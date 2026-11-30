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
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Services;

/// <summary>
/// Follow-up reminders are local state with no server to confirm them, so they are written at once. The table is small
/// and kept in memory as well, so every stored mail can be checked against it without a query.
/// </summary>
public sealed class MailFollowUpService : BaseDatabaseService, IMailFollowUpService, IRecipient<AccountSynchronizationCompleted>, IDisposable
{
    // A timer cannot wait longer than about 49 days; a far reminder re-arms on the way.
    private static readonly TimeSpan MaximumTimerWait = TimeSpan.FromDays(1);

    // The sent copy of a message without a matching Message-ID is accepted by its thread when it was stored after the
    // reminder was armed; providers that rewrite the Message-ID on send store the copy a little after the send.
    private static readonly TimeSpan BindByThreadTolerance = TimeSpan.FromMinutes(2);

    private readonly ILogger _logger = Log.ForContext<MailFollowUpService>();
    private readonly IAccountService _accountService;
    private readonly IMailSnoozeService _snoozeService;
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private readonly SemaphoreSlim _changeLock = new(1, 1);
    private readonly Lock _rowsLock = new();
    private readonly List<MailFollowUpReminder> _rows = [];
    private readonly HashSet<Guid> _synchronizedAccounts = [];
    private Timer? _timer;
    private bool _isLoaded;

    public MailFollowUpService(IDatabaseService databaseService, IMessenger messenger, IAccountService accountService, IMailSnoozeService snoozeService)
        : base(databaseService, messenger)
    {
        _accountService = accountService;
        _snoozeService = snoozeService;

        // Registered at construction so no synchronization that completes before InitializeAsync is missed.
        Messenger.Register<MailFollowUpService, AccountSynchronizationCompleted>(this, static (service, message) => service.Receive(message));
    }

    public bool HasAny
    {
        get
        {
            lock (_rowsLock)
                return _rows.Count > 0;
        }
    }

    public async Task InitializeAsync()
    {
        if (_isLoaded) return;

        await _loadLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_isLoaded) return;

            var rows = await Connection.Table<MailFollowUpReminder>().ToListAsync().ConfigureAwait(false);
            lock (_rowsLock)
            {
                _rows.Clear();
                _rows.AddRange(rows);
            }

            _isLoaded = true;
        }
        finally
        {
            _loadLock.Release();
        }

        ArmTimer();
    }

    public MailFollowUpReminder? Find(MailCopy mail)
    {
        if (mail == null) return null;

        var accountId = MailConversationIdentity.AccountId(mail);
        lock (_rowsLock)
            return _rows.FirstOrDefault(row => row.Matches(accountId, mail))?.Clone();
    }

    public async Task<MailFollowUpReminder?> SetAsync(MailCopy sentMail, DateTime dueUtc)
    {
        ArgumentNullException.ThrowIfNull(sentMail);

        var messageId = MailHeaderExtensions.NormalizeMessageId(sentMail.MessageId);
        if (string.IsNullOrEmpty(messageId))
            throw new InvalidOperationException("The message has no Message-ID to watch for replies.");

        var accountId = MailConversationIdentity.AccountId(sentMail);
        if (accountId == Guid.Empty)
            throw new InvalidOperationException("The message has no account.");

        await InitializeAsync().ConfigureAwait(false);

        var sentAtUtc = sentMail.CreationDate == default ? DateTime.UtcNow : sentMail.CreationDate;
        var threadId = string.IsNullOrWhiteSpace(sentMail.ThreadId) ? null : sentMail.ThreadId;

        await _changeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var probe = new MailFollowUpReminder { MailAccountId = accountId, MessageId = messageId, ThreadId = threadId, SentAtUtc = sentAtUtc };
            if (await HasReplyAsync(probe).ConfigureAwait(false))
                return null;

            var row = FindRow(accountId, messageId);
            if (row != null)
            {
                row.DueAtUtc = dueUtc;
                row.SentAtUtc ??= sentAtUtc;
                row.ThreadId = threadId ?? row.ThreadId;
                await Connection.UpdateAsync(row, typeof(MailFollowUpReminder)).ConfigureAwait(false);
            }
            else
            {
                row = new MailFollowUpReminder
                {
                    Id = Guid.NewGuid(),
                    MailAccountId = accountId,
                    MessageId = messageId,
                    ThreadId = threadId,
                    DueAtUtc = dueUtc,
                    SentAtUtc = sentAtUtc,
                    CreatedAtUtc = DateTime.UtcNow
                };

                await Connection.InsertAsync(row, typeof(MailFollowUpReminder)).ConfigureAwait(false);
                lock (_rowsLock)
                    _rows.Add(row);
            }

            _logger.Information("Follow-up reminder set until {Due:u}.", dueUtc);
            ArmTimer();

            var stored = row.Clone();
            ReportUIChange(new MailFollowUpChanged(MailFollowUpChangeReason.Set, [stored]));
            return stored;
        }
        finally
        {
            _changeLock.Release();
        }
    }

    public async Task ArmOutgoingAsync(Guid accountId, string messageId, string? threadId, DateTime dueUtc)
    {
        var normalized = MailHeaderExtensions.NormalizeMessageId(messageId);
        if (accountId == Guid.Empty || string.IsNullOrEmpty(normalized)) return;

        await InitializeAsync().ConfigureAwait(false);

        await _changeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var row = FindRow(accountId, normalized);
            if (row != null)
            {
                row.DueAtUtc = dueUtc;
                row.ThreadId = string.IsNullOrWhiteSpace(threadId) ? row.ThreadId : threadId;
                await Connection.UpdateAsync(row, typeof(MailFollowUpReminder)).ConfigureAwait(false);
            }
            else
            {
                row = new MailFollowUpReminder
                {
                    Id = Guid.NewGuid(),
                    MailAccountId = accountId,
                    MessageId = normalized,
                    ThreadId = string.IsNullOrWhiteSpace(threadId) ? null : threadId,
                    DueAtUtc = dueUtc,
                    CreatedAtUtc = DateTime.UtcNow
                };

                await Connection.InsertAsync(row, typeof(MailFollowUpReminder)).ConfigureAwait(false);
                lock (_rowsLock)
                    _rows.Add(row);
            }

            _logger.Information("Follow-up reminder armed for an outgoing message until {Due:u}.", dueUtc);
            ArmTimer();
            ReportUIChange(new MailFollowUpChanged(MailFollowUpChangeReason.Set, [row.Clone()]));
        }
        finally
        {
            _changeLock.Release();
        }
    }

    public async Task CancelOutgoingAsync(Guid accountId, string messageId)
    {
        var normalized = MailHeaderExtensions.NormalizeMessageId(messageId);
        if (string.IsNullOrEmpty(normalized)) return;

        await InitializeAsync().ConfigureAwait(false);

        await _changeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (FindRow(accountId, normalized) is { } row)
                await RemoveAsync([row], MailFollowUpChangeReason.Cancelled).ConfigureAwait(false);
        }
        finally
        {
            _changeLock.Release();
        }
    }

    public async Task<IReadOnlyList<MailFollowUpReminder>> CancelAsync(IEnumerable<MailCopy> mails)
    {
        await InitializeAsync().ConfigureAwait(false);
        if (!HasAny) return [];

        await _changeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var rows = new List<MailFollowUpReminder>();
            lock (_rowsLock)
            {
                foreach (var mail in mails ?? [])
                {
                    if (mail == null) continue;

                    var accountId = MailConversationIdentity.AccountId(mail);
                    foreach (var row in _rows.Where(row => row.Matches(accountId, mail)))
                    {
                        if (rows.All(existing => existing.Id != row.Id))
                            rows.Add(row);
                    }
                }
            }

            return await RemoveAsync(rows, MailFollowUpChangeReason.Cancelled).ConfigureAwait(false);
        }
        finally
        {
            _changeLock.Release();
        }
    }

    public async Task RestoreAsync(IReadOnlyList<MailFollowUpReminder> rows)
    {
        if (rows == null || rows.Count == 0) return;

        await InitializeAsync().ConfigureAwait(false);

        await _changeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var restored = rows.Select(row => row.Clone()).ToList();
            foreach (var row in restored)
            {
                await Connection.InsertOrReplaceAsync(row, typeof(MailFollowUpReminder)).ConfigureAwait(false);
                lock (_rowsLock)
                {
                    _rows.RemoveAll(existing => existing.Id == row.Id);
                    _rows.Add(row);
                }
            }

            ArmTimer();
            ReportUIChange(new MailFollowUpChanged(MailFollowUpChangeReason.Set, restored.Select(row => row.Clone()).ToList()));
        }
        finally
        {
            _changeLock.Release();
        }
    }

    public async Task ObserveStoredMailAsync(MailCopy mail)
    {
        if (mail == null) return;

        await InitializeAsync().ConfigureAwait(false);

        var accountId = MailConversationIdentity.AccountId(mail);
        if (accountId == Guid.Empty || !HasRowsFor(accountId)) return;

        var folderType = mail.AssignedFolder?.SpecialFolderType;
        if (mail.IsDraft || folderType is SpecialFolderType.Draft or SpecialFolderType.Deleted or SpecialFolderType.Junk) return;

        await _changeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (folderType == SpecialFolderType.Sent)
            {
                await BindSentCopyAsync(accountId, mail).ConfigureAwait(false);
                return;
            }

            List<MailFollowUpReminder> answered;
            lock (_rowsLock)
                answered = _rows.Where(row => row.MailAccountId == accountId && IsReplyTo(mail, row)).ToList();

            if (answered.Count == 0) return;

            var ownAddresses = await GetOwnAddressesAsync(accountId).ConfigureAwait(false);
            if (ownAddresses.Contains(mail.FromAddress?.Trim() ?? string.Empty)) return;

            await RemoveAsync(answered, MailFollowUpChangeReason.Replied).ConfigureAwait(false);
        }
        finally
        {
            _changeLock.Release();
        }
    }

    public async Task RemoveOrphansAsync()
    {
        await InitializeAsync().ConfigureAwait(false);

        List<MailFollowUpReminder> rows;
        lock (_rowsLock)
            rows = _rows.Where(row => row.IsBound).ToList();

        if (rows.Count == 0) return;

        await _changeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var orphans = new List<MailFollowUpReminder>();
            foreach (var row in rows)
            {
                if (await FindSentCopyAsync(row).ConfigureAwait(false) == null)
                    orphans.Add(row);
            }

            await RemoveAsync(orphans, MailFollowUpChangeReason.Dropped).ConfigureAwait(false);
        }
        finally
        {
            _changeLock.Release();
        }
    }

    public void Receive(AccountSynchronizationCompleted message)
    {
        if (message.Result != SynchronizationCompletedState.Success) return;

        lock (_rowsLock)
            _synchronizedAccounts.Add(message.AccountId);

        if (HasRowsFor(message.AccountId))
            _ = EvaluateDueAsync(message.AccountId);
    }

    /// <summary>
    /// Settles the due reminders of an account: a reply removes the reminder, no reply brings the conversation back as a
    /// follow-up, and an armed reminder whose message never reached the Sent folder is dropped.
    /// </summary>
    private async Task EvaluateDueAsync(Guid accountId)
    {
        try
        {
            await InitializeAsync().ConfigureAwait(false);

            await _changeLock.WaitAsync().ConfigureAwait(false);
            try
            {
                var now = DateTime.UtcNow;
                List<MailFollowUpReminder> due;
                lock (_rowsLock)
                    due = _rows.Where(row => row.MailAccountId == accountId && row.IsDue(now)).ToList();

                if (due.Count == 0) return;

                var dropped = new List<MailFollowUpReminder>();
                var replied = new List<MailFollowUpReminder>();
                var woke = new List<MailFollowUpReminder>();

                foreach (var row in due)
                {
                    if (!row.IsBound)
                    {
                        dropped.Add(row);
                        continue;
                    }

                    if (await HasReplyAsync(row).ConfigureAwait(false))
                    {
                        replied.Add(row);
                        continue;
                    }

                    var sentCopy = await FindSentCopyAsync(row).ConfigureAwait(false);
                    if (sentCopy == null)
                    {
                        dropped.Add(row);
                        continue;
                    }

                    var threadId = string.IsNullOrWhiteSpace(sentCopy.ThreadId) ? row.ThreadId : sentCopy.ThreadId;
                    await _snoozeService.WakeForFollowUpAsync(accountId, threadId, sentCopy.Id).ConfigureAwait(false);
                    woke.Add(row);
                }

                await RemoveAsync(dropped, MailFollowUpChangeReason.Dropped).ConfigureAwait(false);
                await RemoveAsync(replied, MailFollowUpChangeReason.Replied).ConfigureAwait(false);
                await RemoveAsync(woke, MailFollowUpChangeReason.Due).ConfigureAwait(false);
            }
            finally
            {
                _changeLock.Release();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not settle the due follow-up reminders of account {AccountId}.", accountId);
        }
    }

    private async Task BindSentCopyAsync(Guid accountId, MailCopy mail)
    {
        var messageId = MailHeaderExtensions.NormalizeMessageId(mail.MessageId);
        MailFollowUpReminder? row;
        lock (_rowsLock)
        {
            row = string.IsNullOrEmpty(messageId)
                ? null
                : _rows.FirstOrDefault(candidate => candidate.MailAccountId == accountId
                    && string.Equals(candidate.MessageId, messageId, StringComparison.OrdinalIgnoreCase));

            row ??= _rows.FirstOrDefault(candidate => candidate.MailAccountId == accountId
                && !candidate.IsBound
                && !string.IsNullOrWhiteSpace(candidate.ThreadId)
                && string.Equals(candidate.ThreadId, mail.ThreadId, StringComparison.Ordinal)
                && mail.CreationDate >= candidate.CreatedAtUtc - BindByThreadTolerance);
        }

        if (row == null) return;

        var changed = false;
        if (!row.IsBound)
        {
            row.SentAtUtc = mail.CreationDate == default ? DateTime.UtcNow : mail.CreationDate;
            changed = true;
        }

        if (!string.IsNullOrEmpty(messageId) && !string.Equals(row.MessageId, messageId, StringComparison.OrdinalIgnoreCase))
        {
            row.MessageId = messageId;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(mail.ThreadId) && !string.Equals(row.ThreadId, mail.ThreadId, StringComparison.Ordinal))
        {
            row.ThreadId = mail.ThreadId;
            changed = true;
        }

        if (!changed) return;

        await Connection.UpdateAsync(row, typeof(MailFollowUpReminder)).ConfigureAwait(false);
        _logger.Information("Follow-up reminder {ReminderId} is watching its sent message.", row.Id);
        ReportUIChange(new MailFollowUpChanged(MailFollowUpChangeReason.Set, [row.Clone()]));
    }

    /// <summary>True when a mail from someone else, stored after the message was sent, answers it.</summary>
    private async Task<bool> HasReplyAsync(MailFollowUpReminder row)
    {
        if (string.IsNullOrEmpty(row.MessageId) || row.SentAtUtc is not { } sentAtUtc) return false;

        var senders = await Connection.QueryScalarsAsync<string>(
            "SELECT MailCopy.FromAddress FROM MailCopy INNER JOIN MailItemFolder ON MailCopy.FolderId = MailItemFolder.Id " +
            "WHERE MailItemFolder.MailAccountId = ? AND MailItemFolder.SpecialFolderType NOT IN (?, ?, ?, ?) AND MailCopy.IsDraft = 0 " +
            "AND MailCopy.CreationDate > ? " +
            "AND ((? <> '' AND MailCopy.ThreadId = ?) OR MailCopy.InReplyTo = ? " +
            "OR instr(';' || COALESCE(MailCopy.\"References\", '') || ';', ?) > 0)",
            row.MailAccountId,
            (int)SpecialFolderType.Sent,
            (int)SpecialFolderType.Draft,
            (int)SpecialFolderType.Deleted,
            (int)SpecialFolderType.Junk,
            sentAtUtc,
            row.ThreadId ?? string.Empty,
            row.ThreadId ?? string.Empty,
            row.MessageId,
            $";{row.MessageId};").ConfigureAwait(false);

        if (senders.Count == 0) return false;

        var ownAddresses = await GetOwnAddressesAsync(row.MailAccountId).ConfigureAwait(false);
        return senders.Any(sender => !ownAddresses.Contains(sender?.Trim() ?? string.Empty));
    }

    /// <summary>The newest copy of the watched message outside Drafts, Deleted and Junk, the Sent copy first.</summary>
    private async Task<MailCopy?> FindSentCopyAsync(MailFollowUpReminder row)
    {
        if (string.IsNullOrEmpty(row.MessageId)) return null;

        var copies = await Connection.QueryAsync<MailCopy>(
            "SELECT MailCopy.* FROM MailCopy INNER JOIN MailItemFolder ON MailCopy.FolderId = MailItemFolder.Id " +
            "WHERE MailItemFolder.MailAccountId = ? AND MailItemFolder.SpecialFolderType NOT IN (?, ?, ?) AND MailCopy.IsDraft = 0 " +
            "AND (MailCopy.MessageId = ? OR MailCopy.MessageId = ?) " +
            "ORDER BY (MailItemFolder.SpecialFolderType = ?) DESC, MailCopy.CreationDate DESC LIMIT 1",
            row.MailAccountId,
            (int)SpecialFolderType.Draft,
            (int)SpecialFolderType.Deleted,
            (int)SpecialFolderType.Junk,
            row.MessageId,
            MailHeaderExtensions.ToHeaderMessageId(row.MessageId),
            (int)SpecialFolderType.Sent).ConfigureAwait(false);

        return copies.Count > 0 ? copies[0] : null;
    }

    private static bool IsReplyTo(MailCopy mail, MailFollowUpReminder row)
    {
        if (row.SentAtUtc is not { } sentAtUtc || mail.CreationDate <= sentAtUtc || string.IsNullOrEmpty(row.MessageId)) return false;

        if (!string.IsNullOrWhiteSpace(row.ThreadId) && string.Equals(row.ThreadId, mail.ThreadId, StringComparison.Ordinal)) return true;

        if (string.Equals(MailHeaderExtensions.NormalizeMessageId(mail.InReplyTo), row.MessageId, StringComparison.OrdinalIgnoreCase)) return true;

        return MailHeaderExtensions.SplitMessageIds(mail.References).Contains(row.MessageId, StringComparer.OrdinalIgnoreCase);
    }

    private async Task<HashSet<string>> GetOwnAddressesAsync(Guid accountId)
    {
        var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(account?.Address))
            addresses.Add(account.Address.Trim());

        var aliases = await _accountService.GetAccountAliasesAsync(accountId).ConfigureAwait(false);
        foreach (var alias in aliases ?? [])
        {
            if (!string.IsNullOrWhiteSpace(alias?.AliasAddress))
                addresses.Add(alias.AliasAddress.Trim());
        }

        return addresses;
    }

    private MailFollowUpReminder? FindRow(Guid accountId, string messageId)
    {
        lock (_rowsLock)
            return _rows.FirstOrDefault(row => row.MailAccountId == accountId
                && string.Equals(row.MessageId, messageId, StringComparison.OrdinalIgnoreCase));
    }

    private bool HasRowsFor(Guid accountId)
    {
        lock (_rowsLock)
            return _rows.Any(row => row.MailAccountId == accountId);
    }

    private async Task<IReadOnlyList<MailFollowUpReminder>> RemoveAsync(List<MailFollowUpReminder> rows, MailFollowUpChangeReason reason)
    {
        if (rows.Count == 0) return [];

        foreach (var row in rows)
        {
            await Connection.DeleteAsync<MailFollowUpReminder>(row.Id).ConfigureAwait(false);
        }

        lock (_rowsLock)
        {
            var ids = rows.Select(row => row.Id).ToHashSet();
            _rows.RemoveAll(row => ids.Contains(row.Id));
        }

        _logger.Information("Removed {Count} follow-up reminder(s): {Reason}.", rows.Count, reason);
        ArmTimer();

        var removed = rows.Select(row => row.Clone()).ToList();
        ReportUIChange(new MailFollowUpChanged(reason, removed));
        return removed;
    }

    private void ArmTimer()
    {
        var now = DateTime.UtcNow;
        DateTime? next;
        lock (_rowsLock)
        {
            next = _rows.Where(row => !row.IsDue(now)).Select(row => (DateTime?)row.DueAtUtc).Min();
        }

        if (next is not { } nextUtc)
        {
            _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }

        var wait = nextUtc - now;
        if (wait < TimeSpan.Zero) wait = TimeSpan.Zero;
        if (wait > MaximumTimerWait) wait = MaximumTimerWait;

        _timer ??= new Timer(_ => OnTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _timer.Change(wait, Timeout.InfiniteTimeSpan);
    }

    private void OnTimer()
    {
        var now = DateTime.UtcNow;
        List<Guid> accounts;
        lock (_rowsLock)
        {
            // An account that has not synchronized since Wino started may not have its replies yet; it is settled
            // after its next successful synchronization instead.
            accounts = _rows
                .Where(row => row.IsDue(now) && _synchronizedAccounts.Contains(row.MailAccountId))
                .Select(row => row.MailAccountId)
                .Distinct()
                .ToList();
        }

        foreach (var accountId in accounts)
        {
            _ = EvaluateDueAsync(accountId);
        }

        ArmTimer();
    }

    public void Dispose()
    {
        Messenger.Unregister<AccountSynchronizationCompleted>(this);
        _timer?.Dispose();
        _loadLock.Dispose();
        _changeLock.Dispose();
    }
}
