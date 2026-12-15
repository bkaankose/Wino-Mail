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
/// the previous design and the decision model cannot produce them. Labels come from Wino Intelligence only: a row the
/// on-device model wrote carries none (rows from earlier packs may still hold its labels, which are not shown).
/// <paramref name="LocalAction"/> is the on-device model's one-time code, carried only for those rows.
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
        classification.IsLocalOnly ? [] : classification.Labels,
        classification.Priority,
        classification.IncludeInBriefing,
        enrichment?.Headline ?? string.Empty,
        enrichment?.Summary ?? string.Empty,
        classification.IsLocalOnly ? LocalCodeOnly(classification.LocalAction) : null);

    // Older packs also stored an action or junk verdict ("required:pay#483920", "junk"); only the code after '#' is kept.
    private static string? LocalCodeOnly(string? stored)
    {
        var codeStart = stored?.IndexOf('#') ?? -1;
        return codeStart >= 0 ? "none" + stored![codeStart..] : null;
    }

    /// <summary>Labels remaining after the user's per-account indicator settings.</summary>
    public IReadOnlyList<string> VisibleLabels(IReadOnlySet<string>? enabledLabels)
        => enabledLabels is null
            ? Labels
            : [.. Labels.Where(enabledLabels.Contains)];
}
