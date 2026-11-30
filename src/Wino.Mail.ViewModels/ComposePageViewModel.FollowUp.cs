#nullable enable
using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.ViewModels;

/// <summary>
/// "Remind me if no reply" from the composer: the choice is armed for the outgoing Message-ID when the draft is sent or
/// scheduled, and the reminder binds to the sent copy once a synchronization stores it.
/// </summary>
public partial class ComposePageViewModel
{
    private readonly IMailFollowUpService? _followUpService;

    /// <summary>Days to wait for a reply before reminding; 0 sets no reminder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFollowUpEnabled))]
    public partial int FollowUpDays { get; set; }

    public bool IsFollowUpEnabled => FollowUpDays > 0;

    [RelayCommand]
    private void SetFollowUpDays(int days) => FollowUpDays = Math.Max(0, days);

    private Guid? _followUpDraftId;

    /// <summary>The choice belongs to the draft it was made for; another draft starts without a reminder.</summary>
    private void ResetFollowUpForDraft(Guid? draftId)
    {
        if (_followUpDraftId == draftId) return;

        _followUpDraftId = draftId;
        FollowUpDays = 0;
    }

    private string? OutgoingMessageId => CurrentMimeMessage?.MessageId ?? CurrentMailDraftItem?.MailCopy?.MessageId;

    /// <summary>Arms the composer's reminder for the message, counted from when it leaves; without one, removes an earlier one.</summary>
    private async Task ApplyOutgoingFollowUpAsync(Guid accountId, string? threadId, DateTime sendBaseUtc)
    {
        if (_followUpService == null || OutgoingMessageId is not { Length: > 0 } messageId) return;

        try
        {
            if (FollowUpDays > 0)
                await _followUpService.ArmOutgoingAsync(accountId, messageId, threadId, sendBaseUtc.AddDays(FollowUpDays)).ConfigureAwait(false);
            else
                await _followUpService.CancelOutgoingAsync(accountId, messageId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not arm the follow-up reminder of an outgoing message.");
        }
    }

    private async Task CancelOutgoingFollowUpAsync(Guid accountId)
    {
        if (_followUpService == null || OutgoingMessageId is not { Length: > 0 } messageId) return;

        try
        {
            await _followUpService.CancelOutgoingAsync(accountId, messageId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not remove the follow-up reminder of a message that was not sent.");
        }
    }
}
