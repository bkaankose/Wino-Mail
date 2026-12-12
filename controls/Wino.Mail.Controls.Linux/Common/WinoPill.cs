using Wino.Core.Domain.Enums;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Common;

/// <summary>
/// A small rounded toggle for one offered detail (Windows WinoPill): an accent outline while off, a solid accent fill
/// with a checkmark while on, so the state does not rely on colour alone. The description is the tooltip and the
/// accessible name.
/// </summary>
public sealed class WinoPill : IDisposable
{
    private readonly Gtk.ToggleButton _button = Gtk.ToggleButton.New();
    private readonly Gtk.Label _check = WinoIcons.Label(WinoIconGlyph.Checkmark, 10);
    private readonly Gtk.Label _text = Gtk.Label.New(string.Empty);
    private readonly IDisposable _toggled;
    private IDisposable? _entrance;

    public WinoPill(string text, string? description)
    {
        WinoLiveObjects.Track(this);
        _button.AddCssClass(WinoCssClass.SuggestionPill);
        _button.SetValign(Gtk.Align.Center);
        _button.SetHalign(Gtk.Align.Start);
        _button.SetFocusOnClick(false);

        _check.AddCssClass(WinoCssClass.SuggestionPillCheck);
        _check.SetValign(Gtk.Align.Center);
        _check.SetVisible(false);
        _text.SetSingleLineMode(true);
        _text.SetEllipsize(Pango.EllipsizeMode.End);
        _text.SetMaxWidthChars(40);
        _text.SetValign(Gtk.Align.Center);

        var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 5);
        content.SetValign(Gtk.Align.Center);
        content.Append(_check);
        content.Append(_text);
        _button.SetChild(content);

        Text = text;
        Description = description;
        _toggled = GtkSignals.OnToggled(_button, () => _check.SetVisible(_button.GetActive()));
    }

    public Gtk.Widget Root => _button;

    /// <summary>The toggle itself, for two-way binding of <see cref="Gtk.ToggleButton.Active"/>.</summary>
    public Gtk.ToggleButton Toggle => _button;

    public string Text
    {
        set => _text.SetText(value ?? string.Empty);
    }

    public string? Description
    {
        set
        {
            var text = string.IsNullOrEmpty(value) ? _text.GetText() : value;
            _button.SetTooltipText(text);
            WinoA11y.Rename(_button, text);
        }
    }

    /// <summary>Pops the pill in like a popup opening; pills that arrive together start one stagger step apart.</summary>
    public void PlayEntrance(int staggerIndex)
    {
        _entrance?.Dispose();
        var index = Math.Clamp(staggerIndex, 0, WinoCssClass.SuggestionPillEnterSteps - 1);
        var cssClass = WinoCssClass.SuggestionPillEnter(index);
        _button.AddCssClass(cssClass);
        _entrance = MainLoop.Delay((uint)(WinoCssClass.SuggestionPillEnterMilliseconds + index * WinoCssClass.SuggestionPillEnterStaggerMilliseconds + 50), () =>
        {
            _entrance = null;
            _button.RemoveCssClass(cssClass);
        });
    }

    public void Dispose()
    {
        _entrance?.Dispose();
        _entrance = null;
        _toggled.Dispose();
    }
}
