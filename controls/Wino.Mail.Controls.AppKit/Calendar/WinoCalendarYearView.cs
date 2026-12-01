using System.Globalization;
using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Mail.Controls.Core.Calendar;
using Wino.Presentation.AppKit;

namespace Wino.Mail.Controls.AppKit.Calendar;

/// <summary>
/// The year view (Windows CalendarYearControl): the twelve months of one year as cards fitted to the view, 4 x 3 when
/// wide and fewer columns when narrow, never scrolling. No events. Each card has the month name as a button (it opens
/// that month), the shortest weekday names from the first day of week and the month's own dates as buttons (each opens
/// that day). Today has the accent fill; the current month's name is in the accent colour.
/// </summary>
public sealed class WinoCalendarYearView : NSView
{
    internal const double Spacing = 12;
    internal const double Padding = 12;

    private readonly WinoCalendarYearMonthView[] _cards = new WinoCalendarYearMonthView[WinoCalendarYearGrid.MonthsPerYear];
    private int _year;
    private DayOfWeek _firstDayOfWeek;
    private CultureInfo? _culture;
    private DateOnly _today;

    public WinoCalendarYearView()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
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

    public override bool IsFlipped => true;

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

    public override void Layout()
    {
        base.Layout();
        double width = Math.Max(0, (double)Bounds.Width - Padding * 2);
        double height = Math.Max(0, (double)Bounds.Height - Padding * 2);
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
internal sealed class WinoCalendarYearMonthView : NSView
{
    internal const double TitleHeight = 30;
    internal const double WeekdayHeight = 18;
    internal const double HeaderHeight = TitleHeight + WeekdayHeight + BottomInset;
    private const double SideInset = 8;
    private const double BottomInset = 6;
    private const double CornerRadius = 8;
    private const double MaximumDaySize = 34;

    private static readonly NSColor CardFill = WinoStyle.SubtleFill;
    private static readonly NSFont WeekdayFont = NSFont.SystemFontOfSize(10.5f, NSFontWeight.Medium);

    private readonly WeakReference<WinoCalendarYearView> _owner;
    private readonly NSButton _monthButton;
    private readonly NSTextField[] _weekdays = new NSTextField[WinoCalendarYearGrid.Columns];
    private readonly NSButton[] _days = new NSButton[WinoCalendarYearGrid.CellCount];
    private DateOnly?[] _cells = new DateOnly?[WinoCalendarYearGrid.CellCount];
    private DateOnly _firstOfMonth;
    private CultureInfo _culture = CultureInfo.CurrentCulture;
    private int _todayIndex = -1;
    private bool _isCurrentMonth;
    private double _fontSize;

    public WinoCalendarYearMonthView(WinoCalendarYearView owner)
    {
        _owner = new WeakReference<WinoCalendarYearView>(owner);
        _monthButton = new NSButton
        {
            Bordered = false,
            Title = string.Empty,
            TranslatesAutoresizingMaskIntoConstraints = true
        };
        _monthButton.OnActivated(this, static card => card.MonthPressed());
        AddSubview(_monthButton);

        for (int column = 0; column < _weekdays.Length; column++)
        {
            var label = WinoStyle.Label(string.Empty, WeekdayFont, WinoStyle.SecondaryText);
            label.TranslatesAutoresizingMaskIntoConstraints = true;
            label.Alignment = NSTextAlignment.Center;
            label.AccessibilityElement = false;
            _weekdays[column] = label;
            AddSubview(label);
        }

        for (int cell = 0; cell < _days.Length; cell++)
        {
            var day = new NSButton
            {
                Bordered = false,
                Title = string.Empty,
                Tag = cell,
                Hidden = true,
                TranslatesAutoresizingMaskIntoConstraints = true
            };
            day.OnActivated(this, static (card, source) => card.DayPressed((int)source.Tag));
            _days[cell] = day;
            AddSubview(day);
        }
    }

    public override bool IsFlipped => true;

    public void Configure(DateOnly firstOfMonth, DayOfWeek firstDayOfWeek, CultureInfo culture, DateOnly today)
    {
        _firstOfMonth = firstOfMonth;
        _culture = culture;
        _isCurrentMonth = WinoCalendarYearGrid.IsSameMonth(today, firstOfMonth);
        _cells = WinoCalendarYearGrid.MonthCells(firstOfMonth, firstDayOfWeek);
        _todayIndex = Array.IndexOf(_cells, today);

        WinoAccessibility.Label(_monthButton, WinoCalendarYearGrid.MonthAccessibilityText(firstOfMonth, culture));
        _monthButton.ToolTip = WinoCalendarYearGrid.MonthAccessibilityText(firstOfMonth, culture);
        ApplyMonthTitle();

        for (int column = 0; column < _weekdays.Length; column++)
            _weekdays[column].StringValue = WinoCalendarYearGrid.WeekdayName(column, firstDayOfWeek, culture);

        for (int cell = 0; cell < _days.Length; cell++)
        {
            var button = _days[cell];
            if (_cells[cell] is not { } date)
            {
                button.Hidden = true;
                continue;
            }
            button.Hidden = false;
            WinoAccessibility.Label(button, WinoCalendarYearGrid.DateAccessibilityText(date, culture));
        }

        _fontSize = 0;
        NeedsLayout = true;
        NeedsDisplay = true;
    }

    public void AccentChanged()
    {
        ApplyMonthTitle();
        NeedsDisplay = true;
    }

    private void ApplyMonthTitle()
    {
        var attributes = new NSStringAttributes
        {
            Font = NSFont.SystemFontOfSize(15, NSFontWeight.Semibold),
            ForegroundColor = _isCurrentMonth ? WinoStyle.Accent : WinoStyle.PrimaryText
        };
        _monthButton.AttributedTitle = new NSAttributedString(WinoCalendarYearGrid.MonthTitle(_firstOfMonth, _culture), attributes);
    }

    private void ApplyDayTitles(double fontSize)
    {
        if (Math.Abs(fontSize - _fontSize) < 0.01) return;
        _fontSize = fontSize;
        var regular = new NSStringAttributes { Font = NSFont.SystemFontOfSize((nfloat)fontSize), ForegroundColor = WinoStyle.PrimaryText };
        var today = new NSStringAttributes { Font = NSFont.SystemFontOfSize((nfloat)fontSize, NSFontWeight.Semibold), ForegroundColor = NSColor.White };
        for (int cell = 0; cell < _days.Length; cell++)
        {
            if (_cells[cell] is not { } date) continue;
            _days[cell].AttributedTitle = new NSAttributedString(WinoCalendarYearGrid.DayText(date, _culture), cell == _todayIndex ? today : regular);
        }
    }

    private void MonthPressed()
    {
        if (_owner.TryGetTarget(out var owner)) owner.RaiseMonth(_firstOfMonth);
    }

    private void DayPressed(int cell)
    {
        if (cell >= 0 && cell < _cells.Length && _cells[cell] is { } date && _owner.TryGetTarget(out var owner)) owner.RaiseDate(date);
    }

    public override void Layout()
    {
        base.Layout();
        double width = (double)Bounds.Width;
        double height = (double)Bounds.Height;
        double gridWidth = Math.Max(0, width - SideInset * 2);
        double columnWidth = gridWidth / WinoCalendarYearGrid.Columns;
        double rowHeight = Math.Max(0, height - HeaderHeight) / WinoCalendarYearGrid.Rows;
        double daySize = Math.Floor(Math.Min(MaximumDaySize, Math.Max(0, Math.Min(columnWidth, rowHeight) - 2)));

        var titleSize = _monthButton.FittingSize;
        double titleWidth = Math.Min(gridWidth, (double)titleSize.Width + 12);
        _monthButton.Frame = new CGRect(Math.Floor((width - titleWidth) / 2), Math.Floor((TitleHeight - (double)titleSize.Height) / 2) + 2, titleWidth, titleSize.Height);

        ApplyDayTitles(Math.Clamp(Math.Round(daySize * 0.42 * 2) / 2, 9, 14));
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
        NeedsDisplay = true;
    }

    public override void DrawRect(CGRect dirtyRect)
    {
        var card = Bounds.Inset((nfloat)0.5, (nfloat)0.5);
        var path = NSBezierPath.FromRoundedRect(card, (nfloat)CornerRadius, (nfloat)CornerRadius);
        CardFill.SetFill();
        path.Fill();
        WinoStyle.ZoneStroke.SetStroke();
        path.LineWidth = 1;
        path.Stroke();

        if (_todayIndex >= 0 && _todayIndex < _days.Length)
        {
            WinoStyle.Accent.SetFill();
            NSBezierPath.FromOvalInRect(_days[_todayIndex].Frame).Fill();
        }
    }
}
