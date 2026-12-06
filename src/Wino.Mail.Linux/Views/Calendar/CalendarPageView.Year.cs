using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.Controls.Linux.Calendar;

namespace Wino.Mail.Linux.Views.Calendar;

/// <summary>
/// The year view in place of the surface while Year is selected (macOS CalendarPageViewController): a date opens the Day
/// view, a month name the Month view, and the arrows step the year through the shell. The surface gets no Year range;
/// it is emptied on entry, so the hidden rail neither moves nor asks for a period, and leaving rebuilds it on the new one.
/// </summary>
internal sealed partial class CalendarPageView
{
    private WinoCalendarYearView? _yearView;

    internal WinoCalendarYearView? YearView => _yearView;

    internal bool ShowsYear => _showsYear;

    partial void BuildYear(Gtk.Stack stack)
    {
        var year = new WinoCalendarYearView();
        _yearView = year;
        stack.AddNamed(year.Root, "year");

        EventHandler<DateOnly> date = (_, day) =>
        {
            CloseQuickEvent();
            _shell.OpenDayView(day);
        };
        EventHandler<DateOnly> month = (_, firstOfMonth) =>
        {
            CloseQuickEvent();
            _shell.OpenMonthView(firstOfMonth);
        };
        _activated.Add(() =>
        {
            year.DateInvoked += date;
            year.MonthInvoked += month;
        });
        _deactivating.Add(() =>
        {
            year.DateInvoked -= date;
            year.MonthInvoked -= month;
            year.Dispose();
            return Task.CompletedTask;
        });
        Bindings.Own(year);
    }

    private void ApplyVisibleRange(WinoCalendarSurface surface, VisibleDateRange? range)
    {
        var year = range?.DisplayType == CalendarDisplayType.Year;
        if (year != _showsYear)
        {
            if (year)
            {
                CloseQuickEvent();
                surface.VisibleRange = null;
            }
            _showsYear = year;
            ApplyVisibleChild();
        }
        if (!year) surface.VisibleRange = range;
        ApplyYear();
    }

    private void ApplyYear()
    {
        if (_yearView is not { } view || ViewModel.CurrentVisibleRange is not { DisplayType: CalendarDisplayType.Year } range
            || ViewModel.CurrentSettings is not { } settings) return;
        view.Update(range.StartDate.Year, settings.FirstDayOfWeek, settings.CultureInfo, _dateContext.GetToday());
    }
}
