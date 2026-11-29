using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.Controls;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Shell;

/// <summary>
/// The mode switcher at the foot of the sidebar: Mail, Calendar, Contacts and To Do, then Settings behind a divider.
/// A click only raises <see cref="ModeSelected"/>; the host decides whether the mode becomes <see cref="Selected"/>.
/// Settings opens its own window, so it is never shown as selected. <see cref="SelectionStyle"/> picks how the selected
/// mode is marked; the looks are classes of the stylesheet.
/// Built from <see cref="WinoModeSwitcherItem"/>s instead, it is a generic group (the header's Daily briefing and Agenda
/// buttons): <see cref="WinoModeSwitcherSelectionMode.Toggle"/> lets a click on the selected item clear the selection, the
/// <see cref="WinoModeSwitcherPresentation.Inline"/> layout sizes it to its fixed-width items, and the selected look is
/// always the accent underline.
/// </summary>
public sealed class WinoModeSwitcher : IDisposable
{
    private const int InlineItemWidth = 36;
    private const int InlineItemHeight = 30;
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);
    private readonly List<Segment> _segments = [];
    private readonly List<ItemView> _items = [];
    private readonly List<IDisposable> _signals = [];
    private Gtk.Button? _settings;
    private WinoApplicationMode _selected = WinoApplicationMode.Mail;
    private ModeSwitcherStyle _style = ModeSwitcherStyle.Underline;
    private bool _applying;
    private bool _disposed;
    private WinoModeSwitcherItem? _selectedItem;
    private Gtk.EventControllerKey? _keys;

    public WinoModeSwitcher()
    {
        _root.AddCssClass(WinoCssClass.ModeSwitcher);
        _root.SetMarginStart(8);
        _root.SetMarginEnd(8);
        _root.SetMarginTop(6);
        _root.SetMarginBottom(10);
        WinoA11y.Label(_root, Translator.KeyboardShortcuts_Mode);
        _root.AddCssClass(StyleClass(_style));
        var styleManager = Adw.StyleManager.GetDefault();
        _signals.Add(GtkSignals.OnNotify(styleManager, "high-contrast", () => ApplyHighContrast(styleManager.GetHighContrast())));
        ApplyHighContrast(styleManager.GetHighContrast());

        foreach (var segment in WinoModeSegments.All)
        {
            var mode = segment.Mode;
            var icon = new WinoIcon(segment.Regular, 18, WinoIconMode.Mono);
            var label = Label(mode);
            if (mode == WinoApplicationMode.Settings)
            {
                var separator = Gtk.Separator.New(Gtk.Orientation.Vertical);
                separator.SetMarginTop(4);
                separator.SetMarginBottom(4);
                _root.Append(separator);
                var settings = Gtk.Button.New();
                settings.AddCssClass("flat");
                settings.SetSizeRequest(40, 32);
                settings.SetChild(icon.Root);
                WinoA11y.LabelWithTooltip(settings, label);
                _settings = settings;
                _signals.Add(GtkSignals.OnClicked(settings, () => ModeSelected?.Invoke(WinoApplicationMode.Settings)));
                _root.Append(settings);
                continue;
            }

            var button = Gtk.ToggleButton.New();
            button.AddCssClass("flat");
            button.SetHexpand(true);
            button.SetSizeRequest(-1, 32);
            button.SetChild(icon.Root);
            WinoA11y.LabelWithTooltip(button, label);
            _segments.Add(new Segment(segment, button, icon));
            _signals.Add(GtkSignals.OnToggled(button, () => OnToggled(mode)));
            _root.Append(button);
        }
        ApplySelection();
    }

    public WinoModeSwitcher(IReadOnlyList<WinoModeSwitcherItem> items, WinoModeSwitcherSelectionMode selectionMode, WinoModeSwitcherPresentation presentation)
    {
        SelectionMode = selectionMode;
        Presentation = presentation;
        _root.AddCssClass(WinoCssClass.ModeSwitcher);
        _root.AddCssClass(WinoCssClass.ModeSwitcherUnderline);
        if (presentation == WinoModeSwitcherPresentation.Inline)
        {
            _root.AddCssClass(WinoCssClass.ModeSwitcherInline);
            _root.SetValign(Gtk.Align.Center);
        }
        else
        {
            _root.SetMarginStart(8);
            _root.SetMarginEnd(8);
            _root.SetMarginTop(6);
            _root.SetMarginBottom(10);
        }
        var styleManager = Adw.StyleManager.GetDefault();
        _signals.Add(GtkSignals.OnNotify(styleManager, "high-contrast", () => ApplyHighContrast(styleManager.GetHighContrast())));
        ApplyHighContrast(styleManager.GetHighContrast());

        foreach (var item in items)
        {
            var icon = new WinoIcon(item.Glyph, 18, WinoIconMode.Mono);
            var badge = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
            badge.AddCssClass(WinoCssClass.ModeSwitcherBadge);
            badge.SetHalign(Gtk.Align.End);
            badge.SetValign(Gtk.Align.Start);
            badge.SetCanTarget(false);
            var content = Gtk.Overlay.New();
            content.SetChild(icon.Root);
            content.AddOverlay(badge);
            content.SetCanTarget(false);

            var button = Gtk.ToggleButton.New();
            button.AddCssClass("flat");
            if (presentation == WinoModeSwitcherPresentation.Inline) button.SetSizeRequest(InlineItemWidth, InlineItemHeight);
            else
            {
                button.SetHexpand(true);
                button.SetSizeRequest(-1, 32);
            }
            button.SetChild(content);
            var view = new ItemView(item, button, icon, badge);
            _items.Add(view);
            item.Changed += ItemChanged;
            _signals.Add(GtkSignals.OnToggled(button, () => OnItemToggled(view)));
            _root.Append(button);
            ApplyItem(view);
        }

        if (selectionMode == WinoModeSwitcherSelectionMode.Toggle)
        {
            var keys = _keys = Gtk.EventControllerKey.New();
            _signals.Add(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
                h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h, (_, args) => MoveFocus(args.Keyval), false));
            _root.AddController(keys);
        }
        ApplyItemSelection();
    }

    public WinoModeSwitcherSelectionMode SelectionMode { get; } = WinoModeSwitcherSelectionMode.Single;

    public WinoModeSwitcherPresentation Presentation { get; } = WinoModeSwitcherPresentation.Card;

    /// <summary>The selected item of an item-based switcher; null selects nothing (Toggle only).</summary>
    public WinoModeSwitcherItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (ReferenceEquals(value, _selectedItem)) return;
            _selectedItem = value;
            ApplyItemSelection();
        }
    }

    /// <summary>
    /// Raised when the user picks an item of an item-based switcher. In <see cref="WinoModeSwitcherSelectionMode.Toggle"/>
    /// it is also raised for the click that clears the selection; <see cref="SelectedItem"/> tells the two apart.
    /// </summary>
    public event Action<WinoModeSwitcherItem>? ItemInvoked;

    /// <summary>Moves keyboard focus to the button of <paramref name="item"/>, when it is shown.</summary>
    public bool FocusItem(WinoModeSwitcherItem item)
        => _items.Find(view => ReferenceEquals(view.Item, item)) is { } view && view.Item.IsVisible && view.Button.GetVisible() && view.Button.GrabFocus();

    public Gtk.Widget Root => _root;

    /// <summary>The app mode shown as active. Settings is ignored.</summary>
    public WinoApplicationMode Selected
    {
        get => _selected;
        set
        {
            if (value == WinoApplicationMode.Settings || value == _selected) return;
            _selected = value;
            ApplySelection();
        }
    }

    /// <summary>How the selected mode is marked (<c>IPreferencesService.ModeSwitcherStyle</c>).</summary>
    public ModeSwitcherStyle SelectionStyle
    {
        get => _style;
        set
        {
            if (value == _style) return;
            _root.RemoveCssClass(StyleClass(_style));
            _style = value;
            _root.AddCssClass(StyleClass(_style));
        }
    }

    public event Action<WinoApplicationMode>? ModeSelected;

    /// <summary>Shows only these modes plus Settings; null shows every segment.</summary>
    public void SetVisibleModes(IReadOnlyCollection<WinoApplicationMode>? visible)
    {
        foreach (var segment in _segments) segment.Button.SetVisible(visible is null || visible.Contains(segment.Info.Mode));
    }

    /// <summary>The mode's title read now, so it follows a language change (the shared segment list keeps the titles of its first use).</summary>
    public static string Title(WinoApplicationMode mode) => mode switch
    {
        WinoApplicationMode.Mail => Translator.KeyboardShortcuts_ModeMail,
        WinoApplicationMode.Calendar => Translator.KeyboardShortcuts_ModeCalendar,
        WinoApplicationMode.Contacts => Translator.ContactsPage_Title,
        WinoApplicationMode.Tasks => Translator.ToDoPage_Title,
        _ => Translator.MenuSettings
    };

    /// <summary>Re-reads every label and tooltip after a language change.</summary>
    public void ApplyLanguage()
    {
        WinoA11y.Label(_root, Translator.KeyboardShortcuts_Mode);
        foreach (var segment in _segments) WinoA11y.LabelWithTooltip(segment.Button, Label(segment.Info.Mode));
        if (_settings is not null) WinoA11y.LabelWithTooltip(_settings, Label(WinoApplicationMode.Settings));
    }

    private void ApplyHighContrast(bool highContrast)
    {
        if (highContrast) _root.AddCssClass(WinoCssClass.ModeSwitcherHighContrast);
        else _root.RemoveCssClass(WinoCssClass.ModeSwitcherHighContrast);
    }

    private static string StyleClass(ModeSwitcherStyle style) => style switch
    {
        ModeSwitcherStyle.Raised => WinoCssClass.ModeSwitcherRaised,
        ModeSwitcherStyle.Tinted => WinoCssClass.ModeSwitcherTinted,
        ModeSwitcherStyle.Accent => WinoCssClass.ModeSwitcherAccent,
        _ => WinoCssClass.ModeSwitcherUnderline,
    };

    private static string Label(WinoApplicationMode mode) => $"{Title(mode)} ({ShortcutLabel(mode)})";

    public static string ShortcutLabel(WinoApplicationMode mode) => mode switch
    {
        WinoApplicationMode.Mail => "Ctrl+1",
        WinoApplicationMode.Calendar => "Ctrl+2",
        WinoApplicationMode.Contacts => "Ctrl+3",
        WinoApplicationMode.Tasks => "Ctrl+4",
        _ => "Ctrl+,"
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var signal in _signals) signal.Dispose();
        _signals.Clear();
        foreach (var view in _items) view.Item.Changed -= ItemChanged;
        if (_keys is not null) _root.RemoveController(_keys);
        ModeSelected = null;
        ItemInvoked = null;
    }

    private void OnToggled(WinoApplicationMode mode)
    {
        if (_applying) return;
        ApplySelection();
        if (mode != _selected) ModeSelected?.Invoke(mode);
    }

    private void ApplySelection()
    {
        _applying = true;
        try
        {
            foreach (var segment in _segments)
            {
                var active = segment.Info.Mode == _selected;
                segment.Button.SetActive(active);
                segment.Icon.SetIcon(active ? segment.Info.Filled : segment.Info.Regular);
            }
        }
        finally { _applying = false; }
    }

    private void OnItemToggled(ItemView view)
    {
        if (_applying || _disposed) return;
        var active = view.Button.GetActive();
        if (!active && SelectionMode == WinoModeSwitcherSelectionMode.Single)
        {
            ApplyItemSelection();
            return;
        }
        _selectedItem = active ? view.Item : null;
        ApplyItemSelection();
        ItemInvoked?.Invoke(view.Item);
    }

    private void ItemChanged(WinoModeSwitcherItem item)
    {
        if (_disposed || _items.Find(view => ReferenceEquals(view.Item, item)) is not { } view) return;
        ApplyItem(view);
        if (!item.IsVisible && ReferenceEquals(item, _selectedItem) && SelectionMode == WinoModeSwitcherSelectionMode.Toggle) SelectedItem = null;
    }

    private static void ApplyItem(ItemView view)
    {
        view.Icon.SetIcon(view.Item.Glyph);
        view.Badge.SetVisible(view.Item.HasBadge);
        view.Button.SetVisible(view.Item.IsVisible);
        WinoA11y.LabelWithTooltip(view.Button, view.Item.Label);
    }

    private void ApplyItemSelection()
    {
        _applying = true;
        try
        {
            foreach (var view in _items) view.Button.SetActive(ReferenceEquals(view.Item, _selectedItem));
        }
        finally { _applying = false; }
    }

    // Arrow keys only move the focus here: a selection opens something, so it takes Enter, Space or a click.
    private bool MoveFocus(uint keyval)
    {
        var visible = _items.Where(view => view.Item.IsVisible).ToList();
        var current = visible.FindIndex(view => view.Button.HasFocus);
        if (current < 0) return false;
        var rtl = _root.GetDirection() == Gtk.TextDirection.Rtl;
        var next = keyval switch
        {
            Gdk.Constants.KEY_Left or Gdk.Constants.KEY_KP_Left => rtl ? current + 1 : current - 1,
            Gdk.Constants.KEY_Right or Gdk.Constants.KEY_KP_Right => rtl ? current - 1 : current + 1,
            Gdk.Constants.KEY_Home or Gdk.Constants.KEY_KP_Home => 0,
            Gdk.Constants.KEY_End or Gdk.Constants.KEY_KP_End => visible.Count - 1,
            _ => -2,
        };
        if (next == -2) return false;
        visible[Math.Clamp(next, 0, visible.Count - 1)].Button.GrabFocus();
        return true;
    }

    private sealed record ItemView(WinoModeSwitcherItem Item, Gtk.ToggleButton Button, WinoIcon Icon, Gtk.Box Badge);

    private sealed record Segment(WinoModeSegment Info, Gtk.ToggleButton Button, WinoIcon Icon);
}
