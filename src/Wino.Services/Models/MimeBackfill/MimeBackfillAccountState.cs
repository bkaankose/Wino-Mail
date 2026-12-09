#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Services.Models.MimeBackfill;

/// <summary>What the background MIME download remembers about one account between launches.</summary>
public sealed class MimeBackfillAccountState
{
    public const int CurrentVersion = 2;

    /// <summary>Version 1 gave up on a message for good after three failures; its entries are read as deferred.</summary>
    public const int FirstVersion = 1;

    /// <summary>The only reason that drops a message for good: its stored MIME could not be read.</summary>
    public const string UnreadableReason = "unreadable";

    public int Version { get; set; } = CurrentVersion;

    /// <summary>Messages the download deferred after a failure, or dropped because their MIME is unreadable, by file id.</summary>
    public Dictionary<Guid, MimeBackfillSkippedMessage> Skipped { get; set; } = [];

    /// <summary>The provider throttled the download; nothing is fetched for the account before this time.</summary>
    public DateTime? BackoffUntilUtc { get; set; }

    /// <summary>The last back-off, doubled on the next throttle and cleared by a successful download.</summary>
    public int BackoffMinutes { get; set; }

    /// <summary>The user removed downloaded mail older than this; such mail is never downloaded again.</summary>
    public DateTime? UserDeletionWatermarkUtc { get; set; }

    public int Downloaded { get; set; }

    /// <summary>When the three-month cleanup last went through the account's downloaded mail.</summary>
    public DateTime? LastEvictionUtc { get; set; }

    public int Evicted { get; set; }
}

public sealed class MimeBackfillSkippedMessage
{
    public int Attempts { get; set; }

    public DateTime LastAttemptUtc { get; set; }

    public string Reason { get; set; } = string.Empty;

    /// <summary>Never tried again; only a message whose stored MIME could not be read.</summary>
    public bool IsPermanent { get; set; }

    /// <summary>A deferred message is tried again after this time, once every other message of the account is done.</summary>
    public DateTime? RetryAfterUtc { get; set; }
}
