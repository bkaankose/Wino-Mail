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
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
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
    private readonly IBriefingOpenItemsService? _briefingOpenItems;
    private readonly List<MailSuggestionViewModel> _intelligenceSuggestions = [];
    private readonly List<MailSuggestionViewModel> _deviceSuggestions = [];
    private bool _isIntelligenceShown;
    private MailSuggestionViewModel? _verifiedCodeSuggestion;
    private string _verifiedCode = string.Empty;
    private bool _hasDeviceAnalysis;

    /// <summary>Every suggestion of the shown message, once each, in the order the reader card offers them.</summary>
    public ObservableCollection<MailSuggestionViewModel> Suggestions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPrimaryActionButton))]
    public partial bool HasSuggestions { get; private set; }

    /// <summary>
    /// The opened reader card lists a suggestion: any after the first, or the first when it offers more than the lead
    /// button's action.
    /// </summary>
    [ObservableProperty]
    public partial bool HasExpandedSuggestions { get; private set; }

    /// <summary>
    /// Set by a reader that offers no dismiss: suggestions dismissed earlier are shown again, since nothing there could
    /// bring them back. Readers that offer dismiss keep hiding them.
    /// </summary>
    public bool IgnoresSuggestionDismissals { get; set; }

    /// <summary>The suggestion whose first action is the reader card's one button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryLineKind), nameof(PrimaryLineValue), nameof(PrimaryLineDetail), nameof(PrimaryActionLabel), nameof(PrimaryActionTooltip), nameof(PrimaryActionGlyph),
        nameof(IsPrimaryActionRequired), nameof(IsPrimaryActionStatus), nameof(IsPrimaryActionButton))]
    public partial MailSuggestionViewModel? PrimarySuggestion { get; private set; }

    public string PrimaryLineKind => PrimarySuggestion?.KindLabel ?? string.Empty;

    public string PrimaryLineValue => PrimarySuggestion?.Title ?? string.Empty;

    /// <summary>The place of the first suggestion, shown dimmed after its value.</summary>
    public string PrimaryLineDetail => PrimarySuggestion?.Location ?? string.Empty;

    /// <summary>The lead button's text; once its action ran, what it did ("Copied", "Task created").</summary>
    public string PrimaryActionLabel => PrimarySuggestion is not { } primary
        ? string.Empty
        : IsPrimaryActionDone ? primary.DoneText ?? Translator.MailSuggestion_Copied : primary.PrimaryActionLabel;

    /// <summary>The lead is a reply the sender waits for, shown in accent text instead of an "Action required" label.</summary>
    public bool IsPrimaryActionRequired => PrimarySuggestion?.IsRequired == true && !IsPrimaryActionDone;

    /// <summary>A lasting action ran, so the lead is a plain status, not a button; undo is in the opened card.</summary>
    public bool IsPrimaryActionStatus => IsPrimaryActionDone && PrimarySuggestion?.DoneText is not null;

    public bool IsPrimaryActionButton => HasSuggestions && !IsPrimaryActionStatus;

    /// <summary>The card's row shows Wino Intelligence's sentence, so the lead button names its fact instead of its verb.</summary>
    [ObservableProperty]
    public partial bool IsLeadBesideSummary { get; set; }

    /// <summary>
    /// The lead reads "Meeting  Thu 3:00 PM" (kind and value) when the row's text is the summary and the fact has no verb of its own;
    /// a code keeps "Copy 482913" and a payment its "Pay ..." text. Without a summary the row's text is the fact, so the lead is the verb.
    /// </summary>
    public bool IsPrimaryLabelFact => IsLeadBesideSummary && !IsPrimaryActionDone && PrimarySuggestion is { } primary
        && !primary.IsRequired && string.IsNullOrWhiteSpace(primary.PrimaryActionText) && primary.PrimaryAction.Kind != MailSuggestionActionKind.Copy;

    public bool IsPrimaryLabelPlain => !IsPrimaryActionRequired && !IsPrimaryLabelFact;

    public string PrimaryActionAutomationName => IsPrimaryLabelFact && PrimarySuggestion is { } primary
        ? $"{primary.PrimaryAction.Label}, {primary.AccessibleName}"
        : PrimaryActionLabel;

    partial void OnIsLeadBesideSummaryChanged(bool value) => NotifyLeadLabel();

    partial void OnIsPrimaryActionDoneChanged(bool value) => NotifyLeadLabel();

    private void NotifyLeadLabel()
    {
        OnPropertyChanged(nameof(IsPrimaryLabelFact));
        OnPropertyChanged(nameof(IsPrimaryLabelPlain));
        OnPropertyChanged(nameof(PrimaryActionAutomationName));
    }

    public string PrimaryActionTooltip => PrimarySuggestion?.SourceText ?? string.Empty;

    /// <summary>The icon before the button's text: the action's own, or a check once it ran.</summary>
    public WinoIconGlyph PrimaryActionGlyph => IsPrimaryActionDone
        ? WinoIconGlyph.Checkmark
        : PrimarySuggestion?.PrimaryAction.Glyph ?? WinoIconGlyph.None;

    /// <summary>The primary suggestion's action just ran (copied, task created), so its button shows a check.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryActionGlyph), nameof(PrimaryActionLabel), nameof(IsPrimaryActionRequired), nameof(IsPrimaryActionStatus), nameof(IsPrimaryActionButton))]
    public partial bool IsPrimaryActionDone { get; private set; }

    partial void OnPrimarySuggestionChanged(MailSuggestionViewModel? oldValue, MailSuggestionViewModel? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= PrimarySuggestion_PropertyChanged;
        if (newValue is not null) newValue.PropertyChanged += PrimarySuggestion_PropertyChanged;
        IsPrimaryActionDone = newValue?.IsChecked == true;
        NotifyLeadLabel();
    }

    private void PrimarySuggestion_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MailSuggestionViewModel.IsChecked) or nameof(MailSuggestionViewModel.DoneText))
        {
            IsPrimaryActionDone = PrimarySuggestion?.IsChecked == true;
            OnPropertyChanged(nameof(PrimaryActionLabel));
            OnPropertyChanged(nameof(IsPrimaryActionStatus));
            OnPropertyChanged(nameof(IsPrimaryActionButton));
        }
    }

    private void ShowSuggestions(MailReaderInsights insights)
    {
        _deviceSuggestions.Clear();
        _hasDeviceAnalysis = false;
        LoadIntelligenceSuggestions();

        // Mail in the Junk folder offers nothing: a scam's code or date is not one to act on.
        if (insights is AnalyzedReaderInsights analyzed && IsSuggestionEligible(initializedMailItemViewModel?.MailCopy) &&
            initializedMailItemViewModel?.MailCopy is { } mail)
        {
            _hasDeviceAnalysis = true;
            RebuildSuggestions();
            _ = ShowSuggestionsAsync(analyzed, mail);
            return;
        }

        Log.Debug("Reader suggestions: no on-device analysis for this message ({InsightsType})", insights.GetType().Name);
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

    /// <summary>
    /// Wino Intelligence is on or off for the shown message. While it is on, the actions it stored for the mail lead the
    /// card; they are read from the device again, since the mail may have been processed after it was opened.
    /// </summary>
    public void SetIntelligenceVisible(bool visible)
    {
        _isIntelligenceShown = visible;
        LoadIntelligenceSuggestions();
    }

    private void LoadIntelligenceSuggestions()
    {
        var mail = initializedMailItemViewModel?.MailCopy;
        var accountId = mail?.AssignedAccount?.Id ?? mail?.AssignedFolder?.MailAccountId ?? Guid.Empty;
        if (!_isIntelligenceShown || _briefingOpenItems is null || mail is null || accountId == Guid.Empty || mail.FileId == Guid.Empty)
        {
            if (_intelligenceSuggestions.Count > 0)
            {
                _intelligenceSuggestions.Clear();
                RebuildSuggestions();
            }

            return;
        }

        _ = LoadIntelligenceSuggestionsAsync(mail, accountId);
    }

    private async Task LoadIntelligenceSuggestionsAsync(MailCopy mail, Guid accountId)
    {
        try
        {
            List<BriefingMailAction> actions = _briefingOpenItems is null ? [] : await _briefingOpenItems.GetMailActionsAsync(accountId, mail.FileId);
            var suggestions = ReaderSuggestionMerger.FromMailFlow(actions);

            await ExecuteUIThread(() =>
            {
                if (!ReferenceEquals(initializedMailItemViewModel?.MailCopy, mail))
                    return;

                if (!_isIntelligenceShown)
                    suggestions.Clear();

                if (suggestions.Select(static item => item.Key).SequenceEqual(_intelligenceSuggestions.Select(static item => item.Key)))
                    return;

                _intelligenceSuggestions.Clear();
                _intelligenceSuggestions.AddRange(suggestions);
                RebuildSuggestions();
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Reading the stored Wino Intelligence actions of a message failed.");
        }
    }

    private static bool IsSuggestionEligible(MailCopy? mail)
        => mail is { IsDraft: false } && mail.AssignedFolder?.SpecialFolderType != SpecialFolderType.Junk;

    private void RebuildSuggestions()
    {
        var mail = initializedMailItemViewModel?.MailCopy;
        var merged = new List<MailSuggestionViewModel>();
        if (IsSuggestionEligible(mail))
        {
            var intelligence = _isIntelligenceShown ? _intelligenceSuggestions : new List<MailSuggestionViewModel>();
            var verified = new List<MailSuggestionViewModel>(1);
            if (_hasDeviceAnalysis && _verifiedCodeSuggestion is not null)
                verified.Add(_verifiedCodeSuggestion);

            var device = _hasDeviceAnalysis ? _deviceSuggestions : new List<MailSuggestionViewModel>();
            merged = ReaderSuggestionMerger.Merge(intelligence, verified, device);
        }

        if (mail is not null && !IgnoresSuggestionDismissals)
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
                Log.Debug("Reader suggestions: {DeviceCount} on device from {EntityCount} entities, {IntelligenceCount} from Wino Intelligence, bulk {IsBulk}, task {CanCreateTask}, calendar {CanAddToCalendar}",
                    _deviceSuggestions.Count, analyzed.Analysis.Entities.Count, _intelligenceSuggestions.Count,
                    context.IsBulk, context.CanCreateTask, context.CanAddToCalendar);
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
        HasExpandedSuggestions = Suggestions.Count > 1 || (Suggestions.Count == 1 && Suggestions[0].Actions.Count > 1);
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
                        await ExecuteUIThread(() =>
                        {
                            chip.DoneText = Translator.MailSuggestion_TaskCreated;
                            chip.IsChecked = true;
                        });
                    break;
                case MailSuggestionActionKind.OpenLink when chip.LinkAddress is { } address:
                    (await (_linkBrowserService?.OpenLinkAsync(address, CurrentMailAccountId) ?? ExternalLauncher.LaunchUriAsync(address))).ThrowIfNotSucceeded();
                    break;
                case MailSuggestionActionKind.Reply:
                    await HandleMailOperationAsync(MailOperation.Reply);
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
        var sameFact = _deviceSuggestions.Concat(_intelligenceSuggestions).Where(chip => ReaderSuggestionMerger.ValueKey(chip) == valueKey).ToList();
        if (_verifiedCodeSuggestion is { } code && ReaderSuggestionMerger.ValueKey(code) == valueKey)
            sameFact.Add(code);

        if (initializedMailItemViewModel?.MailCopy is { } mail)
        {
            _suggestionDismissals?.Dismiss(mail.UniqueId, card);
            foreach (var chip in sameFact)
                _suggestionDismissals?.Dismiss(mail.UniqueId, chip);
        }

        _deviceSuggestions.RemoveAll(sameFact.Contains);
        _intelligenceSuggestions.RemoveAll(sameFact.Contains);
        if (_verifiedCodeSuggestion is not null && sameFact.Contains(_verifiedCodeSuggestion))
            _verifiedCodeSuggestion = null;

        UpdateSuggestionState();
    }

    [RelayCommand]
    private void DismissAllSuggestions()
    {
        if (initializedMailItemViewModel?.MailCopy is { } mail)
        {
            foreach (var card in Suggestions.Concat(_deviceSuggestions).Concat(_intelligenceSuggestions))
                _suggestionDismissals?.Dismiss(mail.UniqueId, card);

            if (_verifiedCodeSuggestion is { } code)
                _suggestionDismissals?.Dismiss(mail.UniqueId, code);
        }

        _deviceSuggestions.Clear();
        _intelligenceSuggestions.Clear();
        _verifiedCodeSuggestion = null;
        Suggestions.Clear();
        UpdateSuggestionState();
    }
}
