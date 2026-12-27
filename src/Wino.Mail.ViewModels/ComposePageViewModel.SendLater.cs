#nullable enable
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Reminders;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Send later: an account whose server holds a message until a time gets the send with a deferred send time and keeps
/// nothing here. Any other account keeps the draft and a row in the local send-later queue, which Wino sends itself.
/// </summary>
public partial class ComposePageViewModel : IRecipient<ScheduledSendChanged>
{
    private readonly IScheduledSendService? _scheduledSendService;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSendScheduled))]
    [NotifyPropertyChangedFor(nameof(ScheduledSendInfoTitle))]
    [NotifyPropertyChangedFor(nameof(ScheduledSendInfoMessage))]
    public partial DateTime? ScheduledSendUtc { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScheduledSendInfoTitle))]
    [NotifyPropertyChangedFor(nameof(ScheduledSendInfoMessage))]
    public partial bool IsScheduledSendFailed { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScheduledSendInfoMessage))]
    public partial string? ScheduledSendError { get; set; }

    public bool IsSendScheduled => ScheduledSendUtc.HasValue;

    public string ScheduledSendInfoTitle => IsScheduledSendFailed
        ? Translator.SendLater_FailedTitle
        : ScheduledSendUtc is { } sendAtUtc
            ? string.Format(CultureInfo.CurrentCulture, Translator.SendLater_InfoBarTitle, FormatSendTime(sendAtUtc))
            : string.Empty;

    public string ScheduledSendInfoMessage => IsScheduledSendFailed
        ? string.IsNullOrWhiteSpace(ScheduledSendError)
            ? Translator.SendLater_FailedMessage
            : $"{Translator.SendLater_FailedMessage}\n{ScheduledSendError}"
        : Translator.SendLater_InfoBarMessageLocal;

    [RelayCommand(CanExecute = nameof(canSendWithRequestedSmime))]
    private async Task SendLaterAsync()
    {
        if (ComposingAccount is not { } account || CurrentMailDraftItem?.MailCopy is not { } draft) return;

        if (!await ValidateBeforeSendAsync()) return;

        var sendAtUtc = await _dialogService.ShowSendLaterDialogAsync();
        if (sendAtUtc is not { } utc) return;

        if (_providerRegistry?.GetTraits(account).SupportsServerScheduledSend == true)
        {
            if (await SendCoreAsync(utc))
            {
                _dialogService.InfoBarMessage(Translator.SendLater_ScheduledOnServerTitle,
                    string.Format(CultureInfo.CurrentCulture, Translator.SendLater_ServerScheduledMessage, FormatSendTime(utc)),
                    InfoBarMessageType.Success);
            }

            return;
        }

        if (_scheduledSendService == null) return;

        if (IsSmimeSignatureEnabled || IsSmimeEncryptionEnabled || IsOpenPgpSignatureEnabled || IsOpenPgpEncryptionEnabled)
        {
            _dialogService.InfoBarMessage(Translator.Info_UnsupportedFunctionalityTitle, Translator.SendLater_SmimeNotSupported, InfoBarMessageType.Warning);
            return;
        }

        if (!await UpdateMimeChangesAsync()) return;

        try
        {
            var chosenSuggestions = TakeChosenSuggestionActions();
            await _scheduledSendService.ScheduleAsync(draft, utc);
            await RunChosenSuggestionActionsAsync(draft, chosenSuggestions, isSentLater: true);

            // The reminder waits as an unbound row until the queued send stores its sent copy.
            await ApplyOutgoingFollowUpAsync(account.Id, draft.ThreadId, utc);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not schedule a draft to send later.");
            _dialogService.InfoBarMessage(Translator.Info_RequestCreationFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

    [RelayCommand]
    private async Task CancelScheduledSendAsync()
    {
        if (_scheduledSendService == null || CurrentMailDraftItem is not { } draft) return;

        try
        {
            await _scheduledSendService.CancelAsync(draft.UniqueId);

            if (ComposingAccount is { } account)
                await CancelOutgoingFollowUpAsync(account.Id);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not cancel the scheduled send of a draft.");
        }
    }

    public async void Receive(ScheduledSendChanged message)
    {
        try
        {
            await ExecuteUIThread(() =>
            {
                if (CurrentMailDraftItem is not { } draft || message.Rows.All(row => row.MailUniqueId != draft.UniqueId)) return;

                ApplyScheduledSend(_scheduledSendService?.Find(draft.UniqueId));
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not show a scheduled send change in the composer.");
        }
    }

    private async Task LoadScheduledSendAsync()
    {
        if (_scheduledSendService == null) return;

        await _scheduledSendService.InitializeAsync().ConfigureAwait(false);
        await ExecuteUIThread(() => ApplyScheduledSend(CurrentMailDraftItem is { } draft ? _scheduledSendService.Find(draft.UniqueId) : null));
    }

    private void ApplyScheduledSend(ScheduledSend? row)
    {
        ScheduledSendUtc = row?.SendAtUtc;
        ScheduledSendError = row?.LastError;
        IsScheduledSendFailed = row?.IsFailed == true;
    }

    private static string FormatSendTime(DateTime sendAtUtc)
        => SnoozePresets.FormatShort(DateTime.SpecifyKind(sendAtUtc, DateTimeKind.Utc).ToLocalTime(), DateTime.Now);
}
