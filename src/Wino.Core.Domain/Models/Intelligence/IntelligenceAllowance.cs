#nullable enable
using System;
using Wino.Mail.Contracts.Intelligence;

namespace Wino.Core.Domain.Models.Intelligence;

public enum IntelligenceAllowanceState
{
    Normal,
    AlmostUsed,
    UsedUp,
}

/// <summary>
/// The one monthly allowance every Wino Intelligence feature spends, as a percentage. Money, tokens and per-feature
/// counts are never shown.
/// </summary>
public sealed record IntelligenceAllowance(int UsedPercent, IntelligenceAllowanceState State, DateTimeOffset? ResetsAtUtc)
{
    public const int AlmostUsedPercent = 90;

    public bool IsUsedUp => State == IntelligenceAllowanceState.UsedUp;

    /// <summary>Null when the API sent no pool (an older server, or no subscription).</summary>
    public static IntelligenceAllowance? From(AiUsageStatusDto? usage)
    {
        if (usage is null || usage.PoolLimitMicroUsd <= 0)
            return null;

        var isEmpty = usage.IsExhausted || usage.PoolRemainingMicroUsd <= 0;
        int percent;
        if (isEmpty)
        {
            percent = 100;
        }
        else
        {
            // "100%" while something is left would read as used up, so a pool that is not empty stops at 99.
            var raw = Math.Ceiling(Math.Max((double)usage.PoolUsedMicroUsd, 0d) * 100d / usage.PoolLimitMicroUsd);
            percent = (int)Math.Clamp(raw, 0d, 99d);
        }

        var state = isEmpty ? IntelligenceAllowanceState.UsedUp
            : percent >= AlmostUsedPercent ? IntelligenceAllowanceState.AlmostUsed
            : IntelligenceAllowanceState.Normal;

        return new IntelligenceAllowance(percent, state, usage.ResetsAtUtc);
    }

    public string UsedText => IsUsedUp
        ? Translator.WinoIntelligence_Allowance_UsedUp
        : string.Format(Translator.WinoIntelligence_Allowance_UsedPercent, UsedPercent);

    /// <summary>"Resets on …", or the paused sentence once the allowance is used up.</summary>
    public string DescribeDetail(DateTimeOffset? fallbackResetsAtUtc)
    {
        var resetsAt = ResetsAtUtc ?? fallbackResetsAtUtc;
        if (IsUsedUp)
        {
            return resetsAt is DateTimeOffset pausedUntil
                ? string.Format(Translator.WinoIntelligence_Allowance_Paused, pausedUntil.LocalDateTime)
                : Translator.WinoIntelligence_Allowance_PausedNoDate;
        }

        return resetsAt is DateTimeOffset resets
            ? string.Format(Translator.WinoIntelligence_Allowance_Resets, resets.LocalDateTime)
            : string.Empty;
    }
}
