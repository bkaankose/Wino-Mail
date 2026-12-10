using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Suggestions;

/// <summary>
/// The quiet line of the Preview style under an input (Windows SuggestionPreviewLine): a sparkle, what the local model
/// filled or asks about, a chevron that opens the review popover, and a remove button. It decides nothing; the page
/// sets its text. The text is replaced in place, so the line never blanks between two results, and with
/// <see cref="ReserveSpace"/> its height is kept while it is empty, so the controls around it never move.
/// </summary>
public sealed class WinoSuggestionLine : IDisposable
{
    private const int LineHeight = 32;

    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
    private readonly Gtk.Box _content = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);
    private readonly Gtk.Button _open = Gtk.Button.New();
    private readonly Gtk.Label _text = Gtk.Label.New(string.Empty);
    private readonly Gtk.Button _remove = Gtk.Button.New();
    private readonly List<IDisposable> _subscriptions = [];
    private bool _disposed;

    public WinoSuggestionLine()
    {
        WinoLiveObjects.Track(this);
        _root.AddCssClass(WinoCssClass.SuggestionLine);
        _root.SetHalign(Gtk.Align.Start);
        _root.SetValign(Gtk.Align.Center);

        var sparkle = WinoIcons.Label(WinoIconGlyph.Sparkle, 14);
        sparkle.AddCssClass("dim-label");
        sparkle.SetCanTarget(false);
        _text.AddCssClass("caption");
        _text.SetXalign(0);
        _text.SetSingleLineMode(true);
        _text.SetEllipsize(Pango.EllipsizeMode.End);
        _text.SetMaxWidthChars(56);
        var chevron = WinoIcons.Label(WinoIconGlyph.ChevronDown, 10);
        chevron.AddCssClass("dim-label");
        chevron.SetCanTarget(false);
        var openContent = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        openContent.Append(sparkle);
        openContent.Append(_text);
        openContent.Append(chevron);
        _open.SetChild(openContent);
        _open.AddCssClass("flat");
        _open.SetValign(Gtk.Align.Center);
        WinoA11y.HasPopup(_open);

        _remove.SetChild(WinoIcons.Label(WinoIconGlyph.Dismiss, 10));
        _remove.AddCssClass("flat");
        _remove.AddCssClass("circular");
        _remove.SetValign(Gtk.Align.Center);
        WinoA11y.Label(_remove, Translator.SmartSuggestion_RemoveDetails);
        _remove.SetTooltipText(Translator.SmartSuggestion_RemoveDetailsTooltip);

        _content.Append(_open);
        _content.Append(_remove);
        _content.SetVisible(false);
        _root.Append(_content);

        _subscriptions.Add(GtkSignals.OnClicked(_open, () => OpenRequested?.Invoke()));
        _subscriptions.Add(GtkSignals.OnClicked(_remove, () => RemoveRequested?.Invoke()));
    }

    public Gtk.Widget Root => _root;

    /// <summary>The widget the review popover points at when no input is given.</summary>
    public Gtk.Widget Anchor => _open;

    public bool IsShown => _content.GetVisible();

    public string Text => _text.GetText();

    /// <summary>Keeps the line's height while it is empty (the input is in use), so it appearing or going moves nothing.</summary>
    public bool ReserveSpace
    {
        set => _root.SetSizeRequest(-1, value ? LineHeight : -1);
    }

    /// <summary>The line or Ctrl+. opens the review popover.</summary>
    public event Action? OpenRequested;

    /// <summary>The remove button: the details are taken back, the text stays.</summary>
    public event Action? RemoveRequested;

    /// <summary>
    /// Shows <paramref name="text"/>. <paramref name="isQuestion"/> draws it as secondary text (an unsure detail that was
    /// not filled); <paramref name="accessibleName"/> is what a screen reader says for the line.
    /// </summary>
    public void Show(string text, bool isQuestion, string accessibleName, string tooltip)
    {
        if (_disposed) return;
        if (!string.Equals(_text.GetText(), text, StringComparison.Ordinal)) _text.SetText(text);
        if (isQuestion) _text.AddCssClass("dim-label");
        else _text.RemoveCssClass("dim-label");
        WinoA11y.Rename(_open, accessibleName);
        _open.SetTooltipText(tooltip);
        _content.SetVisible(true);
    }

    public void Hide()
    {
        if (_disposed) return;
        _content.SetVisible(false);
    }

    /// <summary>Puts keyboard focus on the line, after the review popover closed by a click inside it.</summary>
    public bool FocusLine() => _content.GetVisible() && _open.GrabFocus();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        OpenRequested = null;
        RemoveRequested = null;
    }
}
