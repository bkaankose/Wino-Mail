using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Models.Notifications;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Platform.Linux.Notifications;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    public Task<CustomNotificationSoundDraft?> ShowCustomNotificationSoundDialogAsync(CustomNotificationSoundDraft? current)
        => PresentAsync(owner => CustomNotificationSoundDialog.PresentAsync(owner, current, services.GetRequiredService<LinuxNotificationSounds>()), null);
}
