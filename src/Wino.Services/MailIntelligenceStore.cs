#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using SQLite;
using Wino.Core.Domain.Entities.Intelligence;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Contracts.Content;
using Wino.Mail.Contracts.Intelligence;

namespace Wino.Services;

/// <summary>
/// Device-local intelligence database. Separate from the mail database so the cutover is
/// a file delete rather than a migration against live mail.
/// </summary>
public sealed partial class MailIntelligenceStore(
    IApplicationConfiguration applicationConfiguration) : IMailIntelligenceStore, IIntelligenceResultKeyRows, IAsyncDisposable
{
    private const string DatabaseName = "WinoMailIntelligence.db";

    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private SQLiteAsyncConnection? _connection;
    private bool _disposed;

    public bool DatabaseExists => File.Exists(GetDatabasePath());

    public async Task InitializeAsync()
    {
        using var lease = await GetConnectionLeaseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private string GetDatabasePath()
        => Path.Combine(applicationConfiguration.ApplicationDataFolderPath, DatabaseName);

    private async Task<SQLiteAsyncConnection> InitializeConnectionAsync()
    {
        if (_connection is not null)
        {
            return _connection;
        }

        SQLiteAsyncConnection? connection = null;
        try
        {
            Directory.CreateDirectory(applicationConfiguration.ApplicationDataFolderPath);
            connection = new SQLiteAsyncConnection(
                GetDatabasePath(),
                SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.FullMutex);

            await connection.CreateTableAsync<ClassificationArtifactRow>().ConfigureAwait(false);
            await connection.CreateTableAsync<EnrichmentArtifactRow>().ConfigureAwait(false);
            await connection.CreateTableAsync<BriefingIgnoreRow>().ConfigureAwait(false);
            await connection.CreateTableAsync<BriefingViewStateRow>().ConfigureAwait(false);
            await connection.CreateTableAsync<MailIntelligenceAccessRow>().ConfigureAwait(false);
            await connection.CreateTableAsync<AccountIntelligenceSnapshotRow>().ConfigureAwait(false);
            await connection.CreateTableAsync<IntelligenceResultKeyRow>().ConfigureAwait(false);
            await connection.CreateTableAsync<LocalInsightArtifactRow>().ConfigureAwait(false);
            await connection.CreateTableAsync<LocalAnalysisStateRow>().ConfigureAwait(false);
            await connection.CreateTableAsync<DeviceSummaryRow>().ConfigureAwait(false);

            _connection = connection;
            return connection;
        }
        catch
        {
            if (connection is not null)
            {
                try
                {
                    await connection.CloseAsync().ConfigureAwait(false);
                }
                catch
                {
                    // Preserve the initialization failure if closing also fails.
                }
            }

            throw;
        }
    }

    // ---- legacy v2 jobs --------------------------------------------------------------
    // Builds before the streamed route recorded server jobs in a MailIntelligenceJob table.
    // Nothing creates it any more; the coordinator reads what is left once, deletes the jobs
    // on the server and the table goes with the last row. Remove with the v2 cleanup.

    private const string LegacyJobTable = "MailIntelligenceJob";

    public async Task<IReadOnlyList<LegacyMailIntelligenceJob>> GetLegacyJobsAsync(CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        if (!await LegacyJobTableExistsAsync(lease.Connection).ConfigureAwait(false))
        {
            return [];
        }

        var rows = await lease.Connection.QueryAsync<LegacyJobProjection>(
            $"SELECT JobId, MailboxId, CreatedUtc FROM {LegacyJobTable}").ConfigureAwait(false);
        return [.. rows.Select(static row => new LegacyMailIntelligenceJob(row.JobId, row.MailboxId, row.CreatedUtc))];
    }

    public async Task DeleteLegacyJobsAsync(IReadOnlyCollection<Guid> jobIds, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        if (!await LegacyJobTableExistsAsync(lease.Connection).ConfigureAwait(false))
        {
            return;
        }

        await lease.Connection.RunInTransactionAsync(connection =>
        {
            foreach (var jobId in jobIds)
            {
                connection.Execute($"DELETE FROM {LegacyJobTable} WHERE JobId = ?", jobId);
            }

            if (connection.ExecuteScalar<int>($"SELECT COUNT(*) FROM {LegacyJobTable}") == 0)
            {
                connection.Execute($"DROP TABLE {LegacyJobTable}");
            }
        }).ConfigureAwait(false);
    }

    private static async Task<bool> LegacyJobTableExistsAsync(SQLiteAsyncConnection connection)
        => await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = ?", LegacyJobTable).ConfigureAwait(false) > 0;

    private sealed class LegacyJobProjection
    {
        public Guid JobId { get; set; }
        public Guid MailboxId { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    // ---- imports -------------------------------------------------------------------

    public async Task<MailIntelligenceImportResult> ImportClassificationPageAsync(
        Guid localAccountId,
        IReadOnlyList<ClassificationArtifact> artifacts,
        IReadOnlyList<MailIntelligenceItemFailure> failures,
        IReadOnlyDictionary<string, string> desiredHashes,
        CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);

        var fresh = new List<ClassificationArtifact>();
        var stale = 0;
        foreach (var artifact in artifacts)
        {
            if (IsStale(artifact.Key, desiredHashes))
            {
                stale++;
                continue;
            }

            fresh.Add(artifact);
        }

        var now = DateTime.UtcNow;
        var existing = new Dictionary<string, ClassificationArtifactRow>(StringComparer.Ordinal);
        foreach (var chunk in fresh.Select(static x => x.Key.RemoteMessageId).Distinct(StringComparer.Ordinal).Chunk(400))
        {
            foreach (var row in await QueryByIdsAsync<ClassificationArtifactRow>(lease.Connection, "ClassificationArtifact", localAccountId, chunk).ConfigureAwait(false))
            {
                existing[row.RemoteMessageId] = row;
            }
        }

        await lease.Connection.RunInTransactionAsync(connection =>
        {
            foreach (var artifact in fresh)
            {
                existing.TryGetValue(artifact.Key.RemoteMessageId, out var current);
                connection.InsertOrReplace(new ClassificationArtifactRow
                {
                    Key = ClassificationArtifactRow.BuildKey(localAccountId, artifact.Key.RemoteMessageId),
                    LocalAccountId = localAccountId,
                    RemoteMessageId = artifact.Key.RemoteMessageId,
                    ContentHash = artifact.Key.ContentHash,
                    Labels = string.Join(',', artifact.Labels),
                    Priority = artifact.Priority,
                    Hints = string.Join(',', artifact.Hints),
                    IncludeInBriefing = artifact.IncludeInBriefing,
                    CompletedUtc = artifact.CompletedUtc,
                    // Re-importing the same identity keeps the original arrival time, so a duplicate result never
                    // makes an old card look new. A row only the local model wrote never counted as an arrival.
                    FirstImportedUtc = current is { IsLocalOnly: false } ? current.FirstImportedUtc : now,
                    IsLocalOnly = false,
                    LocalScores = current?.LocalScores,
                    LocalPackVersion = current?.LocalPackVersion,
                    LocalAction = current?.LocalAction,
                }, typeof(ClassificationArtifactRow));
            }
        }).ConfigureAwait(false);

        return new MailIntelligenceImportResult(fresh.Count, stale, failures.Count);
    }

    public async Task<MailIntelligenceImportResult> ImportEnrichmentPageAsync(
        Guid localAccountId,
        IReadOnlyList<EnrichmentArtifact> artifacts,
        IReadOnlyList<MailIntelligenceItemFailure> failures,
        IReadOnlyDictionary<string, string> desiredHashes,
        CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);

        var fresh = new List<EnrichmentArtifact>();
        var stale = 0;
        foreach (var artifact in artifacts)
        {
            if (IsStale(artifact.Key, desiredHashes))
            {
                stale++;
                continue;
            }

            fresh.Add(artifact);
        }

        var now = DateTime.UtcNow;
        var existing = await LoadFirstImportedAsync<EnrichmentArtifactRow>(
            lease.Connection, localAccountId, fresh.Select(x => x.Key.RemoteMessageId)).ConfigureAwait(false);

        await lease.Connection.RunInTransactionAsync(connection =>
        {
            foreach (var artifact in fresh)
            {
                connection.InsertOrReplace(new EnrichmentArtifactRow
                {
                    Key = EnrichmentArtifactRow.BuildKey(localAccountId, artifact.Key.RemoteMessageId),
                    LocalAccountId = localAccountId,
                    RemoteMessageId = artifact.Key.RemoteMessageId,
                    ContentHash = artifact.Key.ContentHash,
                    Headline = artifact.Headline,
                    Summary = artifact.Summary,
                    ActionsJson = SerializeActions(artifact.Actions),
                    CompletedUtc = artifact.CompletedUtc,
                    FirstImportedUtc = existing.TryGetValue(artifact.Key.RemoteMessageId, out var first) ? first : now,
                }, typeof(EnrichmentArtifactRow));
            }
        }).ConfigureAwait(false);

        return new MailIntelligenceImportResult(fresh.Count, stale, failures.Count);
    }

    /// <summary>
    /// An artifact is stale when the caller knows a different hash for that message, which
    /// means the content changed after the job was submitted.
    /// </summary>
    private static bool IsStale(MailArtifactKey key, IReadOnlyDictionary<string, string> desiredHashes)
        => desiredHashes.Count > 0 &&
           desiredHashes.TryGetValue(key.RemoteMessageId, out var desired) &&
           !string.Equals(desired, key.ContentHash, StringComparison.OrdinalIgnoreCase);

    private static async Task<Dictionary<string, DateTime>> LoadFirstImportedAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRow>(
        SQLiteAsyncConnection connection,
        Guid localAccountId,
        IEnumerable<string> remoteMessageIds)
        where TRow : new()
    {
        var ids = remoteMessageIds.Distinct(StringComparer.Ordinal).ToArray();
        var result = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        if (ids.Length == 0)
        {
            return result;
        }

        var table = typeof(TRow) == typeof(ClassificationArtifactRow) ? "ClassificationArtifact" : "EnrichmentArtifact";
        foreach (var chunk in ids.Chunk(400))
        {
            var parameters = new object[chunk.Length + 1];
            parameters[0] = localAccountId;
            for (var index = 0; index < chunk.Length; index++)
            {
                parameters[index + 1] = chunk[index];
            }

            var placeholders = string.Join(",", Enumerable.Repeat("?", chunk.Length));
            var rows = await connection.QueryAsync<FirstImportedProjection>(
                $"SELECT RemoteMessageId, FirstImportedUtc FROM {table} WHERE LocalAccountId = ? AND RemoteMessageId IN ({placeholders})",
                parameters).ConfigureAwait(false);

            foreach (var row in rows)
            {
                result[row.RemoteMessageId] = row.FirstImportedUtc;
            }
        }

        return result;
    }

    private sealed class FirstImportedProjection
    {
        public string RemoteMessageId { get; set; } = string.Empty;
        public DateTime FirstImportedUtc { get; set; }
    }

    // ---- artifacts -----------------------------------------------------------------

    public async Task<IReadOnlyDictionary<string, ClassificationArtifact>> GetClassificationArtifactsAsync(
        Guid localAccountId, IReadOnlyCollection<string> remoteMessageIds, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<string, ClassificationArtifact>(StringComparer.Ordinal);
        foreach (var chunk in remoteMessageIds.Distinct(StringComparer.Ordinal).Chunk(400))
        {
            var rows = await QueryByIdsAsync<ClassificationArtifactRow>(lease.Connection, "ClassificationArtifact", localAccountId, chunk).ConfigureAwait(false);
            foreach (var row in rows)
            {
                result[row.RemoteMessageId] = Map(row);
            }
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<string, EnrichmentArtifact>> GetEnrichmentArtifactsAsync(
        Guid localAccountId, IReadOnlyCollection<string> remoteMessageIds, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<string, EnrichmentArtifact>(StringComparer.Ordinal);
        foreach (var chunk in remoteMessageIds.Distinct(StringComparer.Ordinal).Chunk(400))
        {
            var rows = await QueryByIdsAsync<EnrichmentArtifactRow>(lease.Connection, "EnrichmentArtifact", localAccountId, chunk).ConfigureAwait(false);
            foreach (var row in rows)
            {
                result[row.RemoteMessageId] = Map(row);
            }
        }

        return result;
    }

    public async Task<IReadOnlySet<string>> GetProcessedMessageIdsAsync(
        Guid localAccountId, IReadOnlyCollection<string> remoteMessageIds, CancellationToken cancellationToken = default)
    {
        var artifacts = await GetClassificationArtifactsAsync(localAccountId, remoteMessageIds, cancellationToken).ConfigureAwait(false);
        return artifacts.Values.Where(static x => !x.IsLocalOnly).Select(static x => x.Key.RemoteMessageId).ToHashSet(StringComparer.Ordinal);
    }

    // ---- on-device analysis --------------------------------------------------------

    public async Task SaveLocalAnalysisAsync(
        Guid localAccountId, IReadOnlyList<LocalAnalysisWrite> writes, CancellationToken cancellationToken = default)
    {
        if (writes.Count == 0)
        {
            return;
        }

        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var existing = new Dictionary<string, ClassificationArtifactRow>(StringComparer.Ordinal);
        foreach (var chunk in writes.Select(static x => x.RemoteMessageId).Distinct(StringComparer.Ordinal).Chunk(400))
        {
            foreach (var row in await QueryByIdsAsync<ClassificationArtifactRow>(lease.Connection, "ClassificationArtifact", localAccountId, chunk).ConfigureAwait(false))
            {
                existing[row.RemoteMessageId] = row;
            }
        }

        var now = DateTime.UtcNow;
        await lease.Connection.RunInTransactionAsync(connection =>
        {
            foreach (var write in writes)
            {
                var key = ClassificationArtifactRow.BuildKey(localAccountId, write.RemoteMessageId);
                var scores = FormatScores(write.Scores);
                if (existing.TryGetValue(write.RemoteMessageId, out var current) && !current.IsLocalOnly)
                {
                    connection.Execute(
                        "UPDATE ClassificationArtifact SET LocalScores = ?, LocalPackVersion = ?, LocalAction = ? WHERE Key = ?",
                        scores, write.PackVersion, write.LocalAction, key);
                }
                else if (write.SaveLabels)
                {
                    connection.InsertOrReplace(new ClassificationArtifactRow
                    {
                        Key = key,
                        LocalAccountId = localAccountId,
                        RemoteMessageId = write.RemoteMessageId,
                        ContentHash = write.ContentHash,
                        Labels = string.Join(',', write.Labels),
                        Priority = "normal",
                        Hints = string.Empty,
                        IncludeInBriefing = false,
                        CompletedUtc = now,
                        FirstImportedUtc = current?.FirstImportedUtc ?? now,
                        IsLocalOnly = true,
                        LocalScores = scores,
                        LocalPackVersion = write.PackVersion,
                        LocalAction = write.LocalAction,
                    }, typeof(ClassificationArtifactRow));
                }

                var marksAnalysis = !write.SaveLabels && (current is null || current.IsLocalOnly);
                if (string.IsNullOrEmpty(write.InsightsJson) && !marksAnalysis)
                {
                    connection.Delete<LocalInsightArtifactRow>(key);
                }
                else
                {
                    connection.InsertOrReplace(new LocalInsightArtifactRow
                    {
                        Key = key,
                        LocalAccountId = localAccountId,
                        RemoteMessageId = write.RemoteMessageId,
                        PackVersion = write.PackVersion,
                        Json = write.InsightsJson ?? string.Empty,
                    }, typeof(LocalInsightArtifactRow));
                }
            }
        }).ConfigureAwait(false);
    }

    public async Task<IReadOnlySet<string>> GetLocallyAnalysedIdsAsync(
        Guid localAccountId,
        IReadOnlyCollection<string> remoteMessageIds,
        string packVersion,
        IReadOnlySet<string> labelFreeIds,
        CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in remoteMessageIds.Distinct(StringComparer.Ordinal).Chunk(400))
        {
            var parameters = new object[chunk.Length + 2];
            parameters[0] = localAccountId;
            parameters[1] = packVersion;
            for (var index = 0; index < chunk.Length; index++)
            {
                parameters[index + 2] = chunk[index];
            }

            var placeholders = string.Join(",", Enumerable.Repeat("?", chunk.Length));
            var rows = await lease.Connection.QueryAsync<RemoteIdProjection>(
                $"SELECT RemoteMessageId FROM ClassificationArtifact WHERE LocalAccountId = ? AND LocalPackVersion = ? AND RemoteMessageId IN ({placeholders})",
                parameters).ConfigureAwait(false);
            foreach (var row in rows)
            {
                result.Add(row.RemoteMessageId);
            }

            // Analysed without labels: mail Intelligence classifies, and mail whose server row arrived after that.
            var insightRows = await lease.Connection.QueryAsync<LabelFreeProjection>(
                $"""
                SELECT i.RemoteMessageId, (c.Key IS NOT NULL AND COALESCE(c.IsLocalOnly, 0) = 0) AS HasServerRow
                FROM LocalInsightArtifact i LEFT JOIN ClassificationArtifact c ON c.Key = i.Key
                WHERE i.LocalAccountId = ? AND i.PackVersion = ? AND i.RemoteMessageId IN ({placeholders})
                """,
                parameters).ConfigureAwait(false);
            foreach (var row in insightRows)
            {
                if (row.HasServerRow || labelFreeIds.Contains(row.RemoteMessageId))
                {
                    result.Add(row.RemoteMessageId);
                }
            }
        }

        return result;
    }

    public async Task<bool> HasLabelFreeAnalysisAsync(Guid localAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        return await lease.Connection.ExecuteScalarAsync<int>(
            """
            SELECT EXISTS (
                SELECT 1 FROM LocalInsightArtifact i LEFT JOIN ClassificationArtifact c ON c.Key = i.Key
                WHERE i.LocalAccountId = ? AND (c.Key IS NULL OR (c.IsLocalOnly = 1 AND COALESCE(c.LocalPackVersion, '') <> i.PackVersion)))
            """,
            localAccountId).ConfigureAwait(false) == 1;
    }

    public async Task<LocalStoredInsights?> GetLocalInsightsAsync(
        Guid localAccountId, string remoteMessageId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var key = ClassificationArtifactRow.BuildKey(localAccountId, remoteMessageId);
        var packVersion = await lease.Connection.ExecuteScalarAsync<string?>(
            "SELECT LocalPackVersion FROM ClassificationArtifact WHERE Key = ?", key).ConfigureAwait(false);
        var insight = await lease.Connection.FindAsync<LocalInsightArtifactRow>(key).ConfigureAwait(false);

        // Mail Wino Intelligence classifies is analysed without a label row, or keeps the label row an older pack wrote,
        // so an insight row whose pack differs from the label row's is the newer analysis.
        if (insight is not null && insight.PackVersion != packVersion)
        {
            return new LocalStoredInsights(insight.PackVersion, insight.Json.Length > 0 ? insight.Json : null);
        }

        if (string.IsNullOrEmpty(packVersion))
        {
            return null;
        }

        return new LocalStoredInsights(packVersion, insight is not null && insight.Json.Length > 0 ? insight.Json : null);
    }

    public async Task<string?> GetSweptPackVersionAsync(Guid localAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var row = await lease.Connection.FindAsync<LocalAnalysisStateRow>(localAccountId).ConfigureAwait(false);
        return row?.SweptPackVersion;
    }

    public async Task SetSweptPackVersionAsync(Guid localAccountId, string packVersion, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.InsertOrReplaceAsync(new LocalAnalysisStateRow
        {
            LocalAccountId = localAccountId,
            SweptPackVersion = packVersion,
        }, typeof(LocalAnalysisStateRow)).ConfigureAwait(false);
    }

    private static string FormatScores(IReadOnlyList<float> scores)
        => string.Join(',', scores.Select(static score => score.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)));

    private sealed class LabelFreeProjection
    {
        public string RemoteMessageId { get; set; } = string.Empty;
        public bool HasServerRow { get; set; }
    }

    private sealed class RemoteIdProjection
    {
        public string RemoteMessageId { get; set; } = string.Empty;
    }

    public async Task<IReadOnlyList<ClassificationArtifact>> GetBriefingCandidatesAsync(
        Guid localAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var rows = await lease.Connection.Table<ClassificationArtifactRow>()
            .Where(x => x.LocalAccountId == localAccountId && x.IncludeInBriefing)
            .ToListAsync()
            .ConfigureAwait(false);
        return [.. rows.Select(Map)];
    }

    public async Task<DateTime?> GetFirstImportedUtcAsync(
        Guid localAccountId, string remoteMessageId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var row = await lease.Connection.Table<ClassificationArtifactRow>()
            .Where(x => x.LocalAccountId == localAccountId && x.RemoteMessageId == remoteMessageId)
            .FirstOrDefaultAsync()
            .ConfigureAwait(false);
        return row?.FirstImportedUtc;
    }

    private static async Task<List<TRow>> QueryByIdsAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRow>(
        SQLiteAsyncConnection connection, string table, Guid localAccountId, string[] ids)
        where TRow : new()
    {
        var parameters = new object[ids.Length + 1];
        parameters[0] = localAccountId;
        for (var index = 0; index < ids.Length; index++)
        {
            parameters[index + 1] = ids[index];
        }

        var placeholders = string.Join(",", Enumerable.Repeat("?", ids.Length));
        return await connection.QueryAsync<TRow>(
            $"SELECT * FROM {table} WHERE LocalAccountId = ? AND RemoteMessageId IN ({placeholders})",
            parameters).ConfigureAwait(false);
    }

    // ---- briefing state ------------------------------------------------------------

    public async Task SetIgnoredAsync(
        Guid localAccountId, string remoteMessageId, string contentHash, bool isIgnored, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var key = BriefingIgnoreRow.BuildKey(localAccountId, remoteMessageId);
        if (!isIgnored)
        {
            await lease.Connection.DeleteAsync<BriefingIgnoreRow>(key).ConfigureAwait(false);
            return;
        }

        await lease.Connection.InsertOrReplaceAsync(new BriefingIgnoreRow
        {
            Key = key,
            LocalAccountId = localAccountId,
            RemoteMessageId = remoteMessageId,
            ContentHash = contentHash,
            IgnoredUtc = DateTime.UtcNow,
        }, typeof(BriefingIgnoreRow)).ConfigureAwait(false);
    }

    /// <summary>Ignored messages, mapped to the content hash that was ignored.</summary>
    public async Task<IReadOnlyDictionary<string, string>> GetIgnoredAsync(
        Guid localAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var rows = await lease.Connection.Table<BriefingIgnoreRow>()
            .Where(x => x.LocalAccountId == localAccountId)
            .ToListAsync()
            .ConfigureAwait(false);
        return rows.ToDictionary(x => x.RemoteMessageId, x => x.ContentHash, StringComparer.Ordinal);
    }

    public async Task<(DateTime? LastOpenedUtc, DateTime? LastViewedUtc)> GetBriefingViewStateAsync(
        Guid localAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var row = await lease.Connection.Table<BriefingViewStateRow>()
            .Where(x => x.LocalAccountId == localAccountId)
            .FirstOrDefaultAsync()
            .ConfigureAwait(false);
        return (row?.LastOpenedUtc, row?.LastViewedUtc);
    }

    public async Task MarkBriefingViewedAsync(Guid localAccountId, CancellationToken cancellationToken = default)
        => await UpdateViewStateAsync(localAccountId, row => row.LastViewedUtc = DateTime.UtcNow, cancellationToken).ConfigureAwait(false);

    public async Task MarkBriefingOpenedAsync(Guid localAccountId, CancellationToken cancellationToken = default)
        => await UpdateViewStateAsync(localAccountId, row => row.LastOpenedUtc = DateTime.UtcNow, cancellationToken).ConfigureAwait(false);

    private async Task UpdateViewStateAsync(Guid localAccountId, Action<BriefingViewStateRow> mutate, CancellationToken cancellationToken)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var row = await lease.Connection.Table<BriefingViewStateRow>()
            .Where(x => x.LocalAccountId == localAccountId)
            .FirstOrDefaultAsync()
            .ConfigureAwait(false) ?? new BriefingViewStateRow { LocalAccountId = localAccountId };
        mutate(row);
        await lease.Connection.InsertOrReplaceAsync(row, typeof(BriefingViewStateRow)).ConfigureAwait(false);
    }

    // ---- access --------------------------------------------------------------------

    public async Task SaveAccessAsync(
        Guid localAccountId, Guid winoAccountId, Guid mailboxId, bool hasAiPack, bool hasConsent, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.InsertOrReplaceAsync(new MailIntelligenceAccessRow
        {
            LocalAccountId = localAccountId,
            WinoAccountId = winoAccountId,
            MailboxId = mailboxId,
            HasAiPack = hasAiPack,
            HasIntelligenceConsent = hasConsent,
            UpdatedUtc = DateTime.UtcNow,
        }, typeof(MailIntelligenceAccessRow)).ConfigureAwait(false);
    }

    public async Task<(Guid MailboxId, bool HasAiPack, bool HasConsent)?> GetAccessAsync(
        Guid localAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var row = await lease.Connection.Table<MailIntelligenceAccessRow>()
            .Where(x => x.LocalAccountId == localAccountId)
            .FirstOrDefaultAsync()
            .ConfigureAwait(false);
        return row is null ? null : (row.MailboxId, row.HasAiPack, row.HasIntelligenceConsent);
    }

    // ---- cached account snapshot ---------------------------------------------------

    public async Task<string?> GetAccountSnapshotJsonAsync(Guid winoAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        var row = await lease.Connection.Table<AccountIntelligenceSnapshotRow>()
            .Where(x => x.WinoAccountId == winoAccountId)
            .FirstOrDefaultAsync()
            .ConfigureAwait(false);
        return row?.Payload;
    }

    public async Task SaveAccountSnapshotJsonAsync(Guid winoAccountId, string payload, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.InsertOrReplaceAsync(new AccountIntelligenceSnapshotRow
        {
            WinoAccountId = winoAccountId,
            Payload = payload,
            UpdatedUtc = DateTime.UtcNow,
        }, typeof(AccountIntelligenceSnapshotRow)).ConfigureAwait(false);
    }

    public async Task DeleteAccountSnapshotsAsync(CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.ExecuteAsync("DELETE FROM AccountIntelligenceSnapshot").ConfigureAwait(false);
    }

    // ---- result keys ---------------------------------------------------------------

    async Task<IReadOnlyList<IntelligenceResultKeyRow>> IIntelligenceResultKeyRows.GetAllAsync(CancellationToken cancellationToken)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        return await lease.Connection.Table<IntelligenceResultKeyRow>()
            .OrderBy(x => x.CreatedUtc)
            .ToListAsync()
            .ConfigureAwait(false);
    }

    async Task<IntelligenceResultKeyRow?> IIntelligenceResultKeyRows.GetAsync(string keyId, CancellationToken cancellationToken)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        return await lease.Connection.Table<IntelligenceResultKeyRow>()
            .Where(x => x.KeyId == keyId)
            .FirstOrDefaultAsync()
            .ConfigureAwait(false);
    }

    async Task IIntelligenceResultKeyRows.InsertAsync(IntelligenceResultKeyRow row, CancellationToken cancellationToken)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.InsertAsync(row, typeof(IntelligenceResultKeyRow)).ConfigureAwait(false);
    }

    async Task IIntelligenceResultKeyRows.DeleteAsync(string keyId, CancellationToken cancellationToken)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.DeleteAsync<IntelligenceResultKeyRow>(keyId).ConfigureAwait(false);
    }

    async Task IIntelligenceResultKeyRows.DeleteAllAsync(CancellationToken cancellationToken)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.ExecuteAsync("DELETE FROM IntelligenceResultKey").ConfigureAwait(false);
    }

    // ---- summaries of the operating system's text model -------------------------------

    public async Task<string?> GetDeviceSummaryAsync(
        Guid localAccountId, Guid fileId, string contentHash, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        return await lease.Connection.ExecuteScalarAsync<string?>(
            "SELECT Line FROM DeviceSummary WHERE Key = ? AND ContentHash = ?",
            DeviceSummaryRow.BuildKey(localAccountId, fileId),
            contentHash).ConfigureAwait(false);
    }

    public async Task SaveDeviceSummaryAsync(
        Guid localAccountId, Guid fileId, string contentHash, string line, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.InsertOrReplaceAsync(new DeviceSummaryRow
        {
            Key = DeviceSummaryRow.BuildKey(localAccountId, fileId),
            LocalAccountId = localAccountId,
            ContentHash = contentHash,
            Line = line,
            CreatedUtc = DateTime.UtcNow,
        }, typeof(DeviceSummaryRow)).ConfigureAwait(false);
    }

    // ---- lifecycle -----------------------------------------------------------------

    public async Task DeleteAccountAsync(Guid localAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.RunInTransactionAsync(connection =>
        {
            connection.Execute("DELETE FROM ClassificationArtifact WHERE LocalAccountId = ?", localAccountId);
            connection.Execute("DELETE FROM EnrichmentArtifact WHERE LocalAccountId = ?", localAccountId);
            connection.Execute("DELETE FROM BriefingIgnore WHERE LocalAccountId = ?", localAccountId);
            connection.Execute("DELETE FROM BriefingViewState WHERE LocalAccountId = ?", localAccountId);
            connection.Execute("DELETE FROM MailIntelligenceAccess WHERE LocalAccountId = ?", localAccountId);
            connection.Execute("DELETE FROM LocalInsightArtifact WHERE LocalAccountId = ?", localAccountId);
            connection.Execute("DELETE FROM LocalAnalysisState WHERE LocalAccountId = ?", localAccountId);
            connection.Execute("DELETE FROM DeviceSummary WHERE LocalAccountId = ?", localAccountId);
            DeleteBriefingAccount(connection, localAccountId);
        }).ConfigureAwait(false);
    }

    public async Task DeleteServerResultsAsync(Guid localAccountId, CancellationToken cancellationToken = default)
    {
        using var lease = await GetConnectionLeaseAsync(cancellationToken).ConfigureAwait(false);
        await lease.Connection.RunInTransactionAsync(connection =>
        {
            connection.Execute("DELETE FROM ClassificationArtifact WHERE LocalAccountId = ? AND IsLocalOnly = 0", localAccountId);
            connection.Execute("DELETE FROM EnrichmentArtifact WHERE LocalAccountId = ?", localAccountId);
            connection.Execute("DELETE FROM BriefingIgnore WHERE LocalAccountId = ?", localAccountId);
            connection.Execute("DELETE FROM BriefingViewState WHERE LocalAccountId = ?", localAccountId);
            DeleteBriefingAccount(connection, localAccountId);
        }).ConfigureAwait(false);
    }

    public async Task DeleteDatabaseAsync(CancellationToken cancellationToken = default)
    {
        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_connection is not null)
            {
                await _connection.CloseAsync().ConfigureAwait(false);
                _connection = null;
                _briefingTablesReady = false;
            }

            var path = GetDatabasePath();
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var file = path + suffix;
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
        finally
        {
            _operationLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_connection is not null)
        {
            await _connection.CloseAsync().ConfigureAwait(false);
            _connection = null;
        }

        _operationLock.Dispose();
    }

    // ---- mapping -------------------------------------------------------------------

    private static ClassificationArtifact Map(ClassificationArtifactRow row) => new(
        new MailArtifactKey(row.RemoteMessageId, row.ContentHash),
        SplitList(row.Labels),
        row.Priority,
        SplitList(row.Hints),
        row.IncludeInBriefing,
        row.CompletedUtc,
        row.IsLocalOnly,
        row.LocalAction);

    private static EnrichmentArtifact Map(EnrichmentArtifactRow row) => new(
        new MailArtifactKey(row.RemoteMessageId, row.ContentHash),
        row.Headline,
        row.Summary,
        DeserializeActions(row.ActionsJson),
        row.CompletedUtc);

    private static string[] SplitList(string value)
        => string.IsNullOrEmpty(value) ? [] : value.Split(',', StringSplitOptions.RemoveEmptyEntries);

    internal static string SerializeActions(IReadOnlyList<MailSmartAction> actions)
        => actions.Count == 0
            ? string.Empty
            : JsonSerializer.Serialize([.. actions], MailIntelligenceActionsJsonContext.Default.ListMailSmartAction);

    /// <summary>
    /// Reads stored actions back. A payload this build cannot read (an action kind added
    /// later, for example) yields no actions rather than failing: the headline and summary
    /// stand on their own.
    /// </summary>
    internal static IReadOnlyList<MailSmartAction> DeserializeActions(string json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize(json, MailIntelligenceActionsJsonContext.Default.ListMailSmartAction) ?? [];
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            return [];
        }
    }

    private async Task<ConnectionLease> GetConnectionLeaseAsync(CancellationToken cancellationToken)
    {
        await _operationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            var connection = await InitializeConnectionAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new ConnectionLease(connection, _operationLock);
        }
        catch
        {
            _operationLock.Release();
            throw;
        }
    }

    private sealed class ConnectionLease(SQLiteAsyncConnection connection, SemaphoreSlim operationLock) : IDisposable
    {
        public SQLiteAsyncConnection Connection { get; } = connection;

        public void Dispose() => operationLock.Release();
    }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(List<MailSmartAction>))]
internal sealed partial class MailIntelligenceActionsJsonContext : JsonSerializerContext;
