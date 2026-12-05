#nullable enable
namespace Wino.Core.Domain.Models.Personalization;

/// <summary>One swatch of the color picker. Without a <see cref="DisplayName"/> the swatch is announced by its hex value.</summary>
public sealed record ColorPickerOption(string ColorHex, string? DisplayName = null);
