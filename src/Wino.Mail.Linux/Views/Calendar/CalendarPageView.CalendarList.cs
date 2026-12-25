using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Calendar;

/// <summary>
/// A calendar added or removed in Settings while the page is open: Settings is a window of its own, so the page is not
/// navigated to again as on Windows.
/// </summary>
internal sealed partial class CalendarPageView
{
    // An added calendar's events are stored after the calendar itself.
    private const uint CalendarListReloadDelayMilliseconds = 1500;

    partial void BuildCalendarList()
    {
        var reload = Bindings.Own(new MainLoop.Throttle(CalendarListReloadDelayMilliseconds, () => Observe(ViewModel.ReloadCurrentVisibleRangeAsync())));
        Subscribe<CalendarListAdded>(_ => reload.Request());
        Subscribe<CalendarListDeleted>(_ => reload.Request());
    }
}
