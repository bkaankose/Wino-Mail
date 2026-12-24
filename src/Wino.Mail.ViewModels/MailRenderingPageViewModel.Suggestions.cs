#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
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
    private readonly List<MailSuggestionViewModel> _deviceSuggestions = [];
    private MailSuggestionViewModel? _verifiedCodeSuggestion;
    private string _verifiedCode = string.Empty;
    private bool _hasDeviceAnalysis;

    /// <summary>Every suggestion of the shown message, once each, in the order the reader card offers them.</summary>
    public ObservableCollection<MailSuggestionViewModel> Suggestions { get; } = [];

    [ObservableProperty]
    public partial bool HasSuggestions { get; private set; }

    /// <summary>The suggestion whose first action is the reader card's one button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryLineKind), nameof(PrimaryLineValue), nameof(PrimaryActionLabel), nameof(PrimaryActionTooltip))]
    public partial MailSuggestionViewModel? PrimarySuggestion { get; private set; }

    public string PrimaryLineKind => PrimarySuggestion?.KindLabel ?? string.Empty;

    public string PrimaryLineValue => PrimarySuggestion?.Title ?? string.Empty;

    public string PrimaryActionLabel => PrimarySuggestion?.PrimaryActionLabel ?? string.Empty;

    public string PrimaryActionTooltip => PrimarySuggestion?.SourceText ?? string.Empty;

    /// <summary>The primary suggestion's action just ran (copied, task created), so its button shows a check.</summary>
    [ObservableProperty]
    public partial bool IsPrimaryActionDone { get; private set; }

    partial void OnPrimarySuggestionChanged(MailSuggestionViewModel? oldValue, MailSuggestionViewModel? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= PrimarySuggestion_PropertyChanged;
        if (newValue is not null) newValue.PropertyChanged += PrimarySuggestion_PropertyChanged;
        IsPrimaryActionDone = newValue?.IsChecked == true;
    }

    private void PrimarySuggestion_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MailSuggestionViewModel.IsChecked))
            IsPrimaryActionDone = PrimarySuggestion?.IsChecked == true;
    }

    private void ShowSuggestions(MailReaderInsights insights)
    {
        _deviceSuggestions.Clear();
        _hasDeviceAnalysis = false;

        // Mail in the Junk folder offers nothing: a scam's code or date is not one to act on.
        if (insights is AnalyzedReaderInsights analyzed && IsSuggestionEligible(initializedMailItemViewModel?.MailCopy) &&
            initializedMailItemViewModel?.MailCopy is { } mail)
        {
            _hasDeviceAnalysis = true;
            RebuildSuggestions();
            _ = ShowSuggestionsAsync(analyzed, mail);
            return;
        }

        RebuildSuggestions();
    }

    /// <summary>
    /// Takes the one-time code the device verified for the shown message (the stored local verdict, or the reader's own
    /// analysis). It joins the suggestions only where on-device suggestions are offered, so the settings that hide them
    /// hide it too.
    /// </summary>
    public void SetVerifiedCode(string? code)
    {
        code = code?.Trim() ?? string.Empty;
        if (string.Equals(code, _verifiedCode, StringComparison.Ordinal))
            return;

        _verifiedCode = code;
        _verifiedCodeSuggestion = code.Length == 0 ? null : ReaderSuggestionMerger.CreateCodeSuggestion(code, MailSuggestionSource.OnDevice);
        RebuildSuggestions();
    }

    private static bool IsSuggestionEligible(MailCopy? mail)
        => mail is { IsDraft: false } && mail.AssignedFolder?.SpecialFolderType != SpecialFolderType.Junk;

    private void RebuildSuggestions()
    {
        var mail = initializedMailItemViewModel?.MailCopy;
        var merged = new List<MailSuggestionViewModel>();
        if (_hasDeviceAnalysis && IsSuggestionEligible(mail))
        {
            var verified = new List<MailSuggestionViewModel>(1);
            if (_verifiedCodeSuggestion is not null)
                verified.Add(_verifiedCodeSuggestion);

            merged = ReaderSuggestionMerger.Merge(verified, _deviceSuggestions);
        }

        if (mail is not null)
            merged.RemoveAll(suggestion => _suggestionDismissals?.IsDismissed(mail.UniqueId, suggestion) == true);

        if (merged.SequenceEqual(Suggestions))
            return;

        Suggestions.Clear();
        foreach (var suggestion in merged)
            Suggestions.Add(suggestion);

        UpdateSuggestionState();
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

                _deviceSuggestions.Clear();
                _deviceSuggestions.AddRange(MailSuggestionBuilder.BuildForReader(analyzed.Analysis, context));
                RebuildSuggestions();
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
        PrimarySuggestion = Suggestions.Count > 0 ? Suggestions[0] : null;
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

    /// <summary>Dismisses the fact, not only the chip: a copy of it from another source does not take its place.</summary>
    [RelayCommand]
    private void DismissSuggestion(MailSuggestionViewModel? card)
    {
        if (card is null || !Suggestions.Remove(card))
            return;

        var valueKey = ReaderSuggestionMerger.ValueKey(card);
        var sameFact = _deviceSuggestions.Where(chip => ReaderSuggestionMerger.ValueKey(chip) == valueKey).ToList();
        if (_verifiedCodeSuggestion is { } code && ReaderSuggestionMerger.ValueKey(code) == valueKey)
            sameFact.Add(code);

        if (initializedMailItemViewModel?.MailCopy is { } mail)
        {
            _suggestionDismissals?.Dismiss(mail.UniqueId, card);
            foreach (var chip in sameFact)
                _suggestionDismissals?.Dismiss(mail.UniqueId, chip);
        }

        _deviceSuggestions.RemoveAll(sameFact.Contains);
        if (_verifiedCodeSuggestion is not null && sameFact.Contains(_verifiedCodeSuggestion))
            _verifiedCodeSuggestion = null;

        UpdateSuggestionState();
    }

    [RelayCommand]
    private void DismissAllSuggestions()
    {
        if (initializedMailItemViewModel?.MailCopy is { } mail)
        {
            foreach (var card in Suggestions.Concat(_deviceSuggestions))
                _suggestionDismissals?.Dismiss(mail.UniqueId, card);

            if (_verifiedCodeSuggestion is { } code)
                _suggestionDismissals?.Dismiss(mail.UniqueId, code);
        }

        _deviceSuggestions.Clear();
        _verifiedCodeSuggestion = null;
        Suggestions.Clear();
        UpdateSuggestionState();
    }
}
