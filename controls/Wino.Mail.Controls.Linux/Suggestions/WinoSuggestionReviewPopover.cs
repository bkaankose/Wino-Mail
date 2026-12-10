using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Suggestions;

/// <summary>One row of the review popover: the field's glyph, the value, the field and its source words, and the check box.</summary>
/// <param name="MuteText">"Don't suggest for '…'"; null for a detail that cannot be muted.</param>
public sealed record WinoSuggestionRow(WinoIconGlyph Glyph, string Value, string Detail, string AccessibleName, bool IsChecked, string? MuteText);

/// <summary>
/// The review popover of the Preview style (Windows SuggestionReviewFlyout): every detail the local model found in an
/// input, one row per field. A check box applies or leaves out its field through <see cref="Toggled"/>; the owner
/// changes nothing here except through <see cref="SetChecked"/>. Up and Down move between rows, Space toggles, Enter
/// raises <see cref="Done"/>, and Esc or a click outside closes it (<see cref="Closed"/>) and keeps what the boxes say.
/// </summary>
public sealed class WinoSuggestionReviewPopover : IDisposable
{
    private const int ContentWidth = 320;

    private readonly Gtk.Popover _popover = Gtk.Popover.New();
    private readonly Gtk.Box _rows = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
    private readonly Gtk.Label _hint = Gtk.Label.New(Translator.SmartSuggestion_ReviewWaitsHint);
    private readonly Gtk.Button _done = Gtk.Button.NewWithLabel(Translator.Buttons_Done);
    private readonly List<IDisposable> _subscriptions = [];
    private readonly List<IDisposable> _rowSubscriptions = [];
    private readonly List<Gtk.CheckButton> _checks = [];
    private bool _isSilent;
    private bool _disposed;

    public WinoSuggestionReviewPopover()
    {
        WinoLiveObjects.Track(this);
        _popover.AddCssClass(WinoCssClass.SuggestionReview);
        _popover.SetAutohide(true);
        _popover.SetHasArrow(true);
        _popover.SetPosition(Gtk.PositionType.Bottom);
        WinoA11y.Label(_popover, Translator.SmartSuggestion_ReviewTitle);

        var sparkle = WinoIcons.Label(WinoIconGlyph.Sparkle, 14);
        sparkle.AddCssClass("dim-label");
        sparkle.SetCanTarget(false);
        var title = Gtk.Label.New(Translator.SmartSuggestion_ReviewTitle);
        title.AddCssClass("heading");
        title.SetXalign(0);
        var header = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        header.Append(sparkle);
        header.Append(title);

        _hint.AddCssClass("caption");
        _hint.AddCssClass("dim-label");
        _hint.SetWrap(true);
        _hint.SetXalign(0);
        _hint.SetVisible(false);

        WinoA11y.Label(_rows, Translator.SmartSuggestion_ReviewTitle);
        _done.SetHalign(Gtk.Align.End);

        var column = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        column.SetSizeRequest(ContentWidth, -1);
        column.SetMarginTop(10);
        column.SetMarginBottom(10);
        column.SetMarginStart(10);
        column.SetMarginEnd(10);
        column.Append(header);
        column.Append(_hint);
        column.Append(_rows);
        column.Append(_done);
        _popover.SetChild(column);

        // Capture: Enter on a focused check box closes the popover instead of toggling it.
        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        _popover.AddController(keys);
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h, (_, args) => HandleKey(args.Keyval), false));
        _subscriptions.Add(GtkSignals.OnClicked(_done, () => Done?.Invoke()));
        var popover = _popover;
        _subscriptions.Add(GtkSignals.Connect<Gtk.Popover>(h => popover.OnClosed += h, h => popover.OnClosed -= h, (_, _) => Closed?.Invoke()));
    }

    public bool IsOpen => _popover.GetVisible();

    /// <summary>The check box of a row changed by the user: index and new state.</summary>
    public event Action<int, bool>? Toggled;

    public event Action<int>? MuteRequested;

    /// <summary>Done or Enter: the owner closes the popover.</summary>
    public event Action? Done;

    /// <summary>The popover closed, by Esc, a click outside, or <see cref="Hide"/>.</summary>
    public event Action? Closed;

    /// <summary>Check boxes apply at once; false shows the hint that Done applies them (the Review style).</summary>
    public bool IsLive
    {
        set
        {
            _hint.SetVisible(!value);
            if (value) _done.RemoveCssClass("suggested-action");
            else _done.AddCssClass("suggested-action");
        }
    }

    public void SetRows(IReadOnlyList<WinoSuggestionRow> rows)
    {
        if (_disposed) return;
        foreach (var subscription in _rowSubscriptions) subscription.Dispose();
        _rowSubscriptions.Clear();
        _checks.Clear();
        while (_rows.GetFirstChild() is { } child) _rows.Remove(child);

        for (var index = 0; index < rows.Count; index++)
            _rows.Append(BuildRow(rows[index], index));
    }

    /// <summary>Sets a check box without raising <see cref="Toggled"/>.</summary>
    public void SetChecked(int index, bool isChecked)
    {
        if (index < 0 || index >= _checks.Count || _checks[index].GetActive() == isChecked) return;
        _isSilent = true;
        try { _checks[index].SetActive(isChecked); }
        finally { _isSilent = false; }
    }

    /// <summary>
    /// Opens under <paramref name="anchor"/> (GTK puts it above when there is no room). With <paramref name="takeFocus"/>
    /// the first row gets the keyboard focus.
    /// </summary>
    public void Show(Gtk.Widget anchor, bool takeFocus)
    {
        if (_disposed) return;
        if (!ReferenceEquals(_popover.GetParent(), anchor))
        {
            if (_popover.GetParent() is not null) _popover.Unparent();
            _popover.SetParent(anchor);
        }

        _popover.Popup();
        if (takeFocus && _checks.Count > 0) _checks[0].GrabFocus();
    }

    public void Hide()
    {
        if (!_disposed && _popover.GetVisible()) _popover.Popdown();
    }

#if DEBUG
    public string Describe()
        => $"open={IsOpen} rows=[{string.Join(", ", _checks.Select(static check => $"{(check.GetActive() ? "x" : " ")}"))}]";

    public void DebugToggle(int index)
    {
        if (index >= 0 && index < _checks.Count) _checks[index].SetActive(!_checks[index].GetActive());
    }

    public void DebugDone() => Done?.Invoke();
#endif

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var subscription in _rowSubscriptions) subscription.Dispose();
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _rowSubscriptions.Clear();
        _subscriptions.Clear();
        Toggled = null;
        MuteRequested = null;
        Done = null;
        Closed = null;
        if (_popover.GetVisible()) _popover.Popdown();
        // Unparenting inside the closed handler crashes GTK; dispose runs from page release, never from that handler.
        if (_popover.GetParent() is not null) _popover.Unparent();
    }

    private Gtk.Widget BuildRow(WinoSuggestionRow row, int index)
    {
        var icon = WinoIcons.Label(row.Glyph, 16);
        icon.AddCssClass("dim-label");
        icon.SetCanTarget(false);
        var value = Gtk.Label.New(row.Value);
        value.SetXalign(0);
        value.SetEllipsize(Pango.EllipsizeMode.End);
        var detail = Gtk.Label.New(row.Detail);
        detail.SetXalign(0);
        detail.SetEllipsize(Pango.EllipsizeMode.End);
        detail.AddCssClass("caption");
        detail.AddCssClass("dim-label");
        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        text.SetHexpand(true);
        text.Append(value);
        text.Append(detail);
        var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 10);
        content.Append(icon);
        content.Append(text);

        var check = Gtk.CheckButton.New();
        check.SetChild(content);
        check.SetHexpand(true);
        check.SetActive(row.IsChecked);
        WinoA11y.Rename(check, row.AccessibleName);
        _checks.Add(check);
        _rowSubscriptions.Add(GtkSignals.OnToggled(check, () =>
        {
            if (!_isSilent) Toggled?.Invoke(index, check.GetActive());
        }));

        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
        line.Append(check);
        if (row.MuteText is { } muteText)
        {
            var mute = Gtk.Button.New();
            mute.SetChild(WinoIcons.Label(WinoIconGlyph.EyeOff, 12));
            mute.AddCssClass("flat");
            mute.AddCssClass("circular");
            mute.SetValign(Gtk.Align.Center);
            WinoA11y.LabelWithTooltip(mute, muteText);
            _rowSubscriptions.Add(GtkSignals.OnClicked(mute, () => MuteRequested?.Invoke(index)));
            line.Append(mute);
        }

        return line;
    }

    private bool HandleKey(uint keyval)
    {
        if (keyval is not (Gdk.Constants.KEY_Return or Gdk.Constants.KEY_KP_Enter)) return false;
        Done?.Invoke();
        return true;
    }
}
