#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Mail.ViewModels.Helpers;
using Wino.Mail.ViewModels.Suggestions;

namespace Wino.Mail.ViewModels;

/// <summary>
/// The suggestion chips of the draft: what the on-device model finds in the user's own text after typing pauses (a
/// meeting they propose, a promise, an answer they wait for, an attachment they mention). A task or an event the user
/// picks on a chip is only chosen; it is created in the sending account once the message was sent.
/// </summary>
public partial class ComposePageViewModel
{
    /// <summary>Longer than the editor's own pause before it marks dates, so a run reads what the user finished typing.</summary>
    private static readonly TimeSpan SuggestionAnalysisDelay = TimeSpan.FromSeconds(1);

    private readonly HashSet<string> _dismissedSuggestionKeys = new(StringComparer.Ordinal);
    private CancellationTokenSource? _suggestionCancellation;
    private readonly Dictionary<string, TextAnalysis> _sentenceAnalyses = new(StringComparer.Ordinal);
    private List<TextAnalysis>? _suggestionAnalysis;
    private Guid? _suggestionDraftId;
    private readonly AfterSendSuggestionActions? _afterSendSuggestions;
    private Links.SuggestionAbilities _suggestionAbilities;

    public ObservableCollection<MailSuggestionViewModel> Suggestions { get; } = [];

    [ObservableProperty]
    public partial bool HasSuggestions { get; private set; }

    partial void OnFollowUpDaysChanged(int value) => UpdateReminderChips();

    private void UpdateReminderChips()
    {
        foreach (var chip in Suggestions)
        {
            if (chip.Kind == MailSuggestionKind.WaitingForReply)
                chip.IsChecked = IsFollowUpEnabled;
        }
    }

    private void DraftChecks_OwnTextEdited(object? sender, EventArgs e)
    {
        if (sender is not IComposeDraftChecks checks || _localAi is not { IsAvailable: true })
            return;

        var previous = _suggestionCancellation;
        var source = _suggestionCancellation = new CancellationTokenSource();
        previous?.Cancel();
        previous?.Dispose();

        _ = AnalyzeSuggestionsAfterDelayAsync(checks, CurrentMailDraftItem?.UniqueId, source.Token);
    }

    private void CancelSuggestionAnalysis()
    {
        var source = _suggestionCancellation;
        _suggestionCancellation = null;
        source?.Cancel();
        source?.Dispose();
    }

    private async Task AnalyzeSuggestionsAfterDelayAsync(IComposeDraftChecks checks, Guid? draftId, CancellationToken token)
    {
        try
        {
            await Task.Delay(SuggestionAnalysisDelay, token);

            var analysis = await AnalyzeOwnSentencesAsync(checks, token);
            var abilities = _connectedItems is { } connectedItems && ComposingAccount is { } account
                ? await connectedItems.GetSuggestionAbilitiesAsync(account.Id)
                : default;

            await ExecuteUIThread(() =>
            {
                if (token.IsCancellationRequested || draftId != CurrentMailDraftItem?.UniqueId)
                    return;

                _suggestionAnalysis = analysis;
                _suggestionAbilities = abilities;
                RefreshSuggestions();
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Reading the draft for suggestion cards failed.");
        }
    }

    /// <summary>
    /// The model's signals (a promise, a request to meet, a question) describe a whole text, so a draft read at once
    /// cannot say which day belongs to which. Each sentence is read alone, and only the sentences that changed.
    /// </summary>
    private async Task<List<TextAnalysis>> AnalyzeOwnSentencesAsync(IComposeDraftChecks checks, CancellationToken token)
    {
        var text = await checks.GetOwnTextAsync(token);

        if (string.IsNullOrWhiteSpace(text) || _localAi is not { } localAi)
            return [await checks.AnalyzeOwnTextAsync(token)];

        var sentences = SentenceBreak().Split(text);
        var first = Math.Max(0, sentences.Length - MaximumAnalyzedSentences);
        var analyses = new List<TextAnalysis>(sentences.Length - first);
        var read = new Dictionary<string, TextAnalysis>(StringComparer.Ordinal);

        for (var i = first; i < sentences.Length; i++)
        {
            var sentence = sentences[i].Trim();
            if (sentence.Length < MinimumSentenceLength)
                continue;

            if (!read.TryGetValue(sentence, out var analysis) && !_sentenceAnalyses.TryGetValue(sentence, out analysis))
                analysis = DateTimeEntityMerge.Split(await localAi.AnalyzeAsync(sentence, AnalyzerProfile.Compose, token));

            read[sentence] = analysis;
            analyses.Add(analysis);
        }

        await ExecuteUIThread(() =>
        {
            _sentenceAnalyses.Clear();
            foreach (var pair in read)
                _sentenceAnalyses[pair.Key] = pair.Value;
        });

        return analyses;
    }

    private const int MaximumAnalyzedSentences = 24;
    private const int MinimumSentenceLength = 8;

    [GeneratedRegex(@"(?<=[.!?…])\s+|[\r\n]+")]
    private static partial Regex SentenceBreak();

    /// <summary>A card is a draft's own: another draft starts with none and with nothing dismissed.</summary>
    private void ResetSuggestionsForDraft(Guid? draftId)
    {
        if (_suggestionDraftId == draftId) return;

        _suggestionDraftId = draftId;
        CancelSuggestionAnalysis();
        _suggestionAnalysis = null;
        _sentenceAnalyses.Clear();
        _dismissedSuggestionKeys.Clear();
        Suggestions.Clear();
        UpdateSuggestionState();
    }

    /// <summary>
    /// Builds the chips from the last reading again and updates the list in place: a chip still found keeps what the
    /// user chose on it, and a dismissed one does not come back for this draft.
    /// </summary>
    private void RefreshSuggestions()
    {
        if (_suggestionAnalysis is not { } analysis)
            return;

        var now = DateTime.Now;
        var chips = MailSuggestionBuilder.BuildForComposer(
            analysis,
            new MailSuggestionContext(
                DateOnly.FromDateTime(now),
                now,
                CanCreateTask: _suggestionAbilities.CanCreateTask && _afterSendSuggestions is not null,
                CanAddToCalendar: _suggestionAbilities.CanAddToCalendar && _afterSendSuggestions is not null,
                ActsAfterSend: true),
            hasAttachments: IncludedAttachments.Count > 0);

        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chip in chips)
            found.Add(chip.Key);

        for (var i = Suggestions.Count - 1; i >= 0; i--)
        {
            if (!found.Contains(Suggestions[i].Key))
                Suggestions.RemoveAt(i);
        }

        var position = 0;
        foreach (var chip in chips)
        {
            if (_dismissedSuggestionKeys.Contains(chip.Key))
                continue;

            var index = IndexOfSuggestion(chip.Key);
            if (index >= 0)
            {
                position = index + 1;
                continue;
            }

            Suggestions.Insert(Math.Min(position, Suggestions.Count), chip);
            position++;
        }

        UpdateReminderChips();
        UpdateSuggestionState();
    }

    private int IndexOfSuggestion(string key)
    {
        for (var i = 0; i < Suggestions.Count; i++)
        {
            if (string.Equals(Suggestions[i].Key, key, StringComparison.Ordinal))
                return i;
        }

        return -1;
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
                case MailSuggestionActionKind.AttachFiles:
                    await AttachFilesAsync();
                    break;
                case MailSuggestionActionKind.AddToCalendar or MailSuggestionActionKind.CreateTask:
                    await ExecuteUIThread(() =>
                    {
                        action.IsChosen = !action.IsChosen;

                        var isAnyChosen = false;
                        foreach (var other in chip.Actions)
                            isAnyChosen |= other.IsChosen;

                        chip.IsChecked = isAnyChosen;
                    });
                    break;
                case MailSuggestionActionKind.RemindIfNoReply when chip.FollowUpDays > 0:
                    await ExecuteUIThread(() => FollowUpDays = IsFollowUpEnabled ? 0 : chip.FollowUpDays);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "A suggestion action in the composer failed.");
            _dialogService.InfoBarMessage(Translator.Info_RequestCreationFailedTitle, ex.Message, InfoBarMessageType.Error);
        }
    }

    /// <summary>What the user chose on the chips, read before the send clears the draft.</summary>
    private List<AfterSendSuggestionAction> TakeChosenSuggestionActions()
    {
        var chosen = new List<AfterSendSuggestionAction>();

        foreach (var chip in Suggestions)
        {
            foreach (var action in chip.Actions)
            {
                if (!action.IsChosen)
                    continue;

                chosen.Add(new AfterSendSuggestionAction(action.Kind, chip.Start, chip.End, chip.IsAllDay, chip.ItemTitle ?? Subject, chip.Location));
            }
        }

        return chosen;
    }

    /// <summary>
    /// A message sent now waits for the server to take it. One sent later may leave without Wino (the provider holds
    /// it), so its choices are created at once.
    /// </summary>
    private async Task RunChosenSuggestionActionsAsync(MailCopy? mail, List<AfterSendSuggestionAction> chosen, bool isSentLater)
    {
        if (_afterSendSuggestions is null || mail is null || chosen.Count == 0)
            return;

        if (isSentLater)
            await _afterSendSuggestions.RunNowAsync(mail, chosen);
        else
            _afterSendSuggestions.RunWhenSent(mail, chosen);
    }

    [RelayCommand]
    private void DismissSuggestion(MailSuggestionViewModel? card)
    {
        if (card is null || !Suggestions.Remove(card))
            return;

        _dismissedSuggestionKeys.Add(card.Key);
        UpdateSuggestionState();
    }

    [RelayCommand]
    private void DismissAllSuggestions()
    {
        foreach (var card in Suggestions)
            _dismissedSuggestionKeys.Add(card.Key);

        Suggestions.Clear();
        UpdateSuggestionState();
    }
}
