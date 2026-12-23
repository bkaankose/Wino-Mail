#nullable enable
using System;

namespace Wino.Core.Domain.Models.Intelligence;

/// <summary>
/// The hidden switch of the open items briefing (docs/mail-intelligence.md, "Open items briefing"). Off by default; the
/// user environment variable <c>WINO_BRIEFING_OPEN_ITEMS=1</c> turns it on for the next start. It is read once per process.
/// </summary>
public static class BriefingOpenItemsSwitch
{
    public const string EnvironmentVariable = "WINO_BRIEFING_OPEN_ITEMS";

    public static bool IsOn { get; } = Read();

    private static bool Read()
    {
        try
        {
            return Environment.GetEnvironmentVariable(EnvironmentVariable) is { } value
                && (value.Trim() == "1" || value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }
}
