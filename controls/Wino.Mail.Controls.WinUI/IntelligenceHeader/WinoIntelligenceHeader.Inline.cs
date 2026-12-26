using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Wino.Mail.Controls.Core.IntelligenceHeader;
using Wino.Mail.Controls.IntelligenceProgressRing;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using WinRT;

namespace Wino.Mail.Controls.IntelligenceHeader;

/// <summary>
/// The compact row's inline forms. Translate shows its languages, progress and result in place of its button; Summarize
/// shows its progress in place and opens only the finished summary below the row. Failures stay in the row with Try
/// again. Escape closes the innermost of these first, then the opened card.
/// </summary>
public sealed partial class WinoIntelligenceHeader
{
    private static readonly TimeSpan CopiedDuration = TimeSpan.FromMilliseconds(1600);

    private FrameworkElement? _compactTranslateStrip;
    private FrameworkElement? _compactTranslatePick;
    private FrameworkElement? _compactTranslateBusy;
    private FrameworkElement? _compactTranslateResult;
    private FrameworkElement? _compactTranslateError;
    private ComboBox? _compactSourceComboBox;
    private ComboBox? _compactTargetComboBox;
    private ButtonBase? _compactTranslateRunButton;
    private ButtonBase? _compactTranslateCloseButton;
    private WinoIntelligenceProgressRing? _compactTranslateRing;
    private TextBlock? _compactTranslateBusyText;
    private ButtonBase? _compactTranslateCancelButton;
    private ButtonBase? _compactTranslateChangeButton;
    private TextBlock? _compactTranslateResultText;
    private ButtonBase? _compactTranslateToggleButton;
    private ButtonBase? _compactTranslateRemoveButton;
    private TextBlock? _compactTranslateErrorText;
    private ButtonBase? _compactTranslateRetryButton;
    private ButtonBase? _compactTranslateErrorCloseButton;
    private FrameworkElement? _compactSummaryStrip;
    private FrameworkElement? _compactSummaryBusy;
    private FrameworkElement? _compactSummaryError;
    private WinoIntelligenceProgressRing? _compactSummaryRing;
    private TextBlock? _compactSummaryBusyText;
    private ButtonBase? _compactSummaryCancelButton;
    private TextBlock? _compactSummaryErrorText;
    private ButtonBase? _compactSummaryRetryButton;
    private ButtonBase? _compactSummaryErrorCloseButton;
    private FrameworkElement? _compactSummaryPanel;
    private ButtonBase? _compactSummaryCopyButton;
    private FontIcon? _compactSummaryCopyIcon;
    private TextBlock? _compactSummaryCopyText;
    private ButtonBase? _compactSummaryRegenerateButton;
    private ButtonBase? _compactSummaryCloseButton;
    private TextBlock? _compactSummaryResultText;

    private bool _isTranslateFormOpen;
    private bool _isSummaryCopied;
    private string _summaryError = string.Empty;

    /// <summary>The language the shown translation was made from, such as "German".</summary>
    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string TranslatedFromLanguage { get; set; }

    /// <summary>Why the last translation failed; shown in the row with Try again. Empty hides it.</summary>
    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string TranslationErrorText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Translated from {0}")]
    public partial string TranslatedFromFormat { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Original shown")]
    public partial string OriginalShownText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Show translation")]
    public partial string ShowTranslationText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Change languages")]
    public partial string ChangeLanguagesText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Remove translation")]
    public partial string RemoveTranslationText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Hide summary")]
    public partial string HideSummaryText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Close summary")]
    public partial string CloseSummaryText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Copied")]
    public partial string CopiedText { get; set; }

    partial void OnTranslatedFromLanguageChanged(string newValue) => SyncCompactInline();
    partial void OnTranslationErrorTextChanged(string newValue) => SyncCompactInline();
    partial void OnTranslatedFromFormatChanged(string newValue) => SyncCompactInline();
    partial void OnOriginalShownTextChanged(string newValue) => SyncCompactInline();
    partial void OnShowTranslationTextChanged(string newValue) => SyncCompactInline();
    partial void OnChangeLanguagesTextChanged(string newValue) => SyncCompactInline();
    partial void OnRemoveTranslationTextChanged(string newValue) => SyncCompactInline();
    partial void OnHideSummaryTextChanged(string newValue) => SyncCompactInline();
    partial void OnCloseSummaryTextChanged(string newValue) => SyncCompactInline();
    partial void OnCopiedTextChanged(string newValue) => SyncCompactInline();

    /// <summary>An inline form is open in the row; the row's line then only gives up room, nothing else moves.</summary>
    private bool IsRowFormOpen => _isTranslateFormOpen || IsTranslationBusy || SummaryState == WinoIntelligenceFeatureState.Busy;

    private bool IsCompactSummaryOpen => _openPanel == WinoIntelligenceFeature.Summary && SummaryState == WinoIntelligenceFeatureState.Done;

    /// <summary>Marks the matching feature request as failed and keeps <paramref name="message"/> in the row with Try again.</summary>
    /// <returns><see langword="true"/> when <paramref name="requestId"/> matches an active request.</returns>
    public bool FailRequest(Guid requestId, string? message)
    {
        var isSummary = _summaryRequestId == requestId;
        if (!FailRequest(requestId)) return false;
        if (isSummary && IsCompactCard && !string.IsNullOrWhiteSpace(message))
        {
            _summaryError = message;
            if (_openPanel == WinoIntelligenceFeature.Summary) _openPanel = null;
            SyncPanels();
            Announce(message);
        }
        return true;
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    [DynamicWindowsRuntimeCast(typeof(ComboBox))]
    [DynamicWindowsRuntimeCast(typeof(Button))]
    [DynamicWindowsRuntimeCast(typeof(ButtonBase))]
    [DynamicWindowsRuntimeCast(typeof(TextBlock))]
    [DynamicWindowsRuntimeCast(typeof(FontIcon))]
    [DynamicWindowsRuntimeCast(typeof(WinoIntelligenceProgressRing))]
    private void GetInlineTemplateParts()
    {
        _compactTranslateStrip = GetTemplateChild("PART_CompactTranslateStrip") as FrameworkElement;
        _compactTranslatePick = GetTemplateChild("PART_CompactTranslatePick") as FrameworkElement;
        _compactTranslateBusy = GetTemplateChild("PART_CompactTranslateBusy") as FrameworkElement;
        _compactTranslateResult = GetTemplateChild("PART_CompactTranslateResult") as FrameworkElement;
        _compactTranslateError = GetTemplateChild("PART_CompactTranslateError") as FrameworkElement;
        _compactSourceComboBox = GetTemplateChild("PART_CompactSourceComboBox") as ComboBox;
        _compactTargetComboBox = GetTemplateChild("PART_CompactTargetComboBox") as ComboBox;
        _compactTranslateRunButton = GetTemplateChild("PART_CompactTranslateRunButton") as ButtonBase;
        _compactTranslateCloseButton = GetTemplateChild("PART_CompactTranslateCloseButton") as ButtonBase;
        _compactTranslateRing = GetTemplateChild("PART_CompactTranslateRing") as WinoIntelligenceProgressRing;
        _compactTranslateBusyText = GetTemplateChild("PART_CompactTranslateBusyText") as TextBlock;
        _compactTranslateCancelButton = GetTemplateChild("PART_CompactTranslateCancelButton") as ButtonBase;
        _compactTranslateChangeButton = GetTemplateChild("PART_CompactTranslateChangeButton") as ButtonBase;
        _compactTranslateResultText = GetTemplateChild("PART_CompactTranslateResultText") as TextBlock;
        _compactTranslateToggleButton = GetTemplateChild("PART_CompactTranslateToggleButton") as ButtonBase;
        _compactTranslateRemoveButton = GetTemplateChild("PART_CompactTranslateRemoveButton") as ButtonBase;
        _compactTranslateErrorText = GetTemplateChild("PART_CompactTranslateErrorText") as TextBlock;
        _compactTranslateRetryButton = GetTemplateChild("PART_CompactTranslateRetryButton") as ButtonBase;
        _compactTranslateErrorCloseButton = GetTemplateChild("PART_CompactTranslateErrorCloseButton") as ButtonBase;
        _compactSummaryStrip = GetTemplateChild("PART_CompactSummaryStrip") as FrameworkElement;
        _compactSummaryBusy = GetTemplateChild("PART_CompactSummaryBusy") as FrameworkElement;
        _compactSummaryError = GetTemplateChild("PART_CompactSummaryError") as FrameworkElement;
        _compactSummaryRing = GetTemplateChild("PART_CompactSummaryRing") as WinoIntelligenceProgressRing;
        _compactSummaryBusyText = GetTemplateChild("PART_CompactSummaryBusyText") as TextBlock;
        _compactSummaryCancelButton = GetTemplateChild("PART_CompactSummaryCancelButton") as ButtonBase;
        _compactSummaryErrorText = GetTemplateChild("PART_CompactSummaryErrorText") as TextBlock;
        _compactSummaryRetryButton = GetTemplateChild("PART_CompactSummaryRetryButton") as ButtonBase;
        _compactSummaryErrorCloseButton = GetTemplateChild("PART_CompactSummaryErrorCloseButton") as ButtonBase;
        _compactSummaryPanel = GetTemplateChild("PART_CompactSummaryPanel") as FrameworkElement;
        _compactSummaryCopyButton = GetTemplateChild("PART_CompactSummaryCopyButton") as ButtonBase;
        _compactSummaryCopyIcon = GetTemplateChild("PART_CompactSummaryCopyIcon") as FontIcon;
        _compactSummaryCopyText = GetTemplateChild("PART_CompactSummaryCopyText") as TextBlock;
        _compactSummaryRegenerateButton = GetTemplateChild("PART_CompactSummaryRegenerateButton") as ButtonBase;
        _compactSummaryCloseButton = GetTemplateChild("PART_CompactSummaryCloseButton") as ButtonBase;
        _compactSummaryResultText = GetTemplateChild("PART_CompactSummaryResultText") as TextBlock;
        _isTranslateFormOpen = false;
        _isSummaryCopied = false;
        _summaryError = string.Empty;
    }

    private void AttachInlineHandlers(bool attach)
    {
        Hook(_compactTranslateButton, OnCompactTranslateClicked, attach);
        Hook(_compactSummarizeButton, OnCompactSummarizeClicked, attach);
        Hook(_compactTranslateRunButton, OnCompactTranslateRunClicked, attach);
        Hook(_compactTranslateCloseButton, OnCompactTranslateCloseClicked, attach);
        Hook(_compactTranslateCancelButton, OnCompactTranslateCancelClicked, attach);
        Hook(_compactTranslateChangeButton, OnCompactTranslateClicked, attach);
        Hook(_compactTranslateToggleButton, OnCompactTranslateToggleClicked, attach);
        Hook(_compactTranslateRemoveButton, OnCompactTranslateRemoveClicked, attach);
        Hook(_compactTranslateRetryButton, OnCompactTranslateRunClicked, attach);
        Hook(_compactTranslateErrorCloseButton, OnCompactTranslateErrorCloseClicked, attach);
        Hook(_compactSummaryCancelButton, OnSummaryCancelClicked, attach);
        Hook(_compactSummaryRetryButton, OnCompactSummaryRetryClicked, attach);
        Hook(_compactSummaryErrorCloseButton, OnCompactSummaryErrorCloseClicked, attach);
        Hook(_compactSummaryCopyButton, OnCompactSummaryCopyClicked, attach);
        Hook(_compactSummaryRegenerateButton, OnCompactSummaryRetryClicked, attach);
        Hook(_compactSummaryCloseButton, OnCompactSummaryCloseClicked, attach);

        if (_compactSourceComboBox is not null)
        {
            if (attach) _compactSourceComboBox.SelectionChanged += OnCompactSourceChanged;
            else _compactSourceComboBox.SelectionChanged -= OnCompactSourceChanged;
        }
        if (_compactTargetComboBox is not null)
        {
            if (attach) _compactTargetComboBox.SelectionChanged += OnCompactTargetChanged;
            else _compactTargetComboBox.SelectionChanged -= OnCompactTargetChanged;
        }
    }

    private static void Hook(ButtonBase? button, RoutedEventHandler handler, bool attach)
    {
        if (button is null) return;
        if (attach) button.Click += handler;
        else button.Click -= handler;
    }

    /// <summary>Paints the inline forms from the translation and summary state.</summary>
    private void SyncCompactInline()
    {
        if (!IsCompactCard || _compactRow is null) return;

        var translateOn = IsTranslateAvailable && IsIntelligenceOn;
        var translationError = translateOn && !IsTranslationBusy && !_isTranslateFormOpen ? TranslationErrorText : string.Empty;
        var translateBusy = translateOn && IsTranslationBusy;
        var translatePick = translateOn && !translateBusy && _isTranslateFormOpen;
        var translateError = !translateBusy && !translatePick && !string.IsNullOrWhiteSpace(translationError);
        var translateResult = translateOn && !translateBusy && !translatePick && !translateError && HasTranslationResult;
        var translateStrip = translateBusy || translatePick || translateError || translateResult;

        SetVisible(_compactTranslateStrip, translateStrip);
        SetVisible(_compactTranslatePick, translatePick);
        SetVisible(_compactTranslateBusy, translateBusy);
        SetVisible(_compactTranslateResult, translateResult);
        SetVisible(_compactTranslateError, translateError);
        if (_compactTranslateButton is not null) _compactTranslateButton.Visibility = ToVisibility(translateOn && !translateStrip);
        if (_compactTranslateRing is not null) _compactTranslateRing.IsActive = translateBusy;
        if (_compactTranslateStrip is not null)
            AutomationProperties.SetName(_compactTranslateStrip, TranslatePanelHeadingText);

        SetText(_compactTranslateBusyText, string.IsNullOrWhiteSpace(TranslationStatusText) ? TranslateButtonText : TranslationStatusText);
        SetButton(_compactTranslateCancelButton, TranslationCancelButtonText);
        SetButton(_compactTranslateRunButton, HasTranslationResult ? TranslateAgainButtonText : TranslateButtonText);
        if (_compactTranslateRunButton is not null)
        {
            _compactTranslateRunButton.IsEnabled = string.IsNullOrWhiteSpace(SelectedSourceLanguage)
                || !string.Equals(SelectedSourceLanguage, SelectedTargetLanguage, StringComparison.OrdinalIgnoreCase);
        }
        SetIconButton(_compactTranslateCloseButton, ClosePanelText);
        SetIconButton(_compactTranslateChangeButton, ChangeLanguagesText);
        SetIconButton(_compactTranslateRemoveButton, RemoveTranslationText);
        SetIconButton(_compactTranslateErrorCloseButton, ClosePanelText);
        SetText(_compactTranslateResultText, IsTranslationApplied
            ? string.Format(TranslatedFromFormat, string.IsNullOrWhiteSpace(TranslatedFromLanguage) ? TranslationStatusText : TranslatedFromLanguage)
            : OriginalShownText);
        SetButton(_compactTranslateToggleButton, IsTranslationApplied ? ShowOriginalButtonText : ShowTranslationText);
        SetText(_compactTranslateErrorText, translationError);
        if (_compactTranslateErrorText is not null) ToolTipService.SetToolTip(_compactTranslateErrorText, translationError);
        SetButton(_compactTranslateRetryButton, RetryProcessButtonText);
        SyncCompactLanguagePickers();

        var summaryOn = IsSummaryAvailable && IsIntelligenceOn;
        var summaryBusy = summaryOn && SummaryState == WinoIntelligenceFeatureState.Busy;
        var summaryError = summaryOn && !summaryBusy && !string.IsNullOrWhiteSpace(_summaryError);
        var summaryOpen = summaryOn && IsCompactSummaryOpen;
        SetVisible(_compactSummaryStrip, summaryBusy || summaryError);
        SetVisible(_compactSummaryBusy, summaryBusy);
        SetVisible(_compactSummaryError, summaryError);
        if (_compactSummaryRing is not null) _compactSummaryRing.IsActive = summaryBusy;
        SetText(_compactSummaryBusyText, SummarizingText);
        SetButton(_compactSummaryCancelButton, CancelButtonText);
        SetText(_compactSummaryErrorText, summaryError ? _summaryError : string.Empty);
        if (_compactSummaryErrorText is not null) ToolTipService.SetToolTip(_compactSummaryErrorText, summaryError ? _summaryError : null);
        SetButton(_compactSummaryRetryButton, RetryProcessButtonText);
        SetIconButton(_compactSummaryErrorCloseButton, ClosePanelText);
        if (_compactSummarizeButton is not null)
        {
            _compactSummarizeButton.Visibility = ToVisibility(summaryOn && !summaryBusy && !summaryError);
            var name = summaryOpen ? HideSummaryText : SummarizeButtonText;
            AutomationProperties.SetName(_compactSummarizeButton, name);
            ToolTipService.SetToolTip(_compactSummarizeButton, name);
            _compactSummarizeButton.Background = summaryOpen ? SummaryOnBrush() : null;
        }

        SetVisible(_compactSummaryPanel, summaryOpen);
        if (_compactSummaryPanel is not null) AutomationProperties.SetName(_compactSummaryPanel, SummaryHeadingText);
        SetText(_compactSummaryResultText, SummaryText);
        SetText(_compactSummaryCopyText, _isSummaryCopied ? CopiedText : CopyText);
        if (_compactSummaryCopyIcon is not null) _compactSummaryCopyIcon.Glyph = _isSummaryCopied ? "\uE00B" : "\uE01F";
        SetIconButton(_compactSummaryCloseButton, CloseSummaryText);
    }

    [DynamicWindowsRuntimeCast(typeof(Microsoft.UI.Xaml.Media.Brush))]
    private Microsoft.UI.Xaml.Media.Brush? SummaryOnBrush()
        => Resources.TryGetValue("SubtleFillColorSecondaryBrush", out var local) ? local as Microsoft.UI.Xaml.Media.Brush
            : Application.Current.Resources.TryGetValue("SubtleFillColorSecondaryBrush", out var app) ? app as Microsoft.UI.Xaml.Media.Brush : null;

    private void SyncCompactLanguagePickers()
    {
        var languages = TranslationLanguages?.ToArray() ?? [];
        var targets = languages.Where(static x => !string.IsNullOrWhiteSpace(x.Code)).ToArray();
        _isSynchronizingLanguages = true;
        try
        {
            if (_compactSourceComboBox is not null)
            {
                if (!ReferenceEquals(_compactSourceComboBox.Tag, TranslationLanguages))
                {
                    _compactSourceComboBox.ItemsSource = languages;
                    _compactSourceComboBox.Tag = TranslationLanguages;
                }
                _compactSourceComboBox.SelectedItem = languages.FirstOrDefault(x => x.Code == SelectedSourceLanguage);
                AutomationProperties.SetName(_compactSourceComboBox, SourceLanguageLabel);
            }
            if (_compactTargetComboBox is not null)
            {
                if (!ReferenceEquals(_compactTargetComboBox.Tag, TranslationLanguages))
                {
                    _compactTargetComboBox.ItemsSource = targets;
                    _compactTargetComboBox.Tag = TranslationLanguages;
                }
                _compactTargetComboBox.SelectedItem = targets.FirstOrDefault(x => x.Code == SelectedTargetLanguage);
                AutomationProperties.SetName(_compactTargetComboBox, TargetLanguageLabel);
            }
        }
        finally { _isSynchronizingLanguages = false; }
    }

    private static void SetVisible(FrameworkElement? element, bool visible)
    {
        if (element is not null) element.Visibility = ToVisibility(visible);
    }

    private static void SetText(TextBlock? textBlock, string text)
    {
        if (textBlock is not null && textBlock.Text != text) textBlock.Text = text;
    }

    private static void SetButton(ButtonBase? button, string text)
    {
        if (button is null) return;
        button.Content = text;
        AutomationProperties.SetName(button, text);
    }

    private static void SetIconButton(ButtonBase? button, string name)
    {
        if (button is null) return;
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
    }

    private void FocusLater(Control? control)
    {
        if (control is not null) DispatcherQueue.TryEnqueue(() => control.Focus(FocusState.Programmatic));
    }

    private void OnCompactTranslateClicked(object sender, RoutedEventArgs e)
    {
        _isTranslateFormOpen = true;
        TranslationErrorText = string.Empty;
        SyncCompactVisuals();
        FocusLater(_compactTranslateRunButton);
    }

    private void OnCompactTranslateRunClicked(object sender, RoutedEventArgs e)
    {
        _isTranslateFormOpen = false;
        TranslationErrorText = string.Empty;
        SyncCompactVisuals();
        FocusLater(_compactTranslateCancelButton);
        ActionInvoked?.Invoke(this, new WinoIntelligenceActionEventArgs(WinoIntelligenceAction.TranslateSelected));
    }

    private void CloseTranslateForm()
    {
        _isTranslateFormOpen = false;
        SyncCompactVisuals();
        FocusLater(HasTranslationResult ? _compactTranslateToggleButton : _compactTranslateButton);
    }

    private void OnCompactTranslateCloseClicked(object sender, RoutedEventArgs e) => CloseTranslateForm();

    private void OnCompactTranslateCancelClicked(object sender, RoutedEventArgs e)
    {
        if (!IsTranslationBusy) return;
        ActionInvoked?.Invoke(this, new WinoIntelligenceActionEventArgs(WinoIntelligenceAction.CancelTranslation));
        FocusLater(_compactTranslateButton);
    }

    private void OnCompactTranslateToggleClicked(object sender, RoutedEventArgs e)
        => ActionInvoked?.Invoke(this, new WinoIntelligenceActionEventArgs(WinoIntelligenceAction.Translate));

    private void OnCompactTranslateRemoveClicked(object sender, RoutedEventArgs e)
    {
        ActionInvoked?.Invoke(this, new WinoIntelligenceActionEventArgs(WinoIntelligenceAction.RemoveTranslation));
        FocusLater(_compactTranslateButton);
    }

    private void OnCompactTranslateErrorCloseClicked(object sender, RoutedEventArgs e)
    {
        TranslationErrorText = string.Empty;
        FocusLater(_compactTranslateButton);
    }

    private void OnCompactSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isSynchronizingLanguages && _compactSourceComboBox?.SelectedItem is WinoIntelligenceLanguageOption language)
            SelectedSourceLanguage = language.Code;
    }

    private void OnCompactTargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isSynchronizingLanguages && _compactTargetComboBox?.SelectedItem is WinoIntelligenceLanguageOption language)
            SelectedTargetLanguage = language.Code;
    }

    private void OnCompactSummarizeClicked(object sender, RoutedEventArgs e)
    {
        if (!IsSummaryAvailable) return;
        _summaryError = string.Empty;

        if (IsCompactSummaryOpen)
        {
            _openPanel = null;
            SyncPanels();
            return;
        }
        if (SummaryState == WinoIntelligenceFeatureState.Done)
        {
            _openPanel = WinoIntelligenceFeature.Summary;
            SyncPanels();
            return;
        }
        if (SummaryState == WinoIntelligenceFeatureState.Idle)
        {
            StartFeature(WinoIntelligenceFeature.Summary);
            FocusLater(_compactSummaryCancelButton);
        }
    }

    private void OnCompactSummaryRetryClicked(object sender, RoutedEventArgs e)
    {
        _summaryError = string.Empty;
        StartFeature(WinoIntelligenceFeature.Summary);
        FocusLater(_compactSummaryCancelButton);
    }

    private void OnCompactSummaryErrorCloseClicked(object sender, RoutedEventArgs e)
    {
        _summaryError = string.Empty;
        SyncPanels();
        FocusLater(_compactSummarizeButton);
    }

    private void OnCompactSummaryCloseClicked(object sender, RoutedEventArgs e)
    {
        _openPanel = null;
        SyncPanels();
        FocusLater(_compactSummarizeButton);
    }

    private async void OnCompactSummaryCopyClicked(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(SummaryText)) return;
        var package = new DataPackage();
        package.SetText(SummaryText);
        Clipboard.SetContent(package);

        _isSummaryCopied = true;
        SyncCompactInline();
        await Task.Delay(CopiedDuration);
        _isSummaryCopied = false;
        SyncCompactInline();
    }

    /// <summary>Escape closes the innermost open thing: a form in the row, then a running request, the summary, the card.</summary>
    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape || !IsCompactCard || !TryCloseInnermost())
        {
            base.OnKeyDown(e);
            return;
        }
        e.Handled = true;
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private bool TryCloseInnermost()
    {
        if (_isTranslateFormOpen)
        {
            CloseTranslateForm();
            return true;
        }
        if (IsTranslationBusy)
        {
            OnCompactTranslateCancelClicked(this, new RoutedEventArgs());
            return true;
        }
        if (SummaryState == WinoIntelligenceFeatureState.Busy)
        {
            CancelFeature(WinoIntelligenceFeature.Summary);
            FocusLater(_compactSummarizeButton);
            return true;
        }
        if (IsCompactSummaryOpen && (!IsExpanded || IsFocusInside(_compactSummaryPanel)))
        {
            OnCompactSummaryCloseClicked(this, new RoutedEventArgs());
            return true;
        }
        if (IsExpanded && CanExpand)
        {
            IsExpanded = false;
            FocusLater(_compactToggleButton);
            return true;
        }
        return false;
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private bool IsFocusInside(FrameworkElement? element)
    {
        if (element is null || XamlRoot is null) return false;
        for (var current = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject; current is not null; current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, element)) return true;
        }
        return false;
    }
}
