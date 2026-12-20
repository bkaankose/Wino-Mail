using System;

namespace Wino.Core.Domain.Models.MimeBackfill;

/// <summary>Where the background download of an account's mail stands, for the Storage page.</summary>
public enum AccountDownloadState
{
    /// <summary>The account has no mail to download (no mail access, or this app does not download mail in the background).</summary>
    NotApplicable,

    /// <summary>The download starts after the account's first synchronization.</summary>
    WaitingForSynchronization,

    Downloading,

    /// <summary>The download waits for a reason in <see cref="AccountDownloadPauseReason"/>.</summary>
    Paused,

    /// <summary>The account needs the user (sign-in or another account issue); nothing is downloaded until it is fixed.</summary>
    NeedsAttention,

    Completed
}

public enum AccountDownloadPauseReason
{
    None,

    /// <summary>The server throttled the download; it continues by itself.</summary>
    ServerBackoff,

    /// <summary>The device has no network.</summary>
    Offline,

    /// <summary>The server could not be reached; the download tries again soon.</summary>
    ServerUnreachable,

    /// <summary>Less than 2 GB is free on the drive of the downloaded mail; the user must free space.</summary>
    LowDiskSpace
}

public sealed record AccountDownloadStatus(Guid AccountId, AccountDownloadState State, AccountDownloadPauseReason PauseReason = AccountDownloadPauseReason.None);
