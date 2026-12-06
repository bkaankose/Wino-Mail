using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Calendar;

/// <summary>
/// The calendar page's period row (macOS CalendarToolbarView, Windows CalendarTitleBarContent): previous and next
/// period, Today, the range title with the week number ("CW 49") when that preference is on, the Day / Week / Month / Year
/// switcher, which becomes a Day / Week / Work week / Month / Year drop-down on a narrow page, and More with Print at the
/// trailing end. The Week segment opens the remembered week view and carries a menu arrow that switches between Week and
/// Work week. The month and year views page vertically, so their arrows turn a quarter clockwise.
/// </summary>
internal sealed class CalendarToolbar : IDisposable
{
    private static readonly CalendarDisplayType[] DisplayTypes = [CalendarDisplayType.Day, CalendarDisplayType.Week, CalendarDisplayType.WorkWeek, CalendarDisplayType.Month, CalendarDisplayType.Year];
    private static readonly CalendarDisplayType[] SegmentTypes = [CalendarDisplayType.Day, CalendarDisplayType.Week, CalendarDisplayType.Month, CalendarDisplayType.Year];

    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
    private readonly Gtk.Button _previous = Gtk.Button.New();
    private readonly Gtk.Button _next = Gtk.Button.New();
    private readonly Gtk.Button _today = Gtk.Button.NewWithLabel(Translator.Today);
    private readonly Gtk.Label _range = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _weekNumber = Gtk.Label.New(string.Empty);
    private readonly Adw.ToggleGroup _types = Adw.ToggleGroup.New();
    private readonly Gtk.DropDown _typesDropDown;
    private readonly Gtk.Label _weekLabel = Gtk.Label.New(Translator.CalendarTypeSelector_Week);
    private readonly Gtk.Button _weekMenu;
    private readonly Gtk.Button _more;
    private Adw.Toggle? _weekToggle;
    private readonly Gtk.Widget _previousIcon;
    private readonly Gtk.Widget _nextIcon;
    private readonly List<IDisposable> _subscriptions = [];
    private CalendarDisplayType _selected = CalendarDisplayType.Week;
    private CalendarDisplayType _weekViewType = CalendarDisplayType.Week;
    private bool _applying;
    private Action<WinoMenuBuilder>? _moreItems;

    public CalendarToolbar()
    {
        _root.AddCssClass(WinoCssClass.CalendarToolbar);
        _root.SetMarginTop(4);
        _root.SetMarginBottom(8);
        _root.SetMarginStart(7);
        _root.SetMarginEnd(7);

        _previousIcon = new WinoIcon(WinoIconGlyph.ArrowLeft, 12, WinoIconMode.Mono).Root;
        _nextIcon = new WinoIcon(WinoIconGlyph.ArrowRight, 12, WinoIconMode.Mono).Root;
        _previousIcon.AddCssClass(WinoCssClass.CalendarArrow);
        _nextIcon.AddCssClass(WinoCssClass.CalendarArrow);
        _previous.SetChild(_previousIcon);
        _next.SetChild(_nextIcon);
        WinoA11y.LabelWithTooltip(_previous, Translator.Accessibility_PreviousCalendarPeriod);
        WinoA11y.LabelWithTooltip(_next, Translator.Accessibility_NextCalendarPeriod);
        var arrows = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        arrows.AddCssClass("linked");
        arrows.Append(_previous);
        arrows.Append(_next);
        arrows.SetValign(Gtk.Align.Center);
        _today.SetValign(Gtk.Align.Center);

        _range.AddCssClass(WinoCssClass.CalendarRange);
        _range.SetXalign(0);
        _range.SetEllipsize(Pango.EllipsizeMode.End);
        _range.SetWidthChars(4);
        _range.SetSelectable(false);
        _weekNumber.AddCssClass(WinoCssClass.CalendarWeekNumber);
        _weekNumber.AddCssClass("dim-label");
        _weekNumber.SetXalign(0);
        _weekNumber.SetVisible(false);
        var title = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        title.SetHexpand(true);
        title.Append(_range);
        title.Append(_weekNumber);

        _weekMenu = WinoIcons.Button(WinoIconGlyph.ChevronDown, $"{Translator.CalendarTypeSelector_Week}, {Translator.CalendarTypeSelector_WorkWeek}", 10);
        _weekMenu.AddCssClass(WinoCssClass.CalendarWeekMenu);
        _weekMenu.SetValign(Gtk.Align.Center);
        WinoA11y.HasPopup(_weekMenu);
        foreach (var type in SegmentTypes)
        {
            var toggle = Adw.Toggle.New();
            toggle.SetName(type.ToString());
            toggle.SetLabel(Title(type));
            if (type == CalendarDisplayType.Week)
            {
                // The arrow is a button of its own inside the segment, so a click on it opens the menu and leaves the segment alone.
                var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);
                content.SetHalign(Gtk.Align.Center);
                content.Append(_weekLabel);
                content.Append(_weekMenu);
                toggle.SetChild(content);
                _weekToggle = toggle;
            }
            _types.Add(toggle);
        }
        _types.SetValign(Gtk.Align.Center);
        // The toggle group claims a pointer press on any of its segments before a button inside one sees it, so a press
        // on the Week arrow is routed to the arrow here, ahead of the group (keyboard and accessibility reach the arrow itself).
        var arrowPress = Gtk.GestureClick.New();
        arrowPress.SetButton(1);
        arrowPress.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        _subscriptions.Add(GtkSignals.Connect<Gtk.GestureClick, Gtk.GestureClick.PressedSignalArgs>(h => arrowPress.OnPressed += h, h => arrowPress.OnPressed -= h, (_, args) =>
        {
            if (_types.Pick(args.X, args.Y, Gtk.PickFlags.Default) is not { } picked || (picked != _weekMenu && !picked.IsAncestor(_weekMenu))) return;
            arrowPress.SetState(Gtk.EventSequenceState.Claimed);
            OpenWeekMenu();
        }));
        _types.AddController(arrowPress);
        WinoA11y.Label(_types, Translator.KeyboardShortcuts_ModeCalendar);
        _typesDropDown = Gtk.DropDown.NewFromStrings([.. DisplayTypes.Select(Title)]);
        _typesDropDown.SetValign(Gtk.Align.Center);
        _typesDropDown.SetVisible(false);
        WinoA11y.Label(_typesDropDown, Translator.KeyboardShortcuts_ModeCalendar);

        _root.Append(arrows);
        _root.Append(_today);
        _root.Append(title);
        _root.Append(_types);
        _root.Append(_typesDropDown);

        _more = WinoIcons.Button(WinoIconGlyph.More, Translator.More);
        _more.SetValign(Gtk.Align.Center);
        WinoA11y.HasPopup(_more);
        _root.Append(_more);

        _subscriptions.Add(GtkSignals.OnClicked(_previous, () => PreviousRequested?.Invoke(this, EventArgs.Empty)));
        _subscriptions.Add(GtkSignals.OnClicked(_next, () => NextRequested?.Invoke(this, EventArgs.Empty)));
        _subscriptions.Add(GtkSignals.OnClicked(_today, () => TodayRequested?.Invoke(this, EventArgs.Empty)));
        _subscriptions.Add(GtkSignals.OnClicked(_weekMenu, OpenWeekMenu));
        _subscriptions.Add(GtkSignals.OnClicked(_more, OpenMore));
        _subscriptions.Add(GtkSignals.OnNotify(_types, "active-name", () =>
        {
            if (_applying || !Enum.TryParse<CalendarDisplayType>(_types.GetActiveName(), out var type)) return;
            Request(type == CalendarDisplayType.Week ? DisplayedWeekType : type);
        }));
        _subscriptions.Add(GtkSignals.OnNotify(_typesDropDown, "selected", () =>
        {
            var index = _typesDropDown.GetSelected();
            if (!_applying && index < DisplayTypes.Length) Request(DisplayTypes[index]);
        }));
        SelectedType = _selected;
    }

    public Gtk.Widget Root => _root;

    public Gtk.Widget MoreButton => _more;

    public Gtk.Widget WeekMenuButton => _weekMenu;

    /// <summary>Fills the More menu each time it opens; the page adds Print. More hides while nothing would fill it.</summary>
    public Action<WinoMenuBuilder>? MoreItems
    {
        get => _moreItems;
        set
        {
            _moreItems = value;
            _more.SetVisible(value is not null);
        }
    }

    /// <summary>The week view the Week segment opens: Week or WorkWeek (<c>IPreferencesService.CalendarWeekViewType</c>).</summary>
    public CalendarDisplayType WeekViewType
    {
        get => _weekViewType;
        set
        {
            _weekViewType = value == CalendarDisplayType.WorkWeek ? CalendarDisplayType.WorkWeek : CalendarDisplayType.Week;
            ApplyWeekSegment();
        }
    }

    public string RangeText
    {
        get => _range.GetText();
        set => _range.SetText(value ?? string.Empty);
    }

    /// <summary>"CW 49" after the range when the Week number preference is on; empty hides it.</summary>
    public string WeekNumberText
    {
        get => _weekNumber.GetText();
        set
        {
            _weekNumber.SetText(value ?? string.Empty);
            _weekNumber.SetVisible(!string.IsNullOrEmpty(value));
        }
    }

    public CalendarDisplayType SelectedType
    {
        get => _selected;
        set
        {
            _selected = value;
            _applying = true;
            try
            {
                _types.SetActiveName((IsWeekType(value) ? CalendarDisplayType.Week : value).ToString());
                var index = Array.IndexOf(DisplayTypes, value);
                if (index >= 0) _typesDropDown.SetSelected((uint)index);
            }
            finally { _applying = false; }
            ApplyWeekSegment();
            foreach (var icon in (Gtk.Widget[])[_previousIcon, _nextIcon])
            {
                if (value is CalendarDisplayType.Month or CalendarDisplayType.Year) icon.AddCssClass(WinoCssClass.CalendarArrowMonth);
                else icon.RemoveCssClass(WinoCssClass.CalendarArrowMonth);
            }
        }
    }

    public bool IsCompact { get; private set; }

    public void SetCompact(bool compact)
    {
        IsCompact = compact;
        _types.SetVisible(!compact);
        _typesDropDown.SetVisible(compact);
    }

    public event EventHandler? PreviousRequested;
    public event EventHandler? NextRequested;
    public event EventHandler? TodayRequested;
    public event EventHandler<CalendarDisplayType>? DisplayTypeRequested;

    /// <summary>Week or WorkWeek was picked in the Week menu: the page remembers it and shows it.</summary>
    public event EventHandler<CalendarDisplayType>? WeekViewTypeRequested;

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        PreviousRequested = null;
        NextRequested = null;
        TodayRequested = null;
        DisplayTypeRequested = null;
        WeekViewTypeRequested = null;
        _moreItems = null;
    }

    public void OpenWeekMenu()
    {
        var shown = DisplayedWeekType;
        var menu = WinoMenus.Create()
            .Radio(nameof(WeekViewType), Translator.CalendarTypeSelector_Week, shown == CalendarDisplayType.Week, () => ChooseWeekViewType(CalendarDisplayType.Week),
                icon: WinoIconGlyph.CalendarWeek)
            .Radio(nameof(WeekViewType), Translator.CalendarTypeSelector_WorkWeek, shown == CalendarDisplayType.WorkWeek, () => ChooseWeekViewType(CalendarDisplayType.WorkWeek),
                icon: WinoIconGlyph.CalendarWorkWeek)
            .Build();
        ContextMenu.Show(_weekMenu, menu);
    }

    public void OpenMore()
    {
        if (_moreItems is not { } populate) return;
        var builder = WinoMenus.Create();
        populate(builder);
        var menu = builder.Build();
        if (menu.IsEmpty)
        {
            menu.Dispose();
            return;
        }
        ContextMenu.Show(_more, menu);
    }

    public string Describe()
        => $"selected={_selected} weekViewType={_weekViewType} weekSegment='{_weekLabel.GetText()}' active={_types.GetActiveName()} compact={IsCompact} more={_more.GetVisible()}";

    private static bool IsWeekType(CalendarDisplayType type) => type is CalendarDisplayType.Week or CalendarDisplayType.WorkWeek;

    private CalendarDisplayType DisplayedWeekType => IsWeekType(_selected) ? _selected : _weekViewType;

    private void ChooseWeekViewType(CalendarDisplayType type)
    {
        WeekViewTypeRequested?.Invoke(this, type);
        WeekViewType = type;
        Request(type);
    }

    private void ApplyWeekSegment()
    {
        var title = Title(DisplayedWeekType);
        _weekLabel.SetText(title);
        _weekToggle?.SetLabel(title);
        _weekToggle?.SetTooltip(title);
    }

    private void Request(CalendarDisplayType type)
    {
        if (type == _selected) return;
        DisplayTypeRequested?.Invoke(this, type);
    }

    internal static string Title(CalendarDisplayType type) => type switch
    {
        CalendarDisplayType.Day => Translator.CalendarTypeSelector_Day,
        CalendarDisplayType.WorkWeek => Translator.CalendarTypeSelector_WorkWeek,
        CalendarDisplayType.Month => Translator.CalendarTypeSelector_Month,
        CalendarDisplayType.Year => Translator.CalendarTypeSelector_Year,
        _ => Translator.CalendarTypeSelector_Week
    };
}
