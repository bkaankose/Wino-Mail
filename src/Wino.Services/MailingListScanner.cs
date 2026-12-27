#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.MimeStorage;
using Wino.Services.Interfaces;

namespace Wino.Services;

public sealed class MailingListScanner(
    IDatabaseService databaseService,
    IApplicationConfiguration applicationConfiguration,
    IConfigurationService configurationService,
    IMimeFileService mimeFiles,
    IMailUnsubscribeReader unsubscribeReader,
    IMailingListService mailingLists) : IMailingListScanner
{
    private const string LastScanKey = "MailingListsLastScanUtcTicks";

    // Some senders put a new List-Id in every mail; without a limit each mail would add a row.
    private const int MaxListsPerSender = 20;

    // How many mails of a list are read when the unsubscribe headers of its newest mails cannot be used.
    private const int MaxMailsPerList = 3;

    private readonly ILogger _logger = Log.ForContext<MailingListScanner>();
    private readonly SemaphoreSlim _scanLock = new(1, 1);

    public DateTime? LastScanUtc
        => configurationService.Get(LastScanKey, 0L) is > 0 and var ticks ? new DateTime(ticks, DateTimeKind.Utc) : null;

    public async Task ScanAsync(IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        await _scanLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Parsing is processor work, so it never runs on the caller's thread.
            await Task.Run(() => ScanCoreAsync(progress, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _scanLock.Release();
        }
    }

    private async Task ScanCoreAsync(IProgress<int>? progress, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var accounts = await databaseService.Connection.Table<MailAccount>().ToListAsync().ConfigureAwait(false);
        var mails = await GetMailsAsync().ConfigureAwait(false);
        var candidates = new ConcurrentBag<Candidate>();
        int done = 0, reported = -1;

        void Report()
        {
            var percent = (int)(Interlocked.Increment(ref done) * 100L / mails.Count);
            var last = Volatile.Read(ref reported);

            if (percent > last && Interlocked.CompareExchange(ref reported, percent, last) == last)
                progress?.Report(percent);
        }

        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(mails, options, async (mail, token) =>
        {
            if (await ReadListIdAsync(mail, token).ConfigureAwait(false) is { } listId)
                candidates.Add(new Candidate(mail, MailingListService.NormalizeAddress(mail.FromAddress), listId));

            Report();
        }).ConfigureAwait(false);

        var found = new List<MailingListScanItem>();
        foreach (var account in accounts)
        {
            var ownAddresses = await GetOwnAddressesAsync(account).ConfigureAwait(false);

            // A mail the user sent to a list comes back with the list's headers.
            var senders = candidates
                .Where(candidate => candidate.Mail.AccountId == account.Id && candidate.Sender.Length > 0 && !ownAddresses.Contains(candidate.Sender))
                .GroupBy(static candidate => candidate.Sender);

            foreach (var sender in senders)
            {
                var lists = sender
                    .GroupBy(static candidate => candidate.ListId)
                    .Select(static list => list.OrderByDescending(static candidate => candidate.Mail.CreationDate).ToList())
                    .OrderByDescending(static list => list[0].Mail.CreationDate)
                    .Take(MaxListsPerSender);

                foreach (var list in lists)
                {
                    foreach (var candidate in list.Take(MaxMailsPerList))
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        if (await ReadItemAsync(account.Id, candidate.Mail, ownAddresses, cancellationToken).ConfigureAwait(false) is not { } item)
                            continue;

                        found.Add(item);
                        break;
                    }
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        await mailingLists.ReplaceReceivingAsync(accounts.Select(static account => account.Id).ToList(), found).ConfigureAwait(false);
        configurationService.Set(LastScanKey, DateTime.UtcNow.Ticks);

        _logger.Information("The mailing list scan read {Mails} mails in {Elapsed} ms and found {Lists} lists.", mails.Count, watch.ElapsedMilliseconds, found.Count);
    }

    // A mail in several folders (Gmail labels) has one file.
    private async Task<List<StoredMail>> GetMailsAsync()
    {
        var rows = await databaseService.Connection.QueryAsync<StoredMail>(
            "SELECT MailCopy.FileId, MailItemFolder.MailAccountId AS AccountId, MailCopy.FromAddress, MailCopy.FromName, MAX(MailCopy.CreationDate) AS CreationDate " +
            "FROM MailCopy INNER JOIN MailItemFolder ON MailCopy.FolderId = MailItemFolder.Id " +
            "WHERE MailCopy.IsDraft = 0 AND (MailItemFolder.MailboxAddress IS NULL OR MailItemFolder.MailboxAddress = '') " +
            "AND MailItemFolder.SpecialFolderType NOT IN (?, ?, ?) " +
            "GROUP BY MailItemFolder.MailAccountId, MailCopy.FileId",
            (int)SpecialFolderType.Junk, (int)SpecialFolderType.Sent, (int)SpecialFolderType.Draft).ConfigureAwait(false);

        return rows.Where(mail => File.Exists(GetPath(mail))).ToList();
    }

    private string GetPath(StoredMail mail) => MimeStoragePaths.GetMessagePath(applicationConfiguration, mail.AccountId, mail.FileId);

    /// <summary>The List-Id of a mail with unsubscribe headers (empty when it has none), or null for any other mail.</summary>
    private async Task<string?> ReadListIdAsync(StoredMail mail, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(GetPath(mail), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16 * 1024, useAsync: false);
            var headers = await new MimeParser(stream, MimeFormat.Entity).ParseHeadersAsync(cancellationToken).ConfigureAwait(false);

            return headers.Contains(HeaderId.ListUnsubscribe) ? headers[HeaderId.ListId]?.Trim() ?? string.Empty : null;
        }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
        {
            _logger.Debug(ex, "The mailing list scan skipped file {FileId}.", mail.FileId);
            return null;
        }
    }

    private async Task<MailingListScanItem?> ReadItemAsync(Guid accountId, StoredMail mail, HashSet<string> ownAddresses, CancellationToken cancellationToken)
    {
        try
        {
            var message = (await mimeFiles.GetMimeMessageInformationAsync(mail.FileId, accountId, cancellationToken).ConfigureAwait(false)).MimeMessage;
            if (unsubscribeReader.Read(message) is not { CanUnsubscribe: true } info)
                return null;

            var recipient = message.To.Mailboxes
                .Concat(message.Cc.Mailboxes)
                .Select(static mailbox => MailingListService.NormalizeAddress(mailbox.Address))
                .FirstOrDefault(ownAddresses.Contains);

            var copy = new MailCopy { FileId = mail.FileId, FromAddress = mail.FromAddress ?? string.Empty, FromName = mail.FromName ?? string.Empty, CreationDate = mail.CreationDate };
            return new MailingListScanItem(accountId, copy, info, recipient);
        }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
        {
            _logger.Debug(ex, "The mailing list scan skipped file {FileId}.", mail.FileId);
            return null;
        }
    }

    private async Task<HashSet<string>> GetOwnAddressesAsync(MailAccount account)
    {
        var aliases = await databaseService.Connection.Table<MailAccountAlias>().Where(alias => alias.AccountId == account.Id).ToListAsync().ConfigureAwait(false);

        return aliases
            .Select(static alias => MailingListService.NormalizeAddress(alias.AliasAddress))
            .Append(MailingListService.NormalizeAddress(account.Address))
            .Where(static address => address.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
    }

    private sealed record Candidate(StoredMail Mail, string Sender, string ListId);

    private sealed class StoredMail
    {
        public Guid FileId { get; set; }
        public Guid AccountId { get; set; }
        public string? FromAddress { get; set; }
        public string? FromName { get; set; }
        public DateTime CreationDate { get; set; }
    }
}
