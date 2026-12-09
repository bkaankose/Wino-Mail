#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Services.Models.MimeBackfill;

/// <summary>What the background MIME download remembers about one account between launches.</summary>
public sealed class MimeBackfillAccountState
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>Messages the download gave up on for now or for good, by file id.</summary>
    public Dictionary<Guid, MimeBackfillSkippedMessage> Skipped { get; set; } = [];

    /// <summary>The provider throttled the download; nothing is fetched for the account before this time.</summary>
    public DateTime? BackoffUntilUtc { get; set; }

    /// <summary>The last back-off, doubled on the next throttle and cleared by a successful download.</summary>
    public int BackoffMinutes { get; set; }

    /// <summary>The user removed downloaded mail older than this; such mail is never downloaded again.</summary>
    public DateTime? UserDeletionWatermarkUtc { get; set; }

    public int Downloaded { get; set; }
}

public sealed class MimeBackfillSkippedMessage
{
    public int Attempts { get; set; }

    public DateTime LastAttemptUtc { get; set; }

    public string Reason { get; set; } = string.Empty;

    /// <summary>Never tried again, for example a message larger than the download accepts.</summary>
    public bool IsPermanent { get; set; }
}
