using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    public Task<CalendarFileImportChoice?> ShowImportCalendarDialogAsync(string suggestedName)
        => PresentAsync(owner => ImportCalendarDialog.PresentAsync(owner, suggestedName), null);
}
