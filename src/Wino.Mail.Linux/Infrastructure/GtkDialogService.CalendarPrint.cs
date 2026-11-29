using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    /// <summary>Same contract as Windows: the chosen options and action, or null when the user cancels.</summary>
    public Task<CalendarPrintDialogResult?> ShowCalendarPrintDialogAsync(CalendarPrintOptions defaults, CalendarPrintRangeContext context)
        => PresentAsync(owner => CalendarPrintDialog.ShowAsync(owner, defaults, context), null);
}
