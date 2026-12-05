using Android.Content;
using Android.Views;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.Controls.Android.Calendar;
using Wino.Presentation.Android;
using Wino.Presentation.Android.Bindings;

namespace Wino.Mail.Android.Views.Calendar;

/// <summary>
/// Year (Windows CalendarYearControl, the iPhone and iPad year view; issue #1241): the twelve months of the visible year
/// fitted to the content zone without scrolling and no events (<see cref="WinoCalendarYearView"/>). A date opens Day view,
/// a month name opens Month view, and a horizontal swipe changes the year, as the tablet header's arrows do. The surface
/// keeps the period it showed last while the year view covers it, and the agenda list is not offered in Year.
/// </summary>
public sealed partial class CalendarPageFragment
{
    private WinoCalendarYearView? _yearView;
    private bool _surfaceShowsYear;

    private bool IsYear => ViewModel?.CurrentVisibleRange?.DisplayType == CalendarDisplayType.Year;

    private void BuildYear(View view, Context context)
    {
        _yearView = view.FindViewById<WinoCalendarYearView>(Resource.Id.calendar_year);
        if (_yearView is not { } year) return;
        EventHandler<DateOnly> date = (_, day) => _shell?.OpenDayView(day);
        EventHandler<DateOnly> month = (_, first) => _shell?.OpenMonthView(first);
        EventHandler next = (_, _) => GoNext();
        EventHandler previous = (_, _) => GoPrevious();
        year.DateClicked += date;
        year.MonthClicked += month;
        year.SwipedNext += next;
        year.SwipedPrevious += previous;
        Bindings.Own(new ActionDisposable(() =>
        {
            year.DateClicked -= date;
            year.MonthClicked -= month;
            year.SwipedNext -= next;
            year.SwipedPrevious -= previous;
        }));
        // The phone's floating New event button stays clear of the last row of months.
        if (IsPhone)
            year.BottomInset = WinoUnits.Dp(context, 56) + 2 * WinoTokens.Px(context, Resource.Dimension.wino_m3_fab_margin);
    }

    /// <summary>
    /// The surface is never given a Year range; leaving Year rebuilds its rail on the new period, so it does not glide from
    /// the period it kept while hidden.
    /// </summary>
    private bool FilterSurfaceRange(VisibleDateRange? range)
    {
        if (range?.DisplayType == CalendarDisplayType.Year)
        {
            _surfaceShowsYear = true;
            return false;
        }
        if (_surfaceShowsYear && _surface is not null) _surface.VisibleRange = null;
        _surfaceShowsYear = false;
        return true;
    }

    private void ApplyYear()
    {
        if (_yearView is { } year && ViewModel?.CurrentVisibleRange is { DisplayType: CalendarDisplayType.Year } range
            && ViewModel.CurrentSettings is { } settings)
            year.Update(range.StartDate.Year, settings.FirstDayOfWeek, settings.CultureInfo, TodayDate);
        ApplyYearVisibility();
    }

    private void ApplyYearVisibility()
    {
        bool year = IsYear;
        bool blocked = ViewModel?.Readiness.IsBlocked == true;
        if (_yearView is not null) _yearView.Visibility = year && !blocked ? ViewStates.Visible : ViewStates.Gone;
        if (IsPhone)
        {
            ApplyContentVisibility();
            ApplyStripVisibility();
        }
        else if (_surface is not null) _surface.Visibility = year ? ViewStates.Invisible : ViewStates.Visible;
    }
}
