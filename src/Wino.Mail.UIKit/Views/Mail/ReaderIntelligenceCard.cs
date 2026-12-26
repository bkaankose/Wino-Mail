using System.Globalization;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.Controls;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>What the reader's Intelligence card shows; built by the page from the presenter and the ViewModel.</summary>
internal sealed record ReaderIntelligenceCardState(
    WinoIntelligenceHeaderState Header,
    bool IsIntelligenceVisible,
    IReadOnlyList<MailSuggestionViewModel> Suggestions,
    string LeadLabel,
    WinoIconGlyph LeadGlyph,
    bool IsLeadStatus,
    bool IsLeadFact,
    string TranslatedFromLanguage,
    string TranslationErrorText,
    string SummaryErrorText)
{
    public bool HasSuggestions => Suggestions.Count > 0;

    public MailSuggestionViewModel? Primary => Suggestions.Count > 0 ? Suggestions[0] : null;

    /// <summary>A summary the device's own model made; shown only while Wino Intelligence has none.</summary>
    public string DeviceLineText { get; init; } = string.Empty;

    public bool IsDeviceLineBusy { get; init; }

    /// <summary>Whose model made <see cref="DeviceLineText"/>, shown with the opened card.</summary>
    public string DeviceLineSource { get; init; } = string.Empty;

    public bool HasSummary => IsIntelligenceVisible && Header.HasBriefingFact;

    public bool HasDeviceLine => !HasSummary && DeviceLineText.Length > 0;

    /// <summary>A suggestion keeps the line until the summary is there.</summary>
    public bool ShowsDeviceProgress => IsDeviceLineBusy && !HasSummary && !HasDeviceLine && !HasSuggestions;

    public bool CanTranslate => IsIntelligenceVisible && Header.IsTranslateAvailable;

    public bool CanSummarize => IsIntelligenceVisible && Header.IsSummaryAvailable;

    public bool CanProcess => IsIntelligenceVisible && Header.CanRequestProcessing && !HasSuggestions;

    public string StatusText => ShowsDeviceProgress ? Translator.WinoIntelligence_Summarizing
        : IsIntelligenceVisible && !HasSummary && !HasDeviceLine && !HasSuggestions ? WinoIntelligenceHeaderText.Subtitle(Header.ProcessingState) : string.Empty;

    public static ReaderIntelligenceCardState Empty { get; } = new(WinoIntelligenceHeaderState.Empty, false, [],
        string.Empty, WinoIconGlyph.None, false, false, string.Empty, string.Empty, string.Empty);
}

/// <summary>
/// The reader's one Wino Intelligence card (Windows WinoIntelligenceHeader with IsCompact, Mac ReaderIntelligenceCard) in
/// the phone layout: the first line has a grey sparkle, the lead action as a link, then Translate, Summarize and the
/// chevron as 44 pt buttons; under it the summary or the first suggestion (two lines at most) and the labels the mail list
/// shows. A tap on the card outside a button opens or closes the rest: the whole line when it was cut, one row per
/// further fact with its actions as links, and the translation and summary forms. Nothing can be dismissed. With
/// nothing to show the card hides and the page puts Translate and Summarize on the To line (<see cref="CornerButtons"/>).
/// </summary>
internal sealed class ReaderIntelligenceCard : WinoSurfaceView
{
    private const double Target = 44;
    private const double TextInset = 30;

    private static UIColor QuietText => WinoStyle.SecondaryText;

    private readonly UIView _row;
    private readonly UIStackView _rowStack;
    private readonly WinoIconView _sparkle;
    private readonly UIImageView _deviceIcon;
    private readonly UIButton _lead;
    private readonly UIStackView _leadStatus;
    private readonly UILabel _leadStatusText;
    private readonly UIActivityIndicatorView _statusSpinner = Spinner();
    private readonly UILabel _line;
    private readonly NSLayoutConstraint _lineBelowWidth;
    private readonly NSLayoutConstraint _inlineRowHeight;
    private readonly UIStackView _tiles;
    private readonly UIStackView _below;
    private readonly UIView _belowHost;
    private readonly UIStackView _bodyHost;
    private readonly UIButton _translate;
    private readonly UIButton _summarize;
    private readonly UIButton _chevron;
    private readonly UIStackView _body;
    private readonly UILabel _fullLine;
    private readonly UIStackView _deviceDetails;
    private readonly UILabel _deviceSource;
    private readonly UIStackView _facts;
    private readonly UIView _summaryPanel;
    private readonly UIActivityIndicatorView _summarySpinner = Spinner();
    private readonly UIStackView _summaryBusy;
    private readonly UILabel _summaryText;
    private readonly UIStackView _summaryError;
    private readonly UILabel _summaryErrorText;
    private readonly UIStackView _summaryActions;
    private readonly UIView _translatePanel;
    private readonly FormSheetPopUp _source;
    private readonly FormSheetPopUp _target;
    private readonly UIButton _translateRun;
    private readonly UIStackView _translateBusy;
    private readonly UIActivityIndicatorView _translateSpinner = Spinner();
    private readonly UIStackView _translateResult;
    private readonly UILabel _translateResultText;
    private readonly UIButton _translateToggle;
    private readonly UIStackView _translateError;
    private readonly UILabel _translateErrorText;

    private ReaderIntelligenceCardState _state = ReaderIntelligenceCardState.Empty;
    private WinoIntelligenceLanguageOption[] _sourceOptions = [];
    private WinoIntelligenceLanguageOption[] _targetOptions = [];
    private string _contentKey = string.Empty;
    private bool _expanded;
    private bool _summaryOpen;
    private bool _translateOpen;
    private bool _lineCut;
    private bool _syncing;
    private bool _buttonsInCorner;

    public ReaderIntelligenceCard()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        CornerRadius = 12;
        Fill = WinoStyle.Dynamic(WinoStyle.Hex(0x000000, 0.04), WinoStyle.Hex(0xFFFFFF, 0.07));
        IsAccessibilityElement = false;
        AccessibilityLabel = Translator.WinoIntelligence_HeaderTitle;

        CornerButtons = WinoLayout.HStack(0);
        CornerButtons.Hidden = true;
        CornerButtons.Alignment = UIStackViewAlignment.Center;

        _sparkle = new WinoIconView(WinoIconGlyph.Sparkle, 15, QuietText);
        WinoLayout.Size(_sparkle, 18, 18);
        _deviceIcon = new UIImageView(UIImage.GetSystemImage("apple.intelligence", UIImageSymbolConfiguration.Create((nfloat)14)))
        {
            TintColor = QuietText,
            ContentMode = UIViewContentMode.Center,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Size(_deviceIcon, 18, 18);
        _lead = LinkButton(string.Empty, WinoIconGlyph.None);
        _lead.PrimaryActionTriggered += (_, _) => LeadInvoked?.Invoke(this, EventArgs.Empty);
        var leadStatusIcon = new WinoIconView(WinoIconGlyph.Checkmark, 13, WinoStyle.Success);
        _leadStatusText = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, QuietText);
        _leadStatus = WinoLayout.HStack(4, leadStatusIcon, _leadStatusText);
        _leadStatus.Alignment = UIStackViewAlignment.Center;

        _translate = IconButton(WinoIconGlyph.Translate, Translator.WinoIntelligence_Translate);
        _translate.PrimaryActionTriggered += (_, _) => ToggleTranslate();
        _summarize = IconButton(WinoIconGlyph.TextDescription, Translator.WinoIntelligence_Summarize);
        _summarize.PrimaryActionTriggered += (_, _) => ToggleSummary();
        _chevron = IconButton(WinoIconGlyph.ChevronDown, Translator.WinoIntelligence_HeaderTitle);
        _chevron.PrimaryActionTriggered += (_, _) => ToggleExpanded();

        _rowStack = WinoLayout.HStack(8, _sparkle, _deviceIcon, _lead, _leadStatus, _statusSpinner, WinoLayout.Spacer(), _translate, _summarize, _chevron);
        _rowStack.Alignment = UIStackViewAlignment.Center;
        _rowStack.SetCustomSpacing(0, _translate);
        _rowStack.SetCustomSpacing(0, _summarize);

        _line = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, WinoStyle.PrimaryText, 2);
        _rowStack.DirectionalLayoutMargins = new NSDirectionalEdgeInsets(6, 0, 6, 0);
        _inlineRowHeight = _rowStack.HeightAnchor.ConstraintGreaterThanOrEqualTo(44);
        _line.LineBreakMode = UILineBreakMode.TailTruncation;
        _tiles = WinoLayout.HStack(10);
        _tiles.Alignment = UIStackViewAlignment.Center;
        _below = WinoLayout.VStack(6, _line, _tiles);
        _below.Alignment = UIStackViewAlignment.Leading;
        _lineBelowWidth = _line.WidthAnchor.ConstraintEqualTo(_below.WidthAnchor);
        _lineBelowWidth.Active = true;

        _belowHost = WinoLayout.Insets(FillStack(_below), 0, TextInset, 10, 12);
        var rowColumn = WinoLayout.VStack(0, _rowStack, _belowHost);
        rowColumn.Alignment = UIStackViewAlignment.Fill;
        _row = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(rowColumn, _row, 0, 12, 0, 0);
        _row.AddGestureRecognizer(new UITapGestureRecognizer(ToggleExpanded) { CancelsTouchesInView = false });
        _row.IsAccessibilityElement = false;

        _fullLine = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, WinoStyle.PrimaryText, 0);
        _deviceSource = WinoStyle.Label(string.Empty, WinoStyle.Description, QuietText, 0);
        var deviceCopy = LinkButton(Translator.WinoIntelligence_Copy, WinoIconGlyph.Copy);
        deviceCopy.PrimaryActionTriggered += (_, _) => CopyRequested?.Invoke(this, _state.DeviceLineText);
        var deviceRemake = LinkButton(Translator.OnDeviceAi_MakeAgain, WinoIconGlyph.ArrowClockwise);
        deviceRemake.PrimaryActionTriggered += (_, _) => DeviceLineRemakeRequested?.Invoke(this, EventArgs.Empty);
        var deviceReport = LinkButton(Translator.OnDeviceAi_ReportProblem, WinoIconGlyph.None);
        deviceReport.PrimaryActionTriggered += (_, _) => DeviceLineReportRequested?.Invoke(this, EventArgs.Empty);
        // The report link has its own row, so three links never run out of width on an iPhone.
        _deviceDetails = WinoLayout.VStack(0, _deviceSource, WinoLayout.HStack(16, deviceCopy, deviceRemake), deviceReport);
        _deviceDetails.Alignment = UIStackViewAlignment.Leading;
        _facts = WinoLayout.VStack(8);
        _facts.Alignment = UIStackViewAlignment.Fill;

        var summaryCancel = LinkButton(Translator.Buttons_Cancel, WinoIconGlyph.None);
        summaryCancel.PrimaryActionTriggered += (_, _) => SummaryCancelRequested?.Invoke(this, EventArgs.Empty);
        _summaryBusy = WinoLayout.HStack(8, _summarySpinner, WinoStyle.Label(Translator.WinoIntelligence_Summarizing, WinoStyle.Subheadline, QuietText), summaryCancel);
        _summaryBusy.Alignment = UIStackViewAlignment.Center;
        _summaryText = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, WinoStyle.PrimaryText, 0);
        var summaryCopy = LinkButton(Translator.WinoIntelligence_Copy, WinoIconGlyph.Copy);
        summaryCopy.PrimaryActionTriggered += (_, _) => CopySummary();
        var summaryRegenerate = LinkButton(Translator.WinoIntelligence_Regenerate, WinoIconGlyph.ArrowClockwise);
        summaryRegenerate.PrimaryActionTriggered += (_, _) => SummaryRequested?.Invoke(this, EventArgs.Empty);
        _summaryActions = WinoLayout.HStack(16, summaryCopy, summaryRegenerate);
        var summaryClose = LinkButton(Translator.WinoIntelligence_CloseSummary, WinoIconGlyph.Dismiss);
        summaryClose.PrimaryActionTriggered += (_, _) => { _summaryOpen = false; Sync(); };
        var summaryFooter = WinoLayout.HStack(16, _summaryActions, summaryClose);
        _summaryErrorText = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, WinoStyle.Critical, 0);
        var summaryRetry = LinkButton(Translator.WinoIntelligence_RetryProcess, WinoIconGlyph.ArrowClockwise);
        summaryRetry.PrimaryActionTriggered += (_, _) => SummaryRequested?.Invoke(this, EventArgs.Empty);
        _summaryError = WinoLayout.VStack(0, _summaryErrorText, summaryRetry);
        _summaryError.Alignment = UIStackViewAlignment.Leading;
        var summaryHeading = Heading(Translator.WinoIntelligence_Summary);
        var summaryStack = WinoLayout.VStack(4, summaryHeading, _summaryBusy, _summaryText, _summaryError, summaryFooter);
        summaryStack.Alignment = UIStackViewAlignment.Leading;
        foreach (var label in new UIView[] { _summaryText, _summaryError })
            label.WidthAnchor.ConstraintEqualTo(summaryStack.WidthAnchor).Active = true;
        _summaryErrorText.WidthAnchor.ConstraintEqualTo(_summaryError.WidthAnchor).Active = true;
        _summaryPanel = summaryStack;

        _source = new FormSheetPopUp([], -1);
        WinoAccessibility.Label(_source, Translator.WinoIntelligence_SourceLanguage);
        _source.Changed += (_, _) => PickerChanged(_source, _sourceOptions, SourceLanguageChanged);
        _target = new FormSheetPopUp([], -1);
        WinoAccessibility.Label(_target, Translator.WinoIntelligence_TargetLanguage);
        _target.Changed += (_, _) => PickerChanged(_target, _targetOptions, TargetLanguageChanged);
        var arrow = new WinoIconView(WinoIconGlyph.ArrowRight, 12, QuietText);
        var pickers = WinoLayout.HStack(6, _source, arrow, _target);
        pickers.Alignment = UIStackViewAlignment.Center;
        pickers.Distribution = UIStackViewDistribution.Fill;
        _source.WidthAnchor.ConstraintEqualTo(_target.WidthAnchor).Active = true;
        var runConfiguration = UIButtonConfiguration.FilledButtonConfiguration;
        runConfiguration.Title = Translator.WinoIntelligence_Translate;
        runConfiguration.CornerStyle = UIButtonConfigurationCornerStyle.Capsule;
        _translateRun = new UIButton(UIButtonType.System) { Configuration = runConfiguration, TranslatesAutoresizingMaskIntoConstraints = false };
        _translateRun.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)Target).Active = true;
        _translateRun.PrimaryActionTriggered += (_, _) => TranslateRequested?.Invoke(this, EventArgs.Empty);
        var translateClose = LinkButton(Translator.WinoIntelligence_ClosePanel, WinoIconGlyph.Dismiss);
        translateClose.PrimaryActionTriggered += (_, _) => { _translateOpen = false; Sync(); };
        var translateButtons = WinoLayout.HStack(16, _translateRun, translateClose);
        translateButtons.Alignment = UIStackViewAlignment.Center;
        var translateCancel = LinkButton(Translator.Buttons_Cancel, WinoIconGlyph.None);
        translateCancel.PrimaryActionTriggered += (_, _) => TranslationCancelRequested?.Invoke(this, EventArgs.Empty);
        _translateBusy = WinoLayout.HStack(8, _translateSpinner, WinoStyle.Label(Translator.WinoIntelligence_Translating, WinoStyle.Subheadline, QuietText), translateCancel);
        _translateBusy.Alignment = UIStackViewAlignment.Center;
        _translateResultText = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, QuietText, 0);
        _translateToggle = LinkButton(Translator.WinoIntelligence_ShowOriginal, WinoIconGlyph.None);
        _translateToggle.PrimaryActionTriggered += (_, _) => TranslationToggleRequested?.Invoke(this, EventArgs.Empty);
        var translateRemove = LinkButton(Translator.WinoIntelligence_RemoveTranslation, WinoIconGlyph.Dismiss);
        translateRemove.PrimaryActionTriggered += (_, _) => TranslationRemoveRequested?.Invoke(this, EventArgs.Empty);
        var resultButtons = WinoLayout.HStack(16, _translateToggle, translateRemove);
        _translateResult = WinoLayout.VStack(0, _translateResultText, resultButtons);
        _translateResult.Alignment = UIStackViewAlignment.Leading;
        _translateErrorText = WinoStyle.Label(string.Empty, WinoStyle.Subheadline, WinoStyle.Critical, 0);
        var translateRetry = LinkButton(Translator.WinoIntelligence_RetryProcess, WinoIconGlyph.ArrowClockwise);
        translateRetry.PrimaryActionTriggered += (_, _) => TranslateRequested?.Invoke(this, EventArgs.Empty);
        _translateError = WinoLayout.VStack(0, _translateErrorText, translateRetry);
        _translateError.Alignment = UIStackViewAlignment.Leading;
        var translateHeading = Heading(Translator.WinoIntelligence_TranslateMessage);
        var translateStack = WinoLayout.VStack(6, translateHeading, pickers, translateButtons, _translateBusy, _translateResult, _translateError);
        translateStack.Alignment = UIStackViewAlignment.Leading;
        foreach (var view in new UIView[] { pickers, _translateResult, _translateError })
            view.WidthAnchor.ConstraintEqualTo(translateStack.WidthAnchor).Active = true;
        _translateResultText.WidthAnchor.ConstraintEqualTo(_translateResult.WidthAnchor).Active = true;
        _translateErrorText.WidthAnchor.ConstraintEqualTo(_translateError.WidthAnchor).Active = true;
        _translatePanel = translateStack;

        _body = WinoLayout.VStack(10, _fullLine, _deviceDetails, _facts, _translatePanel, _summaryPanel);
        _body.Alignment = UIStackViewAlignment.Fill;
        _bodyHost = WinoLayout.Insets(FillStack(_body), 0, 12 + TextInset, 12, 12);

        var root = WinoLayout.VStack(0, _row, _bodyHost);
        root.Alignment = UIStackViewAlignment.Fill;
        WinoLayout.Fill(root, this);
        Sync();
    }

    /// <summary>Translate and Summarize for the To line, shown while the card has nothing else to show.</summary>
    public UIStackView CornerButtons { get; }

    public event EventHandler? LeadInvoked;
    public event EventHandler<MailSuggestionAction>? ActionInvoked;
    public event EventHandler? SummaryRequested;
    public event EventHandler<string>? CopyRequested;
    public event EventHandler? SummaryCancelRequested;
    public event EventHandler? DeviceLineRemakeRequested;
    public event EventHandler? DeviceLineReportRequested;
    public event EventHandler? TranslateRequested;
    public event EventHandler? TranslationToggleRequested;
    public event EventHandler? TranslationRemoveRequested;
    public event EventHandler? TranslationCancelRequested;
    public event EventHandler<string>? SourceLanguageChanged;
    public event EventHandler<string>? TargetLanguageChanged;

    /// <summary>The page shows the card (it may still be empty, then the To line holds its buttons).</summary>
    public bool HasContent { get; private set; }

    /// <summary>Raised when <see cref="HasContent"/> changes, also when a button on the To line opens a form.</summary>
    public event EventHandler? HasContentChanged;

    public void Update(ReaderIntelligenceCardState state)
    {
        var languagesChanged = !state.Header.Languages.SequenceEqual(_state.Header.Languages);
        if (!string.Equals(state.Header.ContentKey, _contentKey, StringComparison.Ordinal))
        {
            _contentKey = state.Header.ContentKey;
            _expanded = false;
            _summaryOpen = false;
            _translateOpen = false;
        }
        _state = state;
        if (languagesChanged) RebuildLanguages();
        Sync();
    }

#if DEBUG
    public string Dump()
        => $"content={HasContent} row={!_row.Hidden} expanded={_expanded} lead=\"{_lead.Configuration?.Title}\" line=\"{_line.Text}\" tiles={_tiles.ArrangedSubviews.Length} " +
           $"facts={_facts.ArrangedSubviews.Length} translate={!_translate.Hidden} summarize={!_summarize.Hidden} chevron={!_chevron.Hidden} corner={!CornerButtons.Hidden} device={!_deviceIcon.Hidden} details={!_deviceDetails.Hidden}";
#endif

    public void ToggleExpanded()
    {
        if (!CanExpand) return;
        _expanded = !_expanded;
        if (!_expanded) { _summaryOpen = false; _translateOpen = false; }
        Sync();
    }

    private void ToggleTranslate()
    {
        _translateOpen = !_translateOpen || !_expanded;
        if (_translateOpen) { _summaryOpen = false; _expanded = true; }
        Sync();
    }

    private void ToggleSummary()
    {
        var opening = !_summaryOpen || !_expanded;
        _summaryOpen = opening;
        if (opening)
        {
            _translateOpen = false;
            _expanded = true;
        }
        Sync();
        if (opening && _state.Header.SummaryState is WinoIntelligenceFeatureState.Idle && string.IsNullOrEmpty(_state.SummaryErrorText))
            SummaryRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool HasFactRows => _state.Suggestions.Count > 1 || (_state.Primary is { } primary && primary.Actions.Count > 1);

    private bool CanExpand => _lineCut || _state.HasDeviceLine || HasFactRows || _summaryOpen || _translateOpen;

    private bool HasLead => _state.HasSuggestions || _state.CanProcess;

    private bool IsRowEmpty => !HasLead && string.IsNullOrEmpty(_line.Text) && _tiles.ArrangedSubviews.Length == 0 && _state.StatusText.Length == 0;

    private void Sync()
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            var state = _state;
            SyncLead(state);
            SyncLine(state);
            SyncTiles(state);

            var running = state.ShowsDeviceProgress
                || (state.IsIntelligenceVisible && state.Header.IsProcessingRunning && !state.HasSummary && !state.HasDeviceLine && !state.HasSuggestions);
            _statusSpinner.Hidden = !running;
            if (running) _statusSpinner.StartAnimating(); else _statusSpinner.StopAnimating();

            // The icon says whose model wrote the line: Apple's for the device's, the sparkle for Wino Intelligence.
            var isDeviceLine = state.HasDeviceLine || state.ShowsDeviceProgress;
            _sparkle.Hidden = isDeviceLine;
            _deviceIcon.Hidden = !isDeviceLine;

            var rowEmpty = IsRowEmpty;
            var hasPanel = (_summaryOpen && state.CanSummarize) || (_translateOpen && state.CanTranslate) || state.Header.HasTranslationResult;
            var hadContent = HasContent;
            HasContent = !rowEmpty || hasPanel;
            _row.Hidden = rowEmpty;
            PlaceLine(isDeviceLine && !HasLead);
            _belowHost.Hidden = (_line.Hidden || _line.Superview != _below) && _tiles.Hidden;

            PlaceButtons(rowEmpty);
            _translate.Hidden = !state.CanTranslate;
            _summarize.Hidden = !state.CanSummarize;
            _translate.Selected = _translateOpen && _expanded;
            _summarize.Selected = _summaryOpen && _expanded;
            CornerButtons.Hidden = !rowEmpty || (!state.CanTranslate && !state.CanSummarize);

            if (rowEmpty && hasPanel) _expanded = true;
            var expanded = _expanded && CanExpand;
            _chevron.Hidden = !CanExpand || rowEmpty;
            SetIcon(_chevron, expanded ? WinoIconGlyph.ChevronUp : WinoIconGlyph.ChevronDown, 13);
            _chevron.AccessibilityLabel = WinoIntelligenceHeaderText.ExpansionText(expanded);

            _bodyHost.Hidden = !expanded;
            // Without the row the form starts the card, on the card's own edge.
            _bodyHost.DirectionalLayoutMargins = rowEmpty ? new NSDirectionalEdgeInsets(12, 14, 12, 12) : new NSDirectionalEdgeInsets(0, (nfloat)(12 + TextInset), 12, 12);
            _fullLine.Hidden = !(expanded && _lineCut);
            _deviceDetails.Hidden = !(expanded && state.HasDeviceLine);
            _deviceSource.Text = state.DeviceLineSource;
            SyncFacts(state, expanded);
            SyncSummary(state, expanded);
            SyncTranslate(state, expanded);
            Hidden = !HasContent;
            if (hadContent != HasContent) HasContentChanged?.Invoke(this, EventArgs.Empty);
        }
        finally { _syncing = false; }
    }

    private void SyncLead(ReaderIntelligenceCardState state)
    {
        if (state.Primary is not null)
        {
            _lead.Hidden = state.IsLeadStatus;
            _leadStatus.Hidden = !state.IsLeadStatus;
            _leadStatusText.Text = state.LeadLabel;
            SetLink(_lead, state.LeadLabel, state.LeadGlyph);
            return;
        }

        _leadStatus.Hidden = true;
        _lead.Hidden = !state.CanProcess;
        if (state.CanProcess)
        {
            var retry = state.Header.ProcessingState == WinoIntelligenceProcessingState.Failed;
            SetLink(_lead, WinoIntelligenceHeaderText.ProcessTitle(state.Header.ProcessingState), retry ? WinoIconGlyph.ArrowClockwise : WinoIconGlyph.None);
        }
    }

    /// <summary>
    /// The device's line has no buttons beside it, so it takes their place next to the icon. The line of Wino Intelligence
    /// stays below its buttons.
    /// </summary>
    private void PlaceLine(bool inline)
    {
        if (inline == (_line.Superview == _rowStack)) return;
        _lineBelowWidth.Active = false;
        _line.RemoveFromSuperview();
        if (inline) _rowStack.InsertArrangedSubview(_line, 2);
        else _below.InsertArrangedSubview(_line, 0);
        _lineBelowWidth.Active = !inline;
        _inlineRowHeight.Active = inline;
        _rowStack.LayoutMarginsRelativeArrangement = inline;
    }

    private void SyncLine(ReaderIntelligenceCardState state)
    {
        Foundation.NSAttributedString text;
        string plain;
        if (state.HasSummary || state.HasDeviceLine)
        {
            plain = state.HasSummary ? state.Header.BriefingFactText : state.DeviceLineText;
            text = new Foundation.NSAttributedString(plain, new UIStringAttributes { Font = WinoStyle.Subheadline, ForegroundColor = WinoStyle.PrimaryText });
        }
        else if (state.Primary is { } primary && !state.IsLeadFact)
        {
            var parts = new Foundation.NSMutableAttributedString();
            parts.Append(new Foundation.NSAttributedString(primary.KindLabel + "  ", new UIStringAttributes { Font = WinoStyle.Subheadline, ForegroundColor = QuietText }));
            parts.Append(new Foundation.NSAttributedString(primary.Title, new UIStringAttributes { Font = WinoStyle.Scaled(15, UIFontWeight.Medium), ForegroundColor = WinoStyle.PrimaryText }));
            if (!string.IsNullOrWhiteSpace(primary.Location))
                parts.Append(new Foundation.NSAttributedString("  " + primary.Location, new UIStringAttributes { Font = WinoStyle.Subheadline, ForegroundColor = WinoStyle.TertiaryText }));
            text = parts;
            plain = parts.Value;
        }
        else
        {
            plain = state.StatusText;
            text = new Foundation.NSAttributedString(plain, new UIStringAttributes { Font = WinoStyle.Subheadline, ForegroundColor = QuietText });
        }

        if (_line.Text != plain) _line.AttributedText = text;
        _line.Hidden = plain.Length == 0;
        _fullLine.AttributedText = text;
    }

    private void SyncTiles(ReaderIntelligenceCardState state)
    {
        foreach (var view in _tiles.ArrangedSubviews)
        {
            _tiles.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
        }
        _tiles.Hidden = true;
        if (!state.IsIntelligenceVisible) return;

        foreach (var tile in state.Header.Tiles)
        {
            var color = tile.IsWarning ? WinoStyle.Caution : WinoStyle.TertiaryText;
            var views = new List<UIView>(2);
            if (!string.IsNullOrWhiteSpace(tile.Glyph))
            {
                var glyph = new WinoIconView(WinoIconGlyph.None, 12, color) { Glyph = tile.Glyph };
                views.Add(glyph);
            }
            if (!tile.IsAlwaysIconOnly) views.Add(WinoStyle.Label(tile.Text, WinoStyle.Description, tile.IsWarning ? WinoStyle.SecondaryText : WinoStyle.TertiaryText));
            var item = WinoLayout.HStack(4, [.. views]);
            item.Alignment = UIStackViewAlignment.Center;
            item.IsAccessibilityElement = true;
            item.AccessibilityLabel = string.IsNullOrWhiteSpace(tile.AccessibleText) ? tile.Text : tile.AccessibleText;
            _tiles.AddArrangedSubview(item);
        }
        _tiles.Hidden = _tiles.ArrangedSubviews.Length == 0;
    }

    private void SyncFacts(ReaderIntelligenceCardState state, bool expanded)
    {
        foreach (var view in _facts.ArrangedSubviews)
        {
            _facts.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
        }
        if (!expanded) { _facts.Hidden = true; return; }

        for (var index = 0; index < state.Suggestions.Count; index++)
        {
            var suggestion = state.Suggestions[index];
            // The lead fact has a row only when it offers more than the lead's action, and then lists only the others.
            var actions = index == 0 ? suggestion.Actions.Skip(1).ToList() : suggestion.Actions.ToList();
            if (actions.Count == 0) continue;
            _facts.AddArrangedSubview(FactRow(suggestion, actions));
        }
        _facts.Hidden = _facts.ArrangedSubviews.Length == 0;
    }

    /// <summary>A further fact: its icon, kind, value and place on the first line, its actions as links under it.</summary>
    private UIView FactRow(MailSuggestionViewModel suggestion, IReadOnlyList<MailSuggestionAction> actions)
    {
        var text = new Foundation.NSMutableAttributedString();
        text.Append(new Foundation.NSAttributedString(suggestion.KindLabel + "  ", new UIStringAttributes { Font = WinoStyle.Subheadline, ForegroundColor = QuietText }));
        text.Append(new Foundation.NSAttributedString(suggestion.Title, new UIStringAttributes { Font = WinoStyle.Scaled(15, UIFontWeight.Medium), ForegroundColor = WinoStyle.PrimaryText }));
        if (!string.IsNullOrWhiteSpace(suggestion.Location))
            text.Append(new Foundation.NSAttributedString("  " + suggestion.Location, new UIStringAttributes { Font = WinoStyle.Subheadline, ForegroundColor = WinoStyle.TertiaryText }));
        var label = new UILabel { AttributedText = text, Lines = 2, LineBreakMode = UILineBreakMode.TailTruncation, TranslatesAutoresizingMaskIntoConstraints = false };
        var icon = new WinoIconView(suggestion.Glyph, 13, QuietText);
        var line = WinoLayout.HStack(6, icon, label);
        line.Alignment = UIStackViewAlignment.FirstBaseline;

        var buttons = WinoLayout.HStack(16);
        foreach (var action in actions)
        {
            var done = suggestion.IsChecked && (action.Kind == MailSuggestionActionKind.Copy || suggestion.DoneText is not null);
            var title = done ? suggestion.DoneText ?? Translator.MailSuggestion_Copied : action.Label;
            var button = LinkButton(title, done ? WinoIconGlyph.Checkmark : action.Glyph);
            button.AccessibilityLabel = $"{title}, {suggestion.AccessibleName}";
            button.PrimaryActionTriggered += (_, _) => ActionInvoked?.Invoke(this, action);
            buttons.AddArrangedSubview(button);
        }
        var row = WinoLayout.VStack(0, line, WinoLayout.Insets(WinoLayout.HStack(0, buttons, WinoLayout.Spacer()), 0, 19, 0, 0));
        row.Alignment = UIStackViewAlignment.Fill;
        return row;
    }

    private void SyncSummary(ReaderIntelligenceCardState state, bool expanded)
    {
        var open = expanded && _summaryOpen && state.CanSummarize;
        _summaryPanel.Hidden = !open;
        var busy = state.Header.SummaryState == WinoIntelligenceFeatureState.Busy;
        _summaryBusy.Hidden = !busy;
        if (open && busy) _summarySpinner.StartAnimating(); else _summarySpinner.StopAnimating();
        var done = state.Header.SummaryState == WinoIntelligenceFeatureState.Done && !string.IsNullOrWhiteSpace(state.Header.SummaryText);
        _summaryText.Text = state.Header.SummaryText ?? string.Empty;
        _summaryText.Hidden = !done;
        _summaryActions.Hidden = !done;
        var failed = !busy && !done && !string.IsNullOrEmpty(state.SummaryErrorText);
        _summaryErrorText.Text = state.SummaryErrorText;
        _summaryError.Hidden = !failed;
    }

    private void SyncTranslate(ReaderIntelligenceCardState state, bool expanded)
    {
        var header = state.Header;
        var open = expanded && (_translateOpen || header.HasTranslationResult) && state.CanTranslate;
        _translatePanel.Hidden = !open;
        _translateBusy.Hidden = !header.IsTranslationBusy;
        if (open && header.IsTranslationBusy) _translateSpinner.StartAnimating(); else _translateSpinner.StopAnimating();
        var hasResult = header.HasTranslationResult && !header.IsTranslationBusy;
        _translateResult.Hidden = !hasResult;
        _translateResultText.Text = header.IsTranslationApplied
            ? string.Format(CultureInfo.CurrentCulture, Translator.WinoIntelligence_TranslatedFromFormat, state.TranslatedFromLanguage)
            : Translator.WinoIntelligence_OriginalShown;
        SetLink(_translateToggle, header.IsTranslationApplied ? Translator.WinoIntelligence_ShowOriginal : Translator.WinoIntelligence_ShowTranslation, WinoIconGlyph.None);
        _translateErrorText.Text = state.TranslationErrorText;
        _translateError.Hidden = string.IsNullOrEmpty(state.TranslationErrorText) || header.IsTranslationBusy;
        _translateRun.Enabled = !header.IsTranslationBusy;
        _source.Enabled = !header.IsTranslationBusy;
        _target.Enabled = !header.IsTranslationBusy;
        Select(_source, _sourceOptions, header.SelectedSourceLanguage);
        Select(_target, _targetOptions, header.SelectedTargetLanguage);
    }

    private void PlaceButtons(bool inCorner)
    {
        if (inCorner == _buttonsInCorner) return;
        _buttonsInCorner = inCorner;
        var from = inCorner ? _rowStack : CornerButtons;
        foreach (var button in new[] { _translate, _summarize })
        {
            from.RemoveArrangedSubview(button);
            button.RemoveFromSuperview();
        }
        if (inCorner)
        {
            CornerButtons.AddArrangedSubview(_translate);
            CornerButtons.AddArrangedSubview(_summarize);
            return;
        }
        var index = Array.IndexOf(_rowStack.ArrangedSubviews, _chevron);
        _rowStack.InsertArrangedSubview(_translate, (nuint)index);
        _rowStack.InsertArrangedSubview(_summarize, (nuint)(index + 1));
        _rowStack.SetCustomSpacing(0, _translate);
        _rowStack.SetCustomSpacing(0, _summarize);
    }

    private void RebuildLanguages()
    {
        var languages = _state.Header.Languages;
        _sourceOptions = [.. languages];
        _targetOptions = [.. languages.Where(static language => language.Code.Length > 0)];
        _source.SetItems(_sourceOptions.Select(static language => language.Label), WinoIntelligenceHeaderViewState.LanguageIndex(_sourceOptions, _state.Header.SelectedSourceLanguage));
        _target.SetItems(_targetOptions.Select(static language => language.Label), WinoIntelligenceHeaderViewState.LanguageIndex(_targetOptions, _state.Header.SelectedTargetLanguage));
    }

    private static void Select(FormSheetPopUp picker, WinoIntelligenceLanguageOption[] options, string code)
    {
        var index = WinoIntelligenceHeaderViewState.LanguageIndex(options, code);
        if (index >= 0 && picker.SelectedIndex != index) picker.SelectedIndex = index;
    }

    private void PickerChanged(FormSheetPopUp picker, WinoIntelligenceLanguageOption[] options, EventHandler<string>? changed)
    {
        if (_syncing) return;
        var index = picker.SelectedIndex;
        if (index >= 0 && index < options.Length) changed?.Invoke(this, options[index].Code);
    }

    private void CopySummary()
    {
        if (!string.IsNullOrWhiteSpace(_state.Header.SummaryText)) CopyRequested?.Invoke(this, _state.Header.SummaryText);
    }

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        // The opened part repeats the line when the two lines of the row cut it.
        var cut = !_line.Hidden && _line.Bounds.Width > 0 && _line.AttributedText is { } text
            && text.GetBoundingRect(new CoreGraphics.CGSize(_line.Bounds.Width, nfloat.MaxValue), Foundation.NSStringDrawingOptions.UsesLineFragmentOrigin, null).Height > _line.Bounds.Height + 1;
        if (cut == _lineCut) return;
        _lineCut = cut;
        BeginInvokeOnMainThread(Sync);
    }

    private static UIStackView FillStack(UIView content)
    {
        var stack = WinoLayout.VStack(0, content);
        stack.Alignment = UIStackViewAlignment.Fill;
        return stack;
    }

    private static UILabel Heading(string text)
    {
        var label = WinoStyle.Label(text, WinoStyle.Scaled(13, UIFontWeight.Semibold), QuietText);
        label.AccessibilityTraits = UIAccessibilityTrait.Header;
        return label;
    }

    private static UIButton LinkButton(string title, WinoIconGlyph glyph)
    {
        var button = new UIButton(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false };
        SetLink(button, title, glyph);
        button.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)Target).Active = true;
        WinoLayout.Priorities(button, UILayoutConstraintAxis.Horizontal, 760, 760);
        return button;
    }

    private static void SetLink(UIButton button, string title, WinoIconGlyph glyph)
    {
        var configuration = UIButtonConfiguration.PlainButtonConfiguration;
        configuration.Title = title;
        configuration.Image = glyph == WinoIconGlyph.None ? null : WinoIcons.Image(glyph, 13, WinoStyle.Accent);
        configuration.ImagePadding = 5;
        configuration.BaseForegroundColor = WinoStyle.Accent;
        configuration.ContentInsets = new NSDirectionalEdgeInsets(0, 0, 0, 0);
        configuration.TitleLineBreakMode = UILineBreakMode.TailTruncation;
        configuration.TitleTextAttributesTransformer = attributes =>
        {
            attributes[UIStringAttributeKey.Font] = WinoStyle.Scaled(15, UIFontWeight.Medium);
            return attributes;
        };
        button.Configuration = configuration;
        button.AccessibilityLabel = title;
    }

    private static UIButton IconButton(WinoIconGlyph glyph, string label)
    {
        var button = new UIButton(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false };
        SetIcon(button, glyph, 16);
        button.ConfigurationUpdateHandler = static updated =>
        {
            if (updated.Configuration is not { } current) return;
            current.Background.BackgroundColor = updated.Selected ? WinoStyle.SelectedFill : UIColor.Clear;
            current.Background.CornerRadius = 10;
            updated.Configuration = current;
        };
        WinoAccessibility.Label(button, label);
        WinoLayout.Size(button, Target, Target);
        return button;
    }

    private static void SetIcon(UIButton button, WinoIconGlyph glyph, double size)
    {
        var configuration = button.Configuration ?? UIButtonConfiguration.PlainButtonConfiguration;
        configuration.Image = WinoIcons.Image(glyph, size, QuietText);
        configuration.ContentInsets = new NSDirectionalEdgeInsets(0, 0, 0, 0);
        button.Configuration = configuration;
    }

    private static UIActivityIndicatorView Spinner() => new(UIActivityIndicatorViewStyle.Medium) { HidesWhenStopped = true, TranslatesAutoresizingMaskIntoConstraints = false };
}
