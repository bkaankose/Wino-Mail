using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Reminders;

namespace Wino.Mail.ViewModels;

public partial class MailRenderingPageViewModel
{
    /// <summary>When the server sends the shown message, which it holds until then; null for any other message.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsServerScheduledSend))]
    [NotifyPropertyChangedFor(nameof(ServerScheduledSendTitle))]
    public partial DateTime? ServerScheduledSendUtc { get; set; }

    public bool IsServerScheduledSend => ServerScheduledSendUtc.HasValue;

    public string ServerScheduledSendTitle => ServerScheduledSendUtc is { } sendAtUtc
        ? string.Format(CultureInfo.CurrentCulture, Translator.SendLater_InfoBarTitle,
            SnoozePresets.FormatShort(DateTime.SpecifyKind(sendAtUtc, DateTimeKind.Utc).ToLocalTime(), DateTime.Now))
        : string.Empty;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CancelServerScheduledSendAsync()
    {
        if (initializedMailItemViewModel?.MailCopy is not { ServerScheduledSendUtc: not null } mail) return;

        await _requestCoordinator.CancelServerScheduledSendAsync(mail);
    }
}
