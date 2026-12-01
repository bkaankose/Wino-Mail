using System.Globalization;
using CoreGraphics;
using Foundation;
using UIKit;
using Wino.Mail.Controls.Core.Calendar;
using Wino.Presentation.UIKit;

namespace Wino.Mail.Controls.UIKit.Calendar;

/// <summary>
/// The year view (Windows CalendarYearControl; UIKit twin of the AppKit <c>WinoCalendarYearView</c>): the twelve months
/// of one year as cards fitted to the view, 4 x 3 when wide and 3 x 4 on a portrait phone, never scrolling. No events.
/// Each card has the month name as a button (it opens that month), the shortest weekday names from the first day of
/// week and the month's own dates as buttons (each opens that day). Today has the accent fill; the current month's
/// name is in the accent colour. The cards size their text to fit, so Dynamic Type does not grow it.
/// </summary>
public sealed class WinoCalendarYearView : UIView
{
    private readonly WinoCalendarYearMonthView[] _cards = new WinoCalendarYearMonthView[WinoCalendarYearGrid.MonthsPerYear];
    private int _year;
    private DayOfWeek _firstDayOfWeek;
    private CultureInfo? _culture;
    private DateOnly _today;
    private double _bottomInset;

    public WinoCalendarYearView()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        BackgroundColor = UIColor.Clear;
        for (int month = 0; month < _cards.Length; month++)
        {
            var card = new WinoCalendarYearMonthView(this);
            _cards[month] = card;
            AddSubview(card);
        }
        WinoStyle.AccentWatchers.Add(this, static view => view.AccentChanged());
    }

    /// <summary>A date button was pressed: the date, for the Day view.</summary>
    public event EventHandler<DateOnly>? DateInvoked;

    /// <summary>A month name was pressed: the first day of that month, for the Month view.</summary>
    public event EventHandler<DateOnly>? MonthInvoked;

    /// <summary>Space kept clear at the bottom, for the floating tab bar and buttons over the view.</summary>
    public double BottomInset
    {
        get => _bottomInset;
        set
        {
            if (Math.Abs(_bottomInset - value) < 0.5) return;
            _bottomInset = value;
            SetNeedsLayout();
        }
    }

    public double Spacing { get; set; } = 10;

    public double Padding { get; set; } = 12;

    public int Year => _year;

    /// <summary>Shows <paramref name="year"/>; nothing is rebuilt when the year, week start, culture and today are unchanged.</summary>
    public void Update(int year, DayOfWeek firstDayOfWeek, CultureInfo culture, DateOnly today)
    {
        if (year == _year && firstDayOfWeek == _firstDayOfWeek && ReferenceEquals(culture, _culture) && today == _today) return;
        _year = year;
        _firstDayOfWeek = firstDayOfWeek;
        _culture = culture;
        _today = today;
        for (int month = 0; month < _cards.Length; month++)
            _cards[month].Configure(WinoCalendarYearGrid.MonthStart(year, month), firstDayOfWeek, culture, today);
    }

    internal void RaiseDate(DateOnly date) => DateInvoked?.Invoke(this, date);

    internal void RaiseMonth(DateOnly firstOfMonth) => MonthInvoked?.Invoke(this, firstOfMonth);

    private void AccentChanged()
    {
        foreach (var card in _cards) card.AccentChanged();
    }

#if DEBUG
    /// <summary>Presses the button of <paramref name="date"/> as a tap does; false when the year view does not show it.</summary>
    public bool DebugPressDate(DateOnly date)
        => date.Year == _year && _cards[date.Month - 1].DebugPressDate(date);

    /// <summary>Presses the name of <paramref name="month"/> (1 to 12) as a tap does.</summary>
    public bool DebugPressMonth(int month)
    {
        if (month < 1 || month > _cards.Length) return false;
        _cards[month - 1].DebugPressMonth();
        return true;
    }
#endif

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        double width = Math.Max(0, (double)Bounds.Width - Padding * 2);
        double height = Math.Max(0, (double)Bounds.Height - Padding * 2 - BottomInset);
        int columns = WinoCalendarYearGrid.ChooseColumns(width, height, Spacing, WinoCalendarYearMonthView.HeaderHeight);
        int rows = WinoCalendarYearGrid.MonthsPerYear / columns;
        double cardWidth = Math.Floor(WinoCalendarYearGrid.CardSize(width, columns, Spacing));
        double cardHeight = Math.Floor(WinoCalendarYearGrid.CardSize(height, rows, Spacing));
        for (int month = 0; month < _cards.Length; month++)
        {
            int column = month % columns;
            int row = month / columns;
            _cards[month].Frame = new CGRect(Padding + column * (cardWidth + Spacing), Padding + row * (cardHeight + Spacing), cardWidth, cardHeight);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) WinoStyle.AccentWatchers.Remove(this);
        base.Dispose(disposing);
    }
}

/// <summary>One month card of <see cref="WinoCalendarYearView"/>.</summary>
internal sealed class WinoCalendarYearMonthView : UIView
{
    internal const double TitleHeight = 26;
    internal const double WeekdayHeight = 16;
    internal const double HeaderHeight = TitleHeight + WeekdayHeight + BottomInset;
    private const double SideInset = 4;
    private const double BottomInset = 4;
    private const double MaximumDaySize = 36;

    private readonly WeakReference<WinoCalendarYearView> _owner;
    private readonly UIButton _monthButton;
    private readonly UILabel[] _weekdays = new UILabel[WinoCalendarYearGrid.Columns];
    private readonly UIButton[] _days = new UIButton[WinoCalendarYearGrid.CellCount];
    private DateOnly?[] _cells = new DateOnly?[WinoCalendarYearGrid.CellCount];
    private DateOnly _firstOfMonth;
    private CultureInfo _culture = CultureInfo.CurrentCulture;
    private int _todayIndex = -1;
    private bool _isCurrentMonth;
    private double _fontSize;
    private double _titleFontSize;

    public WinoCalendarYearMonthView(WinoCalendarYearView owner)
    {
        _owner = new WeakReference<WinoCalendarYearView>(owner);
        BackgroundColor = WinoStyle.SubtleFill;
        Layer.CornerRadius = 10;
        Layer.CornerCurve = CoreAnimation.CACornerCurve.Continuous;

        var titleConfiguration = UIButtonConfiguration.PlainButtonConfiguration;
        titleConfiguration.ContentInsets = new NSDirectionalEdgeInsets(2, 6, 2, 6);
        titleConfiguration.TitleLineBreakMode = UILineBreakMode.Clip;
        _monthButton = new UIButton { Configuration = titleConfiguration };
        _monthButton.OnPrimaryAction(this, static card => card.MonthPressed());
        AddSubview(_monthButton);

        for (int column = 0; column < _weekdays.Length; column++)
        {
            var label = new UILabel
            {
                TextAlignment = UITextAlignment.Center,
                TextColor = UIColor.SecondaryLabel,
                AdjustsFontSizeToFitWidth = true,
                MinimumScaleFactor = 0.6f,
                IsAccessibilityElement = false
            };
            _weekdays[column] = label;
            AddSubview(label);
        }

        for (int cell = 0; cell < _days.Length; cell++)
        {
            var day = new UIButton { Configuration = PlainDay(), Hidden = true };
            int index = cell;
            var card = new WeakReference<WinoCalendarYearMonthView>(this);
            day.PrimaryActionTriggered += (_, _) => { if (card.TryGetTarget(out var live)) live.DayPressed(index); };
            _days[cell] = day;
            AddSubview(day);
        }
    }

    private static UIButtonConfiguration PlainDay()
    {
        var configuration = UIButtonConfiguration.PlainButtonConfiguration;
        configuration.ContentInsets = new NSDirectionalEdgeInsets(0, 0, 0, 0);
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Capsule;
        configuration.BaseForegroundColor = UIColor.Label;
        configuration.TitleLineBreakMode = UILineBreakMode.Clip;
        return configuration;
    }

    private static UIButtonConfiguration TodayDay()
    {
        var configuration = UIButtonConfiguration.FilledButtonConfiguration;
        configuration.ContentInsets = new NSDirectionalEdgeInsets(0, 0, 0, 0);
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Capsule;
        configuration.BaseBackgroundColor = WinoStyle.Accent;
        configuration.BaseForegroundColor = UIColor.White;
        configuration.TitleLineBreakMode = UILineBreakMode.Clip;
        return configuration;
    }

    public void Configure(DateOnly firstOfMonth, DayOfWeek firstDayOfWeek, CultureInfo culture, DateOnly today)
    {
        _firstOfMonth = firstOfMonth;
        _culture = culture;
        _isCurrentMonth = WinoCalendarYearGrid.IsSameMonth(today, firstOfMonth);
        _cells = WinoCalendarYearGrid.MonthCells(firstOfMonth, firstDayOfWeek);
        _todayIndex = Array.IndexOf(_cells, today);

        _monthButton.AccessibilityLabel = WinoCalendarYearGrid.MonthAccessibilityText(firstOfMonth, culture);

        for (int column = 0; column < _weekdays.Length; column++)
            _weekdays[column].Text = WinoCalendarYearGrid.WeekdayName(column, firstDayOfWeek, culture);

        for (int cell = 0; cell < _days.Length; cell++)
        {
            var button = _days[cell];
            if (_cells[cell] is not { } date)
            {
                button.Hidden = true;
                continue;
            }
            button.Hidden = false;
            button.AccessibilityLabel = WinoCalendarYearGrid.DateAccessibilityText(date, culture);
        }

        _fontSize = 0;
        _titleFontSize = 0;
        SetNeedsLayout();
    }

    public void AccentChanged()
    {
        _fontSize = 0;
        _titleFontSize = 0;
        SetNeedsLayout();
    }

    private void ApplyMonthTitle(double fontSize)
    {
        if (Math.Abs(fontSize - _titleFontSize) < 0.01) return;
        _titleFontSize = fontSize;
        var configuration = _monthButton.Configuration ?? UIButtonConfiguration.PlainButtonConfiguration;
        configuration.AttributedTitle = new NSAttributedString(WinoCalendarYearGrid.MonthTitle(_firstOfMonth, _culture), new UIStringAttributes
        {
            Font = WinoStyle.Fixed(fontSize, UIFontWeight.Semibold),
            ForegroundColor = _isCurrentMonth ? WinoStyle.Accent : UIColor.Label
        });
        _monthButton.Configuration = configuration;
    }

    private void ApplyDayTitles(double fontSize)
    {
        if (Math.Abs(fontSize - _fontSize) < 0.01) return;
        _fontSize = fontSize;
        var regular = WinoStyle.Fixed(fontSize);
        var strong = WinoStyle.Fixed(fontSize, UIFontWeight.Semibold);
        var weekday = WinoStyle.Fixed(Math.Max(8, fontSize - 2), UIFontWeight.Medium);
        foreach (var label in _weekdays) label.Font = weekday;
        for (int cell = 0; cell < _days.Length; cell++)
        {
            if (_cells[cell] is not { } date) continue;
            bool today = cell == _todayIndex;
            var configuration = today ? TodayDay() : PlainDay();
            configuration.AttributedTitle = new NSAttributedString(WinoCalendarYearGrid.DayText(date, _culture),
                new UIStringAttributes { Font = today ? strong : regular });
            _days[cell].Configuration = configuration;
        }
    }

#if DEBUG
    public bool DebugPressDate(DateOnly date)
    {
        int cell = Array.IndexOf(_cells, date);
        if (cell < 0) return false;
        _days[cell].SendActionForControlEvents(UIControlEvent.PrimaryActionTriggered);
        return true;
    }

    public void DebugPressMonth() => _monthButton.SendActionForControlEvents(UIControlEvent.PrimaryActionTriggered);
#endif

    private void MonthPressed()
    {
        if (_owner.TryGetTarget(out var owner)) owner.RaiseMonth(_firstOfMonth);
    }

    private void DayPressed(int cell)
    {
        if (cell >= 0 && cell < _cells.Length && _cells[cell] is { } date && _owner.TryGetTarget(out var owner)) owner.RaiseDate(date);
    }

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        double width = (double)Bounds.Width;
        double height = (double)Bounds.Height;
        double gridWidth = Math.Max(0, width - SideInset * 2);
        double columnWidth = gridWidth / WinoCalendarYearGrid.Columns;
        double rowHeight = Math.Max(0, height - HeaderHeight) / WinoCalendarYearGrid.Rows;
        double daySize = Math.Floor(Math.Min(MaximumDaySize, Math.Max(0, Math.Min(columnWidth, rowHeight) - 1)));

        ApplyMonthTitle(Math.Clamp(Math.Round(width / 9), 12, 17));
        var titleSize = _monthButton.SizeThatFits(new CGSize(gridWidth, TitleHeight));
        double titleWidth = Math.Min(gridWidth, (double)titleSize.Width);
        double titleHeight = Math.Min(TitleHeight, (double)titleSize.Height);
        _monthButton.Frame = new CGRect(Math.Floor((width - titleWidth) / 2), Math.Floor((TitleHeight - titleHeight) / 2) + 1, titleWidth, titleHeight);

        ApplyDayTitles(Math.Clamp(Math.Round(daySize * 0.5 * 2) / 2, 9, 15));
        // Whole-point pitches keep the gaps between rows and columns equal; the grid is centred in the space left.
        double columnPitch = Math.Floor(columnWidth);
        double rowPitch = Math.Floor(rowHeight);
        double gridLeft = Math.Floor(SideInset + (gridWidth - columnPitch * WinoCalendarYearGrid.Columns) / 2);
        double gridTop = Math.Floor(TitleHeight + WeekdayHeight + (rowHeight - rowPitch) * WinoCalendarYearGrid.Rows / 2);
        for (int cell = 0; cell < _days.Length; cell++)
        {
            double x = gridLeft + cell % WinoCalendarYearGrid.Columns * columnPitch + Math.Floor((columnPitch - daySize) / 2);
            double y = gridTop + cell / WinoCalendarYearGrid.Columns * rowPitch + Math.Floor((rowPitch - daySize) / 2);
            _days[cell].Frame = new CGRect(x, y, daySize, daySize);
        }
        for (int column = 0; column < _weekdays.Length; column++)
            _weekdays[column].Frame = new CGRect(gridLeft + column * columnPitch, TitleHeight, columnPitch, WeekdayHeight);
    }
}
