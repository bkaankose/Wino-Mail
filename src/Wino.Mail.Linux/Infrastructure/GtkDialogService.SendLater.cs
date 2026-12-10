using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Services.Interfaces;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    /// <summary>The send time in UTC, or null when the user cancels (macOS AppKitDialogService.MailTriage).</summary>
    public Task<DateTime?> ShowSendLaterDialogAsync()
        => PresentAsync(owner => SnoozeMailDialog.ShowAsync(owner, false, Translator.SendLater_DialogTitle, Translator.SendLater_DialogConfirm,
            localAi: services.GetService<ILocalAiService>()), null);

    /// <summary>The reminder time in UTC, or null when the user cancels.</summary>
    public Task<DateTime?> ShowFollowUpDialogAsync(bool startAtCustomTime)
        => PresentAsync(owner => SnoozeMailDialog.ShowAsync(owner, startAtCustomTime, Translator.MailFollowUp_DialogTitle, Translator.MailFollowUp_DialogPrimaryButton,
            isFollowUp: true, localAi: services.GetService<ILocalAiService>()), null);
}
