#nullable enable
using System;
using SQLite;

namespace Wino.Core.Domain.Entities.Intelligence;

/// <summary>
/// The Classification decision for one message.
/// Keyed by account, remote message id and content hash: an artifact whose hash no longer
/// matches the locally desired content is stale and is ignored rather than merged.
/// There is no revision column - results are device-local and immutable.
/// </summary>
[Table("ClassificationArtifact")]
public sealed class ClassificationArtifactRow
{
    /// <summary>"{localAccountId:D}|{remoteMessageId}".</summary>
    [PrimaryKey]
    public string Key { get; set; } = string.Empty;

    [Indexed]
    public Guid LocalAccountId { get; set; }

    [Indexed]
    public string RemoteMessageId { get; set; } = string.Empty;

    public string ContentHash { get; set; } = string.Empty;

    /// <summary>Comma-separated smart-label names, lowercase.</summary>
    public string Labels { get; set; } = string.Empty;

    public string Priority { get; set; } = "normal";

    /// <summary>Comma-separated smart action kind ids Classification hinted at, for example "oneTimeCode".</summary>
    public string Hints { get; set; } = string.Empty;

    [Indexed]
    public bool IncludeInBriefing { get; set; }

    public DateTime CompletedUtc { get; set; }

    /// <summary>
    /// When this artifact first landed locally. Drives "new since viewed" in the briefing,
    /// replacing the artifact revision the old change feed used.
    /// </summary>
    [Indexed]
    public DateTime FirstImportedUtc { get; set; }

    /// <summary>
    /// True when only the on-device model produced this row. Rows written before local analysis read NULL, which is
    /// false: they are server rows, so nothing already processed is sent to Intelligence again.
    /// </summary>
    public bool IsLocalOnly { get; set; }

    /// <summary>The local model's probabilities in its label order, invariant culture, comma-separated.</summary>
    public string? LocalScores { get; set; }

    /// <summary>The model pack that analysed the message on this device; null when it was never analysed locally.</summary>
    public string? LocalPackVersion { get; set; }

    /// <summary>
    /// The local model's action or junk verdict ("required:pay", "conditional", "optional:download", "junk"); null when
    /// it saw none or never analysed the message. Kept when a server result replaces the row, like the other local columns.
    /// </summary>
    public string? LocalAction { get; set; }

    public static string BuildKey(Guid localAccountId, string remoteMessageId)
        => $"{localAccountId:D}|{remoteMessageId}";
}

/// <summary>
/// What the on-device model read in one message (dates, people, places and signals) as Wino.AI analysis JSON, with
/// offsets into the analysed body text. Kept out of <see cref="ClassificationArtifactRow"/> so the mail list never
/// loads it. No row when the model found nothing, except for mail Wino Intelligence is going to classify: that mail
/// gets no local label row, so an insight row, with empty JSON when nothing was found, records that it was analysed.
/// </summary>
[Table("LocalInsightArtifact")]
public sealed class LocalInsightArtifactRow
{
    /// <summary>"{localAccountId:D}|{remoteMessageId}", like <see cref="ClassificationArtifactRow.BuildKey"/>.</summary>
    [PrimaryKey]
    public string Key { get; set; } = string.Empty;

    [Indexed]
    public Guid LocalAccountId { get; set; }

    public string RemoteMessageId { get; set; } = string.Empty;
    public string PackVersion { get; set; } = string.Empty;
    public string Json { get; set; } = string.Empty;
}

/// <summary>The model pack whose catch-up sweep over the stored MIME of an account finished.</summary>
[Table("LocalAnalysisState")]
public sealed class LocalAnalysisStateRow
{
    [PrimaryKey]
    public Guid LocalAccountId { get; set; }

    public string? SweptPackVersion { get; set; }
}

/// <summary>The Enrichment output for one message: briefing headline and summary, and smart actions.</summary>
[Table("EnrichmentArtifact")]
public sealed class EnrichmentArtifactRow
{
    [PrimaryKey]
    public string Key { get; set; } = string.Empty;

    [Indexed]
    public Guid LocalAccountId { get; set; }

    [Indexed]
    public string RemoteMessageId { get; set; } = string.Empty;

    public string ContentHash { get; set; } = string.Empty;
    public string Headline { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;

    /// <summary>The typed smart actions as JSON, polymorphic on "kind". Empty when there are none.</summary>
    public string ActionsJson { get; set; } = string.Empty;

    public DateTime CompletedUtc { get; set; }
    public DateTime FirstImportedUtc { get; set; }

    public static string BuildKey(Guid localAccountId, string remoteMessageId)
        => $"{localAccountId:D}|{remoteMessageId}";
}

/// <summary>
/// A briefing card the user dismissed. Keyed by message identity plus content hash, so a
/// message whose content changed comes back rather than staying hidden.
/// </summary>
[Table("BriefingIgnore")]
public sealed class BriefingIgnoreRow
{
    /// <summary>"{localAccountId:D}|{remoteMessageId}".</summary>
    [PrimaryKey]
    public string Key { get; set; } = string.Empty;

    [Indexed]
    public Guid LocalAccountId { get; set; }

    public string RemoteMessageId { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public DateTime IgnoredUtc { get; set; }

    public static string BuildKey(Guid localAccountId, string remoteMessageId)
        => $"{localAccountId:D}|{remoteMessageId}";
}

/// <summary>
/// The one-line summary the operating system's text model made of a message. Kept apart from the server's artifacts, so
/// such a message never counts as processed by Wino Intelligence.
/// </summary>
[Table("DeviceSummary")]
public sealed class DeviceSummaryRow
{
    /// <summary>"{localAccountId:D}|{fileId:D}".</summary>
    [PrimaryKey]
    public string Key { get; set; } = string.Empty;

    [Indexed]
    public Guid LocalAccountId { get; set; }

    /// <summary>The hash of the text and the instructions the line was made from; another hash makes the line stale.</summary>
    public string ContentHash { get; set; } = string.Empty;

    public string Line { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; }

    public static string BuildKey(Guid localAccountId, Guid fileId) => $"{localAccountId:D}|{fileId:D}";
}

/// <summary>When the briefing was last opened and viewed, per account.</summary>
[Table("BriefingViewState")]
public sealed class BriefingViewStateRow
{
    [PrimaryKey]
    public Guid LocalAccountId { get; set; }

    public DateTime? LastOpenedUtc { get; set; }
    public DateTime? LastViewedUtc { get; set; }
}

/// <summary>
/// Per-account intelligence access and the server mailbox id this device submits against.
/// </summary>
[Table("MailIntelligenceAccess")]
public sealed class MailIntelligenceAccessRow
{
    [PrimaryKey]
    public Guid LocalAccountId { get; set; }

    public Guid WinoAccountId { get; set; }
    public Guid MailboxId { get; set; }
    public bool HasAiPack { get; set; }
    public bool HasIntelligenceConsent { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>
/// Cached account-scoped server metadata (billing, consent, usage) so intelligence
/// surfaces render without waiting for the network.
/// </summary>
[Table("AccountIntelligenceSnapshot")]
public sealed class AccountIntelligenceSnapshotRow
{
    [PrimaryKey]
    public Guid WinoAccountId { get; set; }

    public string Payload { get; set; } = "{}";
    public DateTime UpdatedUtc { get; set; }
}
