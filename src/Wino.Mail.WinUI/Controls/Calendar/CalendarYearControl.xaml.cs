using System;
using System.Globalization;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Calendar;

namespace Wino.Mail.WinUI.Controls.Calendar;

/// <summary>
/// The year view: the twelve months of one year fitted to the available space. Dates only, no
/// events: a date opens that day and a month name opens that month.
/// </summary>
public sealed partial class CalendarYearControl : UserControl
{
    private const int MonthsPerYear = 12;
    private const double MinimumCardWidth = 250d;
    private const double Spacing = 12d;

    [GeneratedDependencyProperty]
    public partial VisibleDateRange? VisibleRange { get; set; }

    [GeneratedDependencyProperty]
    public partial CalendarSettings? CalendarSettings { get; set; }

    public event EventHandler<CalendarYearDateEventArgs>? DateInvoked;
    public event EventHandler<CalendarYearDateEventArgs>? MonthInvoked;

    public CalendarYearControl()
    {
        InitializeComponent();
        YearBlock.Owner = this;
    }

    internal void OnDateInvoked(DateOnly date) => DateInvoked?.Invoke(this, new CalendarYearDateEventArgs(date));

    internal void OnMonthInvoked(DateOnly date) => MonthInvoked?.Invoke(this, new CalendarYearDateEventArgs(date));

    partial void OnVisibleRangeChanged(VisibleDateRange? newValue) => Refresh();

    partial void OnCalendarSettingsChanged(CalendarSettings? newValue) => Refresh();

    private void Refresh()
    {
        if (VisibleRange is not { DisplayType: CalendarDisplayType.Year } range || CalendarSettings is not { } settings)
            return;

        var culture = settings.CultureInfo ?? CultureInfo.CurrentCulture;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var current = YearBlock.Year;

        if (current is not null &&
            current.Year == range.StartDate.Year &&
            current.FirstDayOfWeek == settings.FirstDayOfWeek &&
            ReferenceEquals(current.Culture, culture) &&
            current.Today == today)
        {
            return;
        }

        YearBlock.Year = new CalendarYearItem(range.StartDate.Year, settings.FirstDayOfWeek, culture, today);
    }

    private void YearRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var padding = YearRoot.Padding;
        var availableWidth = Math.Max(0d, e.NewSize.Width - padding.Left - padding.Right);
        var availableHeight = Math.Max(0d, e.NewSize.Height - padding.Top - padding.Bottom);

        var columns = availableWidth >= 4 * MinimumCardWidth + 3 * Spacing ? 4
            : availableWidth >= 3 * MinimumCardWidth + 2 * Spacing ? 3
            : availableWidth >= 2 * MinimumCardWidth + Spacing ? 2
            : 1;
        var rows = MonthsPerYear / columns;
        var cardHeight = Math.Max(0d, Math.Floor((availableHeight - (rows - 1) * Spacing) / rows));

        YearBlock.ApplyLayout(columns, cardHeight, Spacing);
    }
}

public sealed class CalendarYearDateEventArgs(DateOnly date) : EventArgs
{
    public DateOnly Date { get; } = date;
}
