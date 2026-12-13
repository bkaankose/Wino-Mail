#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.ViewModels.Companion;

namespace Wino.Mail.ViewModels.Calendar;

public sealed partial class AgendaPaneViewModel : ObservableObject, IDisposable
{
    public const int DayCount = 7;
    public const int MaximumEvents = 200;

    private static readonly TimeSpan RefreshDebounce = TimeSpan.FromMilliseconds(250);

    private readonly IMessenger _messenger;
    private readonly CompanionContentService _content;
    private readonly IPreferencesService _preferences;
    private readonly IAppModeReadinessService _readiness;
    private readonly INotificationResponseService _responses;
    private readonly INavigationService _navigation;
    private readonly ICalendarService _calendarService;
    private readonly IMailDialogService _dialogService;
    private readonly IDispatcher _dispatcher;

    private CancellationTokenSource? _openCancellation;
    private CancellationTokenSource? _debounceCancellation;
    private List<CalendarItemViewModel> _events = [];
    private DateOnly _loadedDay;
    private int _generation;
    private bool _isFollowingAvailability;

    public AgendaPaneViewModel(
        IMessenger messenger,
        CompanionContentService content,
        IPreferencesService preferences,
        IAppModeReadinessService readiness,
        INotificationResponseService responses,
        INavigationService navigation,
        ICalendarService calendarService,
        IMailDialogService dialogService,
        IDispatcher dispatcher)
    {
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _content = content;
        _preferences = preferences;
        _readiness = readiness;
        _responses = responses;
        _navigation = navigation;
        _calendarService = calendarService;
        _dialogService = dialogService;
        _dispatcher = dispatcher;
    }

    public event EventHandler? CloseRequested;

    /// <summary>Raised on any thread; the host marshals before it touches its own UI.</summary>
    public event EventHandler? AvailabilityChanged;

    public ObservableCollection<AgendaPaneDay> Days { get; } = [];

    public bool IsAvailable { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContent))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContent))]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoadError))]
    [NotifyPropertyChangedFor(nameof(ShowContent))]
    public partial string LoadError { get; set; } = string.Empty;

    public bool HasLoadError => !string.IsNullOrWhiteSpace(LoadError);

    public bool ShowContent => !IsLoading && !IsEmpty && !HasLoadError;

    public void FollowAvailability()
    {
        if (!_isFollowingAvailability)
        {
            _isFollowingAvailability = true;
            _preferences.PreferenceChanged += PreferenceChanged;
            _readiness.ReadinessInvalidated += ReadinessInvalidated;
        }

        _ = RefreshAvailabilityAsync();
    }

    private async Task RefreshAvailabilityAsync()
    {
        var isAvailable = false;
        try
        {
            if (_preferences.IsAgendaPaneEnabled)
            {
                var visibility = await _readiness.GetVisibilityAsync().ConfigureAwait(false);
                isAvailable = visibility.VisibleModes.Contains(WinoApplicationMode.Calendar);
            }
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Could not decide whether the agenda pane is available.");
        }

        if (IsAvailable == isAvailable)
            return;

        IsAvailable = isAvailable;
        AvailabilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task OpenAsync()
    {
        if (_openCancellation is null)
        {
            _openCancellation = new CancellationTokenSource();
            _messenger.Register<AgendaPaneViewModel, CalendarItemAdded>(this, static (recipient, _) => recipient.ScheduleRefresh());
            _messenger.Register<AgendaPaneViewModel, CalendarItemUpdated>(this, static (recipient, _) => recipient.ScheduleRefresh());
            _messenger.Register<AgendaPaneViewModel, CalendarItemDeleted>(this, static (recipient, _) => recipient.ScheduleRefresh());
            _messenger.Register<AgendaPaneViewModel, CalendarListAdded>(this, static (recipient, _) => recipient.ScheduleRefresh());
            _messenger.Register<AgendaPaneViewModel, CalendarListUpdated>(this, static (recipient, _) => recipient.ScheduleRefresh());
            _messenger.Register<AgendaPaneViewModel, CalendarListDeleted>(this, static (recipient, _) => recipient.ScheduleRefresh());
            _messenger.Register<AgendaPaneViewModel, CalendarListRefreshed>(this, static (recipient, _) => recipient.ScheduleRefresh());
            _messenger.Register<AgendaPaneViewModel, AccountRemovedMessage>(this, static (recipient, _) => recipient.ScheduleRefresh());
            _ = FollowClockAsync(_openCancellation.Token);
        }

        await LoadAsync(_openCancellation.Token).ConfigureAwait(false);
    }

    public void Close()
    {
        Interlocked.Increment(ref _generation);
        _messenger.UnregisterAll(this);
        _debounceCancellation?.Cancel();
        _debounceCancellation?.Dispose();
        _debounceCancellation = null;
        _openCancellation?.Cancel();
        _openCancellation?.Dispose();
        _openCancellation = null;
    }

    [RelayCommand]
    private Task RetryAsync() => _openCancellation is { } cancellation ? LoadAsync(cancellation.Token) : Task.CompletedTask;

    [RelayCommand]
    private async Task NewEventAsync()
    {
        try
        {
            var calendar = await ResolveNewEventCalendarAsync().ConfigureAwait(false);
            var now = DateTime.Now;
            var start = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Kind).AddHours(1);
            var args = new CalendarEventComposeNavigationArgs
            {
                SelectedCalendarId = calendar?.Id,
                RequireCalendarPickerWhenUnresolved = calendar is null,
                StartDate = start,
                EndDate = start.AddHours(1),
                UsesDefaultTime = true
            };

            await _dispatcher.ExecuteOnUIThread(() =>
            {
                CloseRequested?.Invoke(this, EventArgs.Empty);
                _navigation.ChangeApplicationMode(WinoApplicationMode.Calendar, new ShellModeActivationContext { Parameter = args });
            }).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await ReportErrorAsync(exception).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private async Task OpenEventAsync(AgendaPaneItem? item)
    {
        if (item is null)
            return;

        try
        {
            await _dispatcher.ExecuteOnUIThread(() => CloseRequested?.Invoke(this, EventArgs.Empty)).ConfigureAwait(false);
            await _responses.OpenCalendarItemAsync(item.Item.Id).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await ReportErrorAsync(exception).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private async Task JoinEventAsync(AgendaPaneItem? item)
    {
        if (item is null)
            return;

        try
        {
            await _responses.JoinOnlineAsync(item.Item.Id).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await ReportErrorAsync(exception).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private Task OpenCalendarAsync()
        => _dispatcher.ExecuteOnUIThread(() =>
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            _navigation.ChangeApplicationMode(WinoApplicationMode.Calendar);
        });

    private async Task<AccountCalendar?> ResolveNewEventCalendarAsync()
    {
        var writable = new List<AccountCalendar>();
        foreach (var account in await _content.GetAccountsAsync().ConfigureAwait(false))
        {
            var calendars = await _calendarService.GetAccountCalendarsAsync(account.Id).ConfigureAwait(false) ?? [];
            writable.AddRange(calendars.Where(static calendar => !calendar.IsReadOnly));
        }

        if (writable.Count == 1)
            return writable[0];

        return _preferences.NewEventButtonBehavior == NewEventButtonBehavior.AlwaysUseSpecificCalendar
               && _preferences.DefaultNewEventCalendarId is { } configuredId
            ? writable.FirstOrDefault(calendar => calendar.Id == configuredId)
            : null;
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var generation = Interlocked.Increment(ref _generation);

        try
        {
            await _dispatcher.ExecuteOnUIThread(() =>
            {
                LoadError = string.Empty;
                IsLoading = Days.Count == 0;
                if (IsLoading)
                    IsEmpty = false;
            }).ConfigureAwait(false);

            var accounts = await _content.GetAccountsAsync().ConfigureAwait(false);
            var now = DateTime.Now;
            var events = await _content
                .GetUpcomingEventsAsync(accounts, now.Date.AddDays(DayCount), MaximumEvents, cancellationToken, skipCancelled: true)
                .ConfigureAwait(false);

            await _dispatcher.ExecuteOnUIThread(() =>
            {
                if (generation != Volatile.Read(ref _generation))
                    return;

                _events = events;
                IsLoading = false;
                Rebuild(DateTime.Now);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "The agenda pane could not load its events.");

            await _dispatcher.ExecuteOnUIThread(() =>
            {
                if (generation != Volatile.Read(ref _generation))
                    return;

                Days.Clear();
                IsLoading = false;
                IsEmpty = false;
                LoadError = Translator.AgendaPane_ErrorMessage;
            }).ConfigureAwait(false);
        }
    }

    private void Rebuild(DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var settings = _preferences.GetCurrentCalendarSettings();
        var upcoming = _events.Where(item => item.EndDate > now).ToList();

        var days = upcoming
            .GroupBy(item => CompanionContentService.DisplayDay(item, now))
            .OrderBy(static group => group.Key)
            .Select(group => new AgendaPaneDay(
                group.Key,
                today,
                group.Select(item => new AgendaPaneItem(
                    item,
                    group.Key,
                    now,
                    settings,
                    CalendarJoinLinkResolver.TryGetEffectiveJoinUri(item.CalendarItem, out _))).ToList()))
            .ToList();

        if (days.Count > 0 && days[0].Date != today)
            days.Insert(0, new AgendaPaneDay(today, today, []));

        _loadedDay = today;
        IsEmpty = days.Count == 0;

        if (days.Select(static day => day.Signature).SequenceEqual(Days.Select(static day => day.Signature)))
            return;

        Days.Clear();
        foreach (var day in days)
            Days.Add(day);
    }

    private async Task FollowClockAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(61 - DateTime.Now.Second), cancellationToken).ConfigureAwait(false);

                if (DateOnly.FromDateTime(DateTime.Now) != _loadedDay)
                {
                    await LoadAsync(cancellationToken).ConfigureAwait(false);
                    continue;
                }

                await _dispatcher.ExecuteOnUIThread(() =>
                {
                    if (!cancellationToken.IsCancellationRequested && !IsLoading && !HasLoadError)
                        Rebuild(DateTime.Now);
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "The agenda pane stopped following the clock.");
        }
    }

    private void ScheduleRefresh()
    {
        if (_openCancellation is not { } open)
            return;

        try
        {
            var debounce = CancellationTokenSource.CreateLinkedTokenSource(open.Token);
            var previous = Interlocked.Exchange(ref _debounceCancellation, debounce);
            previous?.Cancel();
            _ = DebounceRefreshAsync(debounce.Token);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task DebounceRefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(RefreshDebounce, cancellationToken).ConfigureAwait(false);
            await LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private Task ReportErrorAsync(Exception exception)
        => _dispatcher.ExecuteOnUIThread(() => _dialogService.InfoBarMessage(
            Translator.GeneralTitle_Error,
            exception.Message,
            InfoBarMessageType.Error));

    private void PreferenceChanged(object? sender, string propertyName)
    {
        if (propertyName == nameof(IPreferencesService.IsAgendaPaneEnabled))
            _ = RefreshAvailabilityAsync();
    }

    private void ReadinessInvalidated(object? sender, EventArgs e) => _ = RefreshAvailabilityAsync();

    public void Dispose()
    {
        if (_isFollowingAvailability)
        {
            _isFollowingAvailability = false;
            _preferences.PreferenceChanged -= PreferenceChanged;
            _readiness.ReadinessInvalidated -= ReadinessInvalidated;
        }

        Close();
    }
}
