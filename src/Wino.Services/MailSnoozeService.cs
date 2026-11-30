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
/// Snooze rows are local state with no server to confirm them, so they are written at once. The table is small and
/// kept in memory as well, so lists and menus can ask about a conversation without a query.
/// </summary>
public sealed class MailSnoozeService : BaseDatabaseService, IMailSnoozeService, IDisposable
{
    // A timer cannot wait longer than about 49 days; a far snooze re-arms on the way.
    private static readonly TimeSpan MaximumTimerWait = TimeSpan.FromDays(1);

    private readonly ILogger _logger = Log.ForContext<MailSnoozeService>();
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private readonly Lock _rowsLock = new();
    private readonly List<MailSnooze> _rows = [];
    private Timer? _wakeTimer;
    private DateTime _lastWakeCheckUtc = DateTime.UtcNow;
    private bool _isLoaded;

    public MailSnoozeService(IDatabaseService databaseService, IMessenger messenger) : base(databaseService, messenger)
    {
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

            var rows = await Connection.Table<MailSnooze>().ToListAsync().ConfigureAwait(false);
            lock (_rowsLock)
            {
                _rows.Clear();
                _rows.AddRange(rows);
            }

            _lastWakeCheckUtc = DateTime.UtcNow;
            _isLoaded = true;
        }
        finally
        {
            _loadLock.Release();
        }

        ArmWakeTimer();
    }

    public MailSnooze? Find(MailCopy mail)
    {
        if (mail == null) return null;

        var accountId = MailConversationIdentity.AccountId(mail);
        lock (_rowsLock)
            return _rows.FirstOrDefault(row => row.Matches(accountId, mail));
    }

    public async Task<IReadOnlyList<MailSnooze>> GetAllAsync()
    {
        await InitializeAsync().ConfigureAwait(false);

        lock (_rowsLock)
            return _rows.Select(Copy).ToList();
    }

    public async Task<Guid?> GetRepresentativeMailIdAsync(MailSnooze snooze)
    {
        if (snooze == null) return null;

        var matchClause = string.IsNullOrWhiteSpace(snooze.ThreadId) ? "MailCopy.Id = ?" : "MailCopy.ThreadId = ?";

        // A follow-up is about the user's own sent message, which may be the only mail of its conversation.
        var excludedTypes = snooze.Kind == MailSnoozeKind.FollowUp
            ? new[] { SpecialFolderType.Deleted, SpecialFolderType.Junk, SpecialFolderType.Draft }
            : new[] { SpecialFolderType.Deleted, SpecialFolderType.Junk, SpecialFolderType.Sent, SpecialFolderType.Draft };
        var placeholders = string.Join(", ", excludedTypes.Select(_ => "?"));
        var parameters = new List<object> { snooze.MailAccountId };
        parameters.AddRange(excludedTypes.Select(type => (object)(int)type));
        parameters.Add((object?)snooze.ThreadId ?? snooze.MailCopyId ?? string.Empty);

        var mails = await Connection.QueryAsync<MailCopy>(
            "SELECT MailCopy.* FROM MailCopy INNER JOIN MailItemFolder ON MailCopy.FolderId = MailItemFolder.Id " +
            $"WHERE MailItemFolder.MailAccountId = ? AND MailItemFolder.SpecialFolderType NOT IN ({placeholders}) AND MailCopy.IsDraft = 0 AND {matchClause} " +
            "ORDER BY MailCopy.CreationDate DESC LIMIT 1",
            [.. parameters]).ConfigureAwait(false);

        return mails.Count > 0 ? mails[0].UniqueId : null;
    }

    public async Task<IReadOnlyList<MailSnooze>> GetAsync(IEnumerable<Guid> accountIds)
    {
        await InitializeAsync().ConfigureAwait(false);

        var accounts = accountIds.ToHashSet();
        lock (_rowsLock)
            return _rows.Where(row => accounts.Contains(row.MailAccountId)).ToList();
    }

    public async Task<IReadOnlyList<MailSnooze>> SnoozeAsync(IEnumerable<MailCopy> mails, DateTime untilUtc)
    {
        await InitializeAsync().ConfigureAwait(false);

        var stored = new List<MailSnooze>();
        var now = DateTime.UtcNow;

        foreach (var mail in DistinctConversations(mails))
        {
            var existing = Find(mail);
            if (existing != null)
            {
                existing.SnoozedUntilUtc = untilUtc;
                existing.NotifiedAtUtc = null;
                await Connection.UpdateAsync(existing, typeof(MailSnooze)).ConfigureAwait(false);
                stored.Add(existing);
                continue;
            }

            var row = new MailSnooze
            {
                Id = Guid.NewGuid(),
                MailAccountId = MailConversationIdentity.AccountId(mail),
                ThreadId = string.IsNullOrWhiteSpace(mail.ThreadId) ? null : mail.ThreadId,
                MailCopyId = string.IsNullOrWhiteSpace(mail.ThreadId) ? mail.Id : null,
                SnoozedUntilUtc = untilUtc,
                CreatedAtUtc = now
            };

            await Connection.InsertAsync(row, typeof(MailSnooze)).ConfigureAwait(false);
            lock (_rowsLock)
                _rows.Add(row);

            stored.Add(row);
        }

        if (stored.Count > 0)
        {
            _logger.Information("Snoozed {Count} conversation(s) until {Until:u}.", stored.Count, untilUtc);
            ArmWakeTimer();
            ReportUIChange(new MailSnoozeChanged(MailSnoozeChangeReason.Snoozed, stored.Select(Copy).ToList()));
        }

        return stored.Select(Copy).ToList();
    }

    public async Task RestoreAsync(IReadOnlyList<MailSnooze> rows)
    {
        if (rows == null || rows.Count == 0) return;

        await InitializeAsync().ConfigureAwait(false);

        var restored = rows.Select(Copy).ToList();
        foreach (var row in restored)
        {
            await Connection.InsertOrReplaceAsync(row, typeof(MailSnooze)).ConfigureAwait(false);
            lock (_rowsLock)
            {
                _rows.RemoveAll(existing => existing.Id == row.Id);
                _rows.Add(row);
            }
        }

        ArmWakeTimer();

        var now = DateTime.UtcNow;
        var reason = restored.Any(row => !row.IsDue(now)) ? MailSnoozeChangeReason.Snoozed : MailSnoozeChangeReason.Woke;
        ReportUIChange(new MailSnoozeChanged(reason, restored.Select(Copy).ToList()));
    }

    public async Task<IReadOnlyList<MailSnooze>> UnsnoozeAsync(IEnumerable<MailCopy> mails, MailSnoozeChangeReason reason)
    {
        await InitializeAsync().ConfigureAwait(false);

        var rows = new List<MailSnooze>();
        foreach (var mail in mails ?? [])
        {
            if (Find(mail) is { } row && rows.All(existing => existing.Id != row.Id))
                rows.Add(row);
        }

        return await RemoveAsync(rows, reason).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MailSnooze>> ClearDueAsync(IEnumerable<Guid> accountIds)
    {
        await InitializeAsync().ConfigureAwait(false);

        var accounts = accountIds.ToHashSet();
        var now = DateTime.UtcNow;
        List<MailSnooze> due;
        lock (_rowsLock)
            due = _rows.Where(row => accounts.Contains(row.MailAccountId) && row.IsDue(now)).ToList();

        return await RemoveAsync(due, MailSnoozeChangeReason.Cleared).ConfigureAwait(false);
    }

    public async Task EndForThreadAsync(Guid accountId, string threadId)
    {
        if (string.IsNullOrWhiteSpace(threadId)) return;

        await InitializeAsync().ConfigureAwait(false);

        List<MailSnooze> rows;
        lock (_rowsLock)
            rows = _rows.Where(row => row.MailAccountId == accountId && string.Equals(row.ThreadId, threadId, StringComparison.Ordinal)).ToList();

        await RemoveAsync(rows, MailSnoozeChangeReason.Ended).ConfigureAwait(false);
    }

    public async Task<MailSnooze?> WakeForFollowUpAsync(Guid accountId, string? threadId, string? mailCopyId)
    {
        if (accountId == Guid.Empty || (string.IsNullOrWhiteSpace(threadId) && string.IsNullOrWhiteSpace(mailCopyId))) return null;

        await InitializeAsync().ConfigureAwait(false);

        var hasThread = !string.IsNullOrWhiteSpace(threadId);
        var now = DateTime.UtcNow;
        MailSnooze row;
        lock (_rowsLock)
        {
            var existing = _rows.FirstOrDefault(candidate => candidate.MailAccountId == accountId && (hasThread
                ? string.Equals(candidate.ThreadId, threadId, StringComparison.Ordinal)
                : string.IsNullOrWhiteSpace(candidate.ThreadId) && string.Equals(candidate.MailCopyId, mailCopyId, StringComparison.Ordinal)));
            if (existing != null) return Copy(existing);

            row = new MailSnooze
            {
                Id = Guid.NewGuid(),
                MailAccountId = accountId,
                ThreadId = hasThread ? threadId : null,
                MailCopyId = hasThread ? null : mailCopyId,
                // Not later than the last wake check, so the wake timer does not report this row as woken a second time.
                SnoozedUntilUtc = now < _lastWakeCheckUtc ? now : _lastWakeCheckUtc,
                CreatedAtUtc = now,
                Kind = MailSnoozeKind.FollowUp
            };
        }

        await Connection.InsertAsync(row, typeof(MailSnooze)).ConfigureAwait(false);
        lock (_rowsLock)
            _rows.Add(row);

        _logger.Information("A sent message got no reply; its conversation is back.");
        ReportUIChange(new MailSnoozeChanged(MailSnoozeChangeReason.Woke, [Copy(row)]));
        return Copy(row);
    }

    public async Task RemoveOrphansAsync()
    {
        await InitializeAsync().ConfigureAwait(false);

        List<MailSnooze> rows;
        lock (_rowsLock)
            rows = [.. _rows];

        var orphans = new List<MailSnooze>();
        foreach (var row in rows)
        {
            var matchClause = string.IsNullOrWhiteSpace(row.ThreadId) ? "MailCopy.Id = ?" : "MailCopy.ThreadId = ?";
            var count = await Connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM MailCopy INNER JOIN MailItemFolder ON MailCopy.FolderId = MailItemFolder.Id " +
                $"WHERE MailItemFolder.MailAccountId = ? AND MailItemFolder.SpecialFolderType NOT IN (?, ?) AND {matchClause}",
                row.MailAccountId,
                (int)SpecialFolderType.Deleted,
                (int)SpecialFolderType.Junk,
                (object?)row.ThreadId ?? row.MailCopyId ?? string.Empty).ConfigureAwait(false);

            if (count == 0)
                orphans.Add(row);
        }

        if (orphans.Count > 0)
            await RemoveAsync(orphans, MailSnoozeChangeReason.Dropped).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<MailSnooze>> RemoveAsync(List<MailSnooze> rows, MailSnoozeChangeReason reason)
    {
        if (rows.Count == 0) return [];

        foreach (var row in rows)
        {
            await Connection.DeleteAsync<MailSnooze>(row.Id).ConfigureAwait(false);
        }

        lock (_rowsLock)
        {
            var ids = rows.Select(row => row.Id).ToHashSet();
            _rows.RemoveAll(row => ids.Contains(row.Id));
        }

        _logger.Information("Removed {Count} snooze(s): {Reason}.", rows.Count, reason);
        ArmWakeTimer();

        var removed = rows.Select(Copy).ToList();
        ReportUIChange(new MailSnoozeChanged(reason, removed));
        return removed;
    }

    private void ArmWakeTimer()
    {
        var now = DateTime.UtcNow;
        DateTime? next;
        lock (_rowsLock)
        {
            next = _rows.Where(row => !row.IsDue(now)).Select(row => (DateTime?)row.SnoozedUntilUtc).Min();
        }

        if (next is not { } nextUtc)
        {
            _wakeTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }

        var wait = nextUtc - now;
        if (wait < TimeSpan.Zero) wait = TimeSpan.Zero;
        if (wait > MaximumTimerWait) wait = MaximumTimerWait;

        _wakeTimer ??= new Timer(_ => OnWakeTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _wakeTimer.Change(wait, Timeout.InfiniteTimeSpan);
    }

    private void OnWakeTimer()
    {
        var now = DateTime.UtcNow;
        List<MailSnooze> woke;
        lock (_rowsLock)
        {
            woke = _rows
                .Where(row => row.SnoozedUntilUtc > _lastWakeCheckUtc && row.IsDue(now))
                .Select(Copy)
                .ToList();
            _lastWakeCheckUtc = now;
        }

        if (woke.Count > 0)
            ReportUIChange(new MailSnoozeChanged(MailSnoozeChangeReason.Woke, woke));

        ArmWakeTimer();
    }

    private static IEnumerable<MailCopy> DistinctConversations(IEnumerable<MailCopy> mails)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mail in mails ?? [])
        {
            if (mail == null || (string.IsNullOrWhiteSpace(mail.ThreadId) && string.IsNullOrWhiteSpace(mail.Id))) continue;

            var key = $"{MailConversationIdentity.AccountId(mail):N}:{(string.IsNullOrWhiteSpace(mail.ThreadId) ? "id:" + mail.Id : mail.ThreadId)}";
            if (seen.Add(key))
                yield return mail;
        }
    }

    private static MailSnooze Copy(MailSnooze row) => row.Clone();

    public void Dispose()
    {
        _wakeTimer?.Dispose();
        _loadLock.Dispose();
    }
}
