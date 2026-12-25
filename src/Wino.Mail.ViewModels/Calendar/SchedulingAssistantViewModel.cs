#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Itenso.TimePeriod;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Calendar.Scheduling;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.ViewModels.Calendar;

/// <summary>
/// Shows when the people of an event are free and suggests times (#1349). Other people's availability is read from the
/// server while the event page is open and lives only in this object.
/// </summary>
public sealed partial class SchedulingAssistantViewModel(
    IAccountService accountService,
    ICalendarService calendarService,
    ICalendarAvailabilityService availabilityService,
    Func<CalendarSettings> getSettings,
    Func<Action, Task> executeUIThread,
    Action<DateTime, DateTime, bool> setEventTime) : ObservableObject
{
    private const int LoadedDays = 22;
    private const int MaximumLoadedDays = 42;
    private const int SnapMinutes = 15;
    private static readonly TimeSpan LookupDelay = TimeSpan.FromMilliseconds(300);

    private sealed record LocalEvent(CalendarBusyPeriod Period, string Title);

    private sealed record Person(
        string Key,
        string Name,
        bool IsYou,
        bool IsOptional,
        bool IsKnown,
        string Detail,
        List<LocalEvent> Entries)
    {
        public SchedulingParticipant ToParticipant() => new()
        {
            Key = Key,
            IsRequired = !IsOptional,
            BusyPeriods = Entries.Select(entry => entry.Period).ToList()
        };
    }

    private readonly Dictionary<string, PersonAvailability> _availability = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<Guid, List<LocalEvent>> _eventsByCalendar = [];
    private List<LocalEvent> _editedEvents = [];
    private List<Guid> _ownCalendarIds = [];
    private HashSet<string> _ownAddresses = new(StringComparer.OrdinalIgnoreCase);
    private string _availabilityScope = string.Empty;
    private string _localScope = string.Empty;
    private string _loadingKey = string.Empty;
    private CancellationTokenSource? _loadCancellation;
    private Task<List<SharedCalendarInfo>>? _sharedCalendarsTask;

    private SchedulingEventState? _state;
    private DateOnly _baseDate;
    private DateOnly? _pickedDate;
    private double _axisStart = 8;
    private double _axisEnd = 18;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleText))]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>True when a person who has to come is busy at the chosen time.</summary>
    [ObservableProperty]
    public partial bool HasConflict { get; set; }

    /// <summary>Says that no time suits everyone, or that there is none at all. Empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string NoticeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial List<SchedulingSuggestionViewModel> Suggestions { get; set; } = [];

    [ObservableProperty]
    public partial List<SchedulingDayViewModel> Days { get; set; } = [];

    [ObservableProperty]
    public partial List<SchedulingHour> Hours { get; set; } = [];

    [ObservableProperty]
    public partial List<SchedulingRowViewModel> Rows { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSharedCalendars))]
    public partial List<SchedulingSharedCalendarViewModel> SharedCalendars { get; set; } = [];

    /// <summary>The chosen time on the timeline, as fractions of its width.</summary>
    [ObservableProperty]
    public partial double SelectionStart { get; set; }

    [ObservableProperty]
    public partial double SelectionLength { get; set; }

    [ObservableProperty]
    public partial string SelectionText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowPreviousWeekCommand))]
    public partial bool CanShowPreviousWeek { get; set; }

    [ObservableProperty]
    public partial bool CanMoveOnTimeline { get; set; }

    public bool HasNotice => NoticeText.Length > 0;
    public bool HasStatus => StatusText.Length > 0;
    public bool HasSharedCalendars => SharedCalendars.Count > 0;
    public string ToggleText => IsOpen ? Translator.SchedulingAssistant_Hide : Translator.SchedulingAssistant_FindTime;

    /// <summary>The running lookup, for callers that wait for it.</summary>
    public Task LoadTask { get; private set; } = Task.CompletedTask;

    /// <summary>Takes the event as it is now. Call it on the UI thread after every change of the event.</summary>
    public void Update(SchedulingEventState? state)
    {
        _state = state;

        if (state == null || state.End <= state.Start)
        {
            Clear();
            return;
        }

        var startDate = DateOnly.FromDateTime(state.Start);

        // A picked suggestion on another day keeps the list as it is. A date the user sets starts a new search.
        if (_pickedDate != startDate)
        {
            _pickedDate = null;
            _baseDate = startDate;
        }

        ApplySharedCalendarDefaults(state);
        Refresh();
    }

    public void Stop()
    {
        CancelLoad();
        _state = null;
        _availability.Clear();
        _eventsByCalendar = [];
        _editedEvents = [];
        _availabilityScope = string.Empty;
        _localScope = string.Empty;
        _sharedCalendarsTask = null;
    }

    [RelayCommand]
    private void Toggle()
    {
        IsOpen = !IsOpen;

        if (!IsOpen)
            return;

        // Opening the section asks again for the people the server did not answer for.
        foreach (var address in _availability.Where(pair => !pair.Value.IsKnown).Select(pair => pair.Key).ToList())
            _availability.Remove(address);

        Refresh();
    }

    [RelayCommand]
    private void PickSuggestion(SchedulingSuggestionViewModel? suggestion)
    {
        if (suggestion == null || _state is not { } state)
            return;

        var zone = GetDisplayTimeZone(state);
        var start = TimeZoneInfo.ConvertTime(suggestion.Start, zone).DateTime;
        var end = TimeZoneInfo.ConvertTime(suggestion.End, zone).DateTime;

        _pickedDate = DateOnly.FromDateTime(start);
        setEventTime(start, end, state.IsAllDay);
    }

    [RelayCommand]
    private void PickDay(SchedulingDayViewModel? day)
    {
        if (day != null)
            MoveToDate(day.Date);
    }

    [RelayCommand(CanExecute = nameof(CanShowPreviousWeek))]
    private void ShowPreviousWeek() => MoveWeeks(-1);

    [RelayCommand]
    private void ShowNextWeek() => MoveWeeks(1);

    /// <summary>Moves the event to a point on the timeline, given as a fraction of its width.</summary>
    public void MoveTo(double position)
    {
        if (!CanMoveOnTimeline)
            return;

        var minutes = (_axisStart + Math.Clamp(position, 0, 1) * (_axisEnd - _axisStart)) * 60;
        SetStartMinutes((int)(Math.Floor(minutes / SnapMinutes) * SnapMinutes));
    }

    /// <summary>Moves the event by quarters of an hour within its day.</summary>
    public void MoveBySteps(int steps)
    {
        if (!CanMoveOnTimeline || _state is not { } state)
            return;

        var minutes = (int)state.Start.TimeOfDay.TotalMinutes;
        var remainder = minutes % SnapMinutes;
        var snapped = remainder == 0 ? minutes + steps * SnapMinutes : minutes - remainder + (steps > 0 ? steps : steps + 1) * SnapMinutes;
        SetStartMinutes(snapped);
    }

    private void SetStartMinutes(int minutes)
    {
        if (_state is not { } state)
            return;

        var start = state.Start.Date.AddMinutes(Math.Clamp(minutes, 0, 24 * 60 - SnapMinutes));
        if (start != state.Start)
            setEventTime(start, start + (state.End - state.Start), false);
    }

    private void MoveToDate(DateOnly date)
    {
        if (_state is not { } state)
            return;

        _pickedDate = null;
        _baseDate = date;

        var start = date.ToDateTime(TimeOnly.FromTimeSpan(state.Start.TimeOfDay));
        if (start == state.Start)
            Refresh();
        else
            setEventTime(start, start + (state.End - state.Start), state.IsAllDay);
    }

    private void MoveWeeks(int weeks)
    {
        if (_state is not { } state)
            return;

        var weekStart = GetWeekStart(DateOnly.FromDateTime(state.Start)).AddDays(7 * weeks);
        var workingDays = WorkingHours.FromSettings(getSettings()).Days;
        var today = GetToday(state);

        for (var offset = 0; offset < 7; offset++)
        {
            var date = weekStart.AddDays(offset);
            if (date >= today && workingDays.Contains(date.DayOfWeek))
            {
                MoveToDate(date);
                return;
            }
        }

        MoveToDate(weekStart > today ? weekStart : today);
    }

    private void Refresh()
    {
        if (_state is not { } state)
            return;

        var rangeStart = GetWeekStart(_baseDate);
        var eventDays = (int)Math.Ceiling((state.End - state.Start).TotalDays);
        var rangeEnd = rangeStart.AddDays(Math.Min(LoadedDays + eventDays, MaximumLoadedDays));

        var localScope = $"{state.Calendar.Id}|{rangeStart:O}|{rangeEnd:O}";
        var availabilityScope = $"{state.Calendar.Account.Id}|{rangeStart:O}|{rangeEnd:O}";

        if (availabilityScope != _availabilityScope)
        {
            _availabilityScope = availabilityScope;
            _availability.Clear();
        }

        var missing = state.Attendees
            .Select(attendee => attendee.Address)
            .Where(address => !_availability.ContainsKey(address))
            .ToList();

        var needsLocal = localScope != _localScope;

        if (!needsLocal && missing.Count == 0)
        {
            CancelLoad();
            Rebuild();
            return;
        }

        var loadingKey = $"{localScope}|{string.Join('|', missing)}";
        if (loadingKey != _loadingKey)
        {
            CancelLoad();
            _loadingKey = loadingKey;
            _loadCancellation = new CancellationTokenSource();
            IsLoading = true;
            LoadTask = LoadAsync(state, rangeStart, rangeEnd, localScope, needsLocal, missing, _loadCancellation.Token);
        }

        Rebuild();
    }

    private void CancelLoad()
    {
        // The source is not disposed: a load that is still running holds its token.
        _loadCancellation?.Cancel();
        _loadCancellation = null;
        _loadingKey = string.Empty;
        IsLoading = false;
    }

    private async Task LoadAsync(
        SchedulingEventState state,
        DateOnly rangeStart,
        DateOnly rangeEnd,
        string localScope,
        bool needsLocal,
        List<string> missing,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(LookupDelay, cancellationToken).ConfigureAwait(false);

            // A day more on both sides covers the difference between the event's zone and the user's.
            var from = rangeStart.AddDays(-1).ToDateTime(TimeOnly.MinValue);
            var to = rangeEnd.AddDays(1).ToDateTime(TimeOnly.MinValue);

            var availabilityTask = missing.Count == 0
                ? Task.FromResult<IReadOnlyList<PersonAvailability>>([])
                : availabilityService.GetAvailabilityAsync(
                    state.Calendar.Account,
                    missing,
                    FreeSlotCalculator.ToInstant(from, TimeZoneInfo.Local),
                    FreeSlotCalculator.ToInstant(to, TimeZoneInfo.Local),
                    cancellationToken);

            if (needsLocal)
                await LoadCalendarsAsync(state, from, to, localScope, cancellationToken).ConfigureAwait(false);

            var answers = await availabilityTask.ConfigureAwait(false);

            await executeUIThread(() =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                foreach (var answer in answers)
                    _availability[answer.Address] = answer;

                _loadCancellation = null;
                _loadingKey = string.Empty;
                IsLoading = false;
                Rebuild();
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not load calendars for the scheduling assistant");

            await executeUIThread(() =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                // The same load runs again only after the user changes something or opens the section again.
                foreach (var address in missing)
                    _availability[address] = PersonAvailability.NotAvailable(address);

                _localScope = localScope;
                CancelLoad();
                Rebuild();
            }).ConfigureAwait(false);
        }
    }

    private async Task LoadCalendarsAsync(SchedulingEventState state, DateTime from, DateTime to, string localScope, CancellationToken cancellationToken)
    {
        var accounts = (await accountService.GetAccountsAsync().ConfigureAwait(false))
            .Where(GroupedAccountCalendarViewModel.SupportsCalendar)
            .ToList();

        // Whose calendars they are does not change while the page is open, and asking can need the server.
        var shared = await (_sharedCalendarsTask ??= LoadSharedCalendarsAsync(accounts)).WaitAsync(cancellationToken).ConfigureAwait(false);
        var sharedIds = shared.Select(info => info.Calendar.Id).ToHashSet();

        var period = new TimeRange(from, to);
        var events = new Dictionary<Guid, List<LocalEvent>>();
        var editedEvents = new List<LocalEvent>();
        var ownCalendarIds = new List<Guid>();

        foreach (var account in accounts)
        {
            foreach (var calendar in await calendarService.GetAccountCalendarsAsync(account.Id).ConfigureAwait(false))
            {
                var isShared = sharedIds.Contains(calendar.Id);
                var isSelected = calendar.Id == state.Calendar.Id;

                // A calendar that is not synchronized has no events here, which would look like free time.
                if (!isShared && !isSelected && (!calendar.IsExtended || !calendar.IsSynchronizationEnabled))
                    continue;

                if (!isShared)
                    ownCalendarIds.Add(calendar.Id);

                cancellationToken.ThrowIfCancellationRequested();

                var entries = new List<LocalEvent>();
                foreach (var item in await calendarService.GetCalendarEventsAsync(calendar, period).ConfigureAwait(false))
                {
                    if (item.Status == CalendarItemStatus.Cancelled)
                        continue;

                    var entry = ToLocalEvent(item);

                    if (state.EditedItem is { } edited && (item.Id == edited.Id || item.RecurringCalendarItemId == edited.Id))
                        editedEvents.Add(entry);
                    else
                        entries.Add(entry);
                }

                events[calendar.Id] = entries;
            }
        }

        await executeUIThread(() =>
        {
            if (cancellationToken.IsCancellationRequested)
                return;

            _eventsByCalendar = events;
            _editedEvents = editedEvents;
            _ownCalendarIds = ownCalendarIds;
            _ownAddresses = accounts
                .Select(account => account.Address)
                .Where(address => !string.IsNullOrWhiteSpace(address))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            _localScope = localScope;

            if (SharedCalendars.Count != shared.Count)
            {
                SharedCalendars = shared
                    .Select(info => new SchedulingSharedCalendarViewModel(info.Calendar, info.OwnerAddress, Rebuild))
                    .ToList();
            }

            if (_state != null)
                ApplySharedCalendarDefaults(_state);

            Rebuild();
        }).ConfigureAwait(false);
    }

    private async Task<List<SharedCalendarInfo>> LoadSharedCalendarsAsync(List<MailAccount> accounts)
    {
        var lists = await Task.WhenAll(accounts.Select(account => availabilityService.GetSharedCalendarsAsync(account))).ConfigureAwait(false);
        return lists.SelectMany(static list => list).ToList();
    }

    private static LocalEvent ToLocalEvent(CalendarItem item)
    {
        // An all-day event has no zone: it covers the user's own days.
        var start = item.IsAllDayEvent ? item.StartDate : item.LocalStartDate;
        var end = item.IsAllDayEvent ? item.EndDate : item.LocalEndDate;

        return new LocalEvent(
            new CalendarBusyPeriod(
                FreeSlotCalculator.ToInstant(start, TimeZoneInfo.Local),
                FreeSlotCalculator.ToInstant(end, TimeZoneInfo.Local),
                item.ShowAs),
            item.Title ?? string.Empty);
    }

    private void ApplySharedCalendarDefaults(SchedulingEventState state)
    {
        foreach (var calendar in SharedCalendars)
        {
            calendar.ApplyDefault(calendar.OwnerAddress.Length > 0
                && state.Attendees.Any(attendee => attendee.Address.Equals(calendar.OwnerAddress, StringComparison.OrdinalIgnoreCase)));
        }
    }

    private List<Person> BuildPeople(SchedulingEventState state)
    {
        var people = new List<Person>
        {
            new(
                string.Empty,
                Translator.SchedulingAssistant_You,
                IsYou: true,
                IsOptional: false,
                IsKnown: true,
                string.Empty,
                _ownCalendarIds.SelectMany(id => _eventsByCalendar.GetValueOrDefault(id) ?? []).ToList())
        };

        var shown = SharedCalendars.Where(calendar => calendar.IsShown).ToList();

        foreach (var attendee in state.Attendees)
        {
            if (_ownAddresses.Contains(attendee.Address))
                continue;

            var isEditedAttendee = state.EditedItemAttendees.Contains(attendee.Address);
            var ownCalendars = shown.Where(calendar => calendar.OwnerAddress.Equals(attendee.Address, StringComparison.OrdinalIgnoreCase)).ToList();
            var entries = ownCalendars
                .SelectMany(calendar => _eventsByCalendar.GetValueOrDefault(calendar.Calendar.Id) ?? [])
                .Where(entry => !isEditedAttendee || !_editedEvents.Any(edited => HasSameTime(edited, entry) && edited.Title == entry.Title))
                .ToList();

            var isAnswered = _availability.TryGetValue(attendee.Address, out var availability);
            if (availability?.IsKnown == true)
                entries.AddRange(GetUncoveredPeriods(availability, entries, isEditedAttendee));

            people.Add(new Person(
                attendee.Address,
                attendee.Name,
                IsYou: false,
                attendee.IsOptional,
                IsKnown: availability?.IsKnown == true || ownCalendars.Count > 0 || !isAnswered,
                attendee.IsOptional ? Translator.CalendarEventCompose_AttendeeOptional : string.Empty,
                entries));
        }

        foreach (var calendar in shown)
        {
            if (people.Any(person => !person.IsYou && person.Key.Equals(calendar.OwnerAddress, StringComparison.OrdinalIgnoreCase)))
                continue;

            people.Add(new Person(
                calendar.Calendar.Id.ToString(),
                calendar.Name,
                IsYou: false,
                IsOptional: false,
                IsKnown: true,
                Translator.SchedulingAssistant_SharedCalendar,
                _eventsByCalendar.GetValueOrDefault(calendar.Calendar.Id) ?? []));
        }

        return people;
    }

    private static bool HasSameTime(LocalEvent left, LocalEvent right)
        => left.Period.Start == right.Period.Start && left.Period.End == right.Period.End;

    /// <summary>The server's periods without what the person's shared calendar already shows with a title.</summary>
    private List<LocalEvent> GetUncoveredPeriods(PersonAvailability availability, List<LocalEvent> titled, bool isEditedAttendee)
    {
        var result = new List<LocalEvent>();

        // One period of the server with exactly the edited event's time is that event itself.
        var editedPeriods = isEditedAttendee ? _editedEvents.ToList() : [];

        foreach (var period in availability.BusyPeriods)
        {
            var edited = editedPeriods.FindIndex(entry => entry.Period.Start == period.Start && entry.Period.End == period.End);
            if (edited >= 0)
            {
                editedPeriods.RemoveAt(edited);
                continue;
            }

            var cursor = period.Start;
            foreach (var entry in titled.Where(entry => entry.Period.Blocks && entry.Period.Overlaps(period.Start, period.End)).OrderBy(entry => entry.Period.Start))
            {
                if (entry.Period.Start > cursor)
                    result.Add(new LocalEvent(period with { Start = cursor, End = entry.Period.Start }, string.Empty));

                if (entry.Period.End > cursor)
                    cursor = entry.Period.End;
            }

            if (cursor < period.End)
                result.Add(new LocalEvent(period with { Start = cursor }, string.Empty));
        }

        return result;
    }

    private void Rebuild()
    {
        if (_state is not { } state)
            return;

        var zone = GetDisplayTimeZone(state);
        var start = FreeSlotCalculator.ToInstant(state.Start, zone);
        var end = FreeSlotCalculator.ToInstant(state.End, zone);
        var people = BuildPeople(state);

        UpdateStatus(state, people, start, end);

        if (!IsOpen)
            return;

        var settings = getSettings();
        var workingHours = WorkingHours.FromSettings(settings);
        var now = DateTimeOffset.Now;

        UpdateSuggestions(state, people, start, end, settings, workingHours, now);
        UpdateDays(state, settings, workingHours);
        UpdateTimeline(state, people, zone, settings, workingHours, now);
    }

    private void Clear()
    {
        CancelLoad();
        StatusText = string.Empty;
        HasConflict = false;
        NoticeText = string.Empty;
        Suggestions = [];
        Rows = [];
        SelectionLength = 0;
        CanMoveOnTimeline = false;
    }

    private void UpdateStatus(SchedulingEventState state, List<Person> people, DateTimeOffset start, DateTimeOffset end)
    {
        var busy = people.Where(person => person.IsKnown && person.ToParticipant().IsBusy(start, end)).ToList();
        var required = busy.Where(person => !person.IsOptional).ToList();
        var optional = busy.Where(person => person.IsOptional).ToList();
        var unknown = people.Where(person => !person.IsKnown).ToList();
        var others = people.Count(person => !person.IsYou);

        HasConflict = required.Count > 0;

        if (IsLoading && others > 0 && required.Count == 0)
        {
            StatusText = Translator.SchedulingAssistant_Checking;
            return;
        }

        var parts = new List<string>();

        if (required.Count == 1)
            parts.Add(required[0].IsYou ? Translator.SchedulingAssistant_YouBusy : string.Format(Translator.SchedulingAssistant_OneBusy, required[0].Name));
        else if (required.Count > 1)
            parts.Add(string.Format(Translator.SchedulingAssistant_ManyBusy, JoinNames(required)));
        else if (optional.Count == 1)
            parts.Add(string.Format(Translator.SchedulingAssistant_OneOptionalBusy, optional[0].Name));
        else if (optional.Count > 1)
            parts.Add(string.Format(Translator.SchedulingAssistant_ManyOptionalBusy, JoinNames(optional)));
        else if (others > unknown.Count)
            parts.Add(unknown.Count > 0 ? Translator.SchedulingAssistant_KnownFree : Translator.SchedulingAssistant_EveryoneFree);

        if (unknown.Count > 0)
            parts.Add(string.Format(Translator.SchedulingAssistant_NoAvailabilityFor, JoinNames(unknown)));

        StatusText = string.Join(" ", parts);
    }

    private static string JoinNames(List<Person> people)
        => people.Count == 1
            ? people[0].Name
            : string.Format(Translator.SchedulingAssistant_NamesAnd, string.Join(", ", people.Take(people.Count - 1).Select(person => person.Name)), people[^1].Name);

    private void UpdateSuggestions(
        SchedulingEventState state,
        List<Person> people,
        DateTimeOffset start,
        DateTimeOffset end,
        CalendarSettings settings,
        WorkingHours workingHours,
        DateTimeOffset now)
    {
        if (IsLoading)
        {
            NoticeText = string.Empty;
            Suggestions = [];
            return;
        }

        var known = people.Where(person => person.IsKnown).ToList();
        var slots = FreeSlotCalculator.FindSlots(new FreeSlotRequest
        {
            BaseDate = _baseDate,
            Duration = state.IsAllDay ? state.End - state.Start : end - start,
            IsAllDay = state.IsAllDay,
            Now = now,
            EventTimeZone = GetDisplayTimeZone(state),
            WorkTimeZone = TimeZoneInfo.Local,
            WorkingHours = workingHours,
            Participants = known.Select(person => person.ToParticipant()).ToList()
        });

        var suggestions = slots.Select((slot, index) => CreateSuggestion(slot, index, state, known, settings)).ToList();

        NoticeText = slots switch
        {
            [] => Translator.SchedulingAssistant_NoTime,
            [{ IsFreeForRequired: false }, ..] => Translator.SchedulingAssistant_NoCommonTime,
            _ => string.Empty
        };

        // Keeping the same objects keeps the keyboard focus on the button that was pressed.
        if (suggestions.Count != Suggestions.Count || suggestions.Where((suggestion, index) => !suggestion.ShowsSameAs(Suggestions[index])).Any())
            Suggestions = suggestions;

        foreach (var suggestion in Suggestions)
            suggestion.IsSelected = suggestion.Start == start && suggestion.End == end;
    }

    private static SchedulingSuggestionViewModel CreateSuggestion(FreeSlot slot, int index, SchedulingEventState state, List<Person> people, CalendarSettings settings)
    {
        var zone = GetDisplayTimeZone(state);
        var start = TimeZoneInfo.ConvertTime(slot.Start, zone).DateTime;
        var end = TimeZoneInfo.ConvertTime(slot.End, zone).DateTime;
        var busy = people.Where(person => slot.BusyKeys.Contains(person.Key)).ToList();

        return new SchedulingSuggestionViewModel
        {
            Start = slot.Start,
            End = slot.End,
            Label = !slot.IsFreeForRequired
                ? Translator.SchedulingAssistant_FewestConflicts
                : index == 0 ? Translator.SchedulingAssistant_Earliest : Translator.SchedulingAssistant_AlsoFree,
            TimeText = state.IsAllDay ? Translator.CalendarEventCompose_AllDay : FormatTimeRange(start, end, settings),
            DateText = FormatDate(DateOnly.FromDateTime(start), settings),
            DetailText = busy switch
            {
                [] => string.Empty,
                [{ IsYou: true }] => Translator.SchedulingAssistant_YouBusyShort,
                [var person] => string.Format(Translator.SchedulingAssistant_OneBusyShort, person.Name),
                _ => string.Format(Translator.SchedulingAssistant_ManyBusyShort, JoinNames(busy))
            }
        };
    }

    private void UpdateDays(SchedulingEventState state, CalendarSettings settings, WorkingHours workingHours)
    {
        var selected = DateOnly.FromDateTime(state.Start);
        var today = GetToday(state);
        var weekStart = GetWeekStart(selected);

        var dates = Enumerable.Range(0, 7)
            .Select(offset => weekStart.AddDays(offset))
            .Where(date => workingHours.Days.Contains(date.DayOfWeek) || date == selected)
            .ToList();

        CanShowPreviousWeek = weekStart > today;

        if (!dates.SequenceEqual(Days.Select(day => day.Date)))
        {
            Days = dates.Select(date => new SchedulingDayViewModel
            {
                Date = date,
                DayName = settings.CultureInfo.DateTimeFormat.GetAbbreviatedDayName(date.DayOfWeek),
                DayNumber = date.Day.ToString(settings.CultureInfo),
                FullDateText = date.ToString("D", settings.CultureInfo),
                IsEnabled = date >= today || date == selected
            }).ToList();
        }

        foreach (var day in Days)
            day.IsSelected = day.Date == selected;
    }

    private void UpdateTimeline(
        SchedulingEventState state,
        List<Person> people,
        TimeZoneInfo zone,
        CalendarSettings settings,
        WorkingHours workingHours,
        DateTimeOffset now)
    {
        var date = DateOnly.FromDateTime(state.Start);
        var midnight = state.Start.Date;
        var workStart = ToDayHours(FreeSlotCalculator.ToInstant(midnight + workingHours.Start, TimeZoneInfo.Local), midnight, zone);
        var workEnd = ToDayHours(FreeSlotCalculator.ToInstant(midnight + workingHours.End, TimeZoneInfo.Local), midnight, zone);
        var axisStart = Math.Floor(workStart) - 1;
        var axisEnd = Math.Ceiling(workEnd) + 1;
        var eventStart = state.IsAllDay ? workStart : (state.Start - midnight).TotalHours;
        var eventEnd = state.IsAllDay ? workEnd : Math.Min(24, (state.End - midnight).TotalHours);

        axisStart = Math.Clamp(Math.Min(axisStart, Math.Floor(eventStart)), 0, 23);
        axisEnd = Math.Clamp(Math.Max(axisEnd, Math.Ceiling(eventEnd)), axisStart + 1, 24);

        _axisStart = axisStart;
        _axisEnd = axisEnd;

        UpdateHours(settings);

        SelectionStart = state.IsAllDay ? 0 : ToPosition(eventStart);
        SelectionLength = state.IsAllDay ? 1 : ToPosition(eventEnd) - SelectionStart;
        SelectionText = state.IsAllDay
            ? $"{Translator.CalendarEventCompose_AllDay}, {date.ToString("D", settings.CultureInfo)}"
            : $"{FormatTimeRange(state.Start, state.End, settings)}, {date.ToString("D", settings.CultureInfo)}";
        CanMoveOnTimeline = !state.IsAllDay;

        var rows = new List<SchedulingRowViewModel>();

        if (people.Count > 1)
            rows.Add(CreateEveryoneRow(state, people, date, zone, settings, workingHours, now));

        foreach (var person in people)
        {
            var blocks = person.Entries
                .Where(entry => entry.Period.Blocks)
                .OrderBy(entry => entry.Period.Start)
                .Select(entry => CreateBlock(entry.Period.Start, entry.Period.End, midnight, zone, settings, entry.Title, entry.Period.ShowAs, isFree: false))
                .OfType<SchedulingBlock>()
                .ToList();

            rows.Add(CreateRow(person.Name, person.Detail, blocks, !person.IsKnown));
        }

        if (!HasSameRows(rows))
            Rows = rows;
    }

    private void UpdateHours(CalendarSettings settings)
    {
        var step = (_axisEnd - _axisStart) switch
        {
            <= 11 => 1,
            <= 16 => 2,
            _ => 3
        };

        var hours = new List<SchedulingHour>();
        for (var hour = (int)_axisStart; hour < _axisEnd; hour += step)
            hours.Add(new SchedulingHour(settings.GetTimedHourLabelText(hour), ToPosition(hour)));

        if (!hours.SequenceEqual(Hours))
            Hours = hours;
    }

    private SchedulingRowViewModel CreateEveryoneRow(
        SchedulingEventState state,
        List<Person> people,
        DateOnly date,
        TimeZoneInfo zone,
        CalendarSettings settings,
        WorkingHours workingHours,
        DateTimeOffset now)
    {
        var midnight = state.Start.Date;
        var blocks = new List<SchedulingBlock>();

        if (!IsLoading && (workingHours.Days.Contains(date.DayOfWeek) || date == _baseDate))
        {
            var from = FreeSlotCalculator.ToInstant(midnight + workingHours.Start, TimeZoneInfo.Local);
            var to = FreeSlotCalculator.ToInstant(midnight + workingHours.End, TimeZoneInfo.Local);

            if (from < now)
                from = now;

            if (from < to)
            {
                var participants = people.Where(person => person.IsKnown).Select(person => person.ToParticipant()).ToList();
                foreach (var (start, end) in FreeSlotCalculator.FindFreeRanges(participants, from, to))
                {
                    if (CreateBlock(start, end, midnight, zone, settings, string.Empty, CalendarItemShowAs.Free, isFree: true) is { } block)
                        blocks.Add(block);
                }
            }
        }

        return CreateRow(Translator.SchedulingAssistant_Everyone, string.Empty, blocks, hasNoAvailability: false);
    }

    private SchedulingBlock? CreateBlock(
        DateTimeOffset start,
        DateTimeOffset end,
        DateTime midnight,
        TimeZoneInfo zone,
        CalendarSettings settings,
        string title,
        CalendarItemShowAs showAs,
        bool isFree)
    {
        var from = Math.Max(_axisStart, ToDayHours(start, midnight, zone));
        var to = Math.Min(_axisEnd, ToDayHours(end, midnight, zone));

        if (to <= from)
            return null;

        var text = isFree
            ? Translator.CalendarShowAs_Free
            : title.Length > 0
                ? title
                : showAs == CalendarItemShowAs.Tentative ? Translator.CalendarShowAs_Tentative : Translator.CalendarShowAs_Busy;

        var range = FormatTimeRange(TimeZoneInfo.ConvertTime(start, zone).DateTime, TimeZoneInfo.ConvertTime(end, zone).DateTime, settings);

        return new SchedulingBlock(ToPosition(from), ToPosition(to) - ToPosition(from), text, $"{text}, {range}", isFree, showAs);
    }

    private static SchedulingRowViewModel CreateRow(string name, string detail, List<SchedulingBlock> blocks, bool hasNoAvailability)
    {
        var parts = new List<string> { name };
        if (detail.Length > 0)
            parts.Add(detail);

        if (hasNoAvailability)
            parts.Add(Translator.SchedulingAssistant_NoAvailability);

        parts.AddRange(blocks.Select(block => block.Description));

        return new SchedulingRowViewModel
        {
            Name = name,
            Detail = detail,
            HasNoAvailability = hasNoAvailability,
            Blocks = blocks,
            AutomationName = string.Join("; ", parts)
        };
    }

    private bool HasSameRows(List<SchedulingRowViewModel> rows)
        => rows.Count == Rows.Count
            && !rows.Where((row, index) => row.AutomationName != Rows[index].AutomationName || !row.Blocks.SequenceEqual(Rows[index].Blocks)).Any();

    private double ToPosition(double hours) => (hours - _axisStart) / (_axisEnd - _axisStart);

    private static double ToDayHours(DateTimeOffset instant, DateTime midnight, TimeZoneInfo zone)
        => (TimeZoneInfo.ConvertTime(instant, zone).DateTime - midnight).TotalHours;

    private static TimeZoneInfo GetDisplayTimeZone(SchedulingEventState state) => state.IsAllDay ? TimeZoneInfo.Local : state.TimeZone;

    private static DateOnly GetToday(SchedulingEventState state)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.Now, GetDisplayTimeZone(state)).DateTime);

    private DateOnly GetWeekStart(DateOnly date) => date.AddDays(-getSettings().GetWeekOffset(date.DayOfWeek));

    private static string FormatTimeRange(DateTime start, DateTime end, CalendarSettings settings)
        => $"{settings.GetTimeString(start.TimeOfDay)} – {settings.GetTimeString(end.TimeOfDay)}";

    private static string FormatDate(DateOnly date, CalendarSettings settings)
        => $"{settings.CultureInfo.DateTimeFormat.GetAbbreviatedDayName(date.DayOfWeek)}, {date.ToString("M", settings.CultureInfo)}";
}
