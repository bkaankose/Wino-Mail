using System;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.WinUI.Controls.Calendar;

/// <summary>
/// One month of the year view: the month name and its dates as buttons, no events.
/// </summary>
public sealed partial class CalendarYearMonthCard : UserControl
{
    private const int DaysPerWeek = 7;
    private const int WeekRows = 6;
    private const int CellCount = DaysPerWeek * WeekRows;
    private const double MonthHeaderHeight = 36d;
    private const double WeekdayRowHeight = 24d;
    private const double MinimumDaySize = 16d;
    private const double MaximumDaySize = 40d;

    private readonly Button _monthButton;
    private readonly TextBlock _monthTitle;
    private readonly TextBlock[] _weekdayLabels = new TextBlock[DaysPerWeek];
    private readonly Button[] _dayButtons = new Button[CellCount];
    private readonly DateOnly[] _dates = new DateOnly[CellCount];

    [GeneratedDependencyProperty]
    public partial CalendarYearMonthItem? Month { get; set; }

    internal CalendarYearControl? Owner { get; set; }

    public CalendarYearMonthCard()
    {
        InitializeComponent();

        CardRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(MonthHeaderHeight) });
        CardRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(WeekdayRowHeight) });

        for (var row = 0; row < WeekRows; row++)
            CardRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        for (var column = 0; column < DaysPerWeek; column++)
            CardRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _monthTitle = new TextBlock { Style = OwnResource<Style>("YearMonthTitleTextStyle") };
        _monthButton = new Button
        {
            Style = SubtleStyle,
            Padding = new Thickness(6, 2, 6, 2),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Content = _monthTitle
        };
        _monthButton.Click += MonthButtonClick;
        Grid.SetColumnSpan(_monthButton, DaysPerWeek);
        CardRoot.Children.Add(_monthButton);

        for (var column = 0; column < DaysPerWeek; column++)
        {
            var weekday = new TextBlock { Style = OwnResource<Style>("YearWeekdayTextStyle") };
            Grid.SetRow(weekday, 1);
            Grid.SetColumn(weekday, column);
            CardRoot.Children.Add(weekday);
            _weekdayLabels[column] = weekday;
        }

        for (var cell = 0; cell < CellCount; cell++)
        {
            var cellIndex = cell;
            var dayButton = new Button
            {
                Style = SubtleStyle,
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Width = MinimumDaySize,
                Height = MinimumDaySize,
                FontSize = 12
            };
            dayButton.Click += (_, _) => Owner?.OnDateInvoked(_dates[cellIndex]);
            Grid.SetRow(dayButton, 2 + cell / DaysPerWeek);
            Grid.SetColumn(dayButton, cell % DaysPerWeek);
            CardRoot.Children.Add(dayButton);
            _dayButtons[cell] = dayButton;
        }
    }

    private static Style SubtleStyle => AppResource<Style>("SubtleButtonStyle");

    private static Style AccentStyle => AppResource<Style>("AccentButtonStyle");

    private static T AppResource<T>(string key) where T : class
        => Application.Current.Resources[key] as T
           ?? throw new InvalidOperationException($"The resource '{key}' is missing.");

    private T OwnResource<T>(string key) where T : class
        => Resources[key] as T
           ?? throw new InvalidOperationException($"The resource '{key}' is missing.");

    private void MonthButtonClick(object sender, RoutedEventArgs e)
    {
        if (Month is { } month)
            Owner?.OnMonthInvoked(month.FirstOfMonth);
    }

    partial void OnMonthChanged(CalendarYearMonthItem? newValue)
    {
        if (newValue is null)
            return;

        var culture = newValue.Culture;
        var firstOfMonth = newValue.FirstOfMonth;
        var today = newValue.Today;

        _monthTitle.Text = culture.TextInfo.ToTitleCase(culture.DateTimeFormat.GetMonthName(firstOfMonth.Month));
        _monthTitle.Style = OwnResource<Style>(firstOfMonth.Year == today.Year && firstOfMonth.Month == today.Month
            ? "YearCurrentMonthTitleTextStyle"
            : "YearMonthTitleTextStyle");
        AutomationProperties.SetName(_monthButton, firstOfMonth.ToString(culture.DateTimeFormat.YearMonthPattern, culture));
        AutomationProperties.SetAutomationId(_monthButton, $"CalendarYearMonth{firstOfMonth.Year}-{firstOfMonth.Month}");

        for (var column = 0; column < DaysPerWeek; column++)
        {
            var dayOfWeek = (DayOfWeek)(((int)newValue.FirstDayOfWeek + column) % DaysPerWeek);
            _weekdayLabels[column].Text = culture.DateTimeFormat.GetShortestDayName(dayOfWeek);
        }

        var leadingDays = ((int)firstOfMonth.DayOfWeek - (int)newValue.FirstDayOfWeek + DaysPerWeek) % DaysPerWeek;
        var gridStart = firstOfMonth.AddDays(-leadingDays);

        for (var cell = 0; cell < CellCount; cell++)
        {
            var date = gridStart.AddDays(cell);
            var button = _dayButtons[cell];
            _dates[cell] = date;

            var inMonth = date.Month == firstOfMonth.Month && date.Year == firstOfMonth.Year;
            button.Visibility = inMonth ? Visibility.Visible : Visibility.Collapsed;

            if (!inMonth)
                continue;

            button.Content = date.Day.ToString(culture);
            AutomationProperties.SetName(button, date.ToString(culture.DateTimeFormat.LongDatePattern, culture));

            var style = date == today ? AccentStyle : SubtleStyle;
            if (!ReferenceEquals(button.Style, style))
                button.Style = style;
        }
    }

    private void CardRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var padding = CardRoot.Padding;
        var cellWidth = (e.NewSize.Width - padding.Left - padding.Right) / DaysPerWeek;
        var cellHeight = (e.NewSize.Height - padding.Top - padding.Bottom - MonthHeaderHeight - WeekdayRowHeight) / WeekRows;
        var daySize = Math.Clamp(Math.Floor(Math.Min(cellWidth, cellHeight)) - 2d, MinimumDaySize, MaximumDaySize);

        if (_dayButtons[0].Width == daySize)
            return;

        var corner = new CornerRadius(daySize / 2d);

        foreach (var button in _dayButtons)
        {
            button.Width = daySize;
            button.Height = daySize;
            button.CornerRadius = corner;
        }
    }
}
