#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reader;
using Wino.Services.Interfaces;

namespace Wino.Services;

public sealed class MailingListService(IDatabaseService databaseService, IMessenger messenger)
    : BaseDatabaseService(databaseService, messenger), IMailingListService
{
    private readonly ILogger _logger = Log.ForContext<MailingListService>();
    private readonly SemaphoreSlim _writeLock = new(1, 1);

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

        return await SaveAsync(id, mail, info).ConfigureAwait(false);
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

    public async Task ReplaceReceivingAsync(IReadOnlyCollection<Guid> accountIds, IReadOnlyCollection<MailingListScanItem> found)
    {
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await Connection.RunInTransactionAsync(transaction =>
            {
                foreach (var accountId in accountIds)
                {
                    var known = transaction.Table<MailingListSubscription>().Where(list => list.MailAccountId == accountId).ToList()
                        .ToDictionary(static list => (list.SenderAddress, list.ListId));
                    var kept = new HashSet<Guid>();

                    foreach (var item in found.Where(item => item.AccountId == accountId))
                    {
                        var address = NormalizeAddress(item.Mail.FromAddress);
                        var listId = GetListId(item.Info);

                        if (!known.TryGetValue((address, listId), out var list))
                        {
                            list = new MailingListSubscription { Id = Guid.NewGuid(), MailAccountId = accountId, SenderAddress = address, ListId = listId };
                            Apply(list, item.Mail, item.Info, item.RecipientAddress);
                            transaction.Insert(list, typeof(MailingListSubscription));
                            known.Add((address, listId), list);
                        }
                        else if (list.LastMailDateUtc <= item.Mail.CreationDate)
                        {
                            Apply(list, item.Mail, item.Info, item.RecipientAddress);
                            transaction.Execute(UpdateSql, GetUpdateArguments(list));
                        }

                        kept.Add(list.Id);
                    }

                    // The status is read again: an unsubscribe can finish during the scan, and its entry always stays.
                    foreach (var gone in known.Values.Where(list => !kept.Contains(list.Id)))
                        transaction.Execute($"DELETE FROM {nameof(MailingListSubscription)} WHERE Id = ? AND Status = ?", gone.Id, (int)MailingListStatus.Receiving);
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    // Status is left out: an unsubscribe can finish between the read of a list and this write.
    private const string UpdateSql =
        $"UPDATE {nameof(MailingListSubscription)} SET SenderName = ?, OneClickUrl = ?, WebUrl = ?, MailtoUri = ?, MailRecipients = ?, " +
        "MailSubject = ?, MailBody = ?, RecipientAddress = ?, LastMailDateUtc = ? WHERE Id = ?";

    private static object?[] GetUpdateArguments(MailingListSubscription list) =>
    [
        list.SenderName, list.OneClickUrl, list.WebUrl, list.MailtoUri, list.MailRecipients,
        list.MailSubject, list.MailBody, list.RecipientAddress, list.LastMailDateUtc, list.Id
    ];

    private static string GetListId(UnsubscribeInfo info) => info.ListId?.Trim() ?? string.Empty;

    private static void Apply(MailingListSubscription list, MailCopy mail, UnsubscribeInfo info, string? recipient)
    {
        var mailMethod = info.Methods.FirstOrDefault(method => method.Method == UnsubscribeMethod.Mail);

        list.SenderName = mail.FromName?.Trim() ?? string.Empty;
        list.OneClickUrl = info is { IsOneClick: true, OneClickHeadersSigned: true } ? info.OneClickUrl : null;
        list.WebUrl = info.HttpLink;
        list.MailtoUri = info.MailToLink;
        list.MailRecipients = mailMethod is { MailRecipients.Count: > 0 } ? string.Join(",", mailMethod.MailRecipients) : null;
        list.MailSubject = mailMethod?.MailSubject;
        list.MailBody = mailMethod?.MailBody;
        list.RecipientAddress = recipient ?? list.RecipientAddress;
        list.LastMailDateUtc = mail.CreationDate;
    }

    private async Task<MailingListSubscription?> SaveAsync(Guid accountId, MailCopy mail, UnsubscribeInfo info)
    {
        var address = NormalizeAddress(mail.FromAddress);
        if (address.Length == 0)
            return null;

        var listId = GetListId(info);

        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var list = await Connection.Table<MailingListSubscription>()
                .FirstOrDefaultAsync(row => row.MailAccountId == accountId && row.SenderAddress == address && row.ListId == listId)
                .ConfigureAwait(false);

            // Links in older mail may have expired, so only the newest mail replaces them.
            if (list is not null && list.LastMailDateUtc > mail.CreationDate)
                return list;

            if (list is null)
            {
                list = new MailingListSubscription { Id = Guid.NewGuid(), MailAccountId = accountId, SenderAddress = address, ListId = listId };
                Apply(list, mail, info, recipient: null);
                await Connection.InsertAsync(list, typeof(MailingListSubscription)).ConfigureAwait(false);
                return list;
            }

            Apply(list, mail, info, recipient: null);
            await Connection.ExecuteAsync(UpdateSql, GetUpdateArguments(list)).ConfigureAwait(false);
            return list;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    internal static string NormalizeAddress(string? address) => address?.Trim().ToLowerInvariant() ?? string.Empty;

    private sealed class SenderCount
    {
        public Guid AccountId { get; set; }
        public string? Address { get; set; }
        public int Total { get; set; }
        public int Unread { get; set; }
    }
}
