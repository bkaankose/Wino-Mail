using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The find box of the open message (Windows <c>ReaderFindBar</c>): query, "N of M", previous, next and close, floating at
/// the top end of the body so opening it never moves the message. It only raises requests; the reader runs them.
/// </summary>
internal sealed class ReaderFindBar : IDisposable
{
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 4);
    private readonly Gtk.SearchEntry _query = Gtk.SearchEntry.New();
    private readonly Gtk.Label _status = Gtk.Label.New(string.Empty);
    private readonly Gtk.Button _previous = WinoIcons.Button(WinoIconGlyph.ChevronUp, Translator.Composer_FindPrevious);
    private readonly Gtk.Button _next = WinoIcons.Button(WinoIconGlyph.ChevronDown, Translator.Composer_FindNext);
    private readonly Gtk.Button _close = WinoIcons.Button(WinoIconGlyph.Dismiss, Translator.Buttons_Close);
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Gtk.EventControllerKey _keys = Gtk.EventControllerKey.New();

    public ReaderFindBar()
    {
        WinoLiveObjects.Track(this);
        _root.AddCssClass("wino-reader-find");
        _root.AccessibleRole = Gtk.AccessibleRole.Search;
        WinoA11y.Label(_root, Translator.Composer_FindBarLabel);
        _root.SetHalign(Gtk.Align.End);
        _root.SetValign(Gtk.Align.Start);
        _root.SetMarginTop(8);
        _root.SetMarginEnd(20);
        _root.SetMarginStart(20);
        _root.SetVisible(false);

        _query.SetPlaceholderText(Translator.Composer_FindBarLabel);
        _query.SetWidthChars(18);
        _query.SetHexpand(true);
        WinoA11y.Label(_query, Translator.Composer_FindBarLabel);
        _status.AddCssClass("caption");
        _status.AddCssClass("dim-label");
        _status.AddCssClass("wino-find-status");
        _status.AccessibleRole = Gtk.AccessibleRole.Status;
        _status.SetWidthChars(7);
        _status.SetXalign(1);
        _status.SetSingleLineMode(true);
        _previous.SetSensitive(false);
        _next.SetSensitive(false);
        _previous.SetTooltipText(KeyTooltip(Translator.Composer_FindPrevious, "<Shift>Return"));
        _next.SetTooltipText(KeyTooltip(Translator.Composer_FindNext, "Return"));
        _close.SetTooltipText(KeyTooltip(Translator.Buttons_Close, "Escape"));

        _root.Append(_query);
        _root.Append(_status);
        _root.Append(_previous);
        _root.Append(_next);
        _root.Append(_close);

        _subscriptions.Add(GtkSignals.Connect<Gtk.SearchEntry>(h => _query.OnSearchChanged += h, h => _query.OnSearchChanged -= h, (_, _) => QueryChanged?.Invoke(Query)));
        _subscriptions.Add(GtkSignals.Connect<Gtk.SearchEntry>(h => _query.OnNextMatch += h, h => _query.OnNextMatch -= h, (_, _) => NextRequested?.Invoke()));
        _subscriptions.Add(GtkSignals.Connect<Gtk.SearchEntry>(h => _query.OnPreviousMatch += h, h => _query.OnPreviousMatch -= h, (_, _) => PreviousRequested?.Invoke()));
        _subscriptions.Add(GtkSignals.Connect<Gtk.SearchEntry>(h => _query.OnStopSearch += h, h => _query.OnStopSearch -= h, (_, _) => CloseRequested?.Invoke()));
        _subscriptions.Add(GtkSignals.OnClicked(_previous, () => PreviousRequested?.Invoke()));
        _subscriptions.Add(GtkSignals.OnClicked(_next, () => NextRequested?.Invoke()));
        _subscriptions.Add(GtkSignals.OnClicked(_close, () => CloseRequested?.Invoke()));

        // Enter is Next and Shift+Enter Previous, as on Windows; the entry's own activate knows no Shift.
        _keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => _keys.OnKeyPressed += h, h => _keys.OnKeyPressed -= h, (_, args) => HandleKey(args.Keyval, args.State), false));
        _query.AddController(_keys);
    }

    public Gtk.Widget Root => _root;
    public bool IsOpen => _root.GetVisible();
    public string Query => _query.GetText();
    public string StatusText => _status.GetText();
    public bool ShowsNoMatches => _status.HasCssClass("error");
    public bool CanMove => _next.GetSensitive();
    public Gtk.Widget QueryEntry => _query;

    public event Action<string>? QueryChanged;
    public event Action? NextRequested;
    public event Action? PreviousRequested;
    public event Action? CloseRequested;

    public void SetOpen(bool open) => _root.SetVisible(open);

    /// <summary>Shows the ViewModel's query; the entry keeps its caret when the text is already the same.</summary>
    public void SetQuery(string query)
    {
        if (!string.Equals(Query, query, StringComparison.Ordinal)) _query.SetText(query);
    }

    public void SetStatus(string text, bool noMatches)
    {
        _status.SetText(text);
        if (noMatches)
        {
            _status.AddCssClass("error");
            _status.RemoveCssClass("dim-label");
            _query.AddCssClass("error");
        }
        else
        {
            _status.RemoveCssClass("error");
            _status.AddCssClass("dim-label");
            _query.RemoveCssClass("error");
        }
    }

    public void SetCanMove(bool canMove)
    {
        _previous.SetSensitive(canMove);
        _next.SetSensitive(canMove);
    }

    public void FocusQuery()
    {
        _query.GrabFocus();
        _query.SelectRegion(0, -1);
    }

    public bool ContainsFocus(Gtk.Widget? focus) => focus is not null && (ReferenceEquals(focus, _root) || focus.IsAncestor(_root));

    private static string KeyTooltip(string title, string accelerator) => $"{title} ({WinoMenus.AcceleratorLabel(accelerator)})";

    private bool HandleKey(uint keyval, Gdk.ModifierType state)
    {
        if (keyval is not (Gdk.Constants.KEY_Return or Gdk.Constants.KEY_KP_Enter or Gdk.Constants.KEY_ISO_Enter)) return false;
        var modifiers = state & (Gdk.ModifierType.ControlMask | Gdk.ModifierType.ShiftMask | Gdk.ModifierType.AltMask | Gdk.ModifierType.SuperMask);
        if (modifiers == Gdk.ModifierType.ShiftMask) PreviousRequested?.Invoke();
        else if (modifiers == 0) NextRequested?.Invoke();
        else return false;
        return true;
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _query.RemoveController(_keys);
        QueryChanged = null;
        NextRequested = null;
        PreviousRequested = null;
        CloseRequested = null;
    }
}
