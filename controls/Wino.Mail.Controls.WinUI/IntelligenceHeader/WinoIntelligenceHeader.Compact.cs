using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using WinRT;

namespace Wino.Mail.Controls.IntelligenceHeader;

/// <summary>
/// The reader's one-line card. One bar holds a line of text, the host's main action and the chevron; Wino Intelligence
/// and the host's suggestions share it, and either works without the other.
/// </summary>
public sealed partial class WinoIntelligenceHeader
{
    private const string PartLineKindTextBlockName = "PART_LineKindTextBlock";
    private const string PartLineValueTextBlockName = "PART_LineValueTextBlock";
    private const string PartLinePanelName = "PART_LinePanel";
    private const string PartHeaderActionsPanelName = "PART_HeaderActionsPanel";
    private const string PartFeatureRailName = "PART_FeatureRail";
    private const string PartBodyFeatureHostName = "PART_BodyFeatureHost";
    private const string PartRowFeatureHostName = "PART_RowFeatureHost";
    private const string PartExpandedActionsPresenterName = "PART_ExpandedActionsPresenter";
    private const string PartBodyProcessButtonName = "PART_BodyProcessButton";
    private const string PartCompactIconName = "PART_CompactIcon";
    private const string PartRowLeftGroupName = "PART_RowLeftGroup";
    private const string PartRowProcessButtonName = "PART_RowProcessButton";

    /// <summary>At this width and below the main action moves under the line, so the line keeps its room.</summary>
    private const double NarrowWidth = 480;

    // The bar: 10 px before the 16 px sparkle, 10 px to the line, so the line and the left group start 36 px in. The last
    // thing on the right sits 4 px from the edge, as far as the 28 px chevron is from the top and bottom of the 36 px row.
    private const double CompactColumnSpacing = 5;
    private const double CompactChevronSize = 28;
    private static readonly Thickness CompactToggleThickness = new(10, 5, 10, 5);
    private static readonly Thickness WideActionsMargin = new(6, 4, 0, 4);
    private static readonly Thickness WideActionsLastMargin = new(6, 4, 4, 4);
    private static readonly Thickness NarrowActionsMargin = new(36, 0, 4, 6);
    private static readonly Thickness CompactChevronMargin = new(0, 0, 4, 0);
    private static readonly Thickness DefaultChevronPadding = new(0, 0, 12, 0);

    // The opened part starts where the line starts; its right edge lines up with the chevron's glyph.
    private static readonly Thickness CompactBodyPadding = new(36, 10, 12, 12);

    private TextBlock? _lineKindTextBlock;
    private TextBlock? _lineValueTextBlock;
    private FrameworkElement? _linePanel;
    private FrameworkElement? _headerActionsPanel;
    private Panel? _featureRail;
    private Border? _bodyFeatureHost;
    private Border? _rowFeatureHost;
    private ContentPresenter? _expandedActionsPresenter;
    private Button? _bodyProcessButton;
    private FrameworkElement? _compactIcon;
    private FrameworkElement? _rowLeftGroup;
    private Button? _rowProcessButton;
    private bool _isNarrow;

    /// <summary>Lays the header out as the reader's one-line card.</summary>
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

    /// <summary>The accessible name of the card while Wino Intelligence is off.</summary>
    [GeneratedDependencyProperty(DefaultValue = "Suggestions")]
    public partial string HostActionsTitle { get; set; }

    /// <summary>The host's suggestions, shown in the opened card after the labels.</summary>
    [GeneratedDependencyProperty]
    public partial object? ExpandedActions { get; set; }

    partial void OnIsCompactChanged(bool newValue) => OnStatePropertyChanged(this, IsCompactProperty);
    partial void OnIsIntelligenceVisibleChanged(bool newValue) => OnStatePropertyChanged(this, IsIntelligenceVisibleProperty);
    partial void OnHasHostActionsChanged(bool newValue) => OnStatePropertyChanged(this, HasHostActionsProperty);
    partial void OnHasPrimaryActionChanged(bool newValue) => OnStatePropertyChanged(this, HasPrimaryActionProperty);
    partial void OnLineKindTextChanged(string newValue) => OnStatePropertyChanged(this, LineKindTextProperty);
    partial void OnLineValueTextChanged(string newValue) => OnStatePropertyChanged(this, LineValueTextProperty);
    partial void OnHostActionsTitleChanged(string newValue) => OnStatePropertyChanged(this, HostActionsTitleProperty);
    partial void OnExpandedActionsChanged(object? newValue) => OnStatePropertyChanged(this, ExpandedActionsProperty);

    private bool IsCompactCard => IsCompact && !HasHostContent;

    /// <summary>Wino Intelligence parts may be shown. Outside the compact card the host hides the whole header instead.</summary>
    private bool IsIntelligenceOn => !IsCompactCard || IsIntelligenceVisible;

    private bool HasLineSuggestion => IsCompactCard && !string.IsNullOrWhiteSpace(LineValueText);

    private bool HasCompactBriefing => IsIntelligenceOn && HasInsights && !string.IsNullOrWhiteSpace(BriefingFactText);

    private bool HasAnyFeature => IsIntelligenceOn && (IsSummaryAvailable || IsTranslateAvailable
        || (HasInsights && (IsSuggestedRepliesAvailable || IsFindSimilarMailAvailable)));

    /// <summary>
    /// Nothing was found and there is nothing to report: the bar carries the feature buttons itself and only opens to
    /// show a feature's panel or the labels.
    /// </summary>
    private bool IsSlimRow => IsCompactCard && IsIntelligenceVisible && !HasHostActions && !HasCompactBriefing && !HasLineSuggestion
        && !IsProcessingRunning && (CanRequestProcessing || string.IsNullOrWhiteSpace(ResolveSubtitleText())) && HasAnyFeature;

    private bool HasLabels => IsIntelligenceOn && IntelligenceTiles?.Any() == true;

    private bool CanExpandCompact => HasHostActions || HasCompactBriefing || (CanRequestProcessing && !IsSlimRow) || HasLabels
        || (HasInsights && (NeedsReply || !string.IsNullOrWhiteSpace(DeadlineText)))
        || (!IsSlimRow && HasAnyFeature);

    [DynamicWindowsRuntimeCast(typeof(TextBlock))]
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    [DynamicWindowsRuntimeCast(typeof(Panel))]
    [DynamicWindowsRuntimeCast(typeof(Border))]
    [DynamicWindowsRuntimeCast(typeof(ContentPresenter))]
    [DynamicWindowsRuntimeCast(typeof(Button))]
    private void GetCompactTemplateParts()
    {
        _lineKindTextBlock = GetTemplateChild(PartLineKindTextBlockName) as TextBlock;
        _lineValueTextBlock = GetTemplateChild(PartLineValueTextBlockName) as TextBlock;
        _linePanel = GetTemplateChild(PartLinePanelName) as FrameworkElement;
        _headerActionsPanel = GetTemplateChild(PartHeaderActionsPanelName) as FrameworkElement;
        _featureRail = GetTemplateChild(PartFeatureRailName) as Panel;
        _bodyFeatureHost = GetTemplateChild(PartBodyFeatureHostName) as Border;
        _rowFeatureHost = GetTemplateChild(PartRowFeatureHostName) as Border;
        _expandedActionsPresenter = GetTemplateChild(PartExpandedActionsPresenterName) as ContentPresenter;
        _bodyProcessButton = GetTemplateChild(PartBodyProcessButtonName) as Button;
        _compactIcon = GetTemplateChild(PartCompactIconName) as FrameworkElement;
        _rowLeftGroup = GetTemplateChild(PartRowLeftGroupName) as FrameworkElement;
        _rowProcessButton = GetTemplateChild(PartRowProcessButtonName) as Button;
    }

    private void AttachCompactHandlers()
    {
        if (_bodyProcessButton is not null) _bodyProcessButton.Click += OnProcessClicked;
        if (_rowProcessButton is not null) _rowProcessButton.Click += OnProcessClicked;
        SizeChanged += OnCompactSizeChanged;
    }

    private void DetachCompactHandlers()
    {
        if (_bodyProcessButton is not null) _bodyProcessButton.Click -= OnProcessClicked;
        if (_rowProcessButton is not null) _rowProcessButton.Click -= OnProcessClicked;
        SizeChanged -= OnCompactSizeChanged;
    }

    private void OnCompactSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var isNarrow = e.NewSize.Width <= NarrowWidth;
        if (isNarrow == _isNarrow) return;
        _isNarrow = isNarrow;
        SyncCompactVisuals();
    }

    /// <summary>Applies the card's layout: the icon, the line, where the actions and the feature buttons sit.</summary>
    [DynamicWindowsRuntimeCast(typeof(Border))]
    [DynamicWindowsRuntimeCast(typeof(Grid))]
    private void SyncCompactVisuals()
    {
        var compact = IsCompactCard;
        var slim = IsSlimRow;

        if (_layoutRoot is not null) _layoutRoot.CornerRadius = new CornerRadius(compact ? 6 : 8);
        if (_headerToggleButton is not null)
        {
            _headerToggleButton.MinHeight = compact ? 36 : 40;
            _headerToggleButton.Padding = CompactToggleThickness;
        }
        if (compact && _bodyRoot is Border body) body.Padding = CompactBodyPadding;

        if (_headerContentRoot is Grid contentRoot) contentRoot.ColumnSpacing = compact ? CompactColumnSpacing : 8;
        if (_headerIcon is not null) _headerIcon.Visibility = ToVisibility(!compact);
        if (_compactIcon is not null) _compactIcon.Visibility = ToVisibility(compact);

        if (_titleTextBlock is not null) _titleTextBlock.Visibility = ToVisibility(!compact);

        var showSuggestionLine = HasLineSuggestion && !HasCompactBriefing;
        if (_linePanel is not null) _linePanel.Visibility = ToVisibility(showSuggestionLine);
        if (_lineKindTextBlock is not null)
        {
            _lineKindTextBlock.Text = LineKindText;
            _lineKindTextBlock.Visibility = ToVisibility(!string.IsNullOrWhiteSpace(LineKindText));
        }
        if (_lineValueTextBlock is not null) _lineValueTextBlock.Text = LineValueText;

        if (_expandedActionsPresenter is not null) _expandedActionsPresenter.Visibility = ToVisibility(compact && HasHostActions);
        if (_bodyProcessButton is not null)
        {
            _bodyProcessButton.Content = ProcessingState == WinoIntelligenceProcessingState.Failed ? RetryProcessButtonText : ProcessButtonText;
            _bodyProcessButton.Visibility = ToVisibility(compact && CanRequestProcessing && HasPrimaryAction);
            AutomationProperties.SetName(_bodyProcessButton, ProcessAutomationText);
        }

        if (_rowProcessButton is not null)
        {
            _rowProcessButton.Content = ProcessingState == WinoIntelligenceProcessingState.Failed ? RetryProcessButtonText : ProcessButtonText;
            _rowProcessButton.Visibility = ToVisibility(slim && CanRequestProcessing);
            AutomationProperties.SetName(_rowProcessButton, ProcessAutomationText);
        }
        if (_rowLeftGroup is not null) _rowLeftGroup.Visibility = ToVisibility(slim);

        if (_intelligenceTileBar is not null) _intelligenceTileBar.Visibility = ToVisibility(IsIntelligenceOn);

        SyncChevron(compact);
        MoveFeatureRail(slim);
        PlaceHeaderActions(compact && _isNarrow && HasPrimaryAction);
    }

    /// <summary>
    /// The compact card's chevron is a 28 px square 4 px from the edge, and is gone when the card cannot open; the other
    /// headers keep the template's chevron.
    /// </summary>
    private void SyncChevron(bool compact)
    {
        if (_chevronButton is null) return;

        _chevronButton.Width = compact ? CompactChevronSize : double.NaN;
        _chevronButton.Height = compact ? CompactChevronSize : double.NaN;
        _chevronButton.MinWidth = compact ? 0 : 32;
        _chevronButton.Padding = compact ? default : DefaultChevronPadding;
        _chevronButton.Margin = compact ? CompactChevronMargin : default;
        _chevronButton.CornerRadius = new CornerRadius(compact ? 4 : 0);
        _chevronButton.HorizontalContentAlignment = HorizontalAlignment.Center;
        _chevronButton.VerticalAlignment = compact ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        _chevronButton.Visibility = ToVisibility(CanExpand || !compact);
    }

    private void MoveFeatureRail(bool intoRow)
    {
        if (_featureRail is null || _bodyFeatureHost is null || _rowFeatureHost is null) return;

        var target = intoRow ? _rowFeatureHost : _bodyFeatureHost;
        var other = intoRow ? _bodyFeatureHost : _rowFeatureHost;
        if (!ReferenceEquals(target.Child, _featureRail))
        {
            other.Child = null;
            target.Child = _featureRail;
        }

        _rowFeatureHost.Visibility = ToVisibility(intoRow);
        _bodyFeatureHost.Visibility = ToVisibility(!intoRow);
    }

    private void PlaceHeaderActions(bool underLine)
    {
        if (_headerActionsPanel is null) return;

        Grid.SetRow(_headerActionsPanel, underLine ? 1 : 0);
        Grid.SetColumn(_headerActionsPanel, underLine ? 0 : 1);
        Grid.SetColumnSpan(_headerActionsPanel, underLine ? 3 : 1);
        var isLast = IsCompactCard && !CanExpand;
        _headerActionsPanel.Margin = underLine ? NarrowActionsMargin : isLast ? WideActionsLastMargin : WideActionsMargin;
        _headerActionsPanel.HorizontalAlignment = underLine ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
    }
}
