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
/// Ignored conversations are local state with no server to confirm them, so the rows are written at once. They are
/// kept in memory as well, because the synchronizers' rule hook asks about every new mail.
/// </summary>
public sealed class IgnoredThreadService : BaseDatabaseService, IIgnoredThreadService
{
    private readonly ILogger _logger = Log.ForContext<IgnoredThreadService>();
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private readonly Lock _keysLock = new();
    private readonly HashSet<(Guid AccountId, string ThreadId)> _keys = [];
    private bool _isLoaded;

    public IgnoredThreadService(IDatabaseService databaseService, IMessenger messenger) : base(databaseService, messenger)
    {
    }

    public async Task InitializeAsync()
    {
        if (_isLoaded) return;

        await _loadLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_isLoaded) return;

            var rows = await Connection.Table<IgnoredMailThread>().ToListAsync().ConfigureAwait(false);
            lock (_keysLock)
            {
                _keys.Clear();
                foreach (var row in rows.Where(row => !string.IsNullOrWhiteSpace(row.ThreadId)))
                {
                    _keys.Add((row.MailAccountId, row.ThreadId));
                }
            }

            _isLoaded = true;
        }
        finally
        {
            _loadLock.Release();
        }
    }

    public bool IsIgnored(Guid accountId, string? threadId)
    {
        if (string.IsNullOrWhiteSpace(threadId)) return false;

        lock (_keysLock)
            return _keys.Contains((accountId, threadId));
    }

    public bool IsIgnored(MailCopy mail)
        => mail != null && IsIgnored(MailConversationIdentity.AccountId(mail), mail.ThreadId);

    public async Task IgnoreAsync(Guid accountId, string threadId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(threadId);

        await InitializeAsync().ConfigureAwait(false);
        if (IsIgnored(accountId, threadId)) return;

        var row = new IgnoredMailThread
        {
            Id = Guid.NewGuid(),
            MailAccountId = accountId,
            ThreadId = threadId,
            CreatedAtUtc = DateTime.UtcNow
        };

        await Connection.InsertAsync(row, typeof(IgnoredMailThread)).ConfigureAwait(false);
        lock (_keysLock)
            _keys.Add((accountId, threadId));

        _logger.Information("Ignoring a conversation of account {AccountId}.", accountId);
        ReportUIChange(new IgnoredThreadChanged(accountId, threadId, true));
    }

    public async Task StopIgnoringAsync(Guid accountId, string threadId)
    {
        if (string.IsNullOrWhiteSpace(threadId)) return;

        await InitializeAsync().ConfigureAwait(false);

        await Connection.Table<IgnoredMailThread>()
            .DeleteAsync(row => row.MailAccountId == accountId && row.ThreadId == threadId)
            .ConfigureAwait(false);

        bool removed;
        lock (_keysLock)
            removed = _keys.Remove((accountId, threadId));

        if (!removed) return;

        _logger.Information("Stopped ignoring a conversation of account {AccountId}.", accountId);
        ReportUIChange(new IgnoredThreadChanged(accountId, threadId, false));
    }

    public async Task<IReadOnlyList<Guid>> GetMailIdsToArchiveAsync(Guid accountId, string threadId)
    {
        if (string.IsNullOrWhiteSpace(threadId)) return [];

        var mails = await Connection.QueryAsync<MailCopy>(
            "SELECT MailCopy.* FROM MailCopy INNER JOIN MailItemFolder ON MailCopy.FolderId = MailItemFolder.Id " +
            "WHERE MailItemFolder.MailAccountId = ? AND MailCopy.ThreadId = ? AND MailCopy.IsDraft = 0 " +
            "AND MailItemFolder.SpecialFolderType IN (?, ?)",
            accountId,
            threadId,
            (int)SpecialFolderType.Inbox,
            (int)SpecialFolderType.Other).ConfigureAwait(false);

        return mails.Select(mail => mail.UniqueId).Distinct().ToList();
    }
}
