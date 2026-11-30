#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Services;

/// <summary>
/// The local send-later queue. It is the owner-approved exception to "no offline queue": rows are written at once
/// because there is no server to confirm them, and the table is small enough to keep in memory as well.
/// </summary>
public sealed class ScheduledSendService : BaseDatabaseService, IScheduledSendService, IDisposable
{
    // A timer cannot wait longer than about 49 days; a far time re-arms on the way.
    private static readonly TimeSpan MaximumTimerWait = TimeSpan.FromDays(1);

    private readonly ILogger _logger = Log.ForContext<ScheduledSendService>();
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private readonly Lock _rowsLock = new();
    private readonly List<ScheduledSend> _rows = [];
    private Timer? _dueTimer;

    // Rows due before the first check (overdue at start) are reported once, by the first timer tick.
    private DateTime _lastDueCheckUtc = DateTime.MinValue;
    private bool _isLoaded;

    public ScheduledSendService(IDatabaseService databaseService, IMessenger messenger) : base(databaseService, messenger)
    {
    }

    public async Task InitializeAsync()
    {
        if (_isLoaded) return;

        await _loadLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_isLoaded) return;

            var rows = await Connection.Table<ScheduledSend>().ToListAsync().ConfigureAwait(false);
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

        ArmDueTimer();
    }

    public ScheduledSend? Find(Guid mailUniqueId)
    {
        lock (_rowsLock)
            return _rows.FirstOrDefault(row => row.MailUniqueId == mailUniqueId)?.Clone();
    }

    public async Task<IReadOnlyList<ScheduledSend>> GetDueAsync(Guid accountId)
    {
        await InitializeAsync().ConfigureAwait(false);

        var now = DateTime.UtcNow;
        lock (_rowsLock)
            return _rows.Where(row => row.MailAccountId == accountId && !row.IsFailed && row.IsDue(now)).Select(row => row.Clone()).ToList();
    }

    public async Task<ScheduledSend> ScheduleAsync(MailCopy draft, DateTime sendAtUtc)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var accountId = draft.AssignedAccount?.Id ?? draft.AssignedFolder?.MailAccountId
            ?? throw new InvalidOperationException("The draft has no account.");

        await InitializeAsync().ConfigureAwait(false);

        ScheduledSend? existing;
        lock (_rowsLock)
            existing = _rows.FirstOrDefault(row => row.MailUniqueId == draft.UniqueId);

        var row = new ScheduledSend
        {
            Id = existing?.Id ?? Guid.NewGuid(),
            MailAccountId = accountId,
            MailUniqueId = draft.UniqueId,
            SendAtUtc = sendAtUtc,
            CreatedAtUtc = DateTime.UtcNow
        };

        await Connection.InsertOrReplaceAsync(row, typeof(ScheduledSend)).ConfigureAwait(false);
        lock (_rowsLock)
        {
            _rows.RemoveAll(stored => stored.MailUniqueId == draft.UniqueId);
            _rows.Add(row);
        }

        _logger.Information("Scheduled draft {MailUniqueId} to send at {SendAt:u}.", draft.UniqueId, sendAtUtc);
        ArmDueTimer();
        ReportUIChange(new ScheduledSendChanged(ScheduledSendChangeReason.Scheduled, [row.Clone()]));

        return row.Clone();
    }

    public async Task CancelAsync(Guid mailUniqueId)
    {
        await InitializeAsync().ConfigureAwait(false);

        List<ScheduledSend> rows;
        lock (_rowsLock)
            rows = _rows.Where(row => row.MailUniqueId == mailUniqueId).ToList();

        await RemoveAsync(rows, ScheduledSendChangeReason.Cancelled).ConfigureAwait(false);
    }

    public async Task CompleteAsync(Guid id)
    {
        await InitializeAsync().ConfigureAwait(false);

        List<ScheduledSend> rows;
        lock (_rowsLock)
            rows = _rows.Where(row => row.Id == id).ToList();

        await RemoveAsync(rows, ScheduledSendChangeReason.Sent).ConfigureAwait(false);
    }

    public async Task MarkFailedAsync(Guid id, string error)
    {
        await InitializeAsync().ConfigureAwait(false);

        ScheduledSend? row;
        lock (_rowsLock)
            row = _rows.FirstOrDefault(stored => stored.Id == id);

        if (row == null) return;

        row.FailedAtUtc = DateTime.UtcNow;
        row.LastError = error;
        await Connection.UpdateAsync(row, typeof(ScheduledSend)).ConfigureAwait(false);

        _logger.Warning("Scheduled send of draft {MailUniqueId} failed: {Error}", row.MailUniqueId, error);
        ArmDueTimer();
        ReportUIChange(new ScheduledSendChanged(ScheduledSendChangeReason.Failed, [row.Clone()]));
    }

    public async Task RemoveOrphansAsync()
    {
        await InitializeAsync().ConfigureAwait(false);

        List<ScheduledSend> rows;
        lock (_rowsLock)
            rows = [.. _rows];

        var orphans = new List<ScheduledSend>();
        foreach (var row in rows)
        {
            var count = await Connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM MailCopy WHERE UniqueId = ? AND IsDraft = 1", row.MailUniqueId).ConfigureAwait(false);

            if (count == 0)
                orphans.Add(row);
        }

        await RemoveAsync(orphans, ScheduledSendChangeReason.Cancelled).ConfigureAwait(false);
    }

    private async Task RemoveAsync(List<ScheduledSend> rows, ScheduledSendChangeReason reason)
    {
        if (rows.Count == 0) return;

        foreach (var row in rows)
        {
            await Connection.DeleteAsync<ScheduledSend>(row.Id).ConfigureAwait(false);
        }

        lock (_rowsLock)
        {
            var ids = rows.Select(row => row.Id).ToHashSet();
            _rows.RemoveAll(row => ids.Contains(row.Id));
        }

        _logger.Information("Removed {Count} scheduled send(s): {Reason}.", rows.Count, reason);
        ArmDueTimer();
        ReportUIChange(new ScheduledSendChanged(reason, rows.Select(row => row.Clone()).ToList()));
    }

    private void ArmDueTimer()
    {
        DateTime? next;
        lock (_rowsLock)
        {
            next = _rows
                .Where(row => !row.IsFailed && row.SendAtUtc > _lastDueCheckUtc)
                .Select(row => (DateTime?)row.SendAtUtc)
                .Min();
        }

        if (next is not { } nextUtc)
        {
            _dueTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }

        var wait = nextUtc - DateTime.UtcNow;
        if (wait < TimeSpan.Zero) wait = TimeSpan.Zero;
        if (wait > MaximumTimerWait) wait = MaximumTimerWait;

        _dueTimer ??= new Timer(_ => OnDueTimer(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _dueTimer.Change(wait, Timeout.InfiniteTimeSpan);
    }

    private void OnDueTimer()
    {
        var now = DateTime.UtcNow;
        List<ScheduledSend> due;
        lock (_rowsLock)
        {
            due = _rows
                .Where(row => !row.IsFailed && row.SendAtUtc > _lastDueCheckUtc && row.IsDue(now))
                .Select(row => row.Clone())
                .ToList();
            _lastDueCheckUtc = now;
        }

        if (due.Count > 0)
            ReportUIChange(new ScheduledSendChanged(ScheduledSendChangeReason.Due, due));

        ArmDueTimer();
    }

    public void Dispose()
    {
        _dueTimer?.Dispose();
        _loadLock.Dispose();
    }
}
