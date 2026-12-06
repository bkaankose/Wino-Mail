using System.Globalization;
using Wino.Mail.Controls.Core.Calendar;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Controls.Linux.Calendar;

/// <summary>
/// The year view (macOS WinoCalendarYearView, Windows CalendarYearControl): the twelve months of one year as cards
/// fitted to the area, 4 x 3 when wide and fewer columns when narrow, never scrolling. No events. Each card has the
/// month name as a button (it opens that month), the shortest weekday names from the first day of week and the
/// month's own dates as buttons (each opens that day). Today sits on an accent disc; the current month's name is in
/// the accent colour.
/// </summary>
public sealed class WinoCalendarYearView : IDisposable
{
    private const int Spacing = 12;
    private const int Padding = 12;
    private const double CardHeaderHeight = 52;

    private readonly Gtk.Overlay _root = Gtk.Overlay.New();
    private readonly Gtk.DrawingArea _measure = Gtk.DrawingArea.New();
    private readonly Gtk.Grid _grid = Gtk.Grid.New();
    private readonly YearMonthCard[] _cards = new YearMonthCard[WinoCalendarYearGrid.MonthsPerYear];
    private readonly List<IDisposable> _subscriptions = [];
    private readonly MainLoop.Coalescer _relayout;
    private int _columns;
    private int _year;
    private DayOfWeek _firstDayOfWeek;
    private CultureInfo? _culture;
    private DateOnly _today;
    private bool _disposed;

    public WinoCalendarYearView()
    {
        WinoLiveObjects.Track(this);
        _relayout = new MainLoop.Coalescer(Relayout);
        _root.AddCssClass(WinoCssClass.YearView);
        _measure.SetHexpand(true);
        _measure.SetVexpand(true);
        _measure.SetCanTarget(false);
        _root.SetChild(_measure);

        _grid.SetRowHomogeneous(true);
        _grid.SetColumnHomogeneous(true);
        _grid.SetRowSpacing(Spacing);
        _grid.SetColumnSpacing(Spacing);
        _grid.SetMarginTop(Padding);
        _grid.SetMarginBottom(Padding);
        _grid.SetMarginStart(Padding);
        _grid.SetMarginEnd(Padding);
        _grid.SetHalign(Gtk.Align.Fill);
        _grid.SetValign(Gtk.Align.Fill);
        for (var month = 0; month < _cards.Length; month++) _cards[month] = new YearMonthCard(this, _subscriptions);
        // The cards never set the view's minimum size: a window smaller than the year clips it instead of growing or scrolling.
        _root.AddOverlay(_grid);
        _root.SetMeasureOverlay(_grid, false);
        _root.SetClipOverlay(_grid, true);
        _subscriptions.Add(GtkSignals.Connect<Gtk.DrawingArea, Gtk.DrawingArea.ResizeSignalArgs>(h => _measure.OnResize += h, h => _measure.OnResize -= h, (_, _) => _relayout.Request()));
        Attach(4);
    }

    public Gtk.Widget Root => _root;

    public int Year => _year;

    public int Columns => _columns;

    /// <summary>A date button was pressed: the date, for the Day view.</summary>
    public event EventHandler<DateOnly>? DateInvoked;

    /// <summary>A month name was pressed: the first day of that month, for the Month view.</summary>
    public event EventHandler<DateOnly>? MonthInvoked;

    /// <summary>Shows <paramref name="year"/>; nothing is rebuilt when the year, week start, culture and today are unchanged.</summary>
    public void Update(int year, DayOfWeek firstDayOfWeek, CultureInfo culture, DateOnly today)
    {
        if (_disposed || (year == _year && firstDayOfWeek == _firstDayOfWeek && ReferenceEquals(culture, _culture) && today == _today)) return;
        _year = year;
        _firstDayOfWeek = firstDayOfWeek;
        _culture = culture;
        _today = today;
        for (var month = 0; month < _cards.Length; month++)
            _cards[month].Configure(WinoCalendarYearGrid.MonthStart(year, month), firstDayOfWeek, culture, today);
    }

    /// <summary>Moves the keyboard focus to today when this year has it, else to the first day of the year.</summary>
    public bool FocusDate(DateOnly today)
    {
        if (_disposed || _year == 0) return false;
        var date = today.Year == _year ? today : new DateOnly(_year, 1, 1);
        return _cards[date.Month - 1].FocusDay(date);
    }

    /// <summary>The month name button of the card for <paramref name="month"/> (1 to 12).</summary>
    public Gtk.Button MonthButton(int month) => _cards[Math.Clamp(month, 1, 12) - 1].MonthButton;

    /// <summary>The button of <paramref name="date"/> when the shown year has it.</summary>
    public Gtk.Button? DayButton(DateOnly date) => date.Year == _year ? _cards[date.Month - 1].DayButton(date) : null;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _relayout.Dispose();
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        DateInvoked = null;
        MonthInvoked = null;
    }

    internal void RaiseDate(DateOnly date) => DateInvoked?.Invoke(this, date);

    internal void RaiseMonth(DateOnly firstOfMonth) => MonthInvoked?.Invoke(this, firstOfMonth);

    private void Relayout()
    {
        if (_disposed) return;
        double width = Math.Max(0, _measure.GetWidth() - Padding * 2);
        double height = Math.Max(0, _measure.GetHeight() - Padding * 2);
        if (width <= 0 || height <= 0) return;
        Attach(WinoCalendarYearGrid.ChooseColumns(width, height, Spacing, CardHeaderHeight));
    }

    private void Attach(int columns)
    {
        if (columns == _columns) return;
        _columns = columns;
        foreach (var card in _cards)
        {
            if (card.Root.GetParent() is not null) _grid.Remove(card.Root);
        }
        for (var month = 0; month < _cards.Length; month++)
            _grid.Attach(_cards[month].Root, month % columns, month / columns, 1, 1);
    }
}

/// <summary>One month card of <see cref="WinoCalendarYearView"/>: six week rows are always laid out, so every card has the same grid.</summary>
internal sealed class YearMonthCard
{
    private readonly WeakReference<WinoCalendarYearView> _owner;
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
    private readonly Gtk.Button _monthButton = Gtk.Button.New();
    private readonly Gtk.Label _monthLabel = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label[] _weekdays = new Gtk.Label[WinoCalendarYearGrid.Columns];
    private readonly Gtk.Button[] _days = new Gtk.Button[WinoCalendarYearGrid.CellCount];
    private readonly Gtk.Label[] _dayLabels = new Gtk.Label[WinoCalendarYearGrid.CellCount];
    private DateOnly?[] _cells = new DateOnly?[WinoCalendarYearGrid.CellCount];
    private DateOnly _firstOfMonth;

    public YearMonthCard(WinoCalendarYearView owner, List<IDisposable> subscriptions)
    {
        _owner = new WeakReference<WinoCalendarYearView>(owner);
        _root.AddCssClass("card");
        _root.AddCssClass(WinoCssClass.YearCard);
        _root.SetHexpand(true);
        _root.SetVexpand(true);

        _monthButton.AddCssClass("flat");
        _monthButton.AddCssClass(WinoCssClass.YearMonth);
        _monthButton.SetHalign(Gtk.Align.Center);
        _monthLabel.SetEllipsize(Pango.EllipsizeMode.End);
        _monthButton.SetChild(_monthLabel);
        _root.Append(_monthButton);
        subscriptions.Add(GtkSignals.OnClicked(_monthButton, () =>
        {
            if (_owner.TryGetTarget(out var view)) view.RaiseMonth(_firstOfMonth);
        }));

        var names = Gtk.Grid.New();
        names.SetColumnHomogeneous(true);
        for (var column = 0; column < _weekdays.Length; column++)
        {
            var label = Gtk.Label.New(string.Empty);
            label.AddCssClass(WinoCssClass.MiniWeekday);
            _weekdays[column] = label;
            names.Attach(label, column, 0, 1, 1);
        }
        _root.Append(names);

        var days = Gtk.Grid.New();
        days.SetColumnHomogeneous(true);
        days.SetRowHomogeneous(true);
        days.SetVexpand(true);
        for (var cell = 0; cell < _days.Length; cell++)
        {
            var label = Gtk.Label.New(string.Empty);
            label.AddCssClass(WinoCssClass.YearDayLabel);
            label.SetHalign(Gtk.Align.Center);
            label.SetValign(Gtk.Align.Center);
            var button = Gtk.Button.New();
            button.AddCssClass("flat");
            button.AddCssClass(WinoCssClass.YearDay);
            button.SetHalign(Gtk.Align.Center);
            button.SetValign(Gtk.Align.Center);
            button.SetChild(label);
            button.SetVisible(false);
            _days[cell] = button;
            _dayLabels[cell] = label;
            // The slot stays in the grid while its button is hidden, so a month with five week rows keeps six rows.
            var slot = Adw.Bin.New();
            slot.SetChild(button);
            days.Attach(slot, cell % WinoCalendarYearGrid.Columns, cell / WinoCalendarYearGrid.Columns, 1, 1);
            var index = cell;
            subscriptions.Add(GtkSignals.OnClicked(button, () =>
            {
                if (_cells[index] is { } date && _owner.TryGetTarget(out var view)) view.RaiseDate(date);
            }));
        }
        _root.Append(days);
    }

    public Gtk.Widget Root => _root;

    public Gtk.Button MonthButton => _monthButton;

    public void Configure(DateOnly firstOfMonth, DayOfWeek firstDayOfWeek, CultureInfo culture, DateOnly today)
    {
        _firstOfMonth = firstOfMonth;
        _cells = WinoCalendarYearGrid.MonthCells(firstOfMonth, firstDayOfWeek);

        _monthLabel.SetText(WinoCalendarYearGrid.MonthTitle(firstOfMonth, culture));
        WinoA11y.Rename(_monthButton, WinoCalendarYearGrid.MonthAccessibilityText(firstOfMonth, culture));
        _monthButton.SetTooltipText(WinoCalendarYearGrid.MonthAccessibilityText(firstOfMonth, culture));
        if (WinoCalendarYearGrid.IsSameMonth(today, firstOfMonth)) _monthButton.AddCssClass(WinoCssClass.CurrentMonth);
        else _monthButton.RemoveCssClass(WinoCssClass.CurrentMonth);

        for (var column = 0; column < _weekdays.Length; column++)
            _weekdays[column].SetText(WinoCalendarYearGrid.WeekdayName(column, firstDayOfWeek, culture));

        for (var cell = 0; cell < _days.Length; cell++)
        {
            var button = _days[cell];
            if (_cells[cell] is not { } date)
            {
                button.SetVisible(false);
                button.RemoveCssClass(WinoCssClass.Today);
                continue;
            }
            _dayLabels[cell].SetText(WinoCalendarYearGrid.DayText(date, culture));
            WinoA11y.Rename(button, WinoCalendarYearGrid.DateAccessibilityText(date, culture));
            if (date == today) button.AddCssClass(WinoCssClass.Today);
            else button.RemoveCssClass(WinoCssClass.Today);
            button.SetVisible(true);
        }
    }

    public Gtk.Button? DayButton(DateOnly date)
    {
        var index = Array.IndexOf(_cells, date);
        return index >= 0 ? _days[index] : null;
    }

    public bool FocusDay(DateOnly date) => DayButton(date) is { } button && button.GrabFocus();
}
