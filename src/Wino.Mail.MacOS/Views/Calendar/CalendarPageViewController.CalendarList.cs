using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Calendar;

/// <summary>
/// A calendar added or removed in Settings (account > Calendar > Add additional calendar) while this page is open:
/// Settings is a window of its own, so the page is not navigated to again as on Windows.
/// </summary>
public sealed partial class CalendarPageViewController
{
    // An added calendar's events are stored after the calendar itself.
    private const int CalendarListReloadDelayMilliseconds = 1500;
    private int _calendarListVersion;

    private void RegisterCalendarListChanges()
    {
        WeakReferenceMessenger.Default.Register<CalendarPageViewController, CalendarListAdded>(this, static (page, _) => page.CalendarListChanged());
        WeakReferenceMessenger.Default.Register<CalendarPageViewController, CalendarListDeleted>(this, static (page, _) => page.CalendarListChanged());
        Bindings.Own(new ActionDisposable(() =>
        {
            WeakReferenceMessenger.Default.Unregister<CalendarListAdded>(this);
            WeakReferenceMessenger.Default.Unregister<CalendarListDeleted>(this);
        }));
    }

    private async void CalendarListChanged()
    {
        try
        {
            var version = Interlocked.Increment(ref _calendarListVersion);
            await Task.Delay(CalendarListReloadDelayMilliseconds);
            if (version == Volatile.Read(ref _calendarListVersion) && !_released) await ViewModel.ReloadCurrentVisibleRangeAsync();
        }
        catch (Exception exception) { ReportError(exception); }
    }
}
