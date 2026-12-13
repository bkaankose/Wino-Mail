using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Helpers;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.ViewModels.Calendar;

/// <summary>
/// Past events offered while the title of a new event is typed (#1291). Picking one copies its details,
/// except what the user already set on this page or chose before opening it.
/// </summary>
public partial class CalendarEventComposePageViewModel
{
    public const int SuggestionMinimumLength = 2;
    private const int SuggestionLimit = 8;

    private bool _isApplyingSuggestion;
    private bool _isApplyingDefaults;
    private int _suggestionVersion;

    private bool _isStartTimeChosen;
    private bool _isEndChosen;
    private bool _isAllDayChosen;
    private bool _isCalendarChosen;
    private bool _isShowAsChosen;
    private bool _isPrivateChosen;
    private bool _remindersFromSuggestion;
    private string _suggestedLocation;
    private readonly List<string> _suggestedAttendeeEmails = [];
    private Task<CalendarEventSuggestionIndex> _suggestionIndexTask;

    /// <summary>
    /// Set by the view: replaces the notes with this HTML when they are still empty or hold a previous
    /// suggestion's notes, and leaves notes the user wrote alone.
    /// </summary>
    public Func<string, Task> ReplaceUntouchedNotesAsync { get; set; }

    public async Task<List<CalendarEventTitleSuggestion>> SuggestTitlesAsync(string text, CancellationToken cancellationToken = default)
    {
        if (IsEditMode || !IsSuggestionQuery(text))
            return [];

        var calendar = SelectedCalendar;
        var calendarNames = AvailableCalendars.ToDictionary(candidate => candidate.Id, candidate => candidate.Name);
        var index = await GetSuggestionIndexAsync().ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        return index.FindTitles(text, calendar?.Id, calendar?.Account?.Id, SuggestionLimit)
            .Select(match => new CalendarEventTitleSuggestion(match, BuildSuggestionDetail(match, calendarNames)))
            .ToList();
    }

    public async Task<List<string>> SuggestLocationsAsync(string text, CancellationToken cancellationToken = default)
    {
        if (!IsSuggestionQuery(text))
            return [];

        var index = await GetSuggestionIndexAsync().ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        var locations = index.FindLocations(text, SuggestionLimit);

        // The only match being what is already typed offers nothing.
        return locations is [var only] && string.Equals(only, text.Trim(), StringComparison.Ordinal) ? [] : locations;
    }

    /// <summary>Loads past titles and locations once per page, on the first keystroke that asks for them.</summary>
    private Task<CalendarEventSuggestionIndex> GetSuggestionIndexAsync()
        => _suggestionIndexTask ??= LoadSuggestionIndexAsync();

    private async Task<CalendarEventSuggestionIndex> LoadSuggestionIndexAsync()
    {
        try
        {
            return await _calendarService.LoadEventSuggestionIndexAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Could not load past events for title and location suggestions");
            return CalendarEventSuggestionIndex.Empty;
        }
    }

    public async Task ApplyTitleSuggestionAsync(CalendarEventTitleSuggestion suggestion)
    {
        if (suggestion == null || IsEditMode)
            return;

        var version = ++_suggestionVersion;
        Title = suggestion.Title;

        CalendarItem template;
        List<CalendarEventAttendee> attendees;
        List<Reminder> reminders;

        try
        {
            template = await _calendarService.GetCalendarItemAsync(suggestion.Match.TemplateItemId).ConfigureAwait(false);
            if (template == null)
                return;

            attendees = await _calendarService.GetAttendeesAsync(template.Id).ConfigureAwait(false) ?? [];
            reminders = await _calendarService.GetRemindersAsync(template.Id).ConfigureAwait(false) ?? [];

            // An occurrence may keep its people and reminders only on the series.
            if (template.RecurringCalendarItemId is Guid seriesId)
            {
                if (attendees.Count == 0)
                    attendees = await _calendarService.GetAttendeesAsync(seriesId).ConfigureAwait(false) ?? [];

                if (reminders.Count == 0)
                    reminders = await _calendarService.GetRemindersAsync(seriesId).ConfigureAwait(false) ?? [];
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Could not load the event a title suggestion copies");
            return;
        }

        var applied = false;

        await ExecuteUIThread(() =>
        {
            if (version != _suggestionVersion || IsEditMode)
                return;

            ApplyTemplate(template, attendees, reminders);
            applied = true;
        }).ConfigureAwait(false);

        if (!applied || ReplaceUntouchedNotesAsync is not { } replaceNotes)
            return;

        var notesHtml = CalendarDescriptionHtml.ToHtml(template.Description);
        await ExecuteUIThreadAsync(async () =>
        {
            if (version == _suggestionVersion)
                await replaceNotes(notesHtml);
        }).ConfigureAwait(false);
    }

    private static bool IsSuggestionQuery(string text)
        => !string.IsNullOrWhiteSpace(text) && text.Trim().Length >= SuggestionMinimumLength;

    private void ResetSuggestionState(CalendarEventComposeNavigationArgs args)
    {
        // Opening the page from a time slot, a mail or a task fixes the time; New event only proposes one.
        _isStartTimeChosen = args != null && args.StartDate != default && !args.UsesDefaultTime;
        _isAllDayChosen = _isStartTimeChosen;
        _isEndChosen = false;
        _isCalendarChosen = args?.IsCalendarChosen == true;
        _isShowAsChosen = args?.ShowAs != null;
        _isPrivateChosen = false;
        _remindersFromSuggestion = false;
        _suggestedLocation = null;
        _suggestedAttendeeEmails.Clear();
        _suggestionIndexTask = null;
        _suggestionVersion++;
    }

    private void NoteUserChoice(ref bool chosen)
    {
        if (!_isApplyingSuggestion && !_isApplyingDefaults)
            chosen = true;
    }

    partial void OnSelectedShowAsOptionChanged(ShowAsOption value) => NoteUserChoice(ref _isShowAsChosen);

    partial void OnIsPrivateChanged(bool value) => NoteUserChoice(ref _isPrivateChosen);

    private void SetShowAsDefault(ShowAsOption option)
    {
        _isApplyingDefaults = true;

        try
        {
            SelectedShowAsOption = option;
        }
        finally
        {
            _isApplyingDefaults = false;
        }
    }

    private void ApplyTemplate(CalendarItem template, List<CalendarEventAttendee> attendees, List<Reminder> reminders)
    {
        _isApplyingSuggestion = true;

        try
        {
            if (!_isCalendarChosen &&
                AvailableCalendars.FirstOrDefault(calendar => calendar.Id == template.CalendarId) is { } templateCalendar &&
                !ReferenceEquals(templateCalendar, SelectedCalendar))
            {
                SelectedCalendar = templateCalendar;
            }

            ApplyTemplateTimes(template);

            if (string.IsNullOrWhiteSpace(Location) || string.Equals(Location, _suggestedLocation, StringComparison.Ordinal))
            {
                Location = template.Location?.Trim() ?? string.Empty;
                _suggestedLocation = Location;
            }

            if (!_isShowAsChosen)
                SelectedShowAsOption = ShowAsOptions.FirstOrDefault(option => option.ShowAs == template.ShowAs) ?? SelectedShowAsOption;

            if (!_isPrivateChosen)
                IsPrivate = template.Visibility == CalendarItemVisibility.Private;

            if (!_hasChosenReminders)
            {
                SelectReminders(reminders.Select(reminder => new CalendarReminderDraft(reminder.DurationInSeconds, reminder.ReminderType)));
                _remindersFromSuggestion = true;
            }

            ApplyTemplateAttendees(attendees);
        }
        finally
        {
            _isApplyingSuggestion = false;
        }
    }

    /// <summary>
    /// Keeps the day of the new event. The time of day and the all-day choice come from the template unless the page
    /// was opened at a time or the user changed them; the length comes from the template unless the user moved the end.
    /// </summary>
    private void ApplyTemplateTimes(CalendarItem template)
    {
        var templateIsAllDay = template.IsAllDayEvent;
        var templateLength = TimeSpan.FromSeconds(Math.Max(0, template.DurationInSeconds));
        var isAllDay = _isAllDayChosen || _isStartTimeChosen ? IsAllDay : templateIsAllDay;

        var day = StartDate.Date;
        var currentStart = GetEffectiveStartDateTime();
        var currentEnd = GetEffectiveEndDateTime();

        DateTime start;
        DateTime end;

        if (isAllDay)
        {
            start = day;

            if (_isEndChosen && IsAllDay && currentEnd > start)
            {
                end = currentEnd;
            }
            else
            {
                var days = templateIsAllDay ? Math.Max(1, (int)Math.Round(templateLength.TotalDays)) : 1;
                end = day.AddDays(days);
            }
        }
        else
        {
            var timeOfDay = _isStartTimeChosen || templateIsAllDay ? StartTime : template.LocalStartDate.TimeOfDay;
            start = day.Add(timeOfDay);

            var length = templateIsAllDay
                ? (IsAllDay ? DefaultEventDuration : currentEnd - currentStart)
                : templateLength;

            if (length <= TimeSpan.Zero)
                length = DefaultEventDuration;

            end = _isEndChosen && !IsAllDay && currentEnd > start ? currentEnd : start.Add(length);
        }

        ApplyDateRange(start, end, isAllDay);
    }

    /// <summary>Replaces the attendees an earlier suggestion added; people the user added stay.</summary>
    private void ApplyTemplateAttendees(List<CalendarEventAttendee> attendees)
    {
        foreach (var email in _suggestedAttendeeEmails)
        {
            var added = Attendees.FirstOrDefault(attendee => attendee.Email.Equals(email, StringComparison.OrdinalIgnoreCase));
            if (added != null)
                Attendees.Remove(added);
        }

        _suggestedAttendeeEmails.Clear();

        if (!CanAddAttendees)
            return;

        var ownAddress = SelectedCalendar?.Account?.Address;

        foreach (var attendee in attendees.Where(attendee => !attendee.IsOrganizer && !string.IsNullOrWhiteSpace(attendee.Email)))
        {
            if (IsAttendeeLimitReached)
                break;

            if (string.Equals(attendee.Email, ownAddress, StringComparison.OrdinalIgnoreCase) ||
                Attendees.Any(existing => existing.Email.Equals(attendee.Email, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            Attendees.Add(new CalendarComposeAttendeeViewModel(attendee.Name, attendee.Email, attendee.ResolvedContact)
            {
                IsOptional = attendee.IsOptionalAttendee
            });

            _suggestedAttendeeEmails.Add(attendee.Email);
        }
    }

    private static string BuildSuggestionDetail(CalendarEventTitleMatch match, Dictionary<Guid, string> calendarNames)
    {
        var parts = new List<string>(3);

        if (calendarNames.TryGetValue(match.CalendarId, out var calendarName) && !string.IsNullOrWhiteSpace(calendarName))
            parts.Add(calendarName);

        var length = FormatSuggestionLength(match);
        if (!string.IsNullOrEmpty(length))
            parts.Add(length);

        if (!string.IsNullOrWhiteSpace(match.Location))
            parts.Add(match.Location.Trim());

        return string.Join(" · ", parts);
    }

    private static string FormatSuggestionLength(CalendarEventTitleMatch match)
    {
        var length = TimeSpan.FromSeconds(Math.Max(0, match.DurationInSeconds));

        if (match.IsAllDay)
        {
            var days = Math.Max(1, (int)Math.Round(length.TotalDays));
            return days == 1 ? Translator.CalendarEventCompose_AllDay : string.Format(Translator.CalendarEventCompose_DurationDays, days);
        }

        var parts = new List<string>(3);

        if (length.Days > 0)
        {
            parts.Add(length.Days == 1
                ? Translator.CalendarEventCompose_DurationDay
                : string.Format(Translator.CalendarEventCompose_DurationDays, length.Days));
        }

        if (length.Hours > 0)
            parts.Add(string.Format(Translator.CalendarEventCompose_DurationHours, length.Hours));

        if (length.Minutes > 0)
            parts.Add(string.Format(Translator.CalendarEventCompose_DurationMinutes, length.Minutes));

        return string.Join(" ", parts);
    }
}
