#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.ViewModels.Suggestions;

namespace Wino.Mail.ViewModels;

/// <summary>
/// The suggestion chips of the shown message: what the on-device model found that the user can act on (a meeting, a
/// deadline, a follow-up, a payment, a flight, a code). Nothing happens until the user picks an action on a chip.
/// </summary>
public partial class MailRenderingPageViewModel
{
    private readonly SuggestionDismissals? _suggestionDismissals;

    public ObservableCollection<MailSuggestionViewModel> Suggestions { get; } = [];

    [ObservableProperty]
    public partial bool HasSuggestions { get; private set; }

    private void ShowSuggestions(MailReaderInsights insights)
    {
        Suggestions.Clear();
        UpdateSuggestionState();

        // Potential junk offers nothing: a scam's code or date is not one to act on.
        if (insights is AnalyzedReaderInsights analyzed && initializedMailItemViewModel?.MailCopy is { IsDraft: false } mail &&
            Wino.Services.LocalAi.LocalMailAction.Parse(mail.IntelligenceMetadata?.LocalAction) is not { IsPotentialJunk: true })
            _ = ShowSuggestionsAsync(analyzed, mail);
    }

    private async Task ShowSuggestionsAsync(AnalyzedReaderInsights analyzed, MailCopy mail)
    {
        try
        {
            var accountId = mail.AssignedAccount?.Id ?? mail.AssignedFolder?.MailAccountId ?? Guid.Empty;
            var abilities = _connectedItems is { } connectedItems ? await connectedItems.GetSuggestionAbilitiesAsync(accountId) : default;

            await ExecuteUIThread(() =>
            {
                if (!ReferenceEquals(initializedMailItemViewModel?.MailCopy, mail))
                    return;

                var context = new MailSuggestionContext(
                    DateOnly.FromDateTime(DateTime.Now),
                    analyzed.ReferenceLocal,
                    IsSentByUser: mail.AssignedFolder?.SpecialFolderType == SpecialFolderType.Sent,
                    HasInvitation: Invitation.IsVisible,
                    IsBulk: CanUnsubscribe,
                    CanCreateTask: abilities.CanCreateTask,
                    CanAddToCalendar: abilities.CanAddToCalendar);

                Suggestions.Clear();
                foreach (var chip in MailSuggestionBuilder.BuildForReader(analyzed.Analysis, context))
                {
                    if (_suggestionDismissals?.IsDismissed(mail.UniqueId, chip) != true)
                        Suggestions.Add(chip);
                }

                UpdateSuggestionState();
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Building the suggestion chips of a message failed.");
        }
    }

    private void UpdateSuggestionState()
    {
        HasSuggestions = Suggestions.Count > 0;
    }

    [RelayCommand]
    private async Task InvokeSuggestionActionAsync(MailSuggestionAction? action)
    {
        if (action?.Owner is not { } chip)
            return;

        try
        {
            switch (action.Kind)
            {
                case MailSuggestionActionKind.AddToCalendar when initializedMailItemViewModel?.MailCopy is { } mail && _connectedItems is not null:
                    await _connectedItems.CreateEventFromMailAsync(mail, chip.Start, chip.End, chip.IsAllDay, chip.ItemTitle, chip.Location);
                    break;
                case MailSuggestionActionKind.CreateTask when initializedMailItemViewModel?.MailCopy is { } mail && _connectedItems is not null:
                    if (await _connectedItems.CreateTaskFromMailAsync(mail, chip.Start, chip.ItemTitle, onlyMailAccount: true))
                        await ExecuteUIThread(() => chip.IsChecked = true);
                    break;
                case MailSuggestionActionKind.Copy when chip.CopyText is { Length: > 0 } text:
                    (await _clipboardService.CopyTextAsync(text)).ThrowIfNotSucceeded();
                    await ExecuteUIThread(() => chip.IsChecked = true);
                    await Task.Delay(CopiedCheckDuration);
                    await ExecuteUIThread(() => chip.IsChecked = false);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "A suggestion action failed.");
            _dialogService.InfoBarMessage(Translator.Info_RequestCreationFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

    private static readonly TimeSpan CopiedCheckDuration = TimeSpan.FromSeconds(2);

    [RelayCommand]
    private void DismissSuggestion(MailSuggestionViewModel? card)
    {
        if (card is null || !Suggestions.Remove(card))
            return;

        if (initializedMailItemViewModel?.MailCopy is { } mail)
            _suggestionDismissals?.Dismiss(mail.UniqueId, card);

        UpdateSuggestionState();
    }

    [RelayCommand]
    private void DismissAllSuggestions()
    {
        if (initializedMailItemViewModel?.MailCopy is { } mail)
        {
            foreach (var card in Suggestions)
                _suggestionDismissals?.Dismiss(mail.UniqueId, card);
        }

        Suggestions.Clear();
        UpdateSuggestionState();
    }
}
