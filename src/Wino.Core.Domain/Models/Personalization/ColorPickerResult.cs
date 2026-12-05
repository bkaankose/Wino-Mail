#nullable enable
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Personalization;

/// <summary>What the user chose in the color picker. <see cref="ColorHex"/> is set only when a color was picked.</summary>
public sealed record ColorPickerResult(ColorPickerOutcome Outcome, string? ColorHex = null)
{
    public static ColorPickerResult Cancelled { get; } = new(ColorPickerOutcome.Cancelled);

    public static ColorPickerResult Reset { get; } = new(ColorPickerOutcome.Reset);

    public static ColorPickerResult Picked(string colorHex) => new(ColorPickerOutcome.Picked, colorHex);
}
