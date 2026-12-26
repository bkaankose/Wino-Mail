using System.Collections.Generic;

namespace Wino.Core.Domain.Models.DeviceAi;

/// <summary>Which mail accounts Wino Intelligence reads. On-device AI works for the others only.</summary>
/// <param name="CoveredAccountNames">The names of the accounts Wino Intelligence is on for.</param>
/// <param name="HasUncoveredAccounts">At least one account is left for on-device AI.</param>
public sealed record DeviceAiCoverage(List<string> CoveredAccountNames, bool HasUncoveredAccounts)
{
    public bool CoversEveryAccount => CoveredAccountNames.Count > 0 && !HasUncoveredAccounts;
}
