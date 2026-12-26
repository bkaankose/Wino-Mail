using System.Globalization;
using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Extras;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.AppKit;
using Wino.Presentation.Controls;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>What the reader's Intelligence card shows; built by the page from the presenter and the ViewModel.</summary>
internal sealed record ReaderIntelligenceCardState(
    WinoIntelligenceHeaderState Header,
    bool IsIntelligenceVisible,
    IReadOnlyList<MailSuggestionViewModel> Suggestions,
    bool HasExpandedSuggestions,
    string LeadLabel,
    WinoIconGlyph LeadGlyph,
    string LeadTooltip,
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

    public static ReaderIntelligenceCardState Empty { get; } = new(WinoIntelligenceHeaderState.Empty, false, [], false,
        string.Empty, WinoIconGlyph.None, string.Empty, false, false, string.Empty, string.Empty, string.Empty);
}

/// <summary>
/// The reader's one Wino Intelligence card (Windows WinoIntelligenceHeader with IsCompact): a quiet row with a grey
/// monochrome sparkle, the lead action as a link, the summary or the first suggestion, the labels the mail list shows,
/// then the Translate and Summarize icon buttons and the chevron at the far right. A click anywhere on the row outside a
/// button opens or closes the rest: the whole line when it was cut, one row per further fact with its actions as links,
/// and the translation and summary forms. Nothing here can be dismissed and nothing depends on hover. With nothing to
/// show the row is hidden and the page puts Translate and Summarize at the end of the To line (<see cref="CornerButtons"/>).
/// </summary>
internal sealed class ReaderIntelligenceCard : WinoSurfaceView
{
    private static readonly NSColor QuietText = WinoStyle.SecondaryText;

    /// <summary>At this width and below the line and the labels move under the first line, as on Windows.</summary>
    private const double NarrowWidth = 540;

    private readonly ToggleRow _row;
    private readonly NSStackView _rowStack;
    private readonly WinoIconView _sparkle;
    private readonly NSImageView _deviceIcon;
    private readonly NSButton _lead;
    private readonly NSStackView _leadStatus;
    private readonly WinoIconView _leadStatusIcon;
    private readonly NSTextField _leadStatusText;
    private readonly NSProgressIndicator _statusSpinner;
    private readonly NSTextField _line;
    private readonly NSStackView _tiles;
    private readonly NSTextField _lineBelow;
    private readonly NSStackView _tilesBelow;
    private readonly NSStackView _below;
    private readonly NSButton _translate;
    private readonly NSButton _summarize;
    private readonly NSButton _chevron;
    private readonly NSStackView _body;
    private readonly NSTextField _fullLine;
    private readonly NSStackView _deviceDetails;
    private readonly NSTextField _deviceSource;
    private readonly NSStackView _facts;
    private readonly NSView _summaryPanel;
    private readonly NSProgressIndicator _summarySpinner;
    private readonly NSStackView _summaryBusy;
    private readonly NSTextField _summaryText;
    private readonly NSStackView _summaryError;
    private readonly NSTextField _summaryErrorText;
    private readonly NSButton _summaryCopy;
    private readonly NSButton _summaryRegenerate;
    private readonly NSView _translatePanel;
    private readonly NSPopUpButton _source;
    private readonly NSPopUpButton _target;
    private readonly NSButton _translateRun;
    private readonly NSStackView _translateBusy;
    private readonly NSProgressIndicator _translateSpinner;
    private readonly NSStackView _translateResult;
    private readonly NSTextField _translateResultText;
    private readonly NSButton _translateToggle;
    private readonly NSStackView _translateError;
    private readonly NSTextField _translateErrorText;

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
    private bool _narrow;

    public ReaderIntelligenceCard()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        CornerRadius = 8;
        Fill = WinoBriefingCardView.CardFill;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.GroupRole;
        AccessibilityLabel = Translator.WinoIntelligence_HeaderTitle;

        CornerButtons = new NSStackView { Orientation = NSUserInterfaceLayoutOrientation.Horizontal, Spacing = 2, TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };

        _sparkle = new WinoIconView(WinoIconGlyph.Sparkle, 14, QuietText) { AccessibilityElement = false };
        _sparkle.ToolTip = Translator.WinoIntelligence_HeaderTitle;
        _deviceIcon = WinoStyle.SymbolView("apple.intelligence", null, 13, QuietText);
        _deviceIcon.AccessibilityElement = false;
        _lead = LinkButton(string.Empty, WinoIconGlyph.None);
        _lead.Activated += (_, _) => LeadInvoked?.Invoke(this, EventArgs.Empty);
        _leadStatusIcon = new WinoIconView(WinoIconGlyph.Checkmark, 12, WinoStyle.Success);
        _leadStatusText = WinoStyle.Label(string.Empty, WinoStyle.Body, QuietText);
        _leadStatus = WinoLayout.HStack(4, _leadStatusIcon, _leadStatusText);
        _leadStatus.Alignment = NSLayoutAttribute.CenterY;
        _statusSpinner = Spinner();
        _line = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText);
        _line.LineBreakMode = NSLineBreakMode.TruncatingTail;
        // The line gives way first, so the labels stay right after it and the buttons keep their place.
        _line.SetContentCompressionResistancePriority(100, NSLayoutConstraintOrientation.Horizontal);
        _line.SetContentHuggingPriorityForOrientation(240, NSLayoutConstraintOrientation.Horizontal);
        _tiles = WinoLayout.HStack(10);
        _tiles.Alignment = NSLayoutAttribute.CenterY;
        _tiles.SetClippingResistancePriority(700, NSLayoutConstraintOrientation.Horizontal);
        _tiles.SetHuggingPriority(750, NSLayoutConstraintOrientation.Horizontal);

        _translate = IconButton(WinoIconGlyph.Translate, Translator.WinoIntelligence_Translate);
        _translate.Activated += (_, _) => ToggleTranslate();
        _summarize = IconButton(WinoIconGlyph.TextDescription, Translator.WinoIntelligence_Summarize);
        _summarize.Activated += (_, _) => ToggleSummary();
        _chevron = IconButton(WinoIconGlyph.ChevronDown, Translator.WinoIntelligence_HeaderTitle);
        _chevron.Activated += (_, _) => ToggleExpanded();

        var spacer = WinoLayout.Spacer();
        spacer.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        var rowStack = _rowStack = WinoLayout.HStack(8, _sparkle, _deviceIcon, _lead, _leadStatus, _statusSpinner, _line, _tiles, spacer, _translate, _summarize, _chevron);
        rowStack.Alignment = NSLayoutAttribute.CenterY;
        rowStack.Distribution = NSStackViewDistribution.Fill;
        rowStack.DetachesHiddenViews = true;
        rowStack.SetCustomSpacing(10, _line);
        rowStack.SetCustomSpacing(2, _translate);
        rowStack.SetCustomSpacing(2, _summarize);
        // A narrow reader puts the line (two lines at most) and the labels under the first line, on the text edge.
        _lineBelow = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText, 2);
        _lineBelow.LineBreakMode = NSLineBreakMode.TruncatingTail;
        _lineBelow.SetContentCompressionResistancePriority(100, NSLayoutConstraintOrientation.Horizontal);
        _tilesBelow = WinoLayout.HStack(10);
        _tilesBelow.Alignment = NSLayoutAttribute.CenterY;
        _below = WinoLayout.VStack(4, _lineBelow, _tilesBelow);
        _below.Alignment = NSLayoutAttribute.Leading;
        _below.DetachesHiddenViews = true;
        _lineBelow.WidthAnchor.ConstraintLessThanOrEqualTo(_below.WidthAnchor).Active = true;
        _row = new ToggleRow(this);
        var rowColumn = WinoLayout.VStack(2, rowStack, _below);
        rowColumn.Alignment = NSLayoutAttribute.Leading;
        rowColumn.DetachesHiddenViews = true;
        rowStack.WidthAnchor.ConstraintEqualTo(rowColumn.WidthAnchor).Active = true;
        _below.LeadingAnchor.ConstraintEqualTo(rowColumn.LeadingAnchor, 22).Active = true;
        _below.TrailingAnchor.ConstraintEqualTo(rowColumn.TrailingAnchor, -8).Active = true;
        WinoLayout.Fill(rowColumn, _row, 4, 12, 4, 4);
        _row.HeightAnchor.ConstraintGreaterThanOrEqualTo(32).Active = true;

        _fullLine = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText, 0);
        _fullLine.Selectable = true;
        _deviceSource = WinoStyle.Label(string.Empty, WinoStyle.Caption, QuietText, 0);
        var deviceCopy = LinkButton(Translator.WinoIntelligence_Copy, WinoIconGlyph.Copy);
        deviceCopy.Activated += (_, _) => CopyRequested?.Invoke(this, _state.DeviceLineText);
        var deviceRemake = LinkButton(Translator.OnDeviceAi_MakeAgain, WinoIconGlyph.ArrowClockwise);
        deviceRemake.Activated += (_, _) => DeviceLineRemakeRequested?.Invoke(this, EventArgs.Empty);
        var deviceReport = LinkButton(Translator.OnDeviceAi_ReportProblem, WinoIconGlyph.None);
        deviceReport.Activated += (_, _) => DeviceLineReportRequested?.Invoke(this, EventArgs.Empty);
        _deviceDetails = WinoLayout.VStack(4, _deviceSource, WinoLayout.HStack(14, deviceCopy, deviceRemake, deviceReport));
        _deviceDetails.Alignment = NSLayoutAttribute.Leading;
        _facts = WinoLayout.VStack(2);
        _facts.Alignment = NSLayoutAttribute.Leading;

        // Summary form: busy, the text with Copy and Regenerate, or the failure with Try again.
        _summarySpinner = Spinner();
        var summaryCancel = LinkButton(Translator.Buttons_Cancel, WinoIconGlyph.None);
        summaryCancel.Activated += (_, _) => SummaryCancelRequested?.Invoke(this, EventArgs.Empty);
        _summaryBusy = WinoLayout.HStack(6, _summarySpinner, WinoStyle.Label(Translator.WinoIntelligence_Summarizing, WinoStyle.Body, QuietText), summaryCancel);
        _summaryBusy.Alignment = NSLayoutAttribute.CenterY;
        _summaryText = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText, 0);
        _summaryText.Selectable = true;
        _summaryCopy = LinkButton(Translator.WinoIntelligence_Copy, WinoIconGlyph.Copy);
        _summaryCopy.Activated += (_, _) => CopySummary();
        _summaryRegenerate = LinkButton(Translator.WinoIntelligence_Regenerate, WinoIconGlyph.ArrowClockwise);
        _summaryRegenerate.Activated += (_, _) => SummaryRequested?.Invoke(this, EventArgs.Empty);
        var summaryClose = LinkButton(Translator.WinoIntelligence_CloseSummary, WinoIconGlyph.Dismiss);
        summaryClose.Activated += (_, _) => { _summaryOpen = false; Sync(); };
        var summaryActions = WinoLayout.HStack(14, _summaryCopy, _summaryRegenerate, summaryClose);
        _summaryErrorText = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.Critical, 0);
        var summaryRetry = LinkButton(Translator.WinoIntelligence_RetryProcess, WinoIconGlyph.ArrowClockwise);
        summaryRetry.Activated += (_, _) => SummaryRequested?.Invoke(this, EventArgs.Empty);
        _summaryError = WinoLayout.HStack(8, _summaryErrorText, summaryRetry);
        _summaryError.Alignment = NSLayoutAttribute.FirstBaseline;
        var summaryHeading = WinoStyle.Label(Translator.WinoIntelligence_Summary, WinoStyle.CaptionStrong, QuietText);
        var summaryStack = WinoLayout.VStack(6, summaryHeading, _summaryBusy, _summaryText, _summaryError, summaryActions);
        summaryStack.Alignment = NSLayoutAttribute.Leading;
        _summaryText.WidthAnchor.ConstraintEqualTo(summaryStack.WidthAnchor).Active = true;
        _summaryPanel = summaryStack;
        WinoAccessibility.Label(_summaryPanel, Translator.WinoIntelligence_Summary);

        // Translation form: languages and Translate, busy with Cancel, the result with Show original and Remove, or the failure.
        _source = LanguagePicker(Translator.WinoIntelligence_SourceLanguage);
        _source.Activated += (_, _) => PickerChanged(_source, _sourceOptions, SourceLanguageChanged);
        _target = LanguagePicker(Translator.WinoIntelligence_TargetLanguage);
        _target.Activated += (_, _) => PickerChanged(_target, _targetOptions, TargetLanguageChanged);
        _translateRun = new NSButton { Title = Translator.WinoIntelligence_Translate, BezelStyle = NSBezelStyle.Rounded, ControlSize = NSControlSize.Small, TranslatesAutoresizingMaskIntoConstraints = false };
        _translateRun.Activated += (_, _) => TranslateRequested?.Invoke(this, EventArgs.Empty);
        var translateClose = LinkButton(Translator.WinoIntelligence_ClosePanel, WinoIconGlyph.Dismiss);
        translateClose.Activated += (_, _) => { _translateOpen = false; Sync(); };
        var pickers = WinoLayout.HStack(6, _source, new WinoIconView(WinoIconGlyph.ArrowRight, 11, QuietText), _target, _translateRun, translateClose);
        pickers.Alignment = NSLayoutAttribute.CenterY;
        _translateSpinner = Spinner();
        var translateCancel = LinkButton(Translator.Buttons_Cancel, WinoIconGlyph.None);
        translateCancel.Activated += (_, _) => TranslationCancelRequested?.Invoke(this, EventArgs.Empty);
        _translateBusy = WinoLayout.HStack(6, _translateSpinner, WinoStyle.Label(Translator.WinoIntelligence_Translating, WinoStyle.Body, QuietText), translateCancel);
        _translateBusy.Alignment = NSLayoutAttribute.CenterY;
        _translateResultText = WinoStyle.Label(string.Empty, WinoStyle.Body, QuietText);
        _translateToggle = LinkButton(Translator.WinoIntelligence_ShowOriginal, WinoIconGlyph.None);
        _translateToggle.Activated += (_, _) => TranslationToggleRequested?.Invoke(this, EventArgs.Empty);
        var translateRemove = LinkButton(Translator.WinoIntelligence_RemoveTranslation, WinoIconGlyph.Dismiss);
        translateRemove.Activated += (_, _) => TranslationRemoveRequested?.Invoke(this, EventArgs.Empty);
        _translateResult = WinoLayout.HStack(12, new WinoIconView(WinoIconGlyph.Translate, 12, QuietText), _translateResultText, _translateToggle, translateRemove);
        _translateResult.Alignment = NSLayoutAttribute.CenterY;
        _translateResult.SetCustomSpacing(6, _translateResult.ArrangedSubviews[0]);
        _translateErrorText = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.Critical, 0);
        var translateRetry = LinkButton(Translator.WinoIntelligence_RetryProcess, WinoIconGlyph.ArrowClockwise);
        translateRetry.Activated += (_, _) => TranslateRequested?.Invoke(this, EventArgs.Empty);
        _translateError = WinoLayout.HStack(8, _translateErrorText, translateRetry);
        _translateError.Alignment = NSLayoutAttribute.FirstBaseline;
        var translateHeading = WinoStyle.Label(Translator.WinoIntelligence_TranslateMessage, WinoStyle.CaptionStrong, QuietText);
        var translateStack = WinoLayout.VStack(6, translateHeading, pickers, _translateBusy, _translateResult, _translateError);
        translateStack.Alignment = NSLayoutAttribute.Leading;
        _translatePanel = translateStack;
        WinoAccessibility.Label(_translatePanel, Translator.WinoIntelligence_TranslateMessage);

        // The opened part starts on the row's text edge, after the sparkle.
        _body = WinoLayout.VStack(8, _fullLine, _deviceDetails, _facts, _translatePanel, _summaryPanel);
        _body.Alignment = NSLayoutAttribute.Leading;
        _body.DetachesHiddenViews = true;
        _body.EdgeInsets = new NSEdgeInsets(0, 34, 10, 12);
        foreach (var view in new NSView[] { _fullLine, _deviceDetails, _facts, _translatePanel, _summaryPanel })
            view.WidthAnchor.ConstraintEqualTo(_body.WidthAnchor, 1, -46).Active = true;

        var root = WinoLayout.VStack(0, _row, _body);
        root.DetachesHiddenViews = true;
        root.Alignment = NSLayoutAttribute.Leading;
        _row.WidthAnchor.ConstraintEqualTo(root.WidthAnchor).Active = true;
        _body.WidthAnchor.ConstraintEqualTo(root.WidthAnchor).Active = true;
        WinoLayout.Fill(root, this);
        Sync();
    }

    /// <summary>Translate and Summarize for the end of the To line, shown while the card has nothing else to show.</summary>
    public NSStackView CornerButtons { get; }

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

    /// <summary>The page shows the card (it may still be empty, then the corner holds its buttons).</summary>
    public bool HasContent { get; private set; }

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

    /// <summary>One line for the debug bridge.</summary>
    public string Dump()
        => $"content={HasContent} row={!_row.Hidden} narrow={_narrow} expanded={_expanded} lead=\"{_lead.Title}\" line=\"{_fullLine.StringValue}\" tiles={_tiles.ArrangedSubviews.Length + _tilesBelow.ArrangedSubviews.Length} " +
           $"facts={_facts.ArrangedSubviews.Length} translate={!_translate.Hidden} summarize={!_summarize.Hidden} chevron={!_chevron.Hidden} corner={!CornerButtons.Hidden} device={!_deviceIcon.Hidden} details={!_deviceDetails.Hidden}";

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

    private bool IsRowEmpty => !HasLead && _fullLine.StringValue.Length == 0 && _tiles.ArrangedSubviews.Length == 0 && _tilesBelow.ArrangedSubviews.Length == 0 && _state.StatusText.Length == 0;

    private bool HasLead => _state.HasSuggestions || _state.CanProcess;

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
            if (running) _statusSpinner.StartAnimation(this); else _statusSpinner.StopAnimation(this);

            // The icon says whose model wrote the line: Apple's for the device's, the sparkle for Wino Intelligence.
            var isDeviceLine = state.HasDeviceLine || state.ShowsDeviceProgress;
            _sparkle.Hidden = isDeviceLine;
            _deviceIcon.Hidden = !isDeviceLine;

            var rowEmpty = IsRowEmpty;
            var hasPanel = (_summaryOpen && state.CanSummarize) || (_translateOpen && state.CanTranslate) || state.Header.HasTranslationResult;
            HasContent = !rowEmpty || hasPanel;
            _row.Hidden = rowEmpty;
            _below.Hidden = !_narrow || (_lineBelow.Hidden && _tilesBelow.Hidden);

            // With an empty row the buttons go to the To line; the card then only carries an open form.
            PlaceButtons(rowEmpty);
            _translate.Hidden = !state.CanTranslate;
            _summarize.Hidden = !state.CanSummarize;
            _translate.State = _translateOpen && _expanded ? NSCellStateValue.On : NSCellStateValue.Off;
            _summarize.State = _summaryOpen && _expanded ? NSCellStateValue.On : NSCellStateValue.Off;
            CornerButtons.Hidden = !rowEmpty || (!state.CanTranslate && !state.CanSummarize);

            if (rowEmpty && hasPanel) _expanded = true;
            var expanded = _expanded && CanExpand;
            _chevron.Hidden = !CanExpand || rowEmpty;
            _chevron.Image = WinoIcons.Image(expanded ? WinoIconGlyph.ChevronUp : WinoIconGlyph.ChevronDown, 12, QuietText);
            _chevron.ToolTip = WinoIntelligenceHeaderText.ExpansionText(expanded);
            _row.AccessibilityLabel = state.IsIntelligenceVisible ? Translator.WinoIntelligence_HeaderTitle : Translator.MailSuggestion_Header;
            _row.AccessibilityValue = new NSString(WinoIntelligenceHeaderText.ExpansionText(expanded));
            _row.IsToggleEnabled = CanExpand;
            AccessibilityLabel = _row.AccessibilityLabel;

            _body.Hidden = !expanded;
            _fullLine.Hidden = !(expanded && _lineCut);
            _deviceDetails.Hidden = !(expanded && state.HasDeviceLine);
            _deviceSource.StringValue = state.DeviceLineSource;
            SyncFacts(state, expanded);
            SyncSummary(state, expanded);
            SyncTranslate(state, expanded);
            Hidden = !HasContent;
        }
        finally { _syncing = false; }
    }

    private void SyncLead(ReaderIntelligenceCardState state)
    {
        if (state.Primary is not null)
        {
            _lead.Hidden = state.IsLeadStatus;
            _leadStatus.Hidden = !state.IsLeadStatus;
            _leadStatusText.StringValue = state.LeadLabel;
            SetLink(_lead, state.LeadLabel, state.LeadGlyph, WinoStyle.Accent);
            _lead.ToolTip = state.LeadTooltip;
            return;
        }

        _leadStatus.Hidden = true;
        _lead.Hidden = !state.CanProcess;
        if (state.CanProcess)
        {
            var retry = state.Header.ProcessingState == WinoIntelligenceProcessingState.Failed;
            SetLink(_lead, WinoIntelligenceHeaderText.ProcessTitle(state.Header.ProcessingState), retry ? WinoIconGlyph.ArrowClockwise : WinoIconGlyph.None, WinoStyle.Accent);
            _lead.ToolTip = Translator.WinoIntelligence_ProcessAutomation;
        }
    }

    private void SyncLine(ReaderIntelligenceCardState state)
    {
        NSAttributedString text;
        string plain;
        if (state.HasSummary || state.HasDeviceLine)
        {
            plain = state.HasSummary ? state.Header.BriefingFactText : state.DeviceLineText;
            text = new NSAttributedString(plain, new NSStringAttributes { Font = WinoStyle.Body, ForegroundColor = WinoStyle.PrimaryText });
        }
        else if (state.Primary is { } primary && !state.IsLeadFact)
        {
            var parts = new NSMutableAttributedString();
            parts.Append(new NSAttributedString(primary.KindLabel + "  ", new NSStringAttributes { Font = WinoStyle.Body, ForegroundColor = QuietText }));
            parts.Append(new NSAttributedString(primary.Title, new NSStringAttributes { Font = WinoStyle.BodyMedium, ForegroundColor = WinoStyle.PrimaryText }));
            if (!string.IsNullOrWhiteSpace(primary.Location))
                parts.Append(new NSAttributedString("  " + primary.Location, new NSStringAttributes { Font = WinoStyle.Body, ForegroundColor = WinoStyle.TertiaryText }));
            text = parts;
            plain = parts.Value;
        }
        else
        {
            plain = state.StatusText;
            text = new NSAttributedString(plain, new NSStringAttributes { Font = WinoStyle.Body, ForegroundColor = QuietText });
        }

        var shown = _narrow ? _lineBelow : _line;
        var other = _narrow ? _line : _lineBelow;
        if (shown.StringValue != plain || !(shown.AttributedStringValue?.IsEqual(text) ?? false)) shown.AttributedStringValue = text;
        shown.Hidden = plain.Length == 0;
        shown.ToolTip = plain.Length == 0 ? null : plain;
        other.StringValue = string.Empty;
        other.Hidden = true;
        _fullLine.StringValue = plain;
    }

    private void SyncTiles(ReaderIntelligenceCardState state)
    {
        foreach (var stack in new[] { _tiles, _tilesBelow })
        {
            foreach (var view in stack.ArrangedSubviews)
            {
                stack.RemoveArrangedSubview(view);
                view.RemoveFromSuperview();
            }
            stack.Hidden = true;
        }
        if (!state.IsIntelligenceVisible) return;
        var target = _narrow ? _tilesBelow : _tiles;

        foreach (var tile in state.Header.Tiles)
        {
            var color = tile.IsWarning ? WinoStyle.Caution : WinoStyle.TertiaryText;
            var label = WinoStyle.Label(tile.Text, WinoStyle.Caption, tile.IsWarning ? WinoStyle.SecondaryText : WinoStyle.TertiaryText);
            var views = new List<NSView>(2);
            if (!string.IsNullOrWhiteSpace(tile.Glyph))
            {
                var glyph = new WinoIconView(WinoIconGlyph.None, 11, color) { Glyph = tile.Glyph };
                views.Add(glyph);
            }
            if (!tile.IsAlwaysIconOnly) views.Add(label);
            label.SetContentCompressionResistancePriority(700, NSLayoutConstraintOrientation.Horizontal);
            var item = WinoLayout.HStack(4, [.. views]);
            item.Alignment = NSLayoutAttribute.CenterY;
            item.SetClippingResistancePriority(700, NSLayoutConstraintOrientation.Horizontal);
            item.ToolTip = tile.AccessibleText;
            item.AccessibilityElement = true;
            item.AccessibilityRole = NSAccessibilityRoles.StaticTextRole;
            item.AccessibilityLabel = string.IsNullOrWhiteSpace(tile.AccessibleText) ? tile.Text : tile.AccessibleText;
            foreach (var view in views) view.AccessibilityElement = false;
            target.AddArrangedSubview(item);
        }
        target.Hidden = target.ArrangedSubviews.Length == 0;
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

    private NSView FactRow(MailSuggestionViewModel suggestion, IReadOnlyList<MailSuggestionAction> actions)
    {
        var icon = new WinoIconView(suggestion.Glyph, 12, QuietText) { AccessibilityElement = false };
        var kind = WinoStyle.Label(suggestion.KindLabel, WinoStyle.Body, QuietText);
        var value = WinoStyle.Label(suggestion.Title, WinoStyle.BodyMedium, WinoStyle.PrimaryText);
        value.LineBreakMode = NSLineBreakMode.TruncatingTail;
        value.SetContentCompressionResistancePriority(220, NSLayoutConstraintOrientation.Horizontal);
        var views = new List<NSView> { icon, kind, value };
        if (!string.IsNullOrWhiteSpace(suggestion.Location))
        {
            var place = WinoStyle.Label(suggestion.Location, WinoStyle.Body, WinoStyle.TertiaryText);
            place.LineBreakMode = NSLineBreakMode.TruncatingTail;
            place.SetContentCompressionResistancePriority(210, NSLayoutConstraintOrientation.Horizontal);
            views.Add(place);
        }
        foreach (var action in actions)
        {
            var done = suggestion.IsChecked && (action.Kind == MailSuggestionActionKind.Copy || suggestion.DoneText is not null);
            var label = done ? suggestion.DoneText ?? Translator.MailSuggestion_Copied : action.Label;
            var button = LinkButton(label, done ? WinoIconGlyph.Checkmark : action.Glyph);
            button.ToolTip = suggestion.SourceText;
            WinoAccessibility.Label(button, $"{label}, {suggestion.AccessibleName}");
            button.Activated += (_, _) => ActionInvoked?.Invoke(this, action);
            views.Add(button);
        }
        var row = WinoLayout.HStack(6, [.. views]);
        row.Alignment = NSLayoutAttribute.CenterY;
        row.SetCustomSpacing(12, value);
        row.HeightAnchor.ConstraintGreaterThanOrEqualTo(24).Active = true;
        row.ToolTip = suggestion.SourceText;
        row.Menu = ActionsMenu(actions);
        return row;
    }

    private NSMenu ActionsMenu(IReadOnlyList<MailSuggestionAction> actions)
    {
        var menu = new NSMenu { AutoEnablesItems = false };
        foreach (var action in actions)
            menu.AddItem(new NSMenuItem(action.Label, (_, _) => ActionInvoked?.Invoke(this, action)) { Image = WinoIcons.Image(action.Glyph, 14) });
        return menu;
    }

    private void SyncSummary(ReaderIntelligenceCardState state, bool expanded)
    {
        var open = expanded && _summaryOpen && state.CanSummarize;
        _summaryPanel.Hidden = !open;
        var busy = state.Header.SummaryState == WinoIntelligenceFeatureState.Busy;
        _summaryBusy.Hidden = !busy;
        if (open && busy) _summarySpinner.StartAnimation(this); else _summarySpinner.StopAnimation(this);
        var done = state.Header.SummaryState == WinoIntelligenceFeatureState.Done && !string.IsNullOrWhiteSpace(state.Header.SummaryText);
        _summaryText.StringValue = state.Header.SummaryText ?? string.Empty;
        _summaryText.Hidden = !done;
        _summaryCopy.Hidden = !done;
        _summaryRegenerate.Hidden = !done;
        var failed = !busy && !done && !string.IsNullOrEmpty(state.SummaryErrorText);
        _summaryErrorText.StringValue = state.SummaryErrorText;
        _summaryError.Hidden = !failed;
    }

    private void SyncTranslate(ReaderIntelligenceCardState state, bool expanded)
    {
        var header = state.Header;
        var open = expanded && (_translateOpen || header.HasTranslationResult) && state.CanTranslate;
        _translatePanel.Hidden = !open;
        _translateBusy.Hidden = !header.IsTranslationBusy;
        if (open && header.IsTranslationBusy) _translateSpinner.StartAnimation(this); else _translateSpinner.StopAnimation(this);
        var hasResult = header.HasTranslationResult && !header.IsTranslationBusy;
        _translateResult.Hidden = !hasResult;
        _translateResultText.StringValue = header.IsTranslationApplied
            ? string.Format(CultureInfo.CurrentCulture, Translator.WinoIntelligence_TranslatedFromFormat, state.TranslatedFromLanguage)
            : Translator.WinoIntelligence_OriginalShown;
        SetLink(_translateToggle, header.IsTranslationApplied ? Translator.WinoIntelligence_ShowOriginal : Translator.WinoIntelligence_ShowTranslation, WinoIconGlyph.None, WinoStyle.Accent);
        _translateErrorText.StringValue = state.TranslationErrorText;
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
        _rowStack.InsertArrangedSubview(_translate, index);
        _rowStack.InsertArrangedSubview(_summarize, index + 1);
        _rowStack.SetCustomSpacing(2, _translate);
        _rowStack.SetCustomSpacing(2, _summarize);
    }

    private void RebuildLanguages()
    {
        var languages = _state.Header.Languages;
        _sourceOptions = [.. languages];
        _targetOptions = [.. languages.Where(static language => language.Code.Length > 0)];
        _source.RemoveAllItems();
        _source.AddItems([.. _sourceOptions.Select(static language => language.Label)]);
        _target.RemoveAllItems();
        _target.AddItems([.. _targetOptions.Select(static language => language.Label)]);
    }

    private static void Select(NSPopUpButton picker, WinoIntelligenceLanguageOption[] options, string code)
    {
        var index = WinoIntelligenceHeaderViewState.LanguageIndex(options, code);
        if (index >= 0 && picker.IndexOfSelectedItem != index) picker.SelectItem(index);
    }

    private void PickerChanged(NSPopUpButton picker, WinoIntelligenceLanguageOption[] options, EventHandler<string>? changed)
    {
        if (_syncing) return;
        var index = (int)picker.IndexOfSelectedItem;
        if (index >= 0 && index < options.Length) changed?.Invoke(this, options[index].Code);
    }

    private void CopySummary()
    {
        if (!string.IsNullOrWhiteSpace(_state.Header.SummaryText)) CopyRequested?.Invoke(this, _state.Header.SummaryText);
    }

    public override void Layout()
    {
        base.Layout();
        var narrow = Bounds.Width > 0 && Bounds.Width <= NarrowWidth;
        // The opened part repeats the line when the row cut it (two lines when narrow).
        var cut = narrow
            ? !_lineBelow.Hidden && _lineBelow.Frame.Width > 0 && _lineBelow.AttributedStringValue.Size.Width > 2 * _lineBelow.Frame.Width
            : !_line.Hidden && _line.Frame.Width > 0 && _line.AttributedStringValue.Size.Width > _line.Frame.Width + 0.5;
        if (cut == _lineCut && narrow == _narrow) return;
        _lineCut = cut;
        _narrow = narrow;
        BeginInvokeOnMainThread(Sync);
    }

    private static NSButton LinkButton(string title, WinoIconGlyph glyph)
    {
        var button = new NSButton { Bordered = false, TranslatesAutoresizingMaskIntoConstraints = false };
        button.SetButtonType(NSButtonType.MomentaryChange);
        SetLink(button, title, glyph, WinoStyle.Accent);
        button.SetContentCompressionResistancePriority(760, NSLayoutConstraintOrientation.Horizontal);
        button.SetContentHuggingPriorityForOrientation(760, NSLayoutConstraintOrientation.Horizontal);
        return button;
    }

    private static void SetLink(NSButton button, string title, WinoIconGlyph glyph, NSColor color)
    {
        button.AttributedTitle = new NSAttributedString(title, new NSStringAttributes { ForegroundColor = color, Font = WinoStyle.Body });
        button.Image = glyph == WinoIconGlyph.None ? null : WinoIcons.Image(glyph, 12, color);
        button.ImagePosition = glyph == WinoIconGlyph.None ? NSCellImagePosition.NoImage : NSCellImagePosition.ImageLeading;
        WinoAccessibility.Label(button, title);
    }

    private static NSButton IconButton(WinoIconGlyph glyph, string label)
    {
        var button = new NSButton
        {
            Title = string.Empty,
            BezelStyle = NSBezelStyle.Recessed,
            Image = WinoIcons.Image(glyph, 13, QuietText, label),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ToolTip = label,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        button.SetButtonType(NSButtonType.PushOnPushOff);
        button.ShowsBorderOnlyWhileMouseInside = false;
        button.Bordered = false;
        WinoAccessibility.Label(button, label);
        WinoLayout.Size(button, 26, 24);
        button.SetContentHuggingPriorityForOrientation(760, NSLayoutConstraintOrientation.Horizontal);
        return button;
    }

    private static NSProgressIndicator Spinner() => new()
    {
        Style = NSProgressIndicatorStyle.Spinning,
        ControlSize = NSControlSize.Small,
        Indeterminate = true,
        IsDisplayedWhenStopped = false,
        TranslatesAutoresizingMaskIntoConstraints = false
    };

    private static NSPopUpButton LanguagePicker(string label)
    {
        var picker = new NSPopUpButton { ControlSize = NSControlSize.Small, Font = NSFont.SystemFontOfSize(NSFont.SmallSystemFontSize), ToolTip = label, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoAccessibility.Label(picker, label);
        picker.WidthAnchor.ConstraintGreaterThanOrEqualTo(96).Active = true;
        picker.SetContentCompressionResistancePriority(230, NSLayoutConstraintOrientation.Horizontal);
        return picker;
    }

    /// <summary>
    /// The row: a click anywhere outside its buttons opens or closes the card, and it is one button for VoiceOver and
    /// the keyboard (Space and Return toggle it when keyboard navigation is on).
    /// </summary>
    private sealed class ToggleRow : NSView
    {
        private readonly ReaderIntelligenceCard _owner;

        public ToggleRow(ReaderIntelligenceCard owner)
        {
            _owner = owner;
            TranslatesAutoresizingMaskIntoConstraints = false;
            AccessibilityElement = true;
            AccessibilityRole = NSAccessibilityRoles.DisclosureTriangleRole;
        }

        public bool IsToggleEnabled { get; set; }

        public override NSView? HitTest(CGPoint point)
        {
            var hit = base.HitTest(point);
            for (var view = hit; view is not null && view != this; view = view.Superview)
                if (view is NSControl { Enabled: true } and not NSTextField) return hit;
            return hit is null ? null : this;
        }

        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

        public override bool AcceptsFirstResponder() => IsToggleEnabled && NSApplication.SharedApplication.FullKeyboardAccessEnabled;

        public override void MouseUp(NSEvent theEvent)
        {
            var point = ConvertPointFromView(theEvent.LocationInWindow, null);
            if (Bounds.Contains(point)) _owner.ToggleExpanded();
        }

        public override void MouseDown(NSEvent theEvent) { }

        public override void KeyDown(NSEvent theEvent)
        {
            if (theEvent.CharactersIgnoringModifiers is " " or "\r") { _owner.ToggleExpanded(); return; }
            base.KeyDown(theEvent);
        }

        public override bool AccessibilityPerformPress()
        {
            _owner.ToggleExpanded();
            return true;
        }
    }
}
