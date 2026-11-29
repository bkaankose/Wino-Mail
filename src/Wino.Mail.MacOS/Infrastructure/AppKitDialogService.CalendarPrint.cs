using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.MacOS.Views.Dialogs;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>The Print calendar options (Windows CalendarPrintDialog), as a sheet on the calendar's window.</summary>
public sealed partial class AppKitDialogService
{
    public Task<CalendarPrintDialogResult?> ShowCalendarPrintDialogAsync(CalendarPrintOptions defaults, CalendarPrintRangeContext context)
        => PresentAsync(window => new CalendarPrintSheet(defaults, context).PresentAsync(window));
}
