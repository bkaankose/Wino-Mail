using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Microsoft.UI.Xaml.Controls.Primitives;
using Wino.Core.Domain;
using Wino.Core.Domain.Collections;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.WinUI.Helpers;

public static class CalendarXamlHelpers
{
    public static List<AccountCalendarViewModel> GetWritableCalendars(ObservableCollection<AccountCalendarViewModel> calendars)
        => calendars.Where(calendar => !calendar.IsReadOnly).ToList();

    public static string GetEventAutomationName(string title, DateTime start, DateTime end, bool isAllDay,
        bool isRecurring, string location, string calendarName, string stateDescription, CalendarSettings settings)
        => string.Join(", ", new[]
        {
            title,
            CalendarAccessibilityFormatter.FormatPeriod(start, end, isAllDay, settings),
            isRecurring ? Translator.CalendarEventCompose_Recurring : null,
            stateDescription,
            location,
            calendarName
        }.Where(value => !string.IsNullOrWhiteSpace(value)));

    public static string GetEventToolTip(string title, string location, string stateDescription)
        => string.Join(Environment.NewLine, new[] { title, location, stateDescription }.Where(line => !string.IsNullOrWhiteSpace(line)));

    public static string GetEventDateAutomationName(DateTime start, DateTime end, bool isAllDay, CalendarSettings settings)
        => start == default ? string.Empty : CalendarAccessibilityFormatter.FormatPeriod(start, end, isAllDay, settings);

    public static string GetAttendeeAutomationName(string name, string email, AttendeeStatus status, bool isOrganizer, bool isOptional)
        => string.Join(", ", new[]
        {
            name,
            email,
            GetAttendeeStatusText(status),
            isOrganizer ? Translator.CalendarEventDetails_Organizer : null,
            isOptional ? Translator.CalendarEventCompose_AttendeeOptional : null
        }.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct());

    public static CalendarItemViewModel GetFirstAllDayEvent(CalendarEventCollection collection)
        => collection.AllDayEvents.OfType<CalendarItemViewModel>().FirstOrDefault()!;

    public static string GetEventDetailsDateString(CalendarItemViewModel calendarItemViewModel, CalendarSettings settings)
    {
        if (calendarItemViewModel == null || settings == null) return string.Empty;

        var start = calendarItemViewModel.Period.Start;
        var end = calendarItemViewModel.Period.End;

        var timeFormat = DateTimeDisplayFormatter.GetTimeFormat(settings.DayHeaderDisplayType, settings.CultureInfo);
        var dateFormat = $"{DateTimeDisplayFormatter.GetWeekdayMonthDayPattern(settings.CultureInfo)} {timeFormat}";

        // An all-day event ends at midnight after its last day, so it shows its days without times.
        if (calendarItemViewModel.IsAllDayEvent)
        {
            var lastDay = end.Date > start.Date ? end.Date.AddDays(-1) : start.Date;

            if (lastDay == start.Date)
                return $"{start.ToString(DateTimeDisplayFormatter.GetWeekdayMonthDayPattern(settings.CultureInfo), settings.CultureInfo)} · {Translator.CalendarEventDetails_AllDay}";

            var dayFormat = DateTimeDisplayFormatter.GetWeekdayMonthDayPattern(settings.CultureInfo, abbreviatedWeekday: true);
            return $"{start.ToString(dayFormat, settings.CultureInfo)} - {lastDay.ToString(dayFormat, settings.CultureInfo)} · {Translator.CalendarEventDetails_AllDay}";
        }

        if (calendarItemViewModel.IsMultiDayEvent)
        {
            return $"{start.ToString($"{DateTimeDisplayFormatter.GetWeekdayMonthDayPattern(settings.CultureInfo, abbreviatedWeekday: true)} {timeFormat}", settings.CultureInfo)} - {end.ToString($"{DateTimeDisplayFormatter.GetWeekdayMonthDayPattern(settings.CultureInfo, abbreviatedWeekday: true)} {timeFormat}", settings.CultureInfo)}";
        }

        return $"{start.ToString(dateFormat, settings.CultureInfo)} - {end.ToString(timeFormat, settings.CultureInfo)}";
    }

    public static string GetRecurrenceString(CalendarItemViewModel calendarItemViewModel, CalendarSettings settings)
    {
        if (calendarItemViewModel == null || string.IsNullOrEmpty(calendarItemViewModel.CalendarItem.Recurrence))
        {
            return string.Empty;
        }

        var calendarEvent = new CalendarEvent
        {
            Start = new CalDateTime(calendarItemViewModel.StartDate),
            End = new CalDateTime(calendarItemViewModel.EndDate),
        };

        var recurrenceLines = Regex.Split(calendarItemViewModel.CalendarItem.Recurrence, Constants.CalendarEventRecurrenceRuleSeperator);
        var recurrenceRuleLine = recurrenceLines.FirstOrDefault(line => !string.IsNullOrWhiteSpace(line));
        calendarEvent.RecurrenceRule = recurrenceRuleLine == null
            ? null
            : new RecurrencePattern(recurrenceRuleLine);

        var recurrenceRule = calendarEvent.RecurrenceRule;
        if (recurrenceRule == null)
        {
            return string.Empty;
        }

        var frequency = MapFrequency(recurrenceRule.Frequency.ToString());
        if (!frequency.HasValue)
        {
            return string.Empty;
        }

        return CalendarRecurrenceSummaryFormatter.BuildSummary(
            isRecurring: true,
            effectiveStart: calendarItemViewModel.Period.Start,
            effectiveEnd: calendarItemViewModel.Period.End,
            isAllDay: calendarItemViewModel.IsAllDayEvent,
            settings: settings,
            interval: recurrenceRule.Interval <= 0 ? 1 : recurrenceRule.Interval,
            frequency: frequency.Value,
            daysOfWeek: recurrenceRule.ByDay?.Select(day => day.DayOfWeek).ToList() ?? [],
            recurrenceEndDate: recurrenceRule.Until == null
                ? null
                : new DateTimeOffset(DateTime.SpecifyKind(recurrenceRule.Until.AsUtc, DateTimeKind.Utc)));
    }

    public static string GetDetailsPopupDurationString(CalendarItemViewModel calendarItemViewModel, CalendarSettings settings)
    {
        if (calendarItemViewModel == null || settings == null) return string.Empty;

        if (!calendarItemViewModel.IsAllDayEvent && !calendarItemViewModel.IsMultiDayEvent)
        {
            return $"{calendarItemViewModel.Period.Start.ToString("d", settings.CultureInfo)} {settings.GetTimeString(calendarItemViewModel.Period.Duration)}";
        }

        if (calendarItemViewModel.IsMultiDayEvent)
        {
            return $"{calendarItemViewModel.Period.Start.ToString("d", settings.CultureInfo)} - {calendarItemViewModel.Period.End.ToString("d", settings.CultureInfo)}";
        }

        return $"{calendarItemViewModel.Period.Start.ToString("d", settings.CultureInfo)} ({Translator.CalendarItemAllDay})";
    }

    public static Microsoft.UI.Xaml.Visibility GetYearViewVisibility(VisibleDateRange? range)
        => range?.DisplayType == CalendarDisplayType.Year ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    public static Microsoft.UI.Xaml.Visibility GetPeriodViewVisibility(VisibleDateRange? range)
        => range?.DisplayType == CalendarDisplayType.Year ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;

    public static PopupPlacementMode GetDesiredPlacementModeForEventsDetailsPopup(
        CalendarItemViewModel calendarItemViewModel,
        CalendarDisplayType calendarDisplayType)
    {
        if (calendarItemViewModel == null) return PopupPlacementMode.Auto;

        if (calendarItemViewModel.IsAllDayEvent || calendarItemViewModel.IsMultiDayEvent) return PopupPlacementMode.Bottom;

        return XamlHelpers.GetPlaccementModeForCalendarType(calendarDisplayType);
    }

    public static bool HasOnlineMeetingLink(CalendarItemViewModel calendarItemViewModel)
        => CalendarJoinLinkResolver.TryGetEffectiveJoinUri(calendarItemViewModel?.CalendarItem, out _);

    public static string GetAttendeeStatusText(AttendeeStatus status)
    {
        return status switch
        {
            AttendeeStatus.Accepted => Translator.CalendarAttendeeStatus_Accepted,
            AttendeeStatus.Declined => Translator.CalendarAttendeeStatus_Declined,
            AttendeeStatus.Tentative => Translator.CalendarAttendeeStatus_Tentative,
            AttendeeStatus.NeedsAction => Translator.CalendarAttendeeStatus_NeedsAction,
            _ => string.Empty
        };
    }

    public static Microsoft.UI.Xaml.Visibility GetAttendeeStatusVisibility(AttendeeStatus status)
    {
        return Microsoft.UI.Xaml.Visibility.Visible;
    }

    private static CalendarItemRecurrenceFrequency? MapFrequency(string frequency)
    {
        return frequency.ToUpperInvariant() switch
        {
            "DAILY" => CalendarItemRecurrenceFrequency.Daily,
            "WEEKLY" => CalendarItemRecurrenceFrequency.Weekly,
            "MONTHLY" => CalendarItemRecurrenceFrequency.Monthly,
            "YEARLY" => CalendarItemRecurrenceFrequency.Yearly,
            _ => null
        };
    }
}

