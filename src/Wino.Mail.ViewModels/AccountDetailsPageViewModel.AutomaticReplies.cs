#nullable enable
using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Mail.ViewModels;

/// <summary>
/// The Automatic replies entry of the Mail section, for heads that show the account's mail settings on this page
/// (the same rules as <see cref="AccountSettings.AccountMailSettingsPageViewModel"/>).
/// </summary>
public partial class AccountDetailsPageViewModel : IRecipient<AutomaticReplyStateChanged>
{
    private readonly IAutomaticReplyService? _automaticReplies;

    /// <summary>Shown wherever the automatic reply can be managed or explained; hidden for IMAP, POP3 and ActiveSync.</summary>
    [ObservableProperty]
    public partial bool IsAutomaticRepliesEntryVisible { get; set; }

    /// <summary>On or Scheduled from the last known server state; empty when off or not known yet.</summary>
    [ObservableProperty]
    public partial string AutomaticRepliesStatusText { get; set; } = string.Empty;

    public void Receive(AutomaticReplyStateChanged message)
    {
        if (Account?.Id == message.AccountId)
            _ = ExecuteUIThread(UpdateAutomaticRepliesStatusText);
    }

    private async Task RefreshAutomaticRepliesEntryAsync(MailAccount? account)
    {
        if (_automaticReplies is null || account is null)
        {
            await ExecuteUIThread(() => IsAutomaticRepliesEntryVisible = false);
            return;
        }

        try
        {
            var availability = await _automaticReplies.GetAvailabilityAsync(account).ConfigureAwait(false);
            await ExecuteUIThread(() =>
            {
                IsAutomaticRepliesEntryVisible = availability != AutomaticReplyAvailability.NotSupported;
                UpdateAutomaticRepliesStatusText();
            });
        }
        catch (Exception)
        {
            await ExecuteUIThread(() => IsAutomaticRepliesEntryVisible = false);
        }
    }

    private void UpdateAutomaticRepliesStatusText()
    {
        AutomaticRepliesStatusText = _automaticReplies is not null
            && Account is { } account
            && _automaticReplies.TryGetCachedSettings(account.Id, out var settings)
            && settings is not null
            ? settings.Status switch
            {
                AutomaticReplyStatus.AlwaysEnabled => Translator.AutomaticReplies_StatusOn,
                AutomaticReplyStatus.Scheduled => Translator.AutomaticReplies_StatusScheduled,
                _ => string.Empty
            }
            : string.Empty;
    }

    [RelayCommand]
    private void ManageAutomaticReplies()
    {
        if (Account is { } account)
            Messenger.Send(new BreadcrumbNavigationRequested(Translator.AutomaticReplies_Title, WinoPage.AutomaticRepliesPage, account.Id));
    }
}
