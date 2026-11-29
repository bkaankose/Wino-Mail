using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    /// <summary>Same contract as Windows: the wake time in UTC, or null when the user cancels.</summary>
    public Task<DateTime?> ShowSnoozeDialogAsync(bool startAtCustomTime)
        => PresentAsync(owner => SnoozeMailDialog.ShowAsync(owner, startAtCustomTime), null);
}
