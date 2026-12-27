#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using MimeKit;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reader;
using Wino.Services.Interfaces;
using Wino.Services.Logging;

namespace Wino.Services;

public sealed class MailingListService(IDatabaseService databaseService, IMessenger messenger, IMailUnsubscribeReader unsubscribeReader)
    : BaseDatabaseService(databaseService, messenger), IMailingListService
{
    // Some senders put a new List-Id in every mail; without a limit each mail would add a row.
    private const int MaxListsPerSender = 20;

    private readonly ILogger _logger = Log.ForContext<MailingListService>();
    private readonly ThrottledLog _failureLog = new(TimeSpan.FromMinutes(5));
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public async Task ObserveAsync(Guid accountId, Guid fileId, MimeMessage? message)
    {
        if (message is null || !message.Headers.Contains(HeaderId.ListUnsubscribe) || Connection is null)
            return;

        try
        {
            var mails = await Connection.QueryAsync<MailCopy>(
                "SELECT MailCopy.* FROM MailCopy INNER JOIN MailItemFolder ON MailCopy.FolderId = MailItemFolder.Id " +
                "WHERE MailCopy.FileId = ? AND MailItemFolder.MailAccountId = ? AND MailCopy.IsDraft = 0 " +
                "AND (MailItemFolder.MailboxAddress IS NULL OR MailItemFolder.MailboxAddress = '') " +
                "AND MailItemFolder.SpecialFolderType NOT IN (?, ?, ?)",
                fileId, accountId, (int)SpecialFolderType.Junk, (int)SpecialFolderType.Sent, (int)SpecialFolderType.Draft).ConfigureAwait(false);

            if (mails.FirstOrDefault() is not { } mail || unsubscribeReader.Read(message) is not { } info)
                return;

            // A mail the user sent to a list comes back with the list's headers.
            var ownAddresses = await GetOwnAddressesAsync(accountId).ConfigureAwait(false);
            if (ownAddresses.Contains(NormalizeAddress(mail.FromAddress)))
                return;

            var recipient = message.To.Mailboxes
                .Concat(message.Cc.Mailboxes)
                .Select(mailbox => NormalizeAddress(mailbox.Address))
                .FirstOrDefault(ownAddresses.Contains);

            await SaveAsync(accountId, mail, info, recipient).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (_failureLog.ShouldWrite("observe", out var suppressed))
                _logger.Warning(ex, "Could not read the mailing list of file {FileId} ({Suppressed} more failures in the last 5 minutes).", fileId, suppressed);
        }
    }

    public async Task<IReadOnlyList<MailingListInfo>> GetAllAsync()
    {
        var lists = await Connection.Table<MailingListSubscription>().ToListAsync().ConfigureAwait(false);
        if (lists.Count == 0)
            return [];

        var counts = await Connection.QueryAsync<SenderCount>(
            "SELECT MailItemFolder.MailAccountId AS AccountId, LOWER(TRIM(MailCopy.FromAddress)) AS Address, " +
            "COUNT(DISTINCT MailCopy.Id) AS Total, COUNT(DISTINCT CASE WHEN MailCopy.IsRead = 0 THEN MailCopy.Id END) AS Unread " +
            "FROM MailCopy INNER JOIN MailItemFolder ON MailCopy.FolderId = MailItemFolder.Id " +
            "WHERE MailCopy.CreationDate >= ? AND MailCopy.IsDraft = 0 AND MailItemFolder.SpecialFolderType NOT IN (?, ?, ?) " +
            "GROUP BY MailItemFolder.MailAccountId, LOWER(TRIM(MailCopy.FromAddress))",
            DateTime.UtcNow.AddDays(-MailingListInfo.RecentDays),
            (int)SpecialFolderType.Junk, (int)SpecialFolderType.Sent, (int)SpecialFolderType.Draft).ConfigureAwait(false);

        var countsBySender = counts
            .Where(count => count.Address is not null)
            .ToDictionary(count => (count.AccountId, count.Address!));

        return lists
            .Select(list => countsBySender.TryGetValue((list.MailAccountId, list.SenderAddress), out var count)
                ? new MailingListInfo(list, count.Total, count.Unread)
                : new MailingListInfo(list, 0, 0))
            .ToList();
    }

    public async Task<MailingListSubscription?> GetAsync(Guid mailingListId)
        => await Connection.FindAsync<MailingListSubscription>(mailingListId).ConfigureAwait(false);

    public async Task<MailingListSubscription?> GetOrAddAsync(MailCopy mail, UnsubscribeInfo? info)
    {
        ArgumentNullException.ThrowIfNull(mail);

        var accountId = mail.AssignedAccount?.Id ?? mail.AssignedFolder?.MailAccountId;
        if (accountId is not { } id || info is not { CanUnsubscribe: true })
            return null;

        return await SaveAsync(id, mail, info, recipient: null).ConfigureAwait(false);
    }

    public async Task SaveUnsubscribedAsync(Guid mailingListId, MailingListStatus status)
    {
        await Connection.ExecuteAsync(
            $"UPDATE {nameof(MailingListSubscription)} SET {nameof(MailingListSubscription.Status)} = ?, {nameof(MailingListSubscription.UnsubscribedAtUtc)} = ? WHERE {nameof(MailingListSubscription.Id)} = ?",
            (int)status, DateTime.UtcNow, mailingListId).ConfigureAwait(false);

        // The account can be removed while an unsubscribe is on its way.
        if (await GetAsync(mailingListId).ConfigureAwait(false) is not { } list)
            return;

        _logger.Information("A mailing list of account {AccountId} is now {Status}.", list.MailAccountId, status);
        ReportUIChange(new MailingListChanged(list.MailAccountId, mailingListId, status, EntityUpdateSource.Server));
    }

    private async Task<MailingListSubscription?> SaveAsync(Guid accountId, MailCopy mail, UnsubscribeInfo info, string? recipient)
    {
        var address = NormalizeAddress(mail.FromAddress);
        if (address.Length == 0)
            return null;

        var listId = info.ListId?.Trim() ?? string.Empty;
        var mailMethod = info.Methods.FirstOrDefault(method => method.Method == UnsubscribeMethod.Mail);

        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var list = await Connection.Table<MailingListSubscription>()
                .FirstOrDefaultAsync(row => row.MailAccountId == accountId && row.SenderAddress == address && row.ListId == listId)
                .ConfigureAwait(false);

            // Links in older mail may have expired, so only the newest mail replaces them.
            if (list is not null && list.LastMailDateUtc > mail.CreationDate)
                return list;

            var isNew = list is null;
            list ??= new MailingListSubscription { Id = Guid.NewGuid(), MailAccountId = accountId, SenderAddress = address, ListId = listId };
            list.SenderName = mail.FromName?.Trim() ?? string.Empty;
            list.OneClickUrl = info is { IsOneClick: true, OneClickHeadersSigned: true } ? info.OneClickUrl : null;
            list.WebUrl = info.HttpLink;
            list.MailtoUri = info.MailToLink;
            list.MailRecipients = mailMethod is { MailRecipients.Count: > 0 } ? string.Join(",", mailMethod.MailRecipients) : null;
            list.MailSubject = mailMethod?.MailSubject;
            list.MailBody = mailMethod?.MailBody;
            list.RecipientAddress = recipient ?? list.RecipientAddress;
            list.LastMailDateUtc = mail.CreationDate;

            if (isNew)
            {
                await Connection.InsertAsync(list, typeof(MailingListSubscription)).ConfigureAwait(false);
                await TrimListsOfSenderAsync(list).ConfigureAwait(false);
                ReportUIChange(new MailingListChanged(accountId, list.Id, list.Status, EntityUpdateSource.Server));
                return list;
            }

            // Status is left out: an unsubscribe can finish between the read above and this write.
            await Connection.ExecuteAsync(
                $"UPDATE {nameof(MailingListSubscription)} SET SenderName = ?, OneClickUrl = ?, WebUrl = ?, MailtoUri = ?, MailRecipients = ?, " +
                "MailSubject = ?, MailBody = ?, RecipientAddress = ?, LastMailDateUtc = ? WHERE Id = ?",
                list.SenderName, list.OneClickUrl, list.WebUrl, list.MailtoUri, list.MailRecipients,
                list.MailSubject, list.MailBody, list.RecipientAddress, list.LastMailDateUtc, list.Id).ConfigureAwait(false);

            return list;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private Task TrimListsOfSenderAsync(MailingListSubscription added)
        => Connection.ExecuteAsync(
            $"DELETE FROM {nameof(MailingListSubscription)} WHERE Id IN (SELECT Id FROM {nameof(MailingListSubscription)} " +
            "WHERE MailAccountId = ? AND SenderAddress = ? AND Status = ? AND Id <> ? ORDER BY LastMailDateUtc DESC LIMIT -1 OFFSET ?)",
            added.MailAccountId, added.SenderAddress, (int)MailingListStatus.Receiving, added.Id, MaxListsPerSender - 1);

    private async Task<HashSet<string>> GetOwnAddressesAsync(Guid accountId)
    {
        var account = await Connection.FindAsync<MailAccount>(accountId).ConfigureAwait(false);
        var aliases = await Connection.Table<MailAccountAlias>().Where(alias => alias.AccountId == accountId).ToListAsync().ConfigureAwait(false);

        return aliases
            .Select(alias => NormalizeAddress(alias.AliasAddress))
            .Append(NormalizeAddress(account?.Address))
            .Where(address => address.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string NormalizeAddress(string? address) => address?.Trim().ToLowerInvariant() ?? string.Empty;

    private sealed class SenderCount
    {
        public Guid AccountId { get; set; }
        public string? Address { get; set; }
        public int Total { get; set; }
        public int Unread { get; set; }
    }
}
