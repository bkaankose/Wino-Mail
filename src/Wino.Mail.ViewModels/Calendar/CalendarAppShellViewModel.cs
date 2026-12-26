using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Itenso.TimePeriod;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Collections;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.ViewModels.Calendar.Interfaces;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels.Calendar;

public partial class CalendarAppShellViewModel : CalendarBaseViewModel,
    ICalendarShellClient,
    IRecipient<CalendarDisplayTypeChangedMessage>,
    IRecipient<AccountRemovedMessage>,
    IRecipient<AccountLayoutChanged>,
    IRecipient<PreferenceChangedMessage>,
    IRecipient<TaskStateChanged>,
    IRecipient<BulkTaskChanged>
{
    public IPreferencesService PreferencesService { get; }
    public IStatePersistanceService StatePersistenceService { get; }
    public IAccountCalendarStateService AccountCalendarStateService { get; }
    public INavigationService NavigationService { get; }
    public WinoApplicationMode Mode => WinoApplicationMode.Calendar;
    public VisibleDateRange CurrentVisibleRange => CalendarPage.CurrentVisibleRange;
    public string VisibleDateRangeText => CalendarPage.VisibleDateRangeText;
    System.Collections.IEnumerable ICalendarShellClient.GroupedAccountCalendars => AccountCalendarStateService.GroupedAccountCalendars;
    System.Collections.IEnumerable ICalendarShellClient.DateNavigationHeaderItems => DateNavigationHeaderItems;
    object IShellMenuProvider.SelectedMenuItem
    {
        get => null;
        set { }
    }
    System.Windows.Input.ICommand ICalendarShellClient.TodayClickedCommand => TodayClickedCommand;
    System.Windows.Input.ICommand ICalendarShellClient.DateClickedCommand => DateClickedCommand;
    System.Windows.Input.ICommand ICalendarShellClient.PreviousDateRangeCommand => PreviousDateRangeCommand;
    System.Windows.Input.ICommand ICalendarShellClient.NextDateRangeCommand => NextDateRangeCommand;
    System.Windows.Input.ICommand ICalendarShellClient.SyncCommand => SyncCommand;

    public bool CanSynchronizeCalendars => !AccountCalendarStateService.IsAnySynchronizationInProgress;

    public CalendarEventDays EventDays { get; }

    public MenuItemCollection MenuItems { get; private set; }
    public MenuItemCollection FooterItems { get; private set; }

    [ObservableProperty]
    public partial int SelectedMenuItemIndex { get; set; } = -1;

    [ObservableProperty]
    public partial ObservableRangeCollection<string> DateNavigationHeaderItems { get; set; } = [];

    [ObservableProperty]
    public partial int SelectedDateNavigationHeaderIndex { get; set; }

    public bool IsVerticalCalendar => StatePersistenceService.CalendarDisplayType == CalendarDisplayType.Month;

    private readonly SettingsItem _settingsItem = new();
    private readonly SemaphoreSlim _accountCalendarUpdateSemaphoreSlim = new(1);
    private readonly Lazy<CalendarPageViewModel> _lazyCalendarPageViewModel;
    private bool _isCalendarPageSubscriptionAttached;
    private readonly IMailDialogService _dialogService;
    private readonly IAccountService _accountService;
    private readonly ICalendarService _calendarService;
    private readonly IDateContextProvider _dateContextProvider;
    private readonly ITaskQueryService _taskQueryService;
    private bool _runtimeSubscriptionsAttached;
    private bool _hasRegisteredPersistentRecipients;
    private bool _suppressDisplayTypeNavigation;
    private DateTime? _navigationDate;
    private bool _isPresentationActive = true;

    // Windows keeps the original always-presented policy. A retained head can
    // defer range requests without tearing down provider subscriptions on children.
    public void SetPresentationActive(bool isActive) => _isPresentationActive = isActive;

    public CalendarPageNavigationArgs ConsumeDeferredNavigation()
    {
        if (!_navigationDate.HasValue) return null;
        var args = new CalendarPageNavigationArgs { NavigationDate = _navigationDate.Value };
        _navigationDate = null;
        return args;
    }
    private bool _isPreparedForShellShutdown;

    private readonly ISynchronizationManager _synchronizationManager;

    public CalendarAppShellViewModel(
        IMessenger messenger,
        ISynchronizationManager synchronizationManager,
        IPreferencesService preferencesService,
        IStatePersistanceService statePersistanceService,
        IAccountService accountService,
        ICalendarService calendarService,
        IAccountCalendarStateService accountCalendarStateService,
        INavigationService navigationService,
        Lazy<CalendarPageViewModel> calendarPageViewModel,
        IMailDialogService dialogService,
        IDateContextProvider dateContextProvider,
        ITaskQueryService taskQueryService) : base(messenger)
    {
        _synchronizationManager = synchronizationManager;
        PreferencesService = preferencesService;
        StatePersistenceService = statePersistanceService;
        AccountCalendarStateService = accountCalendarStateService;
        NavigationService = navigationService;
        _accountService = accountService;
        _calendarService = calendarService;
        _lazyCalendarPageViewModel = calendarPageViewModel;
        _dialogService = dialogService;
        _dateContextProvider = dateContextProvider;
        _taskQueryService = taskQueryService;

        AccountCalendarStateService.PropertyChanged += AccountCalendarStateServicePropertyChanged;
        EventDays = new CalendarEventDays(LoadDaysWithEventsAsync);
    }

    private async Task<HashSet<DateOnly>> LoadDaysWithEventsAsync(DateOnly start, DateOnly end)
    {
        List<AccountCalendarViewModel> calendars = [];
        await ExecuteUIThread(() => calendars = AccountCalendarStateService.ActiveCalendars.ToList()).ConfigureAwait(false);

        var period = new TimeRange(start.ToDateTime(TimeOnly.MinValue), end.ToDateTime(TimeOnly.MinValue));
        var days = new HashSet<DateOnly>();

        foreach (var calendar in calendars)
        {
            var items = await _calendarService.GetCalendarEventsAsync(calendar, period).ConfigureAwait(false) ?? [];
            foreach (var item in items)
            {
                if (item.IsRecurringParent || item.IsHidden)
                    continue;

                CalendarEventDays.AddEventDays(days, item.LocalStartDate, item.LocalEndDate, start, end);
            }
        }

        // Open tasks count where the calendar shows them (CalendarDueTasksViewModel).
        if (PreferencesService.ShowTasksInCalendar)
        {
            var tasks = await _taskQueryService.GetTasksAsync(view: TaskViewKind.Planned, sort: TaskSortKind.DueDate).ConfigureAwait(false) ?? [];
            foreach (var task in tasks)
            {
                if (task.IsCompleted || task.DueDate is not { } dueDate)
                    continue;

                var day = DateOnly.FromDateTime(dueDate);
                if (day >= start && day < end)
                    days.Add(day);
            }
        }

        return days;
    }

    protected override void OnCalendarItemAdded(CalendarItem calendarItem, EntityUpdateSource source) => EventDays.Refresh();
    protected override void OnCalendarItemUpdated(CalendarItem calendarItem, EntityUpdateSource source) => EventDays.Refresh();
    protected override void OnCalendarItemDeleted(CalendarItem calendarItem, EntityUpdateSource source) => EventDays.Refresh();

    /// <summary>
    /// Resolved on first use so that never opening the calendar never builds the calendar
    /// page view model and everything hanging off it.
    /// </summary>
    private CalendarPageViewModel CalendarPage
    {
        get
        {
            var calendarPageViewModel = _lazyCalendarPageViewModel.Value;

            if (!_isCalendarPageSubscriptionAttached)
            {
                calendarPageViewModel.PropertyChanged += CalendarPageViewModelPropertyChanged;
                _isCalendarPageSubscriptionAttached = true;
            }

            return calendarPageViewModel;
        }
    }

    protected override void OnDispatcherAssigned()
    {
        base.OnDispatcherAssigned();

        _isPreparedForShellShutdown = false;
        _hasCompletedAccountCalendarInitialization = false;
        AccountCalendarStateService.Dispatcher = Dispatcher;
        MenuItems = new MenuItemCollection();
        FooterItems = new MenuItemCollection();
        BuildShellMenu();
        _ = RefreshFooterItemsAsync(false);
    }

    private void CalendarPageViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CalendarPageViewModel.CurrentVisibleRange))
        {
            OnPropertyChanged(nameof(CurrentVisibleRange));
        }

        if (e.PropertyName == nameof(CalendarPageViewModel.CurrentVisibleRange) ||
            e.PropertyName == nameof(CalendarPageViewModel.VisibleDateRangeText))
        {
            OnPropertyChanged(nameof(VisibleDateRangeText));
            UpdateDateNavigationHeaderItems();
        }

        if (e.PropertyName == nameof(CalendarPageViewModel.IsCalendarModeReady))
        {
            // Unavailable commands stay visible and disabled.
            _newEventMenuItem.IsEnabled = CalendarPage.IsCalendarModeReady;
        }
    }

    public void SetDisplayTypeWithoutNavigation(CalendarDisplayType displayType)
    {
        _suppressDisplayTypeNavigation = true;
        try { StatePersistenceService.CalendarDisplayType = displayType; }
        finally { _suppressDisplayTypeNavigation = false; }
    }

    private void PrefefencesChanged(object sender, string e)
    {
        if (e != nameof(StatePersistenceService.CalendarDisplayType))
            return;

        Messenger.Send(new CalendarDisplayTypeChangedMessage(StatePersistenceService.CalendarDisplayType));
        OnPropertyChanged(nameof(IsVerticalCalendar));
        UpdateDateNavigationHeaderItems();

        if (!_suppressDisplayTypeNavigation)
        {
            NavigateCalendarDate(GetDisplayTypeSwitchDate());
        }
    }

    public async void Receive(PreferenceChangedMessage message)
    {
        if (message.PropertyName == nameof(IPreferencesService.IsStoreUpdateNotificationsEnabled))
        {
            await RefreshFooterItemsAsync(false);
        }

        if (message.PropertyName == nameof(IPreferencesService.IsCalendarAccountsGrouped))
        {
            await ApplyCalendarGroupingPreferenceChangeAsync();
        }

        if (message.PropertyName == nameof(IPreferencesService.ShowTasksInCalendar))
        {
            EventDays.Refresh();
        }
    }

    public void Receive(TaskStateChanged message) => EventDays.Refresh();

    public void Receive(BulkTaskChanged message) => EventDays.Refresh();

    internal Task ApplyCalendarGroupingPreferenceChangeAsync()
        => ExecuteUIThread(SyncShellMenuItems);

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeNavigationAsync(mode, parameters);

    public async Task InitializeNavigationAsync(NavigationMode mode, object? parameters, bool requestInitialNavigation = true)
    {
        if (!_hasRegisteredPersistentRecipients)
        {
            RegisterRecipients();
            _hasRegisteredPersistentRecipients = true;
        }

        AttachRuntimeSubscriptions();

        var activationContext = parameters as ShellModeActivationContext;
        var shouldRunStartupFlows = activationContext?.IsInitialActivation ?? true;
        var navigationArgs = activationContext?.Parameter as CalendarPageNavigationArgs;
        var composeArgs = activationContext?.Parameter as CalendarEventComposeNavigationArgs;

        // Preference changes are only relevant while the calendar shell is active, so they stay
        // outside the persistent recipients registered above.
        Messenger.Unregister<PreferenceChangedMessage>(this);
        Messenger.Register<PreferenceChangedMessage>(this);

        await RefreshFooterItemsAsync(mode == NavigationMode.New);
        UpdateDateNavigationHeaderItems();
        await InitializeAccountCalendarsAsync();
        ValidateConfiguredNewEventCalendar();

        // A head presenting the calendar root itself awaits provider readiness without
        // requesting another root route. Windows retains the original navigation path.
        if (!requestInitialNavigation) return;

        if (composeArgs != null)
        {
            if (!await PrepareImportedComposeArgsAsync(composeArgs))
            {
                TodayClicked();
                return;
            }

            NavigationService.Navigate(WinoPage.CalendarEventComposePage, composeArgs);

            if (composeArgs.HasUnsupportedImportContent)
            {
                _dialogService.InfoBarMessage(
                    Translator.FileActivation_ImportWarningTitle,
                    Translator.FileActivation_CalendarImportWarningMessage,
                    InfoBarMessageType.Warning);
            }
        }
        else if (navigationArgs != null)
        {
            NavigationService.Navigate(WinoPage.CalendarPage, navigationArgs);
        }
        else if (shouldRunStartupFlows || CalendarPage.CurrentVisibleRange == null)
        {
            TodayClicked();
        }
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        DetachRuntimeSubscriptions();
        Messenger.Unregister<PreferenceChangedMessage>(this);
        _ = ExecuteUIThread(() =>
        {
            DateNavigationHeaderItems.Clear();
            AccountCalendarStateService.ClearGroupedAccountCalendars();
            SelectedDateNavigationHeaderIndex = -1;
        });
        CalendarPage.CleanupForShellDeactivation();
    }

    public void PrepareForShellShutdown()
    {
        if (_isPreparedForShellShutdown)
            return;

        _isPreparedForShellShutdown = true;
        DetachRuntimeSubscriptions();
        Messenger.Unregister<PreferenceChangedMessage>(this);

        if (_hasRegisteredPersistentRecipients)
        {
            UnregisterRecipients();
            _hasRegisteredPersistentRecipients = false;
        }

        DateNavigationHeaderItems.Clear();
        SelectedDateNavigationHeaderIndex = -1;
        SelectedMenuItemIndex = -1;
        MenuItems?.Clear();
        FooterItems?.Clear();
        AccountCalendarStateService.ClearGroupedAccountCalendars();

        ClearShellMenuItemCaches();
        _datePickerMenuItem = null;
        ShellMenu = null;

        if (_lazyCalendarPageViewModel.IsValueCreated)
        {
            var calendarPage = _lazyCalendarPageViewModel.Value;

            if (_isCalendarPageSubscriptionAttached)
            {
                calendarPage.PropertyChanged -= CalendarPageViewModelPropertyChanged;
                _isCalendarPageSubscriptionAttached = false;
            }

            calendarPage.CleanupForShellDeactivation();
        }

        AccountCalendarStateService.Dispatcher = null;
    }

    private void AccountCalendarStateServicePropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IAccountCalendarStateService.IsAnySynchronizationInProgress))
            return;

        _ = ExecuteUIThread(() =>
        {
            OnPropertyChanged(nameof(CanSynchronizeCalendars));
            SyncCommand.NotifyCanExecuteChanged();
            RefreshShellSynchronizationState();
        });
    }

    private void AttachRuntimeSubscriptions()
    {
        if (_runtimeSubscriptionsAttached)
            return;

        AccountCalendarStateService.AccountCalendarSelectionStateChanged += UpdateAccountCalendarRequested;
        AccountCalendarStateService.CollectiveAccountGroupSelectionStateChanged += AccountCalendarStateCollectivelyChanged;
        StatePersistenceService.StatePropertyChanged += PrefefencesChanged;
        _runtimeSubscriptionsAttached = true;
    }

    private void DetachRuntimeSubscriptions()
    {
        if (!_runtimeSubscriptionsAttached)
            return;

        AccountCalendarStateService.AccountCalendarSelectionStateChanged -= UpdateAccountCalendarRequested;
        AccountCalendarStateService.CollectiveAccountGroupSelectionStateChanged -= AccountCalendarStateCollectivelyChanged;
        StatePersistenceService.StatePropertyChanged -= PrefefencesChanged;
        DetachAccountCalendarSubscription();
        _runtimeSubscriptionsAttached = false;
    }

    private async Task RefreshFooterItemsAsync(bool showNotification)
    {
        await ExecuteUIThread(() =>
        {
            FooterItems.Clear();
        });
    }

    private async void AccountCalendarStateCollectivelyChanged(object sender, GroupedAccountCalendarViewModel e)
    {
        EventDays.Refresh();

        try
        {
            await _accountCalendarUpdateSemaphoreSlim.WaitAsync();

            foreach (var calendar in e.AccountCalendars)
            {
                await _calendarService.UpdateAccountCalendarAsync(calendar.AccountCalendar).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error while waiting for account calendar update semaphore.");
        }
        finally
        {
            _accountCalendarUpdateSemaphoreSlim.Release();
        }
    }

    private async void UpdateAccountCalendarRequested(object sender, AccountCalendarViewModel e)
    {
        EventDays.Refresh();
        await _calendarService.UpdateAccountCalendarAsync(e.AccountCalendar).ConfigureAwait(false);
    }

    private async Task InitializeAccountCalendarsAsync()
    {
        // Runs overlap (activation into a new shell window while an account message is handled, for
        // example). Each run clears and refills the shared list, so an older run that kept adding
        // after a newer one cleared it added every account twice and crashed the menu build (#1303).
        var version = Interlocked.Increment(ref _accountCalendarInitializationVersion);
        bool IsCurrent() => Volatile.Read(ref _accountCalendarInitializationVersion) == version;

        _isAccountCalendarInitializationInProgress = true;
        try
        {
            await Dispatcher.ExecuteOnUIThread(() => AccountCalendarStateService.ClearGroupedAccountCalendars());

            var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
            var accountGroups = await _accountService.GetAccountGroupsAsync().ConfigureAwait(false);
            await ExecuteUIThread(() => _accountGroups = accountGroups).ConfigureAwait(false);

            foreach (var account in accounts)
            {
                if (!IsCurrent())
                    return;

                if (!GroupedAccountCalendarViewModel.SupportsCalendar(account))
                    continue;

                var accountCalendars = await _calendarService.GetAccountCalendarsAsync(account.Id).ConfigureAwait(false);
                if (accountCalendars.Count == 0)
                    continue;

                var calendarViewModels = accountCalendars.Select(calendar => new AccountCalendarViewModel(account, calendar)).ToList();
                var groupedAccountCalendarViewModel = new GroupedAccountCalendarViewModel(account, calendarViewModels);

                await Dispatcher.ExecuteOnUIThread(() =>
                {
                    if (!IsCurrent())
                        return;

                    AccountCalendarStateService.AddGroupedAccountCalendar(groupedAccountCalendarViewModel);

                    // The title bar button is bound before this runs, so it has to be told that
                    // there is now something to synchronize.
                    RefreshShellSynchronizationState();
                });
            }
        }
        finally
        {
            if (IsCurrent())
            {
                _isAccountCalendarInitializationInProgress = false;
                await ExecuteUIThread(CompleteAccountCalendarInitialization);
                EventDays.Refresh();
            }
        }
    }

    private void NavigateCalendarDate(DateTime date)
    {
        _navigationDate = date.Date;
        ForceNavigateCalendarDate();
    }

    private void ForceNavigateCalendarDate()
    {
        if (!_isPresentationActive) return;
        var args = new CalendarPageNavigationArgs
        {
            NavigationDate = _navigationDate ?? DateTime.Now.Date
        };

        NavigationService.Navigate(WinoPage.CalendarPage, args);
        _navigationDate = null;
    }

    [RelayCommand(CanExecute = nameof(CanSynchronizeCalendars))]
    private async Task Sync()
    {
        var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
        foreach (var account in accounts.Where(account => account.HasRemoteCalendarSource()))
        {
            Messenger.Send(new NewCalendarSynchronizationRequested(new CalendarSynchronizationOptions
            {
                AccountId = account.Id,
                Type = CalendarSynchronizationType.Strict
            }));
        }
    }

    private Task SynchronizeAccountAsync(Guid accountId)
    {
        Messenger.Send(new NewCalendarSynchronizationRequested(new CalendarSynchronizationOptions
        {
            AccountId = accountId,
            Type = CalendarSynchronizationType.Strict
        }));
        RefreshShellSynchronizationState();

        return Task.CompletedTask;
    }

    public void OpenDayView(DateOnly date)
    {
        SetDisplayTypeWithoutNavigation(CalendarDisplayType.Day);
        NavigateCalendarDate(date.ToDateTime(TimeOnly.MinValue));
    }

    public void OpenMonthView(DateOnly date)
    {
        SetDisplayTypeWithoutNavigation(CalendarDisplayType.Month);
        NavigateCalendarDate(date.ToDateTime(TimeOnly.MinValue));
    }

    private DateTime GetDisplayTypeSwitchDate()
    {
        var today = _dateContextProvider.GetToday();
        var settings = PreferencesService.GetCurrentCalendarSettings();
        var referenceRange = CurrentVisibleRange
                             ?? CalendarRangeResolver.Resolve(new CalendarDisplayRequest(StatePersistenceService.CalendarDisplayType, today), settings, today);
        var targetRange = CalendarRangeResolver.ChangeDisplayType(referenceRange, StatePersistenceService.CalendarDisplayType, settings, today);
        return targetRange.AnchorDate.ToDateTime(TimeOnly.MinValue);
    }

    [RelayCommand]
    private void TodayClicked()
    {
        CalendarPage.CancelPendingQuickEvent();
        CalendarPage.AnnounceNextVisibleRange();
        var today = _dateContextProvider.GetToday();

        if (StatePersistenceService.CalendarDisplayType == CalendarDisplayType.WorkWeek)
        {
            var settings = PreferencesService.GetCurrentCalendarSettings();
            var todayWorkWeek = CalendarRangeResolver.Resolve(
                new CalendarDisplayRequest(CalendarDisplayType.WorkWeek, today),
                settings,
                today);

            if (!todayWorkWeek.Contains(today))
            {
                _suppressDisplayTypeNavigation = true;

                try
                {
                    StatePersistenceService.CalendarDisplayType = CalendarDisplayType.Week;
                }
                finally
                {
                    _suppressDisplayTypeNavigation = false;
                }
            }
        }

        NavigateCalendarDate(today.ToDateTime(TimeOnly.MinValue));
    }

    [RelayCommand]
    private void PreviousDateRange()
    {
        CalendarPage.CancelPendingQuickEvent();
        CalendarPage.AnnounceNextVisibleRange();
        NavigateRelativePeriod(-1);
    }

    [RelayCommand]
    private void NextDateRange()
    {
        CalendarPage.CancelPendingQuickEvent();
        CalendarPage.AnnounceNextVisibleRange();
        NavigateRelativePeriod(1);
    }

    private void NavigateRelativePeriod(int direction)
    {
        var today = _dateContextProvider.GetToday();
        var settings = PreferencesService.GetCurrentCalendarSettings();
        var referenceRange = CurrentVisibleRange
                             ?? CalendarRangeResolver.Resolve(new CalendarDisplayRequest(StatePersistenceService.CalendarDisplayType, today), settings, today);
        var targetRange = CalendarRangeResolver.Navigate(referenceRange, direction, settings, today);
        NavigateCalendarDate(targetRange.AnchorDate.ToDateTime(TimeOnly.MinValue));
    }

    public async Task HandleNavigationItemInvokedAsync(IMenuItem menuItem)
    {
        switch (menuItem)
        {
            case CalendarAccountMenuItem accountMenuItem:
                SelectCalendarAccount(accountMenuItem.Account.Id);
                break;
            case UngroupedCalendarMenuItem calendarMenuItem:
                calendarMenuItem.Toggle();
                break;
            case NewMailMenuItem:
                await NewEventAsync().ConfigureAwait(false);
                break;
            case SettingsItem:
                NavigationService.Navigate(WinoPage.SettingsPage);
                break;
        }
    }

    [RelayCommand]
    private async Task NewEventAsync()
    {
        CalendarPage.CancelPendingQuickEvent();

        // The pane entry, the command and the shortcut can all fire for one activation (UI Automation
        // invokes the pane entry and selects it), so a second request while the picker is open is dropped.
        if (_isNewEventFlowRunning)
            return;

        _isNewEventFlowRunning = true;

        try
        {
            await RunNewEventFlowAsync();
        }
        finally
        {
            _isNewEventFlowRunning = false;
        }
    }

    private bool _isNewEventFlowRunning;

    private async Task RunNewEventFlowAsync()
    {
        // The pane entry, the shortcut and the command all land here.
        var readiness = CalendarPage.Readiness;
        if (!await readiness.EnsureReadyAsync())
        {
            _dialogService.InfoBarMessage(readiness.Title, readiness.Message, InfoBarMessageType.Warning);
            return;
        }

        // New events cannot be written to read-only calendars, so the picker never offers them.
        var availableGroups = BuildWritableCalendarPickerGroups(AccountCalendarStateService.GroupedAccountCalendars);

        // With a single writable calendar there is nothing to choose: it wins over the New event setting.
        var pickedCalendar = availableGroups is [{ Calendars: [var onlyCalendar] }]
            ? onlyCalendar
            : TryResolveConfiguredNewEventCalendar();
        var isCalendarChosen = false;

        if (pickedCalendar == null)
        {
            if (availableGroups.Count == 0)
            {
                _dialogService.InfoBarMessage(
                    Translator.CalendarEventCompose_NoCalendarsTitle,
                    Translator.CalendarEventCompose_NoCalendarsMessage,
                    InfoBarMessageType.Warning);
                return;
            }

            var pickingResult = await _dialogService.ShowSingleCalendarPickerDialogAsync(availableGroups);
            if (pickingResult.ShouldNavigateToCalendarSettings)
            {
                NavigationService.Navigate(WinoPage.CalendarPreferenceSettingsPage);
                return;
            }

            pickedCalendar = pickingResult.PickedCalendar;
            isCalendarChosen = true;
        }

        if (pickedCalendar == null)
            return;

        var (startDate, endDate) = GetDefaultComposeDateRange();

        NavigationService.Navigate(WinoPage.CalendarEventComposePage, new CalendarEventComposeNavigationArgs
        {
            SelectedCalendarId = pickedCalendar.Id,
            IsCalendarChosen = isCalendarChosen,
            StartDate = startDate,
            EndDate = endDate,
            UsesDefaultTime = true
        });
    }

    public override async Task KeyboardShortcutHook(KeyboardShortcutTriggerDetails args)
    {
        if (args.Handled || args.Mode != WinoApplicationMode.Calendar)
            return;

        if (args.Action == KeyboardShortcutAction.NewEvent)
        {
            await NewEventAsync();
            args.Handled = true;
        }
    }

    [RelayCommand]
    private void DateClicked(CalendarViewDayClickedEventArgs clickedDateArgs)
    {
        CalendarPage.CancelPendingQuickEvent();
        NavigateCalendarDate(clickedDateArgs.ClickedDate);
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();

        UnregisterRecipients();

        Messenger.Register<CalendarDisplayTypeChangedMessage>(this);
        Messenger.Register<AccountRemovedMessage>(this);
        Messenger.Register<AccountLayoutChanged>(this);
        Messenger.Register<TaskStateChanged>(this);
        Messenger.Register<BulkTaskChanged>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();

        Messenger.Unregister<CalendarDisplayTypeChangedMessage>(this);
        Messenger.Unregister<AccountRemovedMessage>(this);
        Messenger.Unregister<AccountLayoutChanged>(this);
        Messenger.Unregister<TaskStateChanged>(this);
        Messenger.Unregister<BulkTaskChanged>(this);
    }

    private void UpdateDateNavigationHeaderItems()
    {
        var headerText = VisibleDateRangeText;
        DateNavigationHeaderItems.ReplaceRange(string.IsNullOrWhiteSpace(headerText)
            ? Array.Empty<string>()
            : new[] { headerText });
        SelectedDateNavigationHeaderIndex = DateNavigationHeaderItems.Count > 0 ? 0 : -1;
    }

    public async void Receive(CalendarDisplayTypeChangedMessage message)
    {
        await ExecuteUIThread(() =>
        {
            OnPropertyChanged(nameof(IsVerticalCalendar));
            UpdateDateNavigationHeaderItems();
        });
    }

    public async void Receive(AccountLayoutChanged message)
    {
        // An inactive calendar mode reads the new layout when it is activated again.
        if (!_runtimeSubscriptionsAttached || Dispatcher == null)
            return;

        await InitializeAccountCalendarsAsync().ConfigureAwait(false);
    }

    public async void Receive(AccountRemovedMessage message)
    {
        await InitializeAccountCalendarsAsync().ConfigureAwait(false);
        await ExecuteUIThread(ValidateConfiguredNewEventCalendar);
    }

    private AccountCalendar TryResolveConfiguredNewEventCalendar()
    {
        ValidateConfiguredNewEventCalendar();

        if (PreferencesService.NewEventButtonBehavior != NewEventButtonBehavior.AlwaysUseSpecificCalendar
            || !PreferencesService.DefaultNewEventCalendarId.HasValue)
        {
            return null;
        }

        return AccountCalendarStateService.AllCalendars
            .FirstOrDefault(calendar => calendar.Id == PreferencesService.DefaultNewEventCalendarId.Value && !calendar.IsReadOnly)?
            .AccountCalendar;
    }

    /// <summary>
    /// Picker groups for a new event: read-only calendars are left out, and accounts left without
    /// a writable calendar are dropped.
    /// </summary>
    internal static List<CalendarPickerAccountGroup> BuildWritableCalendarPickerGroups(IEnumerable<GroupedAccountCalendarViewModel> groups)
        => groups
            .Select(group => new CalendarPickerAccountGroup
            {
                Account = group.Account,
                Calendars = group.AccountCalendars
                    .Select(calendar => calendar.AccountCalendar)
                    .Where(calendar => !calendar.IsReadOnly)
                    .ToList()
            })
            .Where(group => group.Calendars.Count > 0)
            .ToList();

    internal async Task<bool> PrepareImportedComposeArgsAsync(CalendarEventComposeNavigationArgs composeArgs)
    {
        if (!composeArgs.RequireCalendarPickerWhenUnresolved)
            return true;

        var accounts = await _accountService.GetAccountsAsync();
        var aliasesByAccount = await Task.WhenAll(accounts.Select(async account => new
        {
            Account = account,
            Aliases = await _accountService.GetAccountAliasesAsync(account.Id)
        }));

        var hints = composeArgs.AccountAddressHints.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matchedAccounts = aliasesByAccount
            .Where(entry => hints.Contains(entry.Account.Address) ||
                            entry.Aliases.Any(alias => hints.Contains(alias.AliasAddress)))
            .Select(entry => entry.Account)
            .DistinctBy(account => account.Id)
            .ToList();

        AccountCalendar pickedCalendar = null;
        if (matchedAccounts.Count == 1)
        {
            pickedCalendar = AccountCalendarStateService.AllCalendars
                .Where(calendar => calendar.Account.Id == matchedAccounts[0].Id && !calendar.IsReadOnly)
                .OrderByDescending(calendar => calendar.IsPrimary)
                .Select(calendar => calendar.AccountCalendar)
                .FirstOrDefault(calendar => calendar.IsPrimary);
        }

        if (pickedCalendar == null)
        {
            var availableGroups = BuildWritableCalendarPickerGroups(AccountCalendarStateService.GroupedAccountCalendars);

            if (availableGroups.Count == 0)
            {
                _dialogService.InfoBarMessage(
                    Translator.CalendarEventCompose_NoCalendarsTitle,
                    Translator.FileActivation_NoWritableCalendarsMessage,
                    InfoBarMessageType.Warning);
                return false;
            }

            var pickingResult = await _dialogService.ShowSingleCalendarPickerDialogAsync(availableGroups);
            if (pickingResult.ShouldNavigateToCalendarSettings)
            {
                NavigationService.Navigate(WinoPage.CalendarPreferenceSettingsPage);
                return false;
            }

            pickedCalendar = pickingResult.PickedCalendar;
        }

        if (pickedCalendar == null)
            return false;

        composeArgs.SelectedCalendarId = pickedCalendar.Id;

        var selectedAccount = aliasesByAccount.FirstOrDefault(entry => entry.Account.Id == pickedCalendar.AccountId);
        if (selectedAccount != null)
        {
            var ownAddresses = selectedAccount.Aliases
                .Select(alias => alias.AliasAddress)
                .Append(selectedAccount.Account.Address)
                .Where(address => !string.IsNullOrWhiteSpace(address))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            composeArgs.Attendees.RemoveAll(attendee => ownAddresses.Contains(attendee.Email));
        }

        return true;
    }

    private void ValidateConfiguredNewEventCalendar()
    {
        if (PreferencesService.NewEventButtonBehavior != NewEventButtonBehavior.AlwaysUseSpecificCalendar
            || !PreferencesService.DefaultNewEventCalendarId.HasValue)
        {
            return;
        }

        // A calendar that became read-only can no longer take new events either.
        var exists = AccountCalendarStateService.AllCalendars
            .Any(calendar => calendar.Id == PreferencesService.DefaultNewEventCalendarId.Value && !calendar.IsReadOnly);

        if (!exists)
        {
            PreferencesService.NewEventButtonBehavior = NewEventButtonBehavior.AskEachTime;
            PreferencesService.DefaultNewEventCalendarId = null;
        }
    }

    private (DateTime StartDate, DateTime EndDate) GetDefaultComposeDateRange()
    {
        var (startDate, endDate) = GetNextHalfHourRange();
        var today = _dateContextProvider.GetToday();
        var targetDate = GetNewEventDate(CalendarPage.CurrentVisibleRange, today);
        var dayShift = TimeSpan.FromDays(targetDate.DayNumber - today.DayNumber);

        return (startDate + dayShift, endDate + dayShift);
    }

    internal static DateOnly GetNewEventDate(VisibleDateRange visibleRange, DateOnly today)
    {
        if (visibleRange == null)
            return today;

        return visibleRange.DisplayType switch
        {
            CalendarDisplayType.Day => visibleRange.StartDate,
            CalendarDisplayType.Week or CalendarDisplayType.WorkWeek => visibleRange.Contains(today) ? today : visibleRange.StartDate,
            _ => today
        };
    }

    private static (DateTime StartDate, DateTime EndDate) GetNextHalfHourRange()
    {
        var localNow = DateTime.Now;
        var roundedMinutes = localNow.Minute switch
        {
            < 30 => 30,
            30 when localNow.Second == 0 && localNow.Millisecond == 0 => 30,
            _ => 60
        };

        var startDate = new DateTime(localNow.Year, localNow.Month, localNow.Day, localNow.Hour, 0, 0);
        startDate = roundedMinutes == 60 ? startDate.AddHours(1) : startDate.AddMinutes(roundedMinutes);

        return (startDate, startDate.AddMinutes(30));
    }

}
