using Wino.Core.Domain;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    /// <summary>The send time in UTC, or null when the user cancels (macOS AppKitDialogService.MailTriage).</summary>
    public Task<DateTime?> ShowSendLaterDialogAsync()
        => PresentAsync(owner => SnoozeMailDialog.ShowAsync(owner, false, Translator.SendLater_DialogTitle, Translator.SendLater_DialogConfirm), null);
}
