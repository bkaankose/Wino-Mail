using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Messaging.Client.Calendar;

namespace Wino.Mail.UIKit.Views.Calendar;

/// <summary>
/// A calendar added or removed while the page is loaded (Settings > account > Calendar > Add additional calendar):
/// Settings is a sheet over this page, so the page is not navigated to again as on Windows. The loaded range is read
/// again when the page shows next, or after a moment when it is on screen, because an added calendar's events are
/// stored after the calendar itself.
/// </summary>
public abstract partial class CalendarPageViewControllerBase
{
    private const int CalendarListReloadDelayMilliseconds = 1500;
    private bool _calendarListChanged;
    private int _calendarListVersion;

    private void RegisterCalendarListChanges()
    {
        WeakReferenceMessenger.Default.Register<CalendarPageViewControllerBase, CalendarListAdded>(this, static (page, _) => page.CalendarListChanged());
        WeakReferenceMessenger.Default.Register<CalendarPageViewControllerBase, CalendarListDeleted>(this, static (page, _) => page.CalendarListChanged());
    }

    private void UnregisterCalendarListChanges()
    {
        WeakReferenceMessenger.Default.Unregister<CalendarListAdded>(this);
        WeakReferenceMessenger.Default.Unregister<CalendarListDeleted>(this);
    }

    private void CalendarListChanged() => BeginInvokeOnMainThread(async () =>
    {
        if (Released) return;
        _calendarListChanged = true;
        int version = ++_calendarListVersion;
        await Task.Delay(CalendarListReloadDelayMilliseconds);
        if (version == _calendarListVersion && IsViewLoaded && View?.Window is not null && PresentedViewController is null) ReloadForCalendarList();
    });

    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        ReloadForCalendarList();
    }

    private void ReloadForCalendarList()
    {
        if (!_calendarListChanged || Released) return;
        _calendarListChanged = false;
        Observe(ViewModel.ReloadCurrentVisibleRangeAsync());
    }
}
