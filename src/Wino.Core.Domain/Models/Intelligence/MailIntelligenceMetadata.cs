#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Wino.Core.Domain.Models.Intelligence;

/// <summary>
/// What this device knows about one message after processing.
/// Classification supplies the labels, the priority and the briefing decision; Enrichment supplies the
/// headline and summary, and only for messages Classification included. There is deliberately no
/// deadline, due date or status from Intelligence here: those were the least reliable outputs of
/// the previous design and the decision model cannot produce them. <paramref name="LocalAction"/> is the on-device
/// model's action or junk verdict, carried only for rows the device labelled (never over Intelligence's labels).
/// </summary>
public sealed record MailIntelligenceMetadata(
    string RemoteMessageId,
    IReadOnlyList<string> Labels,
    string Priority,
    bool IncludeInBriefing,
    string Headline = "",
    string Summary = "",
    string? LocalAction = null)
{
    public static MailIntelligenceMetadata Empty { get; } = new(string.Empty, [], "normal", false);

    public bool HasLabels => Labels.Count > 0;

    public bool HasHeadline => !string.IsNullOrWhiteSpace(Headline);

    public bool IsHighPriority =>
        string.Equals(Priority, "high", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Priority, "urgent", StringComparison.OrdinalIgnoreCase);

    public static MailIntelligenceMetadata From(ClassificationArtifact classification, EnrichmentArtifact? enrichment = null) => new(
        classification.Key.RemoteMessageId,
        classification.Labels,
        classification.Priority,
        classification.IncludeInBriefing,
        enrichment?.Headline ?? string.Empty,
        enrichment?.Summary ?? string.Empty,
        classification.IsLocalOnly ? classification.LocalAction : null);

    /// <summary>Labels remaining after the user's per-account indicator settings.</summary>
    public IReadOnlyList<string> VisibleLabels(IReadOnlySet<string>? enabledLabels)
        => enabledLabels is null
            ? Labels
            : [.. Labels.Where(enabledLabels.Contains)];
}
