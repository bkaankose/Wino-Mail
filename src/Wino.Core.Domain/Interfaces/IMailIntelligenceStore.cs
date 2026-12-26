#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Intelligence;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Device-local intelligence storage. Holds Classification and Enrichment artifacts keyed by account,
/// remote message id and content hash.
/// It never stores mail bodies or embeddings.
/// </summary>
public interface IMailIntelligenceStore : IInitializeAsync
{
    bool DatabaseExists { get; }

    // Jobs an earlier build submitted with the v2 job protocol. Removable once no installed
    // build can still hold them.
    Task<IReadOnlyList<LegacyMailIntelligenceJob>> GetLegacyJobsAsync(CancellationToken cancellationToken = default);

    /// <summary>Forgets these legacy jobs, and drops their table once none is left.</summary>
    Task DeleteLegacyJobsAsync(IReadOnlyCollection<Guid> jobIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Imports Classification artifacts in a single transaction. An artifact whose hash does not match
    /// the caller's desired hash for that message is skipped rather than stored.
    /// </summary>
    Task<MailIntelligenceImportResult> ImportClassificationPageAsync(
        Guid localAccountId,
        IReadOnlyList<ClassificationArtifact> artifacts,
        IReadOnlyList<MailIntelligenceItemFailure> failures,
        IReadOnlyDictionary<string, string> desiredHashes,
        CancellationToken cancellationToken = default);

    /// <summary>Imports Enrichment artifacts in their own transaction, separate from Classification.</summary>
    Task<MailIntelligenceImportResult> ImportEnrichmentPageAsync(
        Guid localAccountId,
        IReadOnlyList<EnrichmentArtifact> artifacts,
        IReadOnlyList<MailIntelligenceItemFailure> failures,
        IReadOnlyDictionary<string, string> desiredHashes,
        CancellationToken cancellationToken = default);

    // Artifacts.
    Task<IReadOnlyDictionary<string, ClassificationArtifact>> GetClassificationArtifactsAsync(
        Guid localAccountId, IReadOnlyCollection<string> remoteMessageIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, EnrichmentArtifact>> GetEnrichmentArtifactsAsync(
        Guid localAccountId, IReadOnlyCollection<string> remoteMessageIds, CancellationToken cancellationToken = default);

    /// <summary>The messages that have a server artifact. Rows only the on-device model wrote do not count.</summary>
    Task<IReadOnlySet<string>> GetProcessedMessageIdsAsync(
        Guid localAccountId, IReadOnlyCollection<string> remoteMessageIds, CancellationToken cancellationToken = default);

    // On-device analysis.

    /// <summary>
    /// Stores what the on-device model found, in one transaction. A message without a row gets a local-only row; a
    /// server row keeps its labels and only takes the local scores and pack version. A write without labels creates no
    /// label row: its insight row, empty when nothing was found, records the analysis.
    /// </summary>
    Task SaveLocalAnalysisAsync(Guid localAccountId, IReadOnlyList<LocalAnalysisWrite> writes, CancellationToken cancellationToken = default);

    /// <summary>
    /// The messages the on-device model already analysed with <paramref name="packVersion"/>. A message in
    /// <paramref name="labelFreeIds"/> also counts when only its insights were stored with that pack.
    /// </summary>
    Task<IReadOnlySet<string>> GetLocallyAnalysedIdsAsync(
        Guid localAccountId,
        IReadOnlyCollection<string> remoteMessageIds,
        string packVersion,
        IReadOnlySet<string> labelFreeIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// True when the on-device model analysed mail of the account without writing its labels (mail Intelligence was
    /// going to classify) and no server row replaced them yet.
    /// </summary>
    Task<bool> HasLabelFreeAnalysisAsync(Guid localAccountId, CancellationToken cancellationToken = default);

    /// <summary>Null when the on-device model never analysed the message.</summary>
    Task<LocalStoredInsights?> GetLocalInsightsAsync(Guid localAccountId, string remoteMessageId, CancellationToken cancellationToken = default);

    Task<string?> GetSweptPackVersionAsync(Guid localAccountId, CancellationToken cancellationToken = default);
    Task SetSweptPackVersionAsync(Guid localAccountId, string packVersion, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ClassificationArtifact>> GetBriefingCandidatesAsync(Guid localAccountId, CancellationToken cancellationToken = default);

    Task<DateTime?> GetFirstImportedUtcAsync(Guid localAccountId, string remoteMessageId, CancellationToken cancellationToken = default);

    // Briefing state.
    Task SetIgnoredAsync(Guid localAccountId, string remoteMessageId, string contentHash, bool isIgnored, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, string>> GetIgnoredAsync(Guid localAccountId, CancellationToken cancellationToken = default);
    Task<(DateTime? LastOpenedUtc, DateTime? LastViewedUtc)> GetBriefingViewStateAsync(Guid localAccountId, CancellationToken cancellationToken = default);
    Task MarkBriefingViewedAsync(Guid localAccountId, CancellationToken cancellationToken = default);
    Task MarkBriefingOpenedAsync(Guid localAccountId, CancellationToken cancellationToken = default);

    // Access.
    Task SaveAccessAsync(Guid localAccountId, Guid winoAccountId, Guid mailboxId, bool hasAiPack, bool hasConsent, CancellationToken cancellationToken = default);
    Task<(Guid MailboxId, bool HasAiPack, bool HasConsent)?> GetAccessAsync(Guid localAccountId, CancellationToken cancellationToken = default);

    // Cached account snapshot.
    Task<string?> GetAccountSnapshotJsonAsync(Guid winoAccountId, CancellationToken cancellationToken = default);
    Task SaveAccountSnapshotJsonAsync(Guid winoAccountId, string payload, CancellationToken cancellationToken = default);
    Task DeleteAccountSnapshotsAsync(CancellationToken cancellationToken = default);

    // Lifecycle.
    Task DeleteAccountAsync(Guid localAccountId, CancellationToken cancellationToken = default);

    /// <summary>The line the operating system's text model made of exactly this content, or null.</summary>
    Task<string?> GetDeviceSummaryAsync(Guid localAccountId, Guid fileId, string contentHash, CancellationToken cancellationToken = default);
    Task SaveDeviceSummaryAsync(Guid localAccountId, Guid fileId, string contentHash, string line, CancellationToken cancellationToken = default);

    /// <summary>Deletes what Wino Intelligence made for the account; on-device AI results stay.</summary>
    Task DeleteServerResultsAsync(Guid localAccountId, CancellationToken cancellationToken = default);
    Task DeleteDatabaseAsync(CancellationToken cancellationToken = default);
}
