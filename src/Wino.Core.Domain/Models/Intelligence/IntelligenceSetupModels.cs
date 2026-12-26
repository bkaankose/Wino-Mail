#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Intelligence;

/// <summary>What Wino Intelligence reads in one folder: mail for smart labels, mail for the daily briefing, or both.</summary>
public sealed record IntelligenceFolderChoice(
    string RemoteFolderId,
    string DisplayName,
    SpecialFolderType SpecialFolderType,
    bool SmartLabels,
    bool Briefing)
{
    public bool IsRead => SmartLabels || Briefing;
}

/// <param name="IsReadingMail">A run for the account is going; the setup's older mail is read oldest to newest.</param>
public sealed record IntelligenceSetupState(
    Guid AccountId,
    bool IsSetUp,
    bool IsInitialSyncDone,
    bool IsReadingMail,
    int ReadMessageCount,
    int TotalMessageCount,
    DateTime? StartDateUtc)
{
    public static IntelligenceSetupState NotSetUp(Guid accountId, bool isInitialSyncDone)
        => new(accountId, false, isInitialSyncDone, false, 0, 0, null);
}

/// <param name="MessageCount">Distinct messages on this device in the chosen folders since the start date. A message in two folders counts once.</param>
/// <param name="ApproximateMicroUsdPerMail">The server's fixed average cost of one mail through the mail flow, in micro-USD.</param>
/// <param name="PoolLimitMicroUsd">The AI pool of the current period, in micro-USD. Zero when it is not known.</param>
/// <param name="PoolRemainingMicroUsd">What is left of the pool, in micro-USD.</param>
public sealed record IntelligenceSetupEstimate(
    int MessageCount,
    long ApproximateMicroUsdPerMail,
    long PoolLimitMicroUsd,
    long PoolRemainingMicroUsd)
{
    public bool IsQuotaKnown => PoolLimitMicroUsd > 0;

    public long EstimatedMicroUsd => MessageCount * ApproximateMicroUsdPerMail;

    public bool Fits => !IsQuotaKnown || EstimatedMicroUsd <= PoolRemainingMicroUsd;
}

/// <param name="IsFoldersOnly">Change folders: only the folder step, with Save instead of Next.</param>
public sealed record IntelligenceSetupDialogRequest(
    Guid AccountId,
    string AccountAddress,
    IReadOnlyList<IntelligenceFolderChoice> Folders,
    bool IsFoldersOnly);

/// <param name="StartDateUtc">Null for Only new mail.</param>
public sealed record IntelligenceSetupDialogResult(
    IReadOnlyList<IntelligenceFolderChoice> Folders,
    DateTime? StartDateUtc);

public sealed record IntelligenceDisconnectChoice(bool IsConfirmed, bool DeleteData);
