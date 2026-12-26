#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SQLite;
using Wino.Core.Domain.Entities.Intelligence;

namespace Wino.Services;

/// <summary>Everything the mail flow keeps for the briefing, read in one pass at its start.</summary>
public sealed record BriefingStoreContent(
    List<BriefingLineRow> Lines,
    List<BriefingLineHistoryRow> History,
    List<BriefingMailRow> Mails,
    List<BriefingQueueRow> Queue,
    List<BriefingStateRow> State);

// The mail flow tables. They are created the first time the mail flow reads or writes, so a device that never sets an
// account up keeps the intelligence database exactly as it was.
public sealed partial class MailIntelligenceStore
{
    private static readonly string[] BriefingTables = ["BriefingLine", "BriefingLineHistory", "BriefingMail", "BriefingQueue", "BriefingState"];

    private bool _briefingTablesReady;

    private async Task EnsureBriefingTablesAsync(SQLiteAsyncConnection connection)
    {
        if (_briefingTablesReady)
        {
            return;
        }

        await connection.CreateTableAsync<BriefingLineRow>().ConfigureAwait(false);
        await connection.CreateTableAsync<BriefingLineHistoryRow>().ConfigureAwait(false);
        await connection.CreateTableAsync<BriefingMailRow>().ConfigureAwait(false);
        await connection.CreateTableAsync<BriefingQueueRow>().ConfigureAwait(false);
        await connection.CreateTableAsync<BriefingStateRow>().ConfigureAwait(false);
        _briefingTablesReady = true;
    }

    public async Task<BriefingStoreContent> GetBriefingContentAsync(CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var connection = lease.Connection;
        await EnsureBriefingTablesAsync(connection).ConfigureAwait(false);
        return new BriefingStoreContent(
            await connection.Table<BriefingLineRow>().ToListAsync().ConfigureAwait(false),
            await connection.Table<BriefingLineHistoryRow>().OrderBy(row => row.Id).ToListAsync().ConfigureAwait(false),
            await connection.Table<BriefingMailRow>().ToListAsync().ConfigureAwait(false),
            await connection.Table<BriefingQueueRow>().ToListAsync().ConfigureAwait(false),
            await connection.Table<BriefingStateRow>().ToListAsync().ConfigureAwait(false));
    }

    /// <summary>Runs <paramref name="write"/> in one transaction on the intelligence database.</summary>
    public async Task WriteBriefingAsync(Action<SQLiteConnection> write, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await EnsureBriefingTablesAsync(lease.Connection).ConfigureAwait(false);
        await lease.Connection.RunInTransactionAsync(write).ConfigureAwait(false);
    }

    /// <summary>Removes what the mail flow keeps of one account; used when the account itself is removed.</summary>
    public async Task DeleteBriefingAccountAsync(Guid localAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.RunInTransactionAsync(connection => DeleteBriefingAccount(connection, localAccountId)).ConfigureAwait(false);
    }

    /// <summary>Removes the account's mails, queue and state, and the items its mails opened with their history.</summary>
    private static void DeleteBriefingAccount(SQLiteConnection connection, Guid localAccountId)
    {
        var present = connection.Query<TableNameProjection>(
            "SELECT name AS Name FROM sqlite_master WHERE type = 'table' AND name LIKE 'Briefing%'")
            .Select(static row => row.Name)
            .ToHashSet(StringComparer.Ordinal);
        if (!BriefingTables.All(present.Contains))
        {
            return;
        }

        var prefix = $"{localAccountId:N}|";
        connection.Execute("DELETE FROM BriefingMail WHERE LocalAccountId = ?", localAccountId);
        connection.Execute("DELETE FROM BriefingQueue WHERE LocalAccountId = ?", localAccountId);
        connection.Execute("DELETE FROM BriefingState WHERE Key = ? OR substr(Key, 1, ?) = ?",
            BriefingStateKeys.Backfill(localAccountId), BriefingStateKeys.CodeDismissedPrefix(localAccountId).Length, BriefingStateKeys.CodeDismissedPrefix(localAccountId));
        connection.Execute("DELETE FROM BriefingLineHistory WHERE LineId IN (SELECT Id FROM BriefingLine WHERE substr(OpeningMailKey, 1, ?) = ?)", prefix.Length, prefix);
        connection.Execute("DELETE FROM BriefingLine WHERE substr(OpeningMailKey, 1, ?) = ?", prefix.Length, prefix);
    }

    private sealed class TableNameProjection
    {
        public string Name { get; set; } = string.Empty;
    }
}

/// <summary>Keys of <see cref="BriefingStateRow"/>.</summary>
public static class BriefingStateKeys
{
    /// <summary>The account's older mail from this start date (the value, round-trip format) was queued.</summary>
    public static string Backfill(Guid localAccountId) => $"backfill:{localAccountId:N}";

    /// <summary>The user dismissed the one-time code of this mail.</summary>
    public static string CodeDismissed(string mailKey) => $"code:{mailKey}";

    public static string CodeDismissedPrefix(Guid localAccountId) => $"code:{localAccountId:N}|";
}
