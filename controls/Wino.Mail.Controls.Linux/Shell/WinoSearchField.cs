using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Shell;

/// <summary>
/// The search field of every mode (Windows <c>WinoSearchBar</c>): the text, the clear button, the Local, Online and Smart
/// pills, the filter button and the search button in one field. The page owns the reach: a pill raises
/// <see cref="ReachRequested"/> and moves only when the page sets <see cref="Reach"/>.
/// </summary>
public sealed partial class WinoSearchField : IDisposable
{
    private const string PillClass = "wino-reach-pill";

    private readonly Gtk.Overlay _root = Gtk.Overlay.New();
    private readonly Gtk.Box _field = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
    private readonly Gtk.Overlay _pillHost = Gtk.Overlay.New();
    private readonly Gtk.ToggleButton[] _pills;
    private readonly Gtk.Button _filter;
    private readonly Gtk.Button _search;
    private readonly List<IDisposable> _subscriptions = [];
    private SearchBarReach _reach;
    private bool _syncing;
    private bool _smartAvailable;
    private bool _disposed;

    public WinoSearchField(string searchLabel)
    {
        WinoLiveObjects.Track(this);
        _self = new Box(this);
        var self = _self;

        Entry = Gtk.SearchEntry.New();
        Entry.SetHexpand(true);
        Entry.GetFirstChild()?.SetVisible(false);

        _pills = [CreatePill(WinoIconGlyph.Desktop), CreatePill(WinoIconGlyph.Globe), CreatePill(WinoIconGlyph.Sparkle)];
        var thumb = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        thumb.AddCssClass("wino-reach-thumb");
        thumb.SetHalign(Gtk.Align.Start);
        thumb.SetValign(Gtk.Align.Center);
        thumb.SetCanTarget(false);
        Gtk.Box pills;
        using (var role = new GObject.Value(Gtk.AccessibleRole.RadioGroup))
            pills = (Gtk.Box)Gtk.Box.NewWithProperties([new GObject.ConstructArgument("accessible-role", role)]);
        pills.SetSpacing(2);
        for (var index = 0; index < _pills.Length; index++)
        {
            var reach = (SearchBarReach)index;
            var pill = _pills[index];
            pills.Append(pill);
            _subscriptions.Add(GtkSignals.OnToggled(pill, () => self.Value?.PillToggled(reach)));
        }
        _pillHost.SetChild(thumb);
        _pillHost.AddOverlay(pills);
        _pillHost.SetMeasureOverlay(pills, true);
        _pillHost.SetValign(Gtk.Align.Center);
        _pillHost.AddCssClass("wino-reach-pills");
        _pillHost.SetVisible(false);
        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h, (_, args) => self.Value?.PillKey(args.Keyval) ?? false, false));
        pills.AddController(keys);

        _filter = WinoIcons.Button(WinoIconGlyph.Filter, searchLabel, 14);
        _filter.AddCssClass("wino-search-field-button");
        _filter.SetVisible(false);
        _search = WinoIcons.Button(WinoIconGlyph.Find, searchLabel, 14);
        _search.AddCssClass("wino-search-field-button");
        _search.AddCssClass("wino-search-field-go");

        _field.AddCssClass("wino-search-field");
        _field.SetValign(Gtk.Align.Center);
        _field.Append(Entry);
        _field.Append(_pillHost);
        _field.Append(_filter);
        _field.Append(_search);

        _root.SetValign(Gtk.Align.Center);
        _root.SetChild(_field);
        BuildSmartBorder();

        _subscriptions.Add(GtkSignals.OnClicked(_filter, () =>
        {
            if (self.Value is { } field) field.FiltersRequested?.Invoke(field._filter);
        }));
        _subscriptions.Add(GtkSignals.OnClicked(_search, () => self.Value?.SearchClicked?.Invoke()));
        ApplyReach();
    }

    public Gtk.Widget Root => _root;

    public Gtk.SearchEntry Entry { get; }

    /// <summary>The user picked a pill. <see cref="Reach"/> does not change by itself.</summary>
    public event Action<SearchBarReach>? ReachRequested;

    /// <summary>The filter button, as the popover anchor.</summary>
    public event Action<Gtk.Widget>? FiltersRequested;

    public event Action? SearchClicked;

    public SearchBarReach Reach
    {
        get => _reach;
        set
        {
            if (_reach == value) return;
            _reach = value;
            ApplyReach();
            if (value == SearchBarReach.Smart) DrawSmartBorderOnce();
        }
    }

    public bool ArePillsVisible => _pillHost.GetVisible();

    public bool IsPillFocused => _pills.Any(static pill => pill.HasFocus);

    public bool IsSmartPillVisible => _pillHost.GetVisible() && _pills[(int)SearchBarReach.Smart].GetVisible();

    public void SetLabels(string search, string filter, string local, string online, string smart)
    {
        WinoA11y.LabelWithTooltip(_search, search);
        WinoA11y.LabelWithTooltip(_filter, filter);
        WinoA11y.LabelWithTooltip(_pills[(int)SearchBarReach.DownloadedOnly], local);
        WinoA11y.LabelWithTooltip(_pills[(int)SearchBarReach.IncludeServer], online);
        WinoA11y.LabelWithTooltip(_pills[(int)SearchBarReach.Smart], smart);
    }

    /// <summary>A mode without a reach (Calendar, Contacts, To Do, Settings) shows the field alone.</summary>
    public void SetPills(bool visible, bool smartAvailable)
    {
        _smartAvailable = smartAvailable;
        _pills[(int)SearchBarReach.Smart].SetVisible(smartAvailable);
        _pillHost.SetVisible(visible);
    }

    /// <summary>The filter button is never shown for Smart, which takes no filters.</summary>
    public bool ShowsFilterButton
    {
        get => _showsFilter;
        set
        {
            _showsFilter = value;
            _filter.SetVisible(value && _reach != SearchBarReach.Smart);
        }
    }

    private bool _showsFilter;

    /// <summary>Off where the field has no room for it; Enter searches.</summary>
    public bool ShowsSearchButton
    {
        get => _search.GetVisible();
        set => _search.SetVisible(value);
    }

    public void SetSensitive(bool sensitive)
    {
        if (_field.GetSensitive() != sensitive) _field.SetSensitive(sensitive);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopSmartTick();
        _self.Value = null;
        ReachRequested = null;
        FiltersRequested = null;
        SearchClicked = null;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
    }

    private static Gtk.ToggleButton CreatePill(WinoIconGlyph glyph)
    {
        Gtk.ToggleButton pill;
        // The role can only be set at construction; a toggle button would otherwise read as a pressed button.
        using (var role = new GObject.Value(Gtk.AccessibleRole.Radio))
            pill = (Gtk.ToggleButton)Gtk.ToggleButton.NewWithProperties([new GObject.ConstructArgument("accessible-role", role)]);
        pill.SetChild(WinoIcons.Label(glyph, 14));
        pill.AddCssClass("flat");
        pill.AddCssClass(PillClass);
        pill.SetValign(Gtk.Align.Center);
        pill.SetFocusOnClick(false);
        return pill;
    }

    private void PillToggled(SearchBarReach reach)
    {
        if (_syncing) return;
        // A click on the selected pill switches the button off; the page's reach puts it back.
        ApplyReach();
        if (reach != _reach) ReachRequested?.Invoke(reach);
    }

    private bool PillKey(uint keyval)
    {
        var step = keyval switch
        {
            Gdk.Constants.KEY_Left or Gdk.Constants.KEY_KP_Left => _pillHost.GetDirection() == Gtk.TextDirection.Rtl ? 1 : -1,
            Gdk.Constants.KEY_Right or Gdk.Constants.KEY_KP_Right => _pillHost.GetDirection() == Gtk.TextDirection.Rtl ? -1 : 1,
            Gdk.Constants.KEY_Up or Gdk.Constants.KEY_KP_Up => -1,
            Gdk.Constants.KEY_Down or Gdk.Constants.KEY_KP_Down => 1,
            _ => 0,
        };
        if (step == 0) return false;
        var count = _smartAvailable ? 3 : 2;
        var next = ((int)_reach + step + count) % count;
        ReachRequested?.Invoke((SearchBarReach)next);
        _pills[(int)_reach].GrabFocus();
        return true;
    }

    private void ApplyReach()
    {
        _syncing = true;
        try
        {
            for (var index = 0; index < _pills.Length; index++)
            {
                var selected = index == (int)_reach;
                _pills[index].SetActive(selected);
                // One tab stop for the group; the arrow keys move inside it.
                _pills[index].SetFocusable(selected);
                WinoA11y.Checked(_pills[index], selected);
            }
        }
        finally { _syncing = false; }
        Toggle("wino-reach-online", _reach == SearchBarReach.IncludeServer);
        Toggle("wino-reach-smart", _reach == SearchBarReach.Smart);
        _filter.SetVisible(_showsFilter && _reach != SearchBarReach.Smart);
        RefreshSmartBorder();
    }

    private void Toggle(string cssClass, bool on)
    {
        if (on) _field.AddCssClass(cssClass);
        else _field.RemoveCssClass(cssClass);
    }

    private sealed class Box(WinoSearchField value)
    {
        public WinoSearchField? Value { get; set; } = value;
    }
}
