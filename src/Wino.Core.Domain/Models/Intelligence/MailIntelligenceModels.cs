#nullable enable
using System;
using System.Collections.Generic;
using Wino.Mail.Contracts.Content;
using Wino.Mail.Contracts.Intelligence;

namespace Wino.Core.Domain.Models.Intelligence;

public enum MailIntelligenceStageKind
{
    Classification,
    Enrichment,
}

/// <summary>Identity of one artifact. The hash is the freshness key.</summary>
public sealed record MailArtifactKey(string RemoteMessageId, string ContentHash);

/// <param name="Hints">
/// Smart action kinds Classification expects Enrichment to extract, as their wire ids
/// (for example "oneTimeCode").
/// </param>
public sealed record ClassificationArtifact(
    MailArtifactKey Key,
    IReadOnlyList<string> Labels,
    string Priority,
    IReadOnlyList<string> Hints,
    bool IncludeInBriefing,
    DateTime CompletedUtc,
    bool IsLocalOnly = false,
    string? LocalAction = null);

/// <summary>
/// One message the on-device model analysed. <paramref name="Labels"/> are the smart label names without junk;
/// <paramref name="Scores"/> are all label probabilities in the model's order; <paramref name="InsightsJson"/> is null
/// when the model found nothing in the body. <paramref name="SaveLabels"/> is false for mail Wino Intelligence is going
/// to classify: only the insights are kept, and no local-only label row is created. <paramref name="LocalAction"/> is
/// the action or junk verdict as <c>ClassificationArtifactRow.LocalAction</c> stores it.
/// </summary>
public sealed record LocalAnalysisWrite(
    string RemoteMessageId,
    string ContentHash,
    IReadOnlyList<string> Labels,
    IReadOnlyList<float> Scores,
    string PackVersion,
    string? InsightsJson,
    bool SaveLabels = true,
    string? LocalAction = null);

/// <summary>A locally analysed message: the pack that analysed it, and its insights JSON (null when it found nothing).</summary>
public sealed record LocalStoredInsights(string PackVersion, string? Json);

/// <param name="Headline">Briefing headline; empty for mail that is not in the briefing.</param>
/// <param name="Summary">Briefing summary; empty for mail that is not in the briefing.</param>
/// <param name="Actions">Typed smart actions Enrichment extracted, in the order it returned them.</param>
public sealed record EnrichmentArtifact(
    MailArtifactKey Key,
    string Headline,
    string Summary,
    IReadOnlyList<MailSmartAction> Actions,
    DateTime CompletedUtc);

public sealed record MailIntelligenceItemFailure(
    MailArtifactKey Key,
    MailIntelligenceStageKind Stage,
    string ErrorCode);

/// <summary>Outcome of one import.</summary>
public sealed record MailIntelligenceImportResult(
    int Imported,
    int SkippedStale,
    int Failures);

/// <summary>A job an earlier build submitted with the v2 job protocol and never finished.</summary>
public sealed record LegacyMailIntelligenceJob(Guid JobId, Guid MailboxId, DateTime CreatedUtc);

/// <summary>One card in the briefing. Only Classification-included messages become cards.</summary>
public sealed record BriefingCard(
    Guid LocalAccountId,
    Guid MailUniqueId,
    string RemoteMessageId,
    string ContentHash,
    string Subject,
    string SenderName,
    string SenderAddress,
    DateTime ReceivedUtc,
    IReadOnlyList<string> Labels,
    string Priority,
    string Action,
    string? Headline,
    string? Summary,
    DateTime FirstImportedUtc,
    bool IsIgnored)
{
    /// <summary>
    /// A card counts as new when it first arrived after the briefing was last viewed.
    /// This replaces the artifact-revision comparison the old feed used.
    /// </summary>
    public bool IsNewSince(DateTime? lastViewedUtc)
        => lastViewedUtc is null || FirstImportedUtc > lastViewedUtc.Value;
}

/// <summary>Cards for one received day, newest day first.</summary>
public sealed record BriefingDayGroup(DateTime LocalDate, IReadOnlyList<BriefingCard> Cards);
