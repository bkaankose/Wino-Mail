using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.Controls.AccountIcon;
using WinRT;

namespace Wino.Mail.Controls.SearchBar;

/// <summary>
/// A reusable title-bar search field. The Local, Online and Smart pills select where the next search
/// looks. The page's scope button (left) and filter button (right) appear inside the field while it has
/// focus; the field then grows outward by their widths so the query itself does not move. Recent searches are shown through the AutoSuggestBox's own list.
/// </summary>
public sealed partial class WinoSearchBar : Control, IDisposable
{
    // A click on the compact button that light-dismisses the popup must not reopen it straight away.
    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(300);

    private readonly ObservableCollection<SearchBarHistoryEntry> _historyEntries = [];
    private Grid? _root;
    private Grid? _field;
    private AutoSuggestBox? _input;
    private TextBox? _textBox;
    private FrameworkElement? _leadingHost;
    private FrameworkElement? _trailingHost;
    private FrameworkElement? _headerHost;
    private Button? _headerButton;
    private Button? _clearButton;
    private FrameworkElement? _reachHost;
    private RadioButton? _localPill;
    private RadioButton? _onlinePill;
    private RadioButton? _smartPill;
    private Button? _searchButton;
    private Button? _filterButton;
    private Button? _compactButton;
    private ContentControl? _compactHost;
    private Popup? _popup;
    private INotifyCollectionChanged? _observedHistory;
    private DateTime _popupClosedAt;
    private object? _highlightedSuggestion;
    private string _typedText = string.Empty;
    private bool _showingHistory;
    private bool _updatingPills;
    private bool _movingPillByKey;
    private bool _hasFocus;
    private bool _disposed;

    [GeneratedDependencyProperty(DefaultValue = SearchBarMode.Mail)]
    public partial SearchBarMode Mode { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string Text { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string PlaceholderText { get; set; }

    /// <summary>Page-provided suggestions shown while the user types.</summary>
    [GeneratedDependencyProperty]
    public partial object? ItemsSource { get; set; }

    [GeneratedDependencyProperty]
    public partial DataTemplate? ItemTemplate { get; set; }

    /// <summary>Template for <see cref="SearchBarHistoryEntry"/> rows. The default style provides one.</summary>
    [GeneratedDependencyProperty]
    public partial DataTemplate? HistoryItemTemplate { get; set; }

    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsCompact { get; set; }

    [GeneratedDependencyProperty]
    public partial IEnumerable<string>? SearchHistoryItemsSource { get; set; }

    [GeneratedDependencyProperty(DefaultValue = 8)]
    public partial int MaxHistorySuggestionCount { get; set; }

    [GeneratedDependencyProperty(DefaultValue = SearchBarReach.DownloadedOnly)]
    public partial SearchBarReach SearchReach { get; set; }

    /// <summary>Opened by the scope button at the left edge of the field. The button hides when this is null.</summary>
    [GeneratedDependencyProperty]
    public partial FlyoutBase? HeaderFlyout { get; set; }

    /// <summary>Opened by the filter button at the right edge of the field. The button hides when this is null.</summary>
    [GeneratedDependencyProperty]
    public partial FlyoutBase? FilterFlyout { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string SelectedHeaderButtonTitle { get; set; }

    /// <summary>False hides the scope button and the Local/Online toggle, for a page that searches only one place.</summary>
    [GeneratedDependencyProperty(DefaultValue = true)]
    public partial bool ShowsScopeAndReach { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Local")]
    public partial string LocalText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Online")]
    public partial string OnlineText { get; set; }

    /// <summary>True adds the Smart pill, for users with Wino Intelligence.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsSmartSearchAvailable { get; set; }

    /// <summary>True runs a light around the Smart border while the host waits for the answer.</summary>
    [GeneratedDependencyProperty(DefaultValue = false)]
    public partial bool IsSearching { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Smart")]
    public partial string SmartText { get; set; }

    /// <summary>Replaces <see cref="PlaceholderText"/> while Online is selected. Empty keeps the normal one.</summary>
    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string OnlinePlaceholderText { get; set; }

    /// <summary>Replaces <see cref="PlaceholderText"/> while Smart is selected. Empty keeps the normal one.</summary>
    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string SmartPlaceholderText { get; set; }

    [GeneratedDependencyProperty]
    public partial Brush? SmartBorderBrush { get; set; }

    [GeneratedDependencyProperty]
    public partial Brush? SmartLightBrush { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Filter")]
    public partial string FilterText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Search")]
    public partial string SearchButtonText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Clear search")]
    public partial string ClearText { get; set; }

    [GeneratedDependencyProperty(DefaultValue = "Clear history")]
    public partial string ClearHistoryText { get; set; }

    public WinoSearchBar()
    {
        DefaultStyleKey = typeof(WinoSearchBar);
        RegisterPropertyChangedCallback(AutomationProperties.NameProperty, (_, _) => ApplyInputName());
    }

    public event EventHandler<SearchBarSubmittedEventArgs>? SearchSubmitted;
    public event EventHandler<SearchBarTextChangedEventArgs>? SearchTextChanged;
    public event EventHandler? ClearSearchHistoryRequested;
    public event EventHandler? SearchDismissed;

    // TODO: The recent searches list is turned off for now. Set this to true to show it again.
    private const bool IsHistoryEnabled = false;

    private bool IsSmart => Mode == SearchBarMode.Mail && IsSmartSearchAvailable && SearchReach == SearchBarReach.Smart;

    private bool AllowsHistory => IsHistoryEnabled && Mode != SearchBarMode.Settings;

    [DynamicWindowsRuntimeCast(typeof(Grid))]
    [DynamicWindowsRuntimeCast(typeof(Border))]
    [DynamicWindowsRuntimeCast(typeof(AutoSuggestBox))]
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    [DynamicWindowsRuntimeCast(typeof(Button))]
    [DynamicWindowsRuntimeCast(typeof(RadioButton))]
    [DynamicWindowsRuntimeCast(typeof(ContentControl))]
    [DynamicWindowsRuntimeCast(typeof(Popup))]
    protected override void OnApplyTemplate()
    {
        Detach();
        base.OnApplyTemplate();
        if (_disposed) return;

        _root = GetTemplateChild("PART_LayoutRoot") as Grid;
        _field = GetTemplateChild("PART_Field") as Grid;
        _input = GetTemplateChild("PART_AutoSuggestBox") as AutoSuggestBox;
        _leadingHost = GetTemplateChild("PART_LeadingHost") as FrameworkElement;
        _trailingHost = GetTemplateChild("PART_TrailingHost") as FrameworkElement;
        _headerHost = GetTemplateChild("PART_HeaderHost") as FrameworkElement;
        _headerButton = GetTemplateChild("PART_HeaderButton") as Button;
        _clearButton = GetTemplateChild("PART_ClearButton") as Button;
        _reachHost = GetTemplateChild("PART_ReachHost") as FrameworkElement;
        _localPill = GetTemplateChild("PART_LocalPill") as RadioButton;
        _onlinePill = GetTemplateChild("PART_OnlinePill") as RadioButton;
        _smartPill = GetTemplateChild("PART_SmartPill") as RadioButton;
        _searchButton = GetTemplateChild("PART_SearchButton") as Button;
        _filterButton = GetTemplateChild("PART_FilterButton") as Button;
        _compactButton = GetTemplateChild("PART_CompactButton") as Button;
        _compactHost = GetTemplateChild("PART_CompactFieldHost") as ContentControl;
        _popup = GetTemplateChild("PART_SearchPopup") as Popup;

        if (_input is not null)
        {
            _input.Text = Text;
            _input.TextChanged += OnInputTextChanged;
            _input.QuerySubmitted += OnQuerySubmitted;
            _input.SuggestionChosen += OnSuggestionChosen;
            _input.GotFocus += OnInputGotFocus;
            _input.Loaded += OnInputLoaded;
            _input.PreviewKeyDown += OnInputPreviewKeyDown;
            // The text box marks its pointer presses handled; a click on an already focused, empty
            // field still has to bring the recent searches back.
            _input.AddHandler(PointerPressedEvent, new PointerEventHandler(OnInputPointerPressed), true);
        }

        if (_field is not null)
        {
            _field.GotFocus += OnFieldGotFocus;
            _field.LostFocus += OnFieldLostFocus;
            _field.GettingFocus += OnFieldGettingFocus;
        }

        if (_leadingHost is not null) _leadingHost.SizeChanged += OnEdgeSizeChanged;
        if (_trailingHost is not null) _trailingHost.SizeChanged += OnEdgeSizeChanged;
        if (_headerButton is not null) _headerButton.Click += OnHeaderClicked;
        if (_clearButton is not null) _clearButton.Click += OnClearClicked;
        if (_reachHost is not null) _reachHost.PreviewKeyDown += OnReachPreviewKeyDown;
        foreach (var pill in Pills) pill.Checked += OnPillChecked;
        if (_searchButton is not null) _searchButton.Click += OnSearchClicked;
        if (_filterButton is not null) _filterButton.Click += OnFilterClicked;
        if (_compactButton is not null) _compactButton.Click += OnCompactClicked;
        if (_popup is not null)
        {
            _popup.PlacementTarget = _compactButton;
            _popup.VerticalOffset = 4;
            _popup.Closed += OnPopupClosed;
        }

        IsEnabledChanged += OnIsEnabledChanged;
        AttachSmartBorder();

        RebuildHistory();
        UseSuggestionSource(history: false);
        RefreshLayout();
        RefreshVisuals(useTransitions: false);
    }

    partial void OnTextChanged(string newValue)
    {
        if (_input is not null && _input.Text != newValue) _input.Text = newValue;
        RefreshVisuals();
    }

    partial void OnPlaceholderTextChanged(string newValue)
    {
        RefreshVisuals();
        ApplyInputName();
    }

    partial void OnItemsSourceChanged(object? newValue)
    {
        if (!_showingHistory && _input is not null) _input.ItemsSource = newValue;
    }

    partial void OnItemTemplateChanged(DataTemplate? newValue)
    {
        if (!_showingHistory && _input is not null) _input.ItemTemplate = newValue;
    }

    partial void OnHistoryItemTemplateChanged(DataTemplate? newValue)
    {
        if (_showingHistory && _input is not null) _input.ItemTemplate = newValue;
    }

    partial void OnModeChanged(SearchBarMode newValue)
    {
        RebuildHistory();
        RefreshVisuals();
    }

    partial void OnSearchReachChanged(SearchBarReach newValue)
    {
        if (_input is not null && _showingHistory && IsSmart)
        {
            _input.IsSuggestionListOpen = false;
            UseSuggestionSource(history: false);
        }

        RefreshVisuals();
    }

    partial void OnIsSmartSearchAvailableChanged(bool newValue)
    {
        if (!newValue && SearchReach == SearchBarReach.Smart) SearchReach = SearchBarReach.DownloadedOnly;
        RefreshVisuals();
    }

    partial void OnIsSearchingChanged(bool newValue) => RefreshSmartBorder(animate: false);
    partial void OnSmartTextChanged(string newValue) => RefreshVisuals();
    partial void OnOnlinePlaceholderTextChanged(string newValue) => RefreshVisuals();
    partial void OnSmartPlaceholderTextChanged(string newValue) => RefreshVisuals();
    partial void OnSmartBorderBrushChanged(Brush? newValue) => ApplySmartBorderColors();
    partial void OnSmartLightBrushChanged(Brush? newValue) => ApplySmartBorderColors();
    partial void OnShowsScopeAndReachChanged(bool newValue) => RefreshVisuals();
    partial void OnIsCompactChanged(bool newValue) => RefreshLayout();
    partial void OnHeaderFlyoutPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is FlyoutBase oldFlyout)
        {
            oldFlyout.Opened -= OnPageFlyoutOpenedOrClosed;
            oldFlyout.Closed -= OnPageFlyoutOpenedOrClosed;
            oldFlyout.Hide();
        }

        if (e.NewValue is FlyoutBase newFlyout)
        {
            newFlyout.Opened += OnPageFlyoutOpenedOrClosed;
            newFlyout.Closed += OnPageFlyoutOpenedOrClosed;
        }

        RefreshVisuals();
    }

    partial void OnFilterFlyoutPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is FlyoutBase oldFlyout)
        {
            oldFlyout.Opened -= OnPageFlyoutOpenedOrClosed;
            oldFlyout.Closed -= OnPageFlyoutOpenedOrClosed;
            oldFlyout.Hide();
        }

        if (e.NewValue is FlyoutBase newFlyout)
        {
            newFlyout.Opened += OnPageFlyoutOpenedOrClosed;
            newFlyout.Closed += OnPageFlyoutOpenedOrClosed;
        }

        RefreshVisuals();
    }

    partial void OnSelectedHeaderButtonTitleChanged(string newValue) => RefreshVisuals();
    partial void OnLocalTextChanged(string newValue) => RefreshVisuals();
    partial void OnOnlineTextChanged(string newValue) => RefreshVisuals();
    partial void OnFilterTextChanged(string newValue) => RefreshVisuals();
    partial void OnClearTextChanged(string newValue) => RefreshVisuals();
    partial void OnClearHistoryTextChanged(string newValue) => RebuildHistory();
    partial void OnMaxHistorySuggestionCountChanged(int newValue) => RebuildHistory();

    partial void OnSearchHistoryItemsSourceChanged(IEnumerable<string>? newValue)
    {
        if (_observedHistory is not null) _observedHistory.CollectionChanged -= OnHistoryCollectionChanged;
        _observedHistory = newValue as INotifyCollectionChanged;
        if (_observedHistory is not null) _observedHistory.CollectionChanged += OnHistoryCollectionChanged;
        RebuildHistory();
    }

    private void OnHistoryCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildHistory();

    private void RebuildHistory()
    {
        _historyEntries.Clear();
        if (AllowsHistory && SearchHistoryItemsSource is not null)
        {
            foreach (var item in SearchHistoryItemsSource.Where(item => !string.IsNullOrWhiteSpace(item)).Take(Math.Max(0, MaxHistorySuggestionCount)))
                _historyEntries.Add(SearchBarHistoryEntry.Query(item));
        }

        if (_historyEntries.Count > 0) _historyEntries.Add(SearchBarHistoryEntry.ClearAction(ClearHistoryText));
        if (_showingHistory && _input is not null && _historyEntries.Count == 0) _input.IsSuggestionListOpen = false;
    }

    /// <summary>Points the suggestion list at the recent searches or at the page's suggestions.</summary>
    private void UseSuggestionSource(bool history)
    {
        if (_input is null) return;
        _showingHistory = history;
        _input.TextMemberPath = history ? nameof(SearchBarHistoryEntry.QueryText) : string.Empty;
        _input.ItemTemplate = history ? HistoryItemTemplate : ItemTemplate;
        _input.ItemsSource = history ? _historyEntries : ItemsSource;
    }

    private void ShowHistoryIfEmpty()
    {
        if (_input is null || !string.IsNullOrEmpty(_input.Text) || !IsEnabled) return;
        if (IsSmart || !AllowsHistory) return;
        if (!_showingHistory) UseSuggestionSource(history: true);
        _input.IsSuggestionListOpen = _historyEntries.Count > 0;
    }

    private void RefreshVisuals(bool useTransitions = true)
    {
        var isMail = Mode == SearchBarMode.Mail;
        var online = isMail && SearchReach == SearchBarReach.IncludeServer;
        var smart = IsSmart;
        var reachPlaceholder = smart ? SmartPlaceholderText : online ? OnlinePlaceholderText : string.Empty;
        if (_input is not null) _input.PlaceholderText = string.IsNullOrEmpty(reachPlaceholder) ? PlaceholderText : reachPlaceholder;

        if (_headerHost is not null) _headerHost.Visibility = _hasFocus && !smart && ShowsScopeAndReach && HeaderFlyout is not null ? Visibility.Visible : Visibility.Collapsed;
        if (_headerButton is not null)
        {
            AutomationProperties.SetName(_headerButton, SelectedHeaderButtonTitle);
            ToolTipService.SetToolTip(_headerButton, string.IsNullOrEmpty(SelectedHeaderButtonTitle) ? null : SelectedHeaderButtonTitle);
        }

        if (_clearButton is not null)
        {
            _clearButton.Visibility = string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetName(_clearButton, ClearText);
            ToolTipService.SetToolTip(_clearButton, ClearText);
        }

        if (_reachHost is not null) _reachHost.Visibility = isMail && ShowsScopeAndReach ? Visibility.Visible : Visibility.Collapsed;
        if (_smartPill is not null) _smartPill.Visibility = IsSmartSearchAvailable ? Visibility.Visible : Visibility.Collapsed;
        _updatingPills = true;
        RefreshPill(_localPill, LocalText, !online && !smart);
        RefreshPill(_onlinePill, OnlineText, online);
        RefreshPill(_smartPill, SmartText, smart);
        _updatingPills = false;

        if (_searchButton is not null)
        {
            AutomationProperties.SetName(_searchButton, SearchButtonText);
            ToolTipService.SetToolTip(_searchButton, SearchButtonText);
        }

        if (_filterButton is not null)
        {
            _filterButton.Visibility = _hasFocus && !smart && FilterFlyout is not null ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(_filterButton, FilterText);
            ToolTipService.SetToolTip(_filterButton, FilterText);
        }

        VisualStateManager.GoToState(this, IsEnabled ? "Normal" : "Disabled", useTransitions);
        VisualStateManager.GoToState(this, !_hasFocus ? "Unfocused" : online || smart ? "FocusedOutlined" : "Focused", useTransitions);
        VisualStateManager.GoToState(this, smart ? "Smart" : online ? "Online" : "Local", useTransitions);
        MoveReachThumb(smart ? 2 : online ? 1 : 0, useTransitions);
        RefreshSmartBorder(useTransitions);
    }

    private IEnumerable<RadioButton> Pills
    {
        get
        {
            if (_localPill is not null) yield return _localPill;
            if (_onlinePill is not null) yield return _onlinePill;
            if (_smartPill is not null) yield return _smartPill;
        }
    }

    // One tab stop for the group; the arrow keys move inside it.
    private static void RefreshPill(RadioButton? pill, string text, bool isSelected)
    {
        if (pill is null) return;
        pill.IsChecked = isSelected;
        pill.IsTabStop = isSelected;
        AutomationProperties.SetName(pill, text);
        ToolTipService.SetToolTip(pill, text);
    }

    /// <summary>Compact mode shows only an icon; the field itself moves into a popup under it.</summary>
    private void RefreshLayout()
    {
        if (_root is null || _field is null || _compactHost is null) return;
        if (_popup is not null) _popup.IsOpen = false;

        if (IsCompact)
        {
            _root.Children.Remove(_field);
            _compactHost.Content = _field;
        }
        else
        {
            if (ReferenceEquals(_compactHost.Content, _field)) _compactHost.Content = null;
            if (!_root.Children.Contains(_field)) _root.Children.Insert(0, _field);
        }

        if (_compactButton is not null) _compactButton.Visibility = IsCompact ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFieldGotFocus(object sender, RoutedEventArgs e)
    {
        if (_hasFocus) return;
        _hasFocus = true;
        RefreshVisuals();
    }

    // Focus moving between parts of the field raises LostFocus before the next GotFocus, and opening a
    // page flyout moves focus out of the field while the field should stay expanded.
    private void OnFieldLostFocus(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(UpdateFocusState);

    private void OnPageFlyoutOpenedOrClosed(object? sender, object e) => DispatcherQueue.TryEnqueue(UpdateFocusState);

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private void UpdateFocusState()
    {
        if (_disposed || XamlRoot is null) return;
        var hasFocus = IsWithin(FocusManager.GetFocusedElement(XamlRoot) as DependencyObject, _field)
            || HeaderFlyout?.IsOpen == true
            || FilterFlyout?.IsOpen == true;
        if (hasFocus == _hasFocus) return;
        _hasFocus = hasFocus;
        RefreshVisuals();
    }

    // The scope and filter buttons show only while the field has focus. They are shown before Shift+Tab lands on the
    // last button, so that Shift+Tab visits the same stops as Tab.
    private void OnFieldGettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (_hasFocus ||
            _field is null ||
            args.Direction != FocusNavigationDirection.Previous ||
            args.InputDevice != FocusInputDeviceKind.Keyboard ||
            IsWithin(args.OldFocusedElement, _field))
        {
            return;
        }

        _hasFocus = true;
        RefreshVisuals();

        Control? last = _searchButton;

        if (last is null || args.TrySetNewFocusedElement(last))
            return;

        DispatcherQueue.TryEnqueue(() => last.Focus(FocusState.Keyboard));
    }

    private void OnInputLoaded(object sender, RoutedEventArgs e)
    {
        _textBox = FindTextBox(_input);
        ApplyInputName();
        UpdateTextInset();

        // In compact mode the field only enters the tree when the popup opens.
        if (IsCompact && _popup?.IsOpen == true) _input?.Focus(FocusState.Programmatic);
    }

    // The host names the control; the text box carries the name, so the field is read as one "Search" edit.
    private void ApplyInputName()
    {
        if (_textBox is null) return;
        var name = AutomationProperties.GetName(this);
        AutomationProperties.SetName(_textBox, string.IsNullOrEmpty(name) ? PlaceholderText : name);
    }

    private void OnEdgeSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTextInset();

    /// <summary>
    /// Keeps the query clear of the parts laid over the input's ends, and widens the field by the
    /// focus-only page buttons so the query stays where it was before they appeared.
    /// </summary>
    private void UpdateTextInset()
    {
        if (_field is not null)
        {
            var growLeft = IsCompact ? 0 : VisibleWidth(_headerHost);
            var growRight = IsCompact ? 0 : VisibleWidth(_filterButton);
            _field.Margin = new Thickness(-growLeft, 0, -growRight, 0);
        }

        if (_textBox is null) return;
        var left = _leadingHost is null ? 0 : _leadingHost.Margin.Left + _leadingHost.ActualWidth + 8;
        var right = _trailingHost is null ? 0 : _trailingHost.Margin.Right + _trailingHost.ActualWidth;
        _textBox.Padding = new Thickness(left, 0, Math.Max(12, right + 4), 0);
    }

    private static double VisibleWidth(FrameworkElement? element)
        => element is { Visibility: Visibility.Visible } ? element.ActualWidth + element.Margin.Left + element.Margin.Right : 0;

    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsEnabled && _input is not null) _input.IsSuggestionListOpen = false;
        RefreshVisuals();
    }

    private void OnInputGotFocus(object sender, RoutedEventArgs e) => ShowHistoryIfEmpty();

    private void OnInputPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_input?.IsSuggestionListOpen == false) ShowHistoryIfEmpty();
    }

    private void OnInputTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        // Arrowing through the list writes the row's text into the box, and the AutoSuggestBox can
        // report that as user input. Only real typing may switch the list: swapping the source while
        // the keyboard is on a row pulls the list out from under it.
        var isNavigation = _highlightedSuggestion is not null && sender.Text == GetSuggestionText(_highlightedSuggestion);
        var isUserInput = args.Reason == AutoSuggestionBoxTextChangeReason.UserInput && !isNavigation;
        if (!isNavigation) _typedText = sender.Text;

        if (isUserInput)
        {
            _highlightedSuggestion = null;
            if (string.IsNullOrEmpty(sender.Text)) ShowHistoryIfEmpty();
            else if (_showingHistory) UseSuggestionSource(history: false);
        }

        Text = sender.Text;
        SearchTextChanged?.Invoke(this, new SearchBarTextChangedEventArgs(Text, isUserInput));
    }

    private static string GetSuggestionText(object suggestion)
        => suggestion is SearchBarHistoryEntry entry ? entry.QueryText : suggestion.ToString() ?? string.Empty;

    // Enter on a row reached with the arrow keys submits without ChosenSuggestion; remember the row.
    private void OnSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        => _highlightedSuggestion = args.SelectedItem;

    private void OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var chosen = args.ChosenSuggestion ?? _highlightedSuggestion;
        _highlightedSuggestion = null;

        if (chosen is SearchBarHistoryEntry { IsClearAction: true })
        {
            sender.IsSuggestionListOpen = false;
            ClearSearchHistoryRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        var historyEntry = chosen as SearchBarHistoryEntry;
        var query = (historyEntry?.Text ?? args.QueryText).Trim();
        if (query.Length == 0) return;

        var origin = historyEntry is not null
            ? SearchBarSubmissionOrigin.History
            : chosen is null ? SearchBarSubmissionOrigin.KeyboardOrQueryIcon : SearchBarSubmissionOrigin.Suggestion;
        Submit(sender, query, historyEntry is null ? chosen : null, origin);
    }

    private void Submit(AutoSuggestBox input, string query, object? chosenSuggestion, SearchBarSubmissionOrigin origin)
    {
        if (input.Text != query) input.Text = query;
        input.IsSuggestionListOpen = false;

        // Hosts record the query in their history, and a change to the list on screen would reopen it.
        if (_showingHistory) UseSuggestionSource(history: false);

        SearchSubmitted?.Invoke(this, new SearchBarSubmittedEventArgs(query, chosenSuggestion, origin, Mode, SearchReach));

        if (IsCompact && _popup is not null) _popup.IsOpen = false;
    }

    private void OnInputPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // The first Escape closes the list and leaves any highlighted row, the next one clears the
        // query and hands focus back to the page. The AutoSuggestBox's own Escape handling is not
        // used: it restores the last text it saw typed, which is stale once the query was set in code.
        if (e.Key != VirtualKey.Escape || _input is null) return;
        e.Handled = true;

        if (_input.IsSuggestionListOpen)
        {
            _input.IsSuggestionListOpen = false;
            _highlightedSuggestion = null;
            if (_input.Text != _typedText) _input.Text = _typedText;
            return;
        }

        Text = string.Empty;
        if (_popup is not null) _popup.IsOpen = false;
        SearchDismissed?.Invoke(this, EventArgs.Empty);
    }

    private void OnClearClicked(object sender, RoutedEventArgs e)
    {
        Text = string.Empty;
        _input?.Focus(FocusState.Programmatic);
        ShowHistoryIfEmpty();
    }

    // A pill only changes where the next search looks. The query stays, and typing continues in the field.
    private void OnPillChecked(object sender, RoutedEventArgs e)
    {
        if (_updatingPills) return;
        SearchReach = ReferenceEquals(sender, _smartPill) ? SearchBarReach.Smart
            : ReferenceEquals(sender, _onlinePill) ? SearchBarReach.IncludeServer
            : SearchBarReach.DownloadedOnly;

        if (_movingPillByKey) return;
        _input?.Focus(FocusState.Programmatic);
        ShowHistoryIfEmpty();
    }

    private void OnReachPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down)) return;
        e.Handled = true;

        var pills = Pills.Where(pill => pill.Visibility == Visibility.Visible).ToList();
        var current = pills.FindIndex(pill => pill.IsChecked == true);
        if (current < 0) return;
        var step = e.Key is VirtualKey.Right or VirtualKey.Down ? 1 : -1;
        if (FlowDirection == FlowDirection.RightToLeft && e.Key is (VirtualKey.Left or VirtualKey.Right)) step = -step;
        var next = pills[(current + step + pills.Count) % pills.Count];

        _movingPillByKey = true;
        next.IsChecked = true;
        _movingPillByKey = false;
        next.Focus(FocusState.Keyboard);
    }

    private void OnSearchClicked(object sender, RoutedEventArgs e)
    {
        if (_input is null) return;
        var query = _input.Text.Trim();
        if (query.Length == 0)
        {
            _input.Focus(FocusState.Programmatic);
            return;
        }

        Submit(_input, query, null, SearchBarSubmissionOrigin.KeyboardOrQueryIcon);
    }

    private void OnHeaderClicked(object sender, RoutedEventArgs e)
    {
        if (_input is not null) _input.IsSuggestionListOpen = false;
        HeaderFlyout?.ShowAt(_headerButton, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
    }

    private void OnFilterClicked(object sender, RoutedEventArgs e)
    {
        if (_input is not null) _input.IsSuggestionListOpen = false;
        FilterFlyout?.ShowAt(_filterButton, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
    }

    private void OnCompactClicked(object sender, RoutedEventArgs e)
    {
        if (_popup is null || DateTime.UtcNow - _popupClosedAt < ReopenGuard) return;
        _popup.IsOpen = true;
    }

    private void OnPopupClosed(object? sender, object e) => _popupClosedAt = DateTime.UtcNow;

    private void Detach()
    {
        if (_input is not null)
        {
            _input.TextChanged -= OnInputTextChanged;
            _input.QuerySubmitted -= OnQuerySubmitted;
            _input.SuggestionChosen -= OnSuggestionChosen;
            _input.GotFocus -= OnInputGotFocus;
            _input.Loaded -= OnInputLoaded;
            _input.PreviewKeyDown -= OnInputPreviewKeyDown;
            _input.RemoveHandler(PointerPressedEvent, new PointerEventHandler(OnInputPointerPressed));
        }

        if (_field is not null)
        {
            _field.GotFocus -= OnFieldGotFocus;
            _field.LostFocus -= OnFieldLostFocus;
            _field.GettingFocus -= OnFieldGettingFocus;
        }

        if (_leadingHost is not null) _leadingHost.SizeChanged -= OnEdgeSizeChanged;
        if (_trailingHost is not null) _trailingHost.SizeChanged -= OnEdgeSizeChanged;
        _textBox = null;

        if (_headerButton is not null) _headerButton.Click -= OnHeaderClicked;
        if (_clearButton is not null) _clearButton.Click -= OnClearClicked;
        if (_reachHost is not null) _reachHost.PreviewKeyDown -= OnReachPreviewKeyDown;
        foreach (var pill in Pills) pill.Checked -= OnPillChecked;
        if (_searchButton is not null) _searchButton.Click -= OnSearchClicked;
        DetachSmartBorder();
        if (_filterButton is not null) _filterButton.Click -= OnFilterClicked;
        if (_compactButton is not null) _compactButton.Click -= OnCompactClicked;
        if (_popup is not null) _popup.Closed -= OnPopupClosed;
        IsEnabledChanged -= OnIsEnabledChanged;
    }

    [DynamicWindowsRuntimeCast(typeof(TextBox))]
    private static TextBox? FindTextBox(DependencyObject? root)
    {
        if (root is null) return null;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox textBox) return textBox;
            if (FindTextBox(child) is { } nested) return nested;
        }

        return null;
    }

    private static bool IsWithin(DependencyObject? child, DependencyObject? ancestor)
    {
        if (ancestor is null) return false;
        while (child is not null)
        {
            if (ReferenceEquals(child, ancestor)) return true;
            child = VisualTreeHelper.GetParent(child);
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Detach();
        if (_observedHistory is not null) _observedHistory.CollectionChanged -= OnHistoryCollectionChanged;
        HeaderFlyout?.Hide();
        FilterFlyout?.Hide();
        if (_popup is not null) _popup.IsOpen = false;
        SearchSubmitted = null;
        SearchTextChanged = null;
        ClearSearchHistoryRequested = null;
        SearchDismissed = null;
        SearchHistoryItemsSource = null;
        ItemsSource = null;
        HeaderFlyout = null;
        FilterFlyout = null;
        Template = null;
        GC.SuppressFinalize(this);
    }
}
