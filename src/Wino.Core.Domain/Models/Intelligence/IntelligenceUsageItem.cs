#nullable enable
using System;

namespace Wino.Core.Domain.Models.Intelligence;

/// <summary>
/// One usage line with a bar, for the heads that still list usage as rows. The shared page view model fills it with the
/// one monthly allowance only.
/// </summary>
public sealed record IntelligenceUsageItem(string Bucket, string DisplayName, int Used, int Limit)
{
    public int Remaining => Math.Max(Limit - Used, 0);

    public bool IsExhausted => Used >= Limit;

    /// <summary>Only for the progress bar.</summary>
    public double Percentage => Limit <= 0 ? 0 : Math.Min(Used * 100d / Limit, 100d);

    public string Value { get; init; } = string.Format(Translator.WinoIntelligence_UsageBucketValue, Used, Limit);
}

public static class IntelligenceUsage
{
    public const string AllowanceBucket = "allowance";

    // The contracts package has no voice bucket id; the API reports spoken assistant requests under this name.
    public const string VoiceBucket = "voice";
}
