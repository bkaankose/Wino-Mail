using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.ViewModels.Calendar;

/// <summary>Connects the event page to the scheduling assistant (#1349).</summary>
public partial class CalendarEventComposePageViewModel
{
    private readonly ICalendarAvailabilityService _calendarAvailabilityService;
    private readonly List<CalendarComposeAttendeeViewModel> _observedAttendees = [];
    private HashSet<string> _editInitialAttendees = [];
    private bool _isSchedulingUpdatePending;
    private bool _isSchedulingActive;

    /// <summary>
    /// The scheduling assistant asks nothing until <see cref="ActivateScheduling"/>, so a head without its UI makes no
    /// lookups.
    /// </summary>
    public SchedulingAssistantViewModel Scheduling { get; }

    public void ActivateScheduling()
    {
        if (_isSchedulingActive || _calendarAvailabilityService == null)
            return;

        _isSchedulingActive = true;
        Attendees.CollectionChanged += SchedulingAttendeesChanged;
        ObserveAttendees();
        RequestSchedulingUpdate();
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);

        if (!_isSchedulingActive)
            return;

        _isSchedulingActive = false;
        Attendees.CollectionChanged -= SchedulingAttendeesChanged;
        StopObservingAttendees();
        Scheduling.Stop();
    }

    private void SchedulingAttendeesChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        ObserveAttendees();
        RequestSchedulingUpdate();
    }

    private void ObserveAttendees()
    {
        StopObservingAttendees();

        foreach (var attendee in Attendees)
        {
            attendee.PropertyChanged += SchedulingAttendeeChanged;
            _observedAttendees.Add(attendee);
        }
    }

    private void StopObservingAttendees()
    {
        foreach (var attendee in _observedAttendees)
            attendee.PropertyChanged -= SchedulingAttendeeChanged;

        _observedAttendees.Clear();
    }

    private void SchedulingAttendeeChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CalendarComposeAttendeeViewModel.IsOptional))
            RequestSchedulingUpdate();
    }

    /// <summary>
    /// One change of the event sets several properties one after another. The update waits for the last one, so the
    /// assistant never sees a new start with the old end.
    /// </summary>
    private async void RequestSchedulingUpdate()
    {
        if (!_isSchedulingActive || _isSchedulingUpdatePending)
            return;

        _isSchedulingUpdatePending = true;
        await System.Threading.Tasks.Task.Yield();

        await ExecuteUIThread(() =>
        {
            _isSchedulingUpdatePending = false;

            if (_isSchedulingActive)
                Scheduling.Update(CreateSchedulingState());
        });
    }

    private SchedulingEventState CreateSchedulingState()
    {
        if (SelectedCalendar?.Account == null || !HasInitializedComposeDateRange() || !IsDateRangeValid)
            return null;

        return new SchedulingEventState
        {
            Calendar = SelectedCalendar,
            Start = GetEffectiveStartDateTime(),
            End = GetEffectiveEndDateTime(),
            IsAllDay = IsAllDay,
            TimeZone = GetSelectedTimeZone(),
            Attendees = Attendees.Select(attendee => new SchedulingAttendee(attendee.Email, attendee.DisplayName, attendee.IsOptional)).ToList(),
            EditedItem = _editingItem,
            EditedItemAttendees = _editingItem == null ? [] : _editInitialAttendees
        };
    }

    private void ApplyScheduledTime(DateTime start, DateTime end, bool isAllDay)
    {
        ApplyDateRange(start, end, isAllDay);

        // A time the user picked stays when a title suggestion is used afterwards.
        _isStartTimeChosen = true;
        _isEndChosen = true;
    }
}
