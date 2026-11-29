using Wino.Core.Domain.Enums;

namespace Wino.Mail.Controls.Linux.Shell;

/// <summary>One item of an item-based <see cref="WinoModeSwitcher"/>; the switcher follows every property change.</summary>
public sealed class WinoModeSwitcherItem(WinoIconGlyph glyph, string label)
{
    private WinoIconGlyph _glyph = glyph;
    private string _label = label;
    private bool _isVisible = true;
    private bool _hasBadge;

    public WinoIconGlyph Glyph
    {
        get => _glyph;
        set => Set(ref _glyph, value);
    }

    /// <summary>The accessible name and the tooltip.</summary>
    public string Label
    {
        get => _label;
        set => Set(ref _label, value);
    }

    public bool IsVisible
    {
        get => _isVisible;
        set => Set(ref _isVisible, value);
    }

    /// <summary>Shows a small accent dot on the item, for content the user has not seen yet.</summary>
    public bool HasBadge
    {
        get => _hasBadge;
        set => Set(ref _hasBadge, value);
    }

    internal event Action<WinoModeSwitcherItem>? Changed;

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed?.Invoke(this);
    }
}
