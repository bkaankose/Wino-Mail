using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Models;
using Wino.Mail.Controls.ContextFlyout;
using Wino.Mail.Controls.Core.ContextFlyout;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.WinUI.Helpers;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Mail.WinUI.Controls.Calendar;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Calendar;

public sealed partial class CalendarPage : CalendarPageAbstract, ITitleBarSearchHost, IDisposable
{
    private const int PopupDialogOffset = 12;
    private ICalendarShellClient CalendarShellClient { get; } = WinoApplication.Current.Services.GetRequiredService<ICalendarShellClient>();
    private CancellationTokenSource? _searchCancellationTokenSource;
    private long _calendarTypeSelectorChangedToken;
    private long _calendarWeekViewTypeChangedToken;
    private bool _suppressSelectionResetOnPopupClose;
    private bool _hasAttachedNavigationLifetimeEvents;
    private UIElement? _quickEventDismissRoot;
    private double _quickEventHorizontalShift;
    private double _quickEventAnchorX;
    private KeyEventHandler? _quickEventEscapeHandler;
    private PointerEventHandler? _quickEventDismissHandler;

    public ObservableCollection<TitleBarSearchSuggestion> SearchSuggestions { get; } = [];
    public SearchBarMode SearchMode => SearchBarMode.Calendar;

    public string SearchText { get; set; } = string.Empty;

    public CalendarPage()
    {
        // Built once per shell: rebuilding the page on each visit left native memory behind
        // every time the calendar was opened.
        NavigationCacheMode = NavigationCacheMode.Required;

        InitializeComponent();
        QuickEventPopupContent.AddHandler(KeyDownEvent, new KeyEventHandler(QuickEventPopupContentKeyDown), true);
        RefreshCalendarToolbar();
    }

    protected override void OnNavigatingFrom(NavigatingCancelEventArgs e)
    {
        CloseQuickEventPopup(clearSelection: true);
        base.OnNavigatingFrom(e);
    }

    public override void PrepareForClose()
    {
        DetachNavigationLifetimeEvents();
        base.PrepareForClose();
    }

    public void Dispose() => CalendarSurface.Dispose();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (Frame != null)
        {
            WindowCleanupHelper.RetainPage(Frame, this);
        }

        Bindings.Update();
        AttachNavigationLifetimeEvents();
        RefreshCalendarToolbar();

        if (e.NavigationMode == NavigationMode.Back && ViewModel.RestoreVisibleState())
        {
            return;
        }

        var anchorDate = DateOnly.FromDateTime(DateTime.Now.Date);
        CalendarItemTarget? pendingTarget = null;

        if (e.Parameter is CalendarPageNavigationArgs args && !args.RequestDefaultNavigation)
        {
            anchorDate = DateOnly.FromDateTime(args.NavigationDate.Date);
            pendingTarget = args.PendingTarget;
        }
        else if (e.Parameter is CalendarPageNavigationArgs pendingArgs)
        {
            pendingTarget = pendingArgs.PendingTarget;
        }

        var request = new CalendarDisplayRequest(ViewModel.StatePersistanceService.CalendarDisplayType, anchorDate);
        WeakReferenceMessenger.Default.Send(new LoadCalendarMessage(request, PendingTarget: pendingTarget));
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        DetachNavigationLifetimeEvents();
    }

    public async Task OnTitleBarSearchTextChangedAsync()
    {
        _searchCancellationTokenSource?.Cancel();
        _searchCancellationTokenSource?.Dispose();
        _searchCancellationTokenSource = null;

        SearchSuggestions.Clear();

        if (string.IsNullOrWhiteSpace(SearchText))
            return;

        _searchCancellationTokenSource = new CancellationTokenSource();
        var cancellationToken = _searchCancellationTokenSource.Token;

        try
        {
            await Task.Delay(150, cancellationToken);
            var results = await ViewModel.SearchCalendarItemsAsync(SearchText, 6, cancellationToken);

            if (cancellationToken.IsCancellationRequested)
                return;

            foreach (var result in results)
            {
                var subtitleParts = new[]
                {
                    result.AssignedCalendar?.MailAccount?.Name,
                    result.AssignedCalendar?.Name,
                    GetSearchResultDateTimeText(result.LocalStartDate)
                }.Where(part => !string.IsNullOrWhiteSpace(part));

                SearchSuggestions.Add(new TitleBarSearchSuggestion(result.Title, string.Join(" • ", subtitleParts), result));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void OnTitleBarSearchSuggestionChosen(TitleBarSearchSuggestion suggestion)
    {
        SearchText = suggestion.Title;
    }

    private string GetSearchResultDateTimeText(DateTime dateTime)
    {
        var settings = ViewModel.CurrentSettings;
        if (settings == null)
        {
            return dateTime.ToString("g");
        }

        return $"{dateTime.ToString("d", settings.CultureInfo)} {DateTimeDisplayFormatter.FormatTime(dateTime, settings.DayHeaderDisplayType, settings.CultureInfo)}";
    }

    public async Task OnTitleBarSearchSubmittedAsync(string queryText, TitleBarSearchSuggestion? chosenSuggestion)
    {
        SearchText = queryText;

        if (chosenSuggestion?.Tag is CalendarItem selectedItem)
        {
            ViewModel.OpenCalendarSearchResult(selectedItem);
            return;
        }

        var result = (await ViewModel.SearchCalendarItemsAsync(queryText, 1, CancellationToken.None)).FirstOrDefault();
        if (result != null)
        {
            ViewModel.OpenCalendarSearchResult(result);
        }
    }

    private void CalendarSurfaceEmptySlotTapped(object sender, CalendarEmptySlotTappedEventArgs e)
    {
        if (ViewModel.DisplayDetailsCalendarItemViewModel != null)
        {
            ViewModel.DisplayDetailsCalendarItemViewModel = null;
            return;
        }

        // Clicking or dragging an empty slot creates an event; not while Calendar is blocked, and not
        // over a dialog that opened after the click.
        if (!ViewModel.Readiness.IsReady || !IsLoaded || HasOpenDialog())
            return;

        var isAllDay = e.IsAllDay || ViewModel.CurrentVisibleRange?.DisplayType == CalendarDisplayType.Month;
        ViewModel.SelectQuickEventRange(e.ClickedDate,
            e.EndDate ?? (isAllDay ? e.ClickedDate.Date.AddDays(1) : e.ClickedDate.AddMinutes(30)), isAllDay);

        var transform = CalendarSurface.TransformToVisual(CalendarOverlayCanvas);
        var canvasPoint = transform.TransformPoint(e.AnchorPoint);

        TeachingTipPositionerGrid.Width = 1;
        TeachingTipPositionerGrid.Height = 1;

        // In the day view the popup opens below the click; dropping the anchor by one slot keeps the
        // clicked slot visible above it.
        var anchorDrop = ViewModel.CurrentVisibleRange?.DisplayType == CalendarDisplayType.Day && !e.IsAllDay ? e.CellSize.Height : 0d;

        Canvas.SetLeft(TeachingTipPositionerGrid, canvasPoint.X);
        Canvas.SetTop(TeachingTipPositionerGrid, canvasPoint.Y + anchorDrop);

        _quickEventAnchorX = CalendarSurface.TransformToVisual(null).TransformPoint(e.AnchorPoint).X;
        ApplyQuickEventHorizontalShift();

        _suppressSelectionResetOnPopupClose = true;
        QuickEventPopupDialog.IsOpen = false;
        QuickEventPopupDialog.IsOpen = true;
        _suppressSelectionResetOnPopupClose = false;
    }

    private void ViewModelQuickEventCancellationRequested(object? sender, EventArgs e)
        => CloseQuickEventPopup(clearSelection: true);

    [DynamicWindowsRuntimeCast(typeof(ContentDialog))]
    private bool HasOpenDialog()
    {
        if (XamlRoot is null)
            return true;

        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot))
        {
            if (popup.Child is ContentDialog)
                return true;
        }

        return false;
    }

    private void CalendarSurfaceRangeSelectionStarted(object? sender, EventArgs e)
    {
        CloseQuickEventPopup(clearSelection: true);
        ViewModel.DisplayDetailsCalendarItemViewModel = null;
    }

    private async void CalendarSurfaceCalendarItemDropped(object sender, CalendarItemDroppedEventArgs e)
        => await ViewModel.MoveCalendarItemAsync(e.CalendarItemViewModel, e.TargetStart);

    private void QuickEventAccountSelectorItemClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not Wino.Mail.ViewModels.Calendar.Data.AccountCalendarViewModel accountCalendar)
            return;

        ViewModel.SelectedQuickEventAccountCalendar = accountCalendar;
        QuickEventAccountSelectorFlyout.Hide();
    }

    // The popup is not light-dismissed: a light-dismiss popup swallows the press that closes it, so
    // Today, Next or New event needed a second click. A press anywhere outside it closes it here and
    // still reaches the control under the pointer. The popup's own content is in another tree and
    // never raises this handler.
    private void QuickEventPopupOpened(object sender, object e)
    {
        DetachQuickEventDismissWatch();
        ViewModel.QuickEventPills.InputFocused();

        _quickEventDismissRoot = XamlRoot?.Content;
        _quickEventDismissRoot?.AddHandler(PointerPressedEvent, _quickEventDismissHandler ??= new PointerEventHandler(QuickEventDismissPointerPressed), true);

        // Without light dismiss the popup takes no focus and nothing closes it on Escape: Escape is
        // caught wherever focus is, in the window or in the popup (a text box marks the key handled).
        _quickEventDismissRoot?.AddHandler(KeyDownEvent, _quickEventEscapeHandler ??= new KeyEventHandler(QuickEventPopupContentKeyDown), true);
    }

    private void DetachQuickEventDismissWatch()
    {
        if (_quickEventDismissRoot != null && _quickEventDismissHandler != null)
        {
            _quickEventDismissRoot.RemoveHandler(PointerPressedEvent, _quickEventDismissHandler);
        }

        if (_quickEventDismissRoot != null && _quickEventEscapeHandler != null)
        {
            _quickEventDismissRoot.RemoveHandler(KeyDownEvent, _quickEventEscapeHandler);
        }

        _quickEventDismissRoot = null;
    }

    // Above or below the anchor the popup is centred on it, and the popup only flips vertically, so
    // near the left or right window edge it is moved sideways to stay inside the window. The width
    // comes from the content's own layout (a manual measure here left the date line unmeasured),
    // so the shift is applied again once the content has its real size.
    private void ApplyQuickEventHorizontalShift()
    {
        const double edgeMargin = 8d;
        const double fallbackWidth = 480d;

        var rootWidth = XamlRoot?.Size.Width ?? 0d;
        var width = QuickEventPopupContent.ActualWidth > 0d ? QuickEventPopupContent.ActualWidth : fallbackWidth;

        _quickEventHorizontalShift = 0d;

        if (rootWidth > 0d)
        {
            var left = _quickEventAnchorX - (width / 2d);
            var clampedLeft = Math.Clamp(left, edgeMargin, Math.Max(edgeMargin, rootWidth - width - edgeMargin));

            _quickEventHorizontalShift = clampedLeft - left;
        }

        if (QuickEventPopupDialog.ActualPlacement is PopupPlacementMode.Bottom or PopupPlacementMode.Top ||
            (QuickEventPopupDialog.ActualPlacement == PopupPlacementMode.Auto &&
             QuickEventPopupDialog.DesiredPlacement is PopupPlacementMode.Bottom or PopupPlacementMode.Top))
        {
            QuickEventPopupDialog.HorizontalOffset = _quickEventHorizontalShift;
        }
    }

    private void QuickEventPopupContentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (QuickEventPopupDialog.IsOpen)
        {
            ApplyQuickEventHorizontalShift();
        }
    }

    private void QuickEventDismissPointerPressed(object sender, PointerRoutedEventArgs e)
        => CloseQuickEventPopup(clearSelection: true);

    private void QuickEventPopupContentKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            CloseQuickEventPopup(clearSelection: true);
        }
    }

    private void QuickEventPopupClosed(object sender, object e)
    {
        DetachQuickEventDismissWatch();
        ViewModel.QuickEventPills.InputLostFocus();

        if (!_suppressSelectionResetOnPopupClose)
        {
            ViewModel.SelectedQuickEventDate = null;
        }
    }

    [DynamicWindowsRuntimeCast(typeof(Popup))]
    private void PopupPlacementChanged(object sender, object e)
    {
        if (sender is not Popup popup)
        {
            return;
        }

        popup.HorizontalOffset = 0;
        popup.VerticalOffset = 0;

        switch (popup.ActualPlacement)
        {
            case PopupPlacementMode.Top:
                popup.HorizontalOffset = _quickEventHorizontalShift;
                popup.VerticalOffset = PopupDialogOffset * -1;
                break;
            case PopupPlacementMode.Bottom:
                popup.HorizontalOffset = _quickEventHorizontalShift;
                popup.VerticalOffset = PopupDialogOffset;
                break;
            case PopupPlacementMode.Left:
                popup.HorizontalOffset = PopupDialogOffset * -1;
                break;
            case PopupPlacementMode.Right:
                popup.HorizontalOffset = PopupDialogOffset;
                break;
        }
    }

    private void StartTimeDurationSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args)
        => ViewModel.SelectedStartTimeString = args.Text;

    private void EndTimeDurationSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args)
        => ViewModel.SelectedEndTimeString = args.Text;

    private void CalendarTypeSelectorSelectedTypeChanged(DependencyObject sender, DependencyProperty dp)
    {
        var selectedType = CalendarToolbar.SelectedType;
        if (CalendarShellClient.StatePersistenceService.CalendarDisplayType != selectedType)
        {
            CalendarShellClient.StatePersistenceService.CalendarDisplayType = selectedType;
        }
    }

    private void CalendarWeekViewTypeChanged(DependencyObject sender, DependencyProperty dp)
    {
        if (ViewModel.WeekViewType != CalendarToolbar.WeekViewType)
        {
            ViewModel.WeekViewType = CalendarToolbar.WeekViewType;
        }
    }

    private void CalendarToolbarPreviousDateRequested(object? sender, EventArgs e)
        => NavigatePeriods(-1);

    private void CalendarToolbarNextDateRequested(object? sender, EventArgs e)
        => NavigatePeriods(1);

    private void NavigatePeriods(int direction)
    {
        if (ViewModel.CurrentVisibleRange is { DisplayType: CalendarDisplayType.Year } yearRange)
        {
            var anchorDate = yearRange.AnchorDate.AddYears(direction);
            WeakReferenceMessenger.Default.Send(new LoadCalendarMessage(new CalendarDisplayRequest(CalendarDisplayType.Year, anchorDate)));
            return;
        }

        CalendarSurface.NavigatePeriods(direction);
    }

    private void CalendarYearSurfaceDateInvoked(object? sender, CalendarYearDateEventArgs e)
    {
        CloseQuickEventPopup(clearSelection: true);
        CalendarShellClient.OpenDayView(e.Date);
    }

    private void CalendarYearSurfaceMonthInvoked(object? sender, CalendarYearDateEventArgs e)
    {
        CloseQuickEventPopup(clearSelection: true);
        CalendarShellClient.OpenMonthView(e.Date);
    }

    // The rail settled on a period the view model has not loaded; the view model answers through
    // CurrentVisibleRange, which confirms the position without moving the rail again.
    private void CalendarSurfacePeriodSettled(object? sender, CalendarPeriodEventArgs e)
        => WeakReferenceMessenger.Default.Send(new LoadCalendarMessage(new CalendarDisplayRequest(e.DisplayType, e.AnchorDate)));

    // While the rail moves, the title names the period nearest to the viewport; the view model
    // writes the same text once that period settles and loads.
    private void CalendarSurfaceViewportPeriodChanged(object? sender, CalendarPeriodEventArgs e)
    {
        CalendarToolbar.VisibleDateRangeText = ViewModel.FormatRangeText(e.DisplayType, e.AnchorDate);
        CalendarToolbar.VisibleWeekNumberText = ViewModel.FormatWeekNumberText(e.DisplayType, e.AnchorDate);
    }

    private void CalendarSurfaceEmptyAreaContextRequested(object? sender, CalendarEmptyAreaContextRequestedEventArgs e)
    {
        CloseQuickEventPopup(clearSelection: true);

        var canPaste = ViewModel.HasCopiedCalendarItem && ViewModel.Readiness.IsReady;
        var target = e.Target;
        var hasTime = e.HasTime;

        new WinoContextFlyout
        {
            ItemsSource = new ContextFlyoutMenuEntry[]
            {
                new ContextFlyoutCommandEntry
                {
                    Text = Translator.CalendarContextMenu_Paste,
                    IsEnabled = canPaste,
                    AutomationId = "CalendarContextPaste",
                    Command = new AsyncRelayCommand(() => ViewModel.PasteCalendarItemAsync(target, hasTime), () => canPaste)
                }
            }
        }.ShowAt(CalendarSurface, WinoContextFlyoutHelper.CreatePointerAlignedOptions(e.Position));
    }

    private void CalendarSurfaceDayDoubleTapped(object? sender, CalendarPeriodEventArgs e)
    {
        CloseQuickEventPopup(clearSelection: true);
        CalendarShellClient.OpenDayView(e.AnchorDate);
    }

    private void CalendarSurfaceTodayRequested(object? sender, EventArgs e)
    {
        var command = CalendarShellClient.TodayClickedCommand;

        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ViewModel.VisibleDateRangeText) or nameof(ViewModel.VisibleWeekNumberText))
        {
            RefreshCalendarToolbar();
        }
        else if (e.PropertyName == nameof(ViewModel.IsCalendarModeReady) && !ViewModel.IsCalendarModeReady)
        {
            CloseQuickEventPopup(clearSelection: true);
        }
    }

    private void CalendarShellClientPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ICalendarShellClient.VisibleDateRangeText))
        {
            RefreshCalendarToolbar();
        }
    }

    private void CalendarStatePersistenceServiceChanged(object? sender, string propertyName)
    {
        if (propertyName == nameof(IStatePersistanceService.CalendarDisplayType) ||
            propertyName == nameof(IStatePersistanceService.DayDisplayCount))
        {
            RefreshCalendarToolbar();
        }
    }

    private void RefreshCalendarToolbar()
    {
        CalendarToolbar.VisibleDateRangeText = CalendarShellClient.VisibleDateRangeText;
        CalendarToolbar.VisibleWeekNumberText = ViewModel.VisibleWeekNumberText;
        CalendarToolbar.TodayClickedCommand = CalendarShellClient.TodayClickedCommand;
        CalendarToolbar.PrintClickedCommand = ViewModel.PrintCalendarCommand;
        CalendarToolbar.DisplayDayCount = CalendarShellClient.StatePersistenceService.DayDisplayCount;

        if (CalendarToolbar.WeekViewType != ViewModel.WeekViewType)
        {
            CalendarToolbar.WeekViewType = ViewModel.WeekViewType;
        }

        if (CalendarToolbar.SelectedType != CalendarShellClient.StatePersistenceService.CalendarDisplayType)
        {
            CalendarToolbar.SelectedType = CalendarShellClient.StatePersistenceService.CalendarDisplayType;
        }
    }

    private void AttachNavigationLifetimeEvents()
    {
        if (_hasAttachedNavigationLifetimeEvents)
        {
            return;
        }

        _calendarTypeSelectorChangedToken = CalendarToolbar.RegisterSelectedTypeChanged(CalendarTypeSelectorSelectedTypeChanged);
        _calendarWeekViewTypeChangedToken = CalendarToolbar.RegisterWeekViewTypeChanged(CalendarWeekViewTypeChanged);
        CalendarToolbar.PreviousDateRequested += CalendarToolbarPreviousDateRequested;
        CalendarToolbar.NextDateRequested += CalendarToolbarNextDateRequested;
        CalendarSurface.PeriodSettled += CalendarSurfacePeriodSettled;
        CalendarSurface.TodayRequested += CalendarSurfaceTodayRequested;
        CalendarSurface.DayDoubleTapped += CalendarSurfaceDayDoubleTapped;
        CalendarYearSurface.DateInvoked += CalendarYearSurfaceDateInvoked;
        CalendarYearSurface.MonthInvoked += CalendarYearSurfaceMonthInvoked;
        CalendarSurface.EmptyAreaContextRequested += CalendarSurfaceEmptyAreaContextRequested;
        ViewModel.QuickEventCancellationRequested += ViewModelQuickEventCancellationRequested;
        CalendarSurface.ViewportPeriodChanged += CalendarSurfaceViewportPeriodChanged;
        ViewModel.PropertyChanged += ViewModelPropertyChanged;
        CalendarShellClient.PropertyChanged += CalendarShellClientPropertyChanged;
        CalendarShellClient.StatePersistenceService.StatePropertyChanged += CalendarStatePersistenceServiceChanged;
        _hasAttachedNavigationLifetimeEvents = true;
    }

    private void DetachNavigationLifetimeEvents()
    {
        if (!_hasAttachedNavigationLifetimeEvents)
        {
            return;
        }

        CloseQuickEventPopup(clearSelection: true);
        Bindings.StopTracking();
        CalendarToolbar.UnregisterSelectedTypeChanged(_calendarTypeSelectorChangedToken);
        CalendarToolbar.UnregisterWeekViewTypeChanged(_calendarWeekViewTypeChangedToken);
        CalendarToolbar.PreviousDateRequested -= CalendarToolbarPreviousDateRequested;
        CalendarToolbar.NextDateRequested -= CalendarToolbarNextDateRequested;
        CalendarSurface.PeriodSettled -= CalendarSurfacePeriodSettled;
        CalendarSurface.TodayRequested -= CalendarSurfaceTodayRequested;
        CalendarSurface.DayDoubleTapped -= CalendarSurfaceDayDoubleTapped;
        CalendarYearSurface.DateInvoked -= CalendarYearSurfaceDateInvoked;
        CalendarYearSurface.MonthInvoked -= CalendarYearSurfaceMonthInvoked;
        CalendarSurface.EmptyAreaContextRequested -= CalendarSurfaceEmptyAreaContextRequested;
        ViewModel.QuickEventCancellationRequested -= ViewModelQuickEventCancellationRequested;
        CalendarSurface.ViewportPeriodChanged -= CalendarSurfaceViewportPeriodChanged;
        ViewModel.PropertyChanged -= ViewModelPropertyChanged;
        CalendarShellClient.PropertyChanged -= CalendarShellClientPropertyChanged;
        CalendarShellClient.StatePersistenceService.StatePropertyChanged -= CalendarStatePersistenceServiceChanged;
        _searchCancellationTokenSource?.Cancel();
        _searchCancellationTokenSource?.Dispose();
        _searchCancellationTokenSource = null;
        _hasAttachedNavigationLifetimeEvents = false;
    }

    private async void SaveQuickEventClicked(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.SaveQuickEventCommand.CanExecute(null))
        {
            return;
        }

        _suppressSelectionResetOnPopupClose = true;

        try
        {
            QuickEventPopupDialog.IsOpen = false;
            await ViewModel.SaveQuickEventCommand.ExecuteAsync(null);
        }
        finally
        {
            _suppressSelectionResetOnPopupClose = false;
            ViewModel.SelectedQuickEventDate = null;
        }
    }

    private void MoreDetailsClicked(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.GoToEventComposePageCommand.CanExecute(null))
        {
            return;
        }

        _suppressSelectionResetOnPopupClose = true;

        try
        {
            QuickEventPopupDialog.IsOpen = false;
            ViewModel.GoToEventComposePageCommand.Execute(null);
        }
        finally
        {
            _suppressSelectionResetOnPopupClose = false;
            ViewModel.SelectedQuickEventDate = null;
        }
    }

    private void CloseQuickEventPopup(bool clearSelection)
    {
        CalendarSurface.CancelPendingTap();
        _suppressSelectionResetOnPopupClose = !clearSelection;
        QuickEventPopupDialog.IsOpen = false;
        _suppressSelectionResetOnPopupClose = false;

        if (clearSelection)
        {
            ViewModel.SelectedQuickEventDate = null;
        }
    }
}
