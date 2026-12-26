using System;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Wino.Mail.Controls.Core.IntelligenceTileBar;
using Wino.Mail.Controls.IntelligenceProgressRing;
using Wino.Mail.Controls.IntelligenceTileBar;
using WinRT;

namespace Wino.Mail.Controls.IntelligenceHeader;

/// <summary>
/// The reader's compact card. Closed it is one borderless row: the lead action, the summary or what was found, the
/// first labels, the Translate and Summarize buttons and the chevron. The whole row is one button that opens the
/// rest; with nothing more to show it has no chevron and does not react.
/// </summary>
public sealed partial class WinoIntelligenceHeader
{
    private const string PartCompactRowName = "PART_CompactRow";
    private const string PartCompactToggleButtonName = "PART_CompactToggleButton";
    private const string PartCompactSummaryTextBlockName = "PART_CompactSummaryTextBlock";
    private const string PartCompactSuggestionLineName = "PART_CompactSuggestionLine";
    private const string PartCompactKindTextBlockName = "PART_CompactKindTextBlock";
    private const string PartCompactValueTextBlockName = "PART_CompactValueTextBlock";
    private const string PartCompactStatusPanelName = "PART_CompactStatusPanel";
    private const string PartCompactStatusRingName = "PART_CompactStatusRing";
    private const string PartCompactStatusTextBlockName = "PART_CompactStatusTextBlock";
    private const string PartCompactTileBarName = "PART_CompactTileBar";
    private const string PartCompactLineGridName = "PART_CompactLineGrid";
    private const string PartCompactLineHostName = "PART_CompactLineHost";
    private const string PartCompactLeadHostName = "PART_CompactLeadHost";
    private const string PartCompactLeadPresenterName = "PART_CompactLeadPresenter";
    private const string PartCompactToolsPanelName = "PART_CompactToolsPanel";
    private const string PartCompactProcessButtonName = "PART_CompactProcessButton";
    private const string PartCompactTranslateButtonName = "PART_CompactTranslateButton";
    private const string PartCompactSummarizeButtonName = "PART_CompactSummarizeButton";
    private const string PartCompactChevronHostName = "PART_CompactChevronHost";
    private const string PartCompactChevronIconName = "PART_CompactChevronIcon";
    private const string PartBodyFeatureHostName = "PART_BodyFeatureHost";
    private const string PartExpandedActionsPresenterName = "PART_ExpandedActionsPresenter";

    /// <summary>At this width and below the line and the labels move under the lead action, the buttons and the chevron.</summary>
    private const double NarrowWidth = 540;

    // The first and the last ink of the row and of the opened part sit 12 px inside the card's 1 px border, 13 px from
    // its outer edge, as the mail header's text does. Items are 28 px high in a 32 px row, the 18 px line sits 7 px
    // from the top, and items on the line are 10 px apart. The chevron takes the last 28 px, its glyph ending on the inset.
    private const double CompactRowInset = 12;
    private const double CompactItemGap = 10;

    // The row starts with a 16 px sparkle on the inset; the row's first item, a wrapped line and the opened part all
    // start 8 px after it, so every row of the card shares one text edge.
    private const double CompactContentInset = CompactRowInset + 16 + 8;
    private const double CompactFirstLineHeight = 32;
    private const double CompactLineTop = 7;
    private const double CompactChevronWidth = 28;
    private const double CompactRightInset = 4;
    private const double CompactBelowGap = 3;

    // The opened part starts at the row's text edge, after the sparkle.
    private static readonly Thickness CompactBodyPadding = new(CompactContentInset, 1, CompactRowInset, 2);

    private FrameworkElement? _compactRow;
    private WinoIntelligenceRowToggleButton? _compactToggleButton;
    private TextBlock? _compactSummaryTextBlock;
    private FrameworkElement? _compactSuggestionLine;
    private TextBlock? _compactKindTextBlock;
    private TextBlock? _compactValueTextBlock;
    private FrameworkElement? _compactStatusPanel;
    private WinoIntelligenceProgressRing? _compactStatusRing;
    private TextBlock? _compactStatusTextBlock;
    private WinoMailIntelligenceTileBar? _compactTileBar;
    private Grid? _compactLineGrid;
    private FrameworkElement? _compactLineHost;
    private FrameworkElement? _compactLeadHost;
    private ContentPresenter? _compactLeadPresenter;
    private FrameworkElement? _compactToolsPanel;
    private ButtonBase? _compactProcessButton;
    private Button? _compactTranslateButton;
    private Button? _compactSummarizeButton;
    private FrameworkElement? _compactChevronHost;
    private FrameworkElement? _compactChevronIcon;
    private TextBlock? _compactDetailTextBlock;
    private TextBlock? _compactFullLineTextBlock;
    private FrameworkElement? _compactSparkle;
    private FrameworkElement? _compactChip;
    private ContentPresenter? _deviceLineDetailsPresenter;
    private FrameworkElement? _bodyFeatureHost;
    private ContentPresenter? _expandedActionsPresenter;
    private WinoIntelligenceTile[] _compactRowTiles = [];
    private bool _isLineStacked;
    private bool _isNarrow;
    private bool _isLineCut;

    /// <summary>Lays the header out as the reader's compact card.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsCompact { get; set; }

    /// <summary>False when Wino Intelligence is off for this message; the card then carries only the host's suggestions.</summary>
    [GeneratedDependencyProperty(DefaultValue = true)]
    public partial bool IsIntelligenceVisible { get; set; }

    /// <summary>The host shows suggestions in <see cref="ExpandedActions"/>.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool HasHostActions { get; set; }

    /// <summary>The host shows its main action in <see cref="HeaderActions"/>.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool HasPrimaryAction { get; set; }

    /// <summary>What the line names when there is no summary, such as "Meeting".</summary>
    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string LineKindText { get; set; }

    /// <summary>The detail next to <see cref="LineKindText"/>, such as "Thu, Jan 7, 3:00 PM".</summary>
    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string LineValueText { get; set; }

    /// <summary>A quieter detail after <see cref="LineValueText"/>, such as the meeting's place.</summary>
    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string LineDetailText { get; set; }

    /// <summary>The accessible name of the card while Wino Intelligence is off.</summary>
    [GeneratedDependencyProperty(DefaultValue = "Suggestions")]
    public partial string HostActionsTitle { get; set; }

    /// <summary>A summary the device's own model made. It shows only while Wino Intelligence has no line for the message.</summary>
    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string DeviceLineText { get; set; }

    /// <summary>The device's model is making <see cref="DeviceLineText"/>.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsDeviceLineBusy { get; set; }

    /// <summary>The host's content under an opened <see cref="DeviceLineText"/>: who made it and what can be done with it.</summary>
    [GeneratedDependencyProperty]
    public partial object? DeviceLineDetails { get; set; }

    /// <summary>The host's suggestions, shown in the opened card after the labels.</summary>
    [GeneratedDependencyProperty]
    public partial object? ExpandedActions { get; set; }

    partial void OnIsCompactChanged(bool newValue) => OnStatePropertyChanged(this, IsCompactProperty);
    partial void OnIsIntelligenceVisibleChanged(bool newValue) => OnStatePropertyChanged(this, IsIntelligenceVisibleProperty);
    partial void OnHasHostActionsChanged(bool newValue) => OnStatePropertyChanged(this, HasHostActionsProperty);
    partial void OnHasPrimaryActionChanged(bool newValue) => OnStatePropertyChanged(this, HasPrimaryActionProperty);
    partial void OnLineKindTextChanged(string newValue) => OnStatePropertyChanged(this, LineKindTextProperty);
    partial void OnLineDetailTextChanged(string newValue) => OnStatePropertyChanged(this, LineDetailTextProperty);
    partial void OnLineValueTextChanged(string newValue) => OnStatePropertyChanged(this, LineValueTextProperty);
    partial void OnHostActionsTitleChanged(string newValue) => OnStatePropertyChanged(this, HostActionsTitleProperty);
    partial void OnDeviceLineTextChanged(string newValue) => OnStatePropertyChanged(this, DeviceLineTextProperty);
    partial void OnIsDeviceLineBusyChanged(bool newValue) => OnStatePropertyChanged(this, IsDeviceLineBusyProperty);
    partial void OnDeviceLineDetailsChanged(object? newValue) => OnStatePropertyChanged(this, DeviceLineDetailsProperty);
    partial void OnExpandedActionsChanged(object? newValue) => OnStatePropertyChanged(this, ExpandedActionsProperty);

    private bool IsCompactCard => IsCompact && !HasHostContent;

    /// <summary>Wino Intelligence parts may be shown. Outside the compact card the host hides the whole header instead.</summary>
    private bool IsIntelligenceOn => !IsCompactCard || IsIntelligenceVisible;

    private bool HasLineSuggestion => IsCompactCard && !string.IsNullOrWhiteSpace(LineValueText);

    private bool HasCompactBriefing => IsIntelligenceOn && HasInsights && !string.IsNullOrWhiteSpace(BriefingFactText);

    private bool HasDeviceLine => IsCompactCard && !HasCompactBriefing && !string.IsNullOrWhiteSpace(DeviceLineText);

    /// <summary>A suggestion keeps the line until the summary is there.</summary>
    private bool ShowsDeviceProgress => IsCompactCard && IsDeviceLineBusy && !HasCompactBriefing && !HasDeviceLine && !HasLineSuggestion;

    private string SummaryLineText => HasCompactBriefing ? BriefingFactText : HasDeviceLine ? DeviceLineText : string.Empty;

    private bool HasLead => IsCompactCard && HasPrimaryAction && HeaderActions is not null;

    /// <summary>The row starts with a button: the lead action, or Process while the message is not processed.</summary>
    private bool HasLeadArea => HasLead || (IsCompactCard && CanRequestProcessing);

    private bool HasBodyFeature => HasInsights && (IsSuggestedRepliesAvailable || IsFindSimilarMailAvailable);

    /// <summary>The opened part would show something the row does not: a cut summary, a fact or a feature.</summary>
    private bool CanExpandCompact => HasHostActions || _isLineCut || HasDeviceLine
        || (HasInsights && (NeedsReply || !string.IsNullOrWhiteSpace(DeadlineText)))
        || HasBodyFeature;

    [DynamicWindowsRuntimeCast(typeof(TextBlock))]
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    [DynamicWindowsRuntimeCast(typeof(Grid))]
    [DynamicWindowsRuntimeCast(typeof(ContentPresenter))]
    [DynamicWindowsRuntimeCast(typeof(Button))]
    [DynamicWindowsRuntimeCast(typeof(ButtonBase))]
    [DynamicWindowsRuntimeCast(typeof(WinoIntelligenceProgressRing))]
    [DynamicWindowsRuntimeCast(typeof(WinoMailIntelligenceTileBar))]
    private void GetCompactTemplateParts()
    {
        _compactRow = GetTemplateChild(PartCompactRowName) as FrameworkElement;
        _compactToggleButton = GetTemplateChild(PartCompactToggleButtonName) as WinoIntelligenceRowToggleButton;
        _compactLineGrid = GetTemplateChild(PartCompactLineGridName) as Grid;
        _compactLineHost = GetTemplateChild(PartCompactLineHostName) as FrameworkElement;
        _compactSummaryTextBlock = GetTemplateChild(PartCompactSummaryTextBlockName) as TextBlock;
        _compactSuggestionLine = GetTemplateChild(PartCompactSuggestionLineName) as FrameworkElement;
        _compactKindTextBlock = GetTemplateChild(PartCompactKindTextBlockName) as TextBlock;
        _compactValueTextBlock = GetTemplateChild(PartCompactValueTextBlockName) as TextBlock;
        _compactStatusPanel = GetTemplateChild(PartCompactStatusPanelName) as FrameworkElement;
        _compactStatusRing = GetTemplateChild(PartCompactStatusRingName) as WinoIntelligenceProgressRing;
        _compactStatusTextBlock = GetTemplateChild(PartCompactStatusTextBlockName) as TextBlock;
        _compactTileBar = GetTemplateChild(PartCompactTileBarName) as WinoMailIntelligenceTileBar;
        _compactLeadHost = GetTemplateChild(PartCompactLeadHostName) as FrameworkElement;
        _compactLeadPresenter = GetTemplateChild(PartCompactLeadPresenterName) as ContentPresenter;
        _compactToolsPanel = GetTemplateChild(PartCompactToolsPanelName) as FrameworkElement;
        _compactProcessButton = GetTemplateChild(PartCompactProcessButtonName) as ButtonBase;
        _compactTranslateButton = GetTemplateChild(PartCompactTranslateButtonName) as Button;
        _compactSummarizeButton = GetTemplateChild(PartCompactSummarizeButtonName) as Button;
        _compactChevronHost = GetTemplateChild(PartCompactChevronHostName) as FrameworkElement;
        _compactChevronIcon = GetTemplateChild(PartCompactChevronIconName) as FrameworkElement;
        _compactDetailTextBlock = GetTemplateChild("PART_CompactDetailTextBlock") as TextBlock;
        _compactFullLineTextBlock = GetTemplateChild("PART_CompactFullLineTextBlock") as TextBlock;
        _compactSparkle = GetTemplateChild("PART_CompactSparkle") as FrameworkElement;
        _compactChip = GetTemplateChild("PART_CompactChip") as FrameworkElement;
        _deviceLineDetailsPresenter = GetTemplateChild("PART_DeviceLineDetailsPresenter") as ContentPresenter;
        _bodyFeatureHost = GetTemplateChild(PartBodyFeatureHostName) as FrameworkElement;
        _expandedActionsPresenter = GetTemplateChild(PartExpandedActionsPresenterName) as ContentPresenter;
        _compactRowTiles = [];
        _isLineCut = false;
        _isLineStacked = false;
        RememberToolsPlace();
    }

    private void AttachCompactHandlers()
    {
        if (_compactToggleButton is not null)
        {
            _compactToggleButton.Click += OnHeaderToggleClicked;
            _compactToggleButton.ExpandRequested = OnCompactExpandRequested;
            _compactToggleButton.SizeChanged += OnCompactRowPartSizeChanged;
        }
        if (_compactProcessButton is not null) _compactProcessButton.Click += OnProcessClicked;
        if (_compactSummaryTextBlock is not null) _compactSummaryTextBlock.IsTextTrimmedChanged += OnCompactLineTrimmedChanged;
        if (_compactValueTextBlock is not null) _compactValueTextBlock.IsTextTrimmedChanged += OnCompactLineTrimmedChanged;
        if (_compactLeadHost is not null) _compactLeadHost.SizeChanged += OnCompactRowPartSizeChanged;
        if (_compactToolsPanel is not null)
        {
            _compactToolsPanel.SizeChanged += OnCompactRowPartSizeChanged;
            _compactToolsPanel.KeyDown += OnCompactToolsKeyDown;
        }
        if (_compactTileBar is not null) _compactTileBar.SizeChanged += OnCompactRowPartSizeChanged;
        if (_compactChevronIcon is not null) _compactChevronIcon.SizeChanged += OnChevronSizeChanged;
        if (_compactToggleButton is not null)
        {
            _compactToggleButton.PointerEntered += OnCompactTogglePointerEntered;
            _compactToggleButton.PointerExited += OnCompactTogglePointerLeft;
            _compactToggleButton.PointerCanceled += OnCompactTogglePointerLeft;
            _compactToggleButton.PointerCaptureLost += OnCompactTogglePointerLeft;
        }
        SizeChanged += OnCompactSizeChanged;
    }

    private void DetachCompactHandlers()
    {
        if (_compactToggleButton is not null)
        {
            _compactToggleButton.Click -= OnHeaderToggleClicked;
            _compactToggleButton.ExpandRequested = null;
            _compactToggleButton.SizeChanged -= OnCompactRowPartSizeChanged;
        }
        if (_compactProcessButton is not null) _compactProcessButton.Click -= OnProcessClicked;
        if (_compactSummaryTextBlock is not null) _compactSummaryTextBlock.IsTextTrimmedChanged -= OnCompactLineTrimmedChanged;
        if (_compactValueTextBlock is not null) _compactValueTextBlock.IsTextTrimmedChanged -= OnCompactLineTrimmedChanged;
        if (_compactLeadHost is not null) _compactLeadHost.SizeChanged -= OnCompactRowPartSizeChanged;
        if (_compactToolsPanel is not null)
        {
            _compactToolsPanel.SizeChanged -= OnCompactRowPartSizeChanged;
            _compactToolsPanel.KeyDown -= OnCompactToolsKeyDown;
        }
        if (_compactTileBar is not null) _compactTileBar.SizeChanged -= OnCompactRowPartSizeChanged;
        if (_compactChevronIcon is not null) _compactChevronIcon.SizeChanged -= OnChevronSizeChanged;
        if (_compactToggleButton is not null)
        {
            _compactToggleButton.PointerEntered -= OnCompactTogglePointerEntered;
            _compactToggleButton.PointerExited -= OnCompactTogglePointerLeft;
            _compactToggleButton.PointerCanceled -= OnCompactTogglePointerLeft;
            _compactToggleButton.PointerCaptureLost -= OnCompactTogglePointerLeft;
        }
        SizeChanged -= OnCompactSizeChanged;
    }

    private void OnCompactExpandRequested(bool expand)
    {
        if (CanExpand) IsExpanded = expand;
    }

    private void OnCompactSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var isNarrow = e.NewSize.Width <= NarrowWidth;
        if (isNarrow == _isNarrow) return;
        _isNarrow = isNarrow;
        SyncCompactVisuals();
    }

    private void OnCompactRowPartSizeChanged(object sender, SizeChangedEventArgs e) => SyncCompactInsets();

    private void OnCompactLineTrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args)
    {
        if (!IsCompactCard) return;

        var isCut = (_compactSummaryTextBlock?.Visibility == Visibility.Visible && _compactSummaryTextBlock.IsTextTrimmed)
            || (_compactSuggestionLine?.Visibility == Visibility.Visible && _compactValueTextBlock?.IsTextTrimmed == true);
        if (isCut == _isLineCut) return;

        _isLineCut = isCut;
        SyncHeaderVisuals();
        SyncCompactVisuals();
    }

    /// <summary>Hands <see cref="HeaderActions"/> to the presenter of the current layout; an element has one parent.</summary>
    private void SyncHeaderActionsHost()
    {
        var compact = IsCompactCard;
        var leaving = compact ? _headerActionsPresenter : _compactLeadPresenter;
        var target = compact ? _compactLeadPresenter : _headerActionsPresenter;
        if (leaving is not null && leaving.Content is not null) leaving.Content = null;
        if (target is not null && !ReferenceEquals(target.Content, HeaderActions)) target.Content = HeaderActions;
    }

    /// <summary>Applies the compact card's layout; the other headers keep the template's.</summary>
    [DynamicWindowsRuntimeCast(typeof(Border))]
    private void SyncCompactVisuals()
    {
        var compact = IsCompactCard;
        if (_headerRow is not null) _headerRow.Visibility = ToVisibility(!compact);
        if (_compactRow is not null) _compactRow.Visibility = ToVisibility(compact);
        if (!compact)
        {
            if (_compactStatusRing is not null) _compactStatusRing.IsActive = false;
            PlaceCompactTools(false);
            if (_layoutRoot is not null) _layoutRoot.Visibility = Visibility.Visible;
            return;
        }

        if (_bodyRoot is Border body) body.Padding = CompactBodyPadding;

        var expanded = IsExpanded && CanExpand;
        var showSummary = HasCompactBriefing || HasDeviceLine;
        var showSuggestion = !showSummary && HasLineSuggestion;
        var status = ShowsDeviceProgress ? SummarizingText
            : !showSummary && !showSuggestion && IsIntelligenceVisible ? ResolveSubtitleText()
            : string.Empty;
        var isStatusRunning = ShowsDeviceProgress || IsProcessingRunning;
        var showStatus = !string.IsNullOrWhiteSpace(status);

        var rowEmpty = ResolveRowEmpty(showSummary, showSuggestion, showStatus);
        if (_compactRow is not null) _compactRow.Visibility = ToVisibility(!rowEmpty);
        PlaceCompactTools(rowEmpty);
        SyncCompactChrome(!rowEmpty);

        // A narrow reader puts the line on its own: under the first line when the row starts with a button, otherwise
        // wrapping on the first line itself. The labels then go under the line. Opening the card never changes the row:
        // a cut line is shown whole in the opened part instead.
        var wraps = _isNarrow;
        _isLineStacked = wraps && HasLeadArea;
        var wrapping = _isNarrow ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap;
        var maxLines = _isNarrow ? 2 : 1;
        var trimming = TextTrimming.CharacterEllipsis;

        if (_compactSummaryTextBlock is not null)
        {
            _compactSummaryTextBlock.Text = SummaryLineText;
            _compactSummaryTextBlock.Visibility = ToVisibility(showSummary);
            _compactSummaryTextBlock.TextWrapping = wrapping;
            _compactSummaryTextBlock.MaxLines = maxLines;
            _compactSummaryTextBlock.TextTrimming = trimming;
        }
        if (_compactSuggestionLine is not null) _compactSuggestionLine.Visibility = ToVisibility(showSuggestion);
        if (_compactKindTextBlock is not null)
        {
            _compactKindTextBlock.Text = LineKindText;
            _compactKindTextBlock.Visibility = ToVisibility(!string.IsNullOrWhiteSpace(LineKindText));
        }
        if (_compactValueTextBlock is not null)
        {
            _compactValueTextBlock.Text = LineValueText;
            _compactValueTextBlock.TextTrimming = trimming;
        }
        if (_compactDetailTextBlock is not null)
        {
            _compactDetailTextBlock.Text = LineDetailText;
            _compactDetailTextBlock.Visibility = ToVisibility(!string.IsNullOrWhiteSpace(LineDetailText) && !_isNarrow);
        }
        if (_compactFullLineTextBlock is not null)
        {
            var showFullLine = _isLineCut && (showSummary || showSuggestion);
            _compactFullLineTextBlock.Text = !showFullLine ? string.Empty
                : showSummary ? SummaryLineText
                : string.Join("  ", new[] { LineKindText, LineValueText, LineDetailText }.Where(static x => !string.IsNullOrWhiteSpace(x)));
            _compactFullLineTextBlock.Visibility = ToVisibility(showFullLine);
        }
        if (_compactStatusPanel is not null) _compactStatusPanel.Visibility = ToVisibility(showStatus);
        if (_compactStatusTextBlock is not null) _compactStatusTextBlock.Text = status;
        if (_compactStatusRing is not null)
        {
            _compactStatusRing.IsActive = showStatus && isStatusRunning;
            _compactStatusRing.Visibility = ToVisibility(showStatus && isStatusRunning);
        }

        // The icon says whose model wrote the line: the chip for this PC's, the sparkle for Wino Intelligence.
        var showChip = HasDeviceLine || ShowsDeviceProgress;
        if (_compactSparkle is not null) _compactSparkle.Visibility = ToVisibility(!showChip);
        if (_compactChip is not null) _compactChip.Visibility = ToVisibility(showChip);
        if (_deviceLineDetailsPresenter is not null) _deviceLineDetailsPresenter.Visibility = ToVisibility(HasDeviceLine && DeviceLineDetails is not null);

        SyncCompactRowTiles();
        PlaceCompactLine(wraps, showSummary || showSuggestion || showStatus);

        if (_compactLeadHost is not null) _compactLeadHost.Visibility = ToVisibility(HasLeadArea);
        if (_compactProcessButton is not null)
        {
            _compactProcessButton.Content = ProcessButtonContent(ProcessingState == WinoIntelligenceProcessingState.Failed);
            _compactProcessButton.Visibility = ToVisibility(CanRequestProcessing);
            AutomationProperties.SetName(_compactProcessButton, ProcessAutomationText);
        }
        SyncRowIconButton(_compactTranslateButton, IsTranslateAvailable && IsIntelligenceOn, TranslateButtonText);
        SyncRowIconButton(_compactSummarizeButton, IsSummaryAvailable && IsIntelligenceOn, SummarizeButtonText);
        SyncCompactInline();

        // With a chevron the buttons end where it starts; without one the last button's glyph sits on the text edge.
        if (_compactToolsPanel is not null && !rowEmpty) _compactToolsPanel.Margin = new Thickness(0, 2, CompactToolsRight, 0);
        if (_compactChevronHost is not null) _compactChevronHost.Visibility = ToVisibility(CanExpand);
        if (_compactToggleButton is not null)
        {
            _compactToggleButton.IsHitTestVisible = CanExpand;
            _compactToggleButton.IsTabStop = CanExpand;
            _compactToggleButton.SetExpandState(CanExpand, expanded);
            // The row's hover fill follows the box: rounded all round when closed, only at the top when the card is open.
            _compactToggleButton.CornerRadius = expanded ? new CornerRadius(7, 7, 0, 0) : new CornerRadius(7);
        }

        // Translate and Summarize are in the row and the labels stay in it, so the opened part keeps only the rest.
        if (_translateParts?.MainButton is not null) _translateParts.MainButton.Visibility = Visibility.Collapsed;
        if (_summaryParts?.MainButton is not null) _summaryParts.MainButton.Visibility = Visibility.Collapsed;
        if (_bodyFeatureHost is not null) _bodyFeatureHost.Visibility = ToVisibility(HasBodyFeature);
        if (_insightsLockedPanel is not null) _insightsLockedPanel.Visibility = Visibility.Collapsed;
        if (_expandedActionsPresenter is not null) _expandedActionsPresenter.Visibility = ToVisibility(HasHostActions);
        if (_intelligenceTileBar is not null) _intelligenceTileBar.Visibility = Visibility.Collapsed;

        SyncCompactInsets();
    }

    private double CompactToolsRight => CanExpand ? CompactChevronWidth + CompactRightInset : CompactRightInset;

    /// <summary>
    /// The compact card keeps the header's surface (fill, border and corners) around the row, the opened part and the inline
    /// results. With nothing to show there is no surface; the card then takes no room and its buttons sit on the To line.
    /// </summary>
    [DynamicWindowsRuntimeCast(typeof(Border))]
    private void SyncCompactChrome(bool boxed)
    {
        if (_layoutRoot is null) return;
        _layoutRoot.Visibility = ToVisibility(boxed);
        _layoutRoot.Padding = default;
        _layoutRoot.Margin = new Thickness(0, 6, 0, 0);
        if (_bodyRoot is Border body) body.BorderThickness = default;
    }

    private void SyncCompactRowTiles()
    {
        if (_compactTileBar is null) return;

        WinoIntelligenceTile[] tiles = IsIntelligenceOn && HasInsights
            ? (IntelligenceTiles ?? []).Where(static x => x is not null).ToArray()
            : [];
        if (tiles.SequenceEqual(_compactRowTiles)) return;
        _compactRowTiles = tiles;
        _compactTileBar.Items = tiles;
    }

    /// <summary>Labels follow the line with a gap; with no line they start on the row's inset like any first item.</summary>
    private void PlaceCompactLine(bool wraps, bool hasLine)
    {
        if (_compactLineHost is null || _compactTileBar is null) return;

        Grid.SetColumnSpan(_compactLineHost, wraps ? 3 : 1);
        Grid.SetRow(_compactTileBar, wraps ? 1 : 0);
        Grid.SetColumn(_compactTileBar, wraps ? 0 : 1);
        Grid.SetColumnSpan(_compactTileBar, wraps ? 3 : 1);
        _compactTileBar.Margin = wraps ? new Thickness(0, hasLine ? CompactBelowGap + 2 : 0, 0, 0)
            : new Thickness(hasLine ? CompactItemGap : 0, 0, 0, 0);
        if (wraps) _compactLineHost.MaxWidth = double.PositiveInfinity;
    }

    private static void SyncRowIconButton(Button? button, bool visible, string name)
    {
        if (button is null) return;
        button.Visibility = ToVisibility(visible);
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
    }

    /// <summary>
    /// The row button spans the whole row; its padding keeps its text clear of the buttons laid over it. On one line the
    /// line gives up room before the labels do, so the labels stay right after it.
    /// </summary>
    private void SyncCompactInsets()
    {
        if (_compactToggleButton is null || !IsCompactCard) return;

        var leadWidth = HasLeadArea && _compactLeadHost is not null ? _compactLeadHost.ActualWidth : 0;
        var toolsWidth = _compactToolsPanel?.ActualWidth ?? 0;
        var toolsRight = CompactToolsRight;
        var wraps = _isNarrow;
        var hasLabelsBelow = wraps && _compactRowTiles.Length > 0;

        var left = HasLeadArea && !_isLineStacked ? CompactContentInset + leadWidth + CompactItemGap : CompactContentInset;
        var right = _isLineStacked
            ? CompactRowInset
            : Math.Max(CanExpand ? CompactChevronWidth + CompactRightInset : CompactRowInset, toolsWidth > 0 ? toolsRight + toolsWidth + CompactItemGap : 0);
        var top = _isLineStacked ? CompactFirstLineHeight + CompactBelowGap : CompactLineTop;
        var bottom = hasLabelsBelow ? CompactBelowGap + 2 : CompactLineTop;

        var padding = new Thickness(left, top, right, bottom);
        if (_compactToggleButton.Padding != padding) _compactToggleButton.Padding = padding;

        if (_compactLineHost is null || wraps) return;
        var available = _compactToggleButton.ActualWidth - left - right;
        var labels = _compactRowTiles.Length > 0 && _compactTileBar is not null ? _compactTileBar.ActualWidth + _compactTileBar.Margin.Left : 0;
        var maxLine = Math.Max(0, available - labels);
        if (available > 0 && Math.Abs(_compactLineHost.MaxWidth - maxLine) > 0.5) _compactLineHost.MaxWidth = maxLine;
    }

    /// <summary>A closed feature panel returns focus to the button that opened it.</summary>
    private Button? FeatureReturnTarget(Button? chip, Button? rowButton) => IsCompactCard ? rowButton : chip;

    /// <summary>The chevron reads as part of the row's button: primary text while the row is under the pointer.</summary>
    private void OnCompactTogglePointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => SetChevronHot(true);

    private void OnCompactTogglePointerLeft(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => SetChevronHot(false);

    [DynamicWindowsRuntimeCast(typeof(IconElement))]
    [DynamicWindowsRuntimeCast(typeof(Microsoft.UI.Xaml.Media.Brush))]
    private void SetChevronHot(bool hot)
    {
        if (_compactChevronIcon is not IconElement chevron) return;
        var key = hot ? "TextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush";
        if (Application.Current.Resources.TryGetValue(key, out var value) && value is Microsoft.UI.Xaml.Media.Brush brush)
            chevron.Foreground = brush;
    }

    /// <summary>Process is its text alone, after the row's sparkle; Try again shows a circular arrow before its text.</summary>
    private object ProcessButtonContent(bool retry)
    {
        if (!retry) return ProcessButtonText;

        var icon = new Wino.Mail.Controls.AccountIcon.WinoFontIcon
        {
            Glyph = "\uE060",
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        panel.Children.Add(icon);
        panel.Children.Add(new TextBlock { Text = RetryProcessButtonText, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }
}
