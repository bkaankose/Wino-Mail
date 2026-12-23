#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SQLite;
using Wino.Core.Domain.Entities.Intelligence;
using Wino.Core.Domain.Models.Intelligence;

namespace Wino.Services;

/// <summary>Everything the open items briefing keeps, read in one pass at its start.</summary>
public sealed record BriefingStoreContent(
    List<BriefingSubjectRow> Subjects,
    List<BriefingLineRow> Lines,
    List<BriefingLineHistoryRow> History,
    List<BriefingMailRow> Mails,
    List<BriefingQueueRow> Queue,
    List<BriefingStateRow> State);

// The open items briefing tables. They are created only while the briefing switch is on, so with the switch off the
// intelligence database is exactly what it was.
public sealed partial class MailIntelligenceStore
{
    private static readonly string[] BriefingTables =
        ["BriefingSubject", "BriefingLine", "BriefingLineHistory", "BriefingMail", "BriefingQueue", "BriefingState"];

    private static async Task CreateBriefingTablesAsync(SQLiteAsyncConnection connection)
    {
        if (!BriefingOpenItemsSwitch.IsOn)
        {
            return;
        }

        await connection.CreateTableAsync<BriefingSubjectRow>().ConfigureAwait(false);
        await connection.CreateTableAsync<BriefingLineRow>().ConfigureAwait(false);
        await connection.CreateTableAsync<BriefingLineHistoryRow>().ConfigureAwait(false);
        await connection.CreateTableAsync<BriefingMailRow>().ConfigureAwait(false);
        await connection.CreateTableAsync<BriefingQueueRow>().ConfigureAwait(false);
        await connection.CreateTableAsync<BriefingStateRow>().ConfigureAwait(false);
    }

    public async Task<BriefingStoreContent> GetBriefingContentAsync(CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var connection = lease.Connection;
        return new BriefingStoreContent(
            await connection.Table<BriefingSubjectRow>().ToListAsync().ConfigureAwait(false),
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
        await lease.Connection.RunInTransactionAsync(write).ConfigureAwait(false);
    }

    /// <summary>Removes what the briefing keeps of one account; used when the account itself is removed.</summary>
    public async Task DeleteBriefingAccountAsync(Guid localAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.RunInTransactionAsync(connection => DeleteBriefingAccount(connection, localAccountId)).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes what the briefing keeps of one account: its mails and queue, the lines its mails opened, and the subjects
    /// no other account's mail belongs to, with their lines.
    /// </summary>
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
        connection.Execute("DELETE FROM BriefingState WHERE Key = ? OR Key = ?", BriefingStateKeys.Backfill(localAccountId), BriefingStateKeys.Watermark(localAccountId));

        var keptSubjects = connection.Query<SubjectIdsProjection>("SELECT SubjectIds FROM BriefingMail")
            .SelectMany(static row => row.SubjectIds.Split(',', StringSplitOptions.RemoveEmptyEntries))
            .ToHashSet(StringComparer.Ordinal);
        var subjects = connection.Query<IdProjection>("SELECT Id FROM BriefingSubject");
        foreach (var subject in subjects.Where(subject => !keptSubjects.Contains(subject.Id)))
        {
            connection.Execute("DELETE FROM BriefingLineHistory WHERE LineId IN (SELECT Id FROM BriefingLine WHERE SubjectId = ?)", subject.Id);
            connection.Execute("DELETE FROM BriefingLine WHERE SubjectId = ?", subject.Id);
            connection.Execute("DELETE FROM BriefingSubject WHERE Id = ?", subject.Id);
        }

        connection.Execute("DELETE FROM BriefingLineHistory WHERE LineId IN (SELECT Id FROM BriefingLine WHERE substr(OpeningMailKey, 1, ?) = ?)", prefix.Length, prefix);
        connection.Execute("DELETE FROM BriefingLine WHERE substr(OpeningMailKey, 1, ?) = ?", prefix.Length, prefix);
    }

    private sealed class TableNameProjection
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class SubjectIdsProjection
    {
        public string SubjectIds { get; set; } = string.Empty;
    }

    private sealed class IdProjection
    {
        public string Id { get; set; } = string.Empty;
    }
}

/// <summary>Keys of <see cref="BriefingStateRow"/>.</summary>
public static class BriefingStateKeys
{
    /// <summary>The first 30 days of the account were queued.</summary>
    public static string Backfill(Guid localAccountId) => $"backfill:{localAccountId:N}";

    /// <summary>The send time of the account's latest mail the server processed; older mail arriving later is a late mail.</summary>
    public static string Watermark(Guid localAccountId) => $"watermark:{localAccountId:N}";

    /// <summary>The user dismissed the sign-in code of this mail.</summary>
    public static string CodeDismissed(string mailKey) => $"code:{mailKey}";
}
