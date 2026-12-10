#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels.Suggestions;

public enum SmartSuggestionState
{
    None,
    Proposed,
    Applied
}

/// <summary>
/// One input of a page and the details the local model found in it. The control only reports its input:
/// <see cref="TextChanged"/> for typed text (analyzed after a pause, a newer text cancels the older one),
/// <see cref="ValueChanged"/> for a picked value that changes what can be proposed, <see cref="OfferAsync"/> for text
/// that was analyzed elsewhere and <see cref="FlushAsync"/> before the input is committed. The owning ViewModel builds
/// the proposal as one <see cref="SuggestionItem"/> per field; this class decides what is filled, keeps the one undo,
/// and gives every head the same keyboard rules (<see cref="HandleEscape"/>, <see cref="OpenReview"/>) and the same
/// screen reader announcements (<see cref="AnnouncementRequested"/>).
/// </summary>
public sealed partial class SmartSuggestionSource : ObservableObject
{
    /// <summary>Below this a detail is dropped.</summary>
    public const float MinimumConfidence = 0.5f;

    /// <summary>Below this a detail is only asked about ("Did you mean …?"): never filled in on its own.</summary>
    public const float SureConfidence = 0.8f;

    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan TipPause = TimeSpan.FromMilliseconds(900);
    private static readonly TimeSpan AnnouncementPause = TimeSpan.FromSeconds(1);

    private readonly ILocalAiService? _localAi;
    private readonly SmartSuggestionOptions? _options;
    private readonly AnalyzerProfile _profile;
    private readonly Func<string, TextAnalysis, ValueTask<SmartSuggestionProposal?>> _propose;
    private readonly Func<Action, Task> _runOnUiThread;
    private readonly HashSet<string> _dismissed = new(StringComparer.Ordinal);
    private readonly HashSet<SuggestionField> _rejectedFields = [];

    private CancellationTokenSource? _pending;
    private CancellationTokenSource? _pendingAnnouncement;
    private string _text = string.Empty;
    private SmartSuggestionProposal? _proposal;
    private Action? _undo;
    private bool _isFollowing;
    private bool _isDeclined;
    private bool _wasTipShown;
    private string _lastAnnouncement = string.Empty;

    public SmartSuggestionSource(
        ILocalAiService? localAi,
        SmartSuggestionOptions? options,
        AnalyzerProfile profile,
        Func<string, TextAnalysis, ValueTask<SmartSuggestionProposal?>> propose,
        Func<Action, Task> runOnUiThread)
    {
        _localAi = localAi;
        _options = options;
        _profile = profile;
        _propose = propose ?? throw new ArgumentNullException(nameof(propose));
        _runOnUiThread = runOnUiThread ?? throw new ArgumentNullException(nameof(runOnUiThread));
    }

    /// <summary>Raised on the UI thread after details filled the page's fields.</summary>
    public event EventHandler? Filled;

    /// <summary>
    /// Raised on the UI thread with a sentence for screen readers. The head announces it so that a newer announcement
    /// replaces an older one (WinUI: notification event with MostRecent) and never moves focus.
    /// </summary>
    public event EventHandler<string>? AnnouncementRequested;

    /// <summary>The details of the current proposal, one per field. Kept after Esc so <see cref="OpenReview"/> can bring one back.</summary>
    public ObservableCollection<SuggestionItemViewModel> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProposed))]
    [NotifyPropertyChangedFor(nameof(IsApplied))]
    [NotifyPropertyChangedFor(nameof(IsStripVisible))]
    [NotifyPropertyChangedFor(nameof(IsTipOpen))]
    [NotifyPropertyChangedFor(nameof(IsLineVisible))]
    [NotifyPropertyChangedFor(nameof(Message))]
    [NotifyPropertyChangedFor(nameof(LineText))]
    [NotifyPropertyChangedFor(nameof(LineAutomationName))]
    public partial SmartSuggestionState State { get; set; }

    /// <summary>The values the line shows, joined with " · ". The title shows only in the review popup.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Message))]
    [NotifyPropertyChangedFor(nameof(LineText))]
    [NotifyPropertyChangedFor(nameof(LineAutomationName))]
    public partial string Summary { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Message))]
    [NotifyPropertyChangedFor(nameof(LineText))]
    [NotifyPropertyChangedFor(nameof(LineAutomationName))]
    public partial bool IsUnsure { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStripVisible))]
    [NotifyPropertyChangedFor(nameof(IsTipOpen))]
    public partial bool UsesTip { get; set; }

    /// <summary>The review popup is open. Two-way: a head that closes it by itself sets false.</summary>
    [ObservableProperty]
    public partial bool IsReviewOpen { get; set; }

    /// <summary>The popup was opened by the user and takes focus; otherwise (Review style, opened after a pause) it must not.</summary>
    public bool IsReviewOpenedByUser { get; private set; }

    /// <summary>Changes in the review popup apply at once (Preview, AutoFill); in the Review style they wait for Done.</summary>
    public bool IsReviewLive => Presentation != SuggestionPresentation.Review;

    public bool IsProposed => State == SmartSuggestionState.Proposed;

    public bool IsApplied => State == SmartSuggestionState.Applied;

    public bool IsStripVisible => State == SmartSuggestionState.Applied || (IsProposed && !UsesTip);

    /// <summary>The Preview line has something to show.</summary>
    public bool IsLineVisible => State != SmartSuggestionState.None;

    /// <summary>Two-way for a tip: closing the tip dismisses the proposal.</summary>
    public bool IsTipOpen
    {
        get => IsProposed && UsesTip;
        set
        {
            if (!value && IsTipOpen)
                Dismiss();
        }
    }

    /// <summary>The strip's and the tip's line.</summary>
    public string Message => State switch
    {
        SmartSuggestionState.Applied => string.Format(CultureInfo.CurrentCulture, Translator.SmartSuggestion_AppliedFormat, Summary),
        SmartSuggestionState.Proposed when IsUnsure => string.Format(CultureInfo.CurrentCulture, Translator.SmartSuggestion_UnsureFormat, Summary),
        _ => Summary
    };

    /// <summary>The Preview line: the filled values, or "Did you mean …?" when nothing is filled.</summary>
    public string LineText => State switch
    {
        SmartSuggestionState.Applied => Summary,
        SmartSuggestionState.Proposed when IsUnsure => string.Format(CultureInfo.CurrentCulture, Translator.SmartSuggestion_UnsureFormat, Summary),
        SmartSuggestionState.Proposed => Summary,
        _ => string.Empty
    };

    public string LineAutomationName => State switch
    {
        SmartSuggestionState.None => string.Empty,
        SmartSuggestionState.Proposed when IsUnsure => string.Format(CultureInfo.CurrentCulture, AnnounceUnsureFormat, Summary),
        _ => string.Format(CultureInfo.CurrentCulture, Translator.SmartSuggestion_LineNameFormat, LineText)
    };

    /// <summary>The text the current state is about, and what the model found in it.</summary>
    public string? AnalyzedText { get; private set; }

    public TextAnalysis? Analysis { get; private set; }

    /// <summary>False when the head shows no suggestions or the AI Features are not available: nothing is analyzed.</summary>
    public bool IsActive => _options is { HasPresenter: true } && _localAi is { IsAvailable: true };

    public SuggestionPresentation Presentation => _options?.Presentation ?? SuggestionPresentation.Strip;

    /// <summary>The fields that are filled now.</summary>
    public IReadOnlySet<SuggestionField> AppliedFields => IsApplied
        ? Items.Where(static item => item.IsAccepted).Select(static item => item.Field).ToHashSet()
        : new HashSet<SuggestionField>();

    public static SuggestionConfidenceBand GetBand(float confidence)
        => confidence >= SureConfidence ? SuggestionConfidenceBand.Sure
            : confidence >= MinimumConfidence ? SuggestionConfidenceBand.Unsure
            : SuggestionConfidenceBand.Dropped;

    /// <summary>The input's text changed. Call on the UI thread.</summary>
    public void TextChanged(string? text)
    {
        _text = text ?? string.Empty;
        CancelPending();
        ScheduleAnnouncement();

        if (string.IsNullOrWhiteSpace(_text))
        {
            Withdraw();
            Forget();
            return;
        }

        if (!IsActive || string.Equals(_text, AnalyzedText, StringComparison.Ordinal))
            return;

        var pending = new CancellationTokenSource();
        _pending = pending;
        _ = AnalyzeAfterPauseAsync(_text, pending.Token);
    }

    /// <summary>
    /// A picked value changed what can be proposed (another list, a time the user set by hand): the proposal is built
    /// again from the analysis at hand, without running the model.
    /// </summary>
    public void ValueChanged()
    {
        if (Analysis is not { } analysis || AnalyzedText is not { } text || !string.Equals(text, _text, StringComparison.Ordinal))
            return;

        _ = EvaluateSafelyAsync(text, analysis, CancellationToken.None);
    }

    /// <summary>Text that is complete as given (a submitted field, a shown message) and what the model found in it.</summary>
    public Task OfferAsync(string text, TextAnalysis analysis)
    {
        CancelPending();
        _text = text ?? string.Empty;

        return EvaluateSafelyAsync(_text, analysis ?? TextAnalysis.Empty, CancellationToken.None);
    }

    /// <summary>
    /// Before the input is committed: when its details are being followed (filled automatically, or accepted once by
    /// the user), a text typed faster than the pause is analyzed now and sure details are filled. Unsure details and a
    /// proposal nobody accepted are never applied here.
    /// </summary>
    public async Task FlushAsync(string? text)
    {
        CancelPending();

        if (!IsActive || _localAi is not { } localAi || string.IsNullOrWhiteSpace(text) ||
            string.Equals(text, AnalyzedText, StringComparison.Ordinal) || _isDeclined ||
            (!_isFollowing && !FillsOnItsOwn))
        {
            return;
        }

        try
        {
            var analysis = await localAi.AnalyzeAsync(text, _profile).ConfigureAwait(false);
            await EvaluateAsync(text, analysis, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Reading the details of an input before saving failed; it is saved as typed.");
        }
    }

    /// <summary>
    /// The fields the proposal fills were set anew (another selection behind the same text): what was filled is not
    /// taken back, and the proposal is built again for the new values. Dismissals stay.
    /// </summary>
    public void Rebase()
    {
        _undo = null;
        _proposal = null;
        Items.Clear();
        State = SmartSuggestionState.None;
        Summary = string.Empty;
        ValueChanged();
    }

    /// <summary>The input was committed or closed: what is filled stays, and dismissals are forgotten.</summary>
    public void Reset()
    {
        CancelPending();
        CancelAnnouncement();
        _text = string.Empty;
        _undo = null;
        _lastAnnouncement = string.Empty;
        Forget();
    }

    /// <summary>
    /// Esc in the input, in this order: the popup closes; else the filled or proposed details are taken back and the
    /// text stays; else false, and the input's own Esc runs.
    /// </summary>
    public bool HandleEscape()
    {
        if (IsReviewOpen)
        {
            CloseReview();
            return true;
        }

        if (IsApplied)
        {
            Undo();
            return true;
        }

        if (IsProposed)
        {
            Dismiss();
            return true;
        }

        return false;
    }

    /// <summary>Ctrl+. or Alt+Down in the input, or a click on the line. After Esc the details come back unchecked.</summary>
    public bool OpenReview()
    {
        if (Items.Count == 0)
            return false;

        IsReviewOpenedByUser = true;
        IsReviewOpen = true;
        return true;
    }

    /// <summary>
    /// Asks the head to announce a sentence now, such as "Task added, due tomorrow at 20:00." after a commit.
    /// </summary>
    public void Announce(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        CancelAnnouncement();
        _lastAnnouncement = text;
        AnnouncementRequested?.Invoke(this, text);
    }

    /// <summary>The applied details for a sentence such as "Task added, {0}.": "Due date: Tomorrow, 20:00; Repeat: Every week".</summary>
    public string DescribeApplied()
        => IsApplied ? DescribeItems(Items.Where(static item => item.IsAccepted && item.Field != SuggestionField.Title)) : string.Empty;

    [RelayCommand]
    private void Apply()
    {
        if (_proposal is not { } proposal || Items.Count == 0)
            return;

        if (!Items.Any(static item => item.IsAccepted))
        {
            foreach (var item in Items)
                item.SetAcceptedSilently(true);
        }

        _isFollowing = true;
        ApplyAccepted(proposal);
    }

    /// <summary>Takes back what is filled, or turns down what is proposed. Nothing fills on its own for the rest of this input.</summary>
    [RelayCommand]
    private void Dismiss()
    {
        if (_proposal is not { } proposal || State == SmartSuggestionState.None)
            return;

        if (IsApplied)
            RunUndo();

        Decline(proposal);
    }

    [RelayCommand]
    private void Undo()
    {
        if (!IsApplied || _proposal is not { } proposal)
            return;

        RunUndo();
        Decline(proposal);
    }

    [RelayCommand]
    private void OpenReviewFromLine() => OpenReview();

    /// <summary>Done, Enter, Esc or a click outside closes the popup. The Review style applies the checked details at Done.</summary>
    [RelayCommand]
    private void CompleteReview()
    {
        if (!IsReviewLive && _proposal is { } proposal && Items.Any(static item => item.IsAccepted))
        {
            _isFollowing = true;
            ApplyAccepted(proposal);
        }

        CloseReview();
    }

    /// <summary>"Don't suggest for '…'": the detail is left out now and never suggested again for these words.</summary>
    [RelayCommand]
    private void MuteItem(SuggestionItemViewModel? item)
    {
        if (item is null || !Items.Contains(item))
            return;

        _options?.MuteStore?.Mute(item.Item.MuteKey);

        var wasAccepted = item.IsAccepted && IsApplied;
        Items.Remove(item);

        if (!Items.Any(static row => row.Field != SuggestionField.Title))
        {
            CloseReview();
            Withdraw();
            return;
        }

        if (wasAccepted && _proposal is { } proposal)
            ApplyAccepted(proposal);
        else
            UpdateSummary();
    }

    /// <summary>Closes the popup and keeps what its check boxes say.</summary>
    public void CloseReview()
    {
        IsReviewOpen = false;
        IsReviewOpenedByUser = false;
    }

    private bool FillsOnItsOwn => Presentation is SuggestionPresentation.AutoFill or SuggestionPresentation.Preview;

    private async Task AnalyzeAfterPauseAsync(string text, CancellationToken cancellationToken)
    {
        if (_localAi is not { } localAi)
            return;

        try
        {
            var pause = Presentation is SuggestionPresentation.Tip or SuggestionPresentation.Review ? TipPause : TypingPause;
            await Task.Delay(pause, cancellationToken).ConfigureAwait(false);

            var analysis = await localAi.AnalyzeAsync(text, _profile, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
                return;

            await EvaluateAsync(text, analysis, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Reading the details of an input failed.");
        }
    }

    private async Task EvaluateSafelyAsync(string text, TextAnalysis analysis, CancellationToken cancellationToken)
    {
        try
        {
            await EvaluateAsync(text, analysis, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Building a suggestion for an input failed.");
        }
    }

    private async Task EvaluateAsync(string text, TextAnalysis analysis, CancellationToken cancellationToken)
    {
        var proposal = IsActive ? await _propose(text, analysis).ConfigureAwait(false) : null;

        await _runOnUiThread(() =>
        {
            if (cancellationToken.IsCancellationRequested || !string.Equals(text, _text, StringComparison.Ordinal))
                return;

            AnalyzedText = text;
            Analysis = analysis;
            Show(Filter(proposal));
        }).ConfigureAwait(false);
    }

    /// <summary>Drops details below the minimum and muted ones; null when no detail other than the title is left.</summary>
    private SmartSuggestionProposal? Filter(SmartSuggestionProposal? proposal)
    {
        if (proposal is null)
            return null;

        var muteStore = _options?.MuteStore;
        var items = proposal.Items
            .Where(item => item.Band != SuggestionConfidenceBand.Dropped && muteStore?.IsMuted(item.MuteKey) != true)
            .ToList();

        if (!items.Any(static item => item.Field != SuggestionField.Title))
            return null;

        return items.Count == proposal.Items.Count
            ? proposal
            : proposal with { Signature = SmartSuggestionProposal.SignatureOf(items), Items = items };
    }

    private void Show(SmartSuggestionProposal? proposal)
    {
        if (proposal is null)
        {
            Withdraw();
            return;
        }

        if (State != SmartSuggestionState.None && string.Equals(_proposal?.Signature, proposal.Signature, StringComparison.Ordinal))
        {
            // Same details for a changed text: the line stays as it is, but the fill must belong to the new text.
            _proposal = proposal;
            if (IsApplied)
                ApplyAccepted(proposal, isRefresh: true);

            return;
        }

        var isSure = IsSure(proposal);

        if (_isFollowing && isSure)
        {
            RunUndo();
            SetProposal(proposal, isSure, accept: true);
            ApplyAccepted(proposal);
            return;
        }

        if (_dismissed.Contains(DismissKey(proposal)))
        {
            if (IsApplied)
                RunUndo();

            SetProposal(proposal, isSure, accept: false);
            State = SmartSuggestionState.None;
            UpdateSummary();
            return;
        }

        if (isSure && !_isDeclined && FillsOnItsOwn)
        {
            if (IsApplied)
                RunUndo();

            _isFollowing = true;
            SetProposal(proposal, isSure, accept: true);
            ApplyAccepted(proposal);
            return;
        }

        if (IsApplied)
            RunUndo();

        var usesTip = isSure && !_isDeclined && Presentation == SuggestionPresentation.Tip && (!_wasTipShown || IsTipOpen);
        _wasTipShown |= usesTip;

        SetProposal(proposal, isSure, accept: isSure && !_isDeclined);
        UsesTip = usesTip;
        State = SmartSuggestionState.Proposed;
        UpdateSummary();

        if (isSure && !_isDeclined && Presentation == SuggestionPresentation.Review && !IsReviewOpen)
        {
            IsReviewOpenedByUser = false;
            IsReviewOpen = true;
        }
    }

    /// <summary>A proposal is sure when its least sure When detail is, or, without one, its least sure detail.</summary>
    private static bool IsSure(SmartSuggestionProposal proposal)
    {
        var when = proposal.Items.Where(static item => item.Field == SuggestionField.When).ToList();
        var deciding = when.Count > 0 ? when : proposal.Items.Where(static item => item.Field != SuggestionField.Title).ToList();
        return deciding.Count > 0 && deciding.Min(static item => item.Confidence) >= SureConfidence;
    }

    /// <summary>
    /// Puts the proposal's details into <see cref="Items"/>. Accepted are the sure details whose field the user did not
    /// uncheck during this input; an unsure detail always starts unchecked.
    /// </summary>
    private void SetProposal(SmartSuggestionProposal proposal, bool isSure, bool accept)
    {
        _proposal = proposal;
        IsUnsure = !isSure;
        UsesTip = false;

        Items.Clear();
        foreach (var item in proposal.Items)
        {
            var isAccepted = accept && item.Band == SuggestionConfidenceBand.Sure && !_rejectedFields.Contains(item.Field);
            Items.Add(new SuggestionItemViewModel(item, isAccepted, ItemAcceptedChanged));
        }
    }

    private void ItemAcceptedChanged(SuggestionItemViewModel item)
    {
        if (item.IsAccepted)
            _rejectedFields.Remove(item.Field);
        else
            _rejectedFields.Add(item.Field);

        if (_proposal is not { } proposal)
            return;

        if (!IsReviewLive)
        {
            UpdateSummary();
            return;
        }

        if (item.IsAccepted)
            _isFollowing = true;

        ApplyAccepted(proposal);
    }

    /// <summary>A dismissal is about the details, not the title, so editing the other words keeps it dismissed.</summary>
    private static string DismissKey(SmartSuggestionProposal proposal)
        => SmartSuggestionProposal.SignatureOf(proposal.Items.Where(static item => item.Field != SuggestionField.Title));

    /// <summary>Takes back what is filled and fills the checked fields; with none checked the details stay proposed.</summary>
    private void ApplyAccepted(SmartSuggestionProposal proposal, bool isRefresh = false)
    {
        RunUndo();

        var fields = Items.Where(static item => item.IsAccepted).Select(static item => item.Field).ToHashSet();
        if (fields.Count == 0)
        {
            State = SmartSuggestionState.Proposed;
            UpdateSummary();
            return;
        }

        _undo = proposal.Apply(fields);
        UsesTip = false;
        IsUnsure = false;
        State = SmartSuggestionState.Applied;
        UpdateSummary();

        if (!isRefresh)
            Filled?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateSummary()
    {
        var shown = Items.Where(item => item.Field != SuggestionField.Title && (!IsApplied || item.IsAccepted)).ToList();
        if (shown.Count == 0 && IsApplied)
            shown = Items.Where(static item => item.IsAccepted).ToList();

        Summary = string.Join(" · ", shown.Select(static item => item.ValueText));
        ScheduleAnnouncement();
    }

    /// <summary>The text no longer holds the details: what they filled is taken back, and nothing is shown.</summary>
    private void Withdraw()
    {
        if (IsApplied)
            RunUndo();

        _proposal = null;
        Items.Clear();
        CloseReview();
        State = SmartSuggestionState.None;
        Summary = string.Empty;
        IsUnsure = false;
        ScheduleAnnouncement();
    }

    /// <summary>
    /// The user said no: this change is not offered again, and for the rest of this input nothing is filled in on its
    /// own and no tip opens. The details stay in <see cref="Items"/>, unchecked, for the review popup.
    /// </summary>
    private void Decline(SmartSuggestionProposal proposal)
    {
        _dismissed.Add(DismissKey(proposal));
        _isFollowing = false;
        _isDeclined = true;

        foreach (var item in Items)
            item.SetAcceptedSilently(false);

        UsesTip = false;
        State = SmartSuggestionState.None;
        UpdateSummary();
    }

    private void RunUndo()
    {
        var undo = _undo;
        _undo = null;
        undo?.Invoke();
    }

    private void Forget()
    {
        AnalyzedText = null;
        Analysis = null;
        _proposal = null;
        _isFollowing = false;
        _isDeclined = false;
        _wasTipShown = false;
        _dismissed.Clear();
        _rejectedFields.Clear();
        Items.Clear();
        CloseReview();
        State = SmartSuggestionState.None;
        Summary = string.Empty;
        IsUnsure = false;
    }

    private void CancelPending()
    {
        var pending = Interlocked.Exchange(ref _pending, null);
        if (pending is null)
            return;

        pending.Cancel();
        pending.Dispose();
    }

    /// <summary>Announcements wait until the text and the details were stable for a second, and say a changed line once.</summary>
    private void ScheduleAnnouncement()
    {
        CancelAnnouncement();

        if (Presentation is SuggestionPresentation.Strip or SuggestionPresentation.Tip)
            return;

        var pending = new CancellationTokenSource();
        _pendingAnnouncement = pending;
        _ = AnnounceAfterPauseAsync(pending.Token);
    }

    private async Task AnnounceAfterPauseAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(AnnouncementPause, cancellationToken).ConfigureAwait(false);
            await _runOnUiThread(() =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                var text = BuildAnnouncement();
                if (string.Equals(text, _lastAnnouncement, StringComparison.Ordinal))
                    return;

                _lastAnnouncement = text;
                if (text.Length > 0)
                    AnnouncementRequested?.Invoke(this, text);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private string BuildAnnouncement()
    {
        if (IsApplied)
        {
            var applied = Items.Where(static item => item.IsAccepted && item.Field != SuggestionField.Title).ToList();
            if (applied.Count == 0)
                return string.Empty;

            return string.Format(
                CultureInfo.CurrentCulture,
                applied.Count == 1 ? Translator.SmartSuggestion_AnnounceOne : Translator.SmartSuggestion_AnnounceMany,
                DescribeItems(applied));
        }

        if (IsProposed)
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                IsUnsure ? AnnounceUnsureFormat : AnnounceReviewFormat,
                Summary);
        }

        return string.Empty;
    }

    private string AnnounceUnsureFormat => _options is { ReviewUsesCommandKey: true }
        ? Translator.SmartSuggestion_AnnounceUnsure_MacOS
        : Translator.SmartSuggestion_AnnounceUnsure;

    private string AnnounceReviewFormat => _options is { ReviewUsesCommandKey: true }
        ? Translator.SmartSuggestion_AnnounceReview_MacOS
        : Translator.SmartSuggestion_AnnounceReview;

    private static string DescribeItems(IEnumerable<SuggestionItemViewModel> items)
        => string.Join("; ", items.Select(static item =>
            string.Format(CultureInfo.CurrentCulture, Translator.SmartSuggestion_LabeledFormat, item.Label, item.ValueText)));

    private void CancelAnnouncement()
    {
        var pending = Interlocked.Exchange(ref _pendingAnnouncement, null);
        if (pending is null)
            return;

        pending.Cancel();
        pending.Dispose();
    }
}
