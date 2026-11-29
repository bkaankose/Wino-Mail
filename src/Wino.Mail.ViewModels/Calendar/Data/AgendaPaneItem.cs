#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Calendar;

namespace Wino.Mail.ViewModels.Calendar.Data;

public sealed class AgendaPaneItem
{
    private const int ImminentMinutes = 60;

    internal AgendaPaneItem(CalendarItemViewModel item, DateOnly day, DateTime now, CalendarSettings? settings, bool isOnline)
    {
        Item = item;
        IsOnline = isOnline;
        CalendarName = item.AssignedCalendar?.Name ?? string.Empty;
        CalendarColorHex = CalendarAgenda.ColorHex(item) ?? string.Empty;

        var dayStart = day.ToDateTime(TimeOnly.MinValue);
        var fillsDay = item.IsAllDayEvent || item.StartDate < dayStart;
        var lastDay = DateOnly.FromDateTime(item.EndDate.AddTicks(-1));
        var start = fillsDay ? Translator.QuickEventDialog_IsAllDay : CalendarAgenda.StartText(item, day, settings);

        if (lastDay > day)
        {
            var until = string.Format(Translator.AgendaPane_UntilFormat, lastDay.ToString("M", CultureInfo.CurrentCulture));
            TimeText = $"{start} · {until}";
        }
        else
        {
            TimeText = fillsDay ? start : CalendarAgenda.TimeRangeText(item.StartDate, item.EndDate, settings);
        }

        if (!fillsDay && day == DateOnly.FromDateTime(now))
        {
            var minutes = (int)Math.Ceiling((item.StartDate - now).TotalMinutes);
            IsHappeningNow = minutes <= 0;
            LeadText = IsHappeningNow
                ? Translator.Companion_EventNow
                : minutes < ImminentMinutes ? string.Format(Translator.Companion_EventInMinutesFormat, minutes) : string.Empty;
        }

        var details = new List<string> { Title, TimeText };
        if (HasLeadText)
            details.Add(LeadText);
        if (HasLocation)
            details.Add(Location);
        if (!string.IsNullOrEmpty(CalendarName))
            details.Add(CalendarName);
        if (item.StateDescription is { Length: > 0 } state)
            details.Add(state);

        AccessibleText = string.Join(", ", details);
        JoinAccessibleText = string.Format(Translator.AgendaPane_JoinAccessibleNameFormat, Title);
        Signature = string.Join('|', item.Id, Title, TimeText, LeadText, Location, CalendarColorHex, IsOnline, item.ShowAs, item.NeedsResponse);
    }

    public CalendarItemViewModel Item { get; }

    public string Title => string.IsNullOrWhiteSpace(Item.Title) ? Translator.MailItemNoSubject : Item.Title;

    public string Location => Item.Location?.Trim() ?? string.Empty;

    public bool HasLocation => !string.IsNullOrEmpty(Location);

    public string TimeText { get; }

    public string LeadText { get; } = string.Empty;

    public bool HasLeadText => !string.IsNullOrEmpty(LeadText);

    public bool IsHappeningNow { get; }

    public string CalendarName { get; }

    public string CalendarColorHex { get; }

    public bool IsOnline { get; }

    public CalendarItemShowAs ShowAs => Item.ShowAs;

    public bool IsFree => ShowAs == CalendarItemShowAs.Free;

    public bool IsTentative => ShowAs == CalendarItemShowAs.Tentative;

    public bool IsSolid => !IsFree && !IsTentative;

    public bool NeedsResponse => Item.NeedsResponse;

    public string AccessibleText { get; }

    public string JoinAccessibleText { get; }

    internal string Signature { get; }
}
