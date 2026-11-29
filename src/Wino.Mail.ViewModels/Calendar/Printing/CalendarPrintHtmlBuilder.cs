#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Presentation;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.ViewModels.Calendar.Printing;

/// <summary>
/// The HTML of a calendar printout: an agenda list, a month grid or one event. Every text is encoded; an event
/// description is server HTML and goes in as HTML for the engine to sanitize. Paper styles only: the engine prints in
/// the light scheme and drops backgrounds when colour is off, so marks are borders.
/// </summary>
public static class CalendarPrintHtmlBuilder
{
    public const int MonthCellEventLimit = 4;

    private const string NeutralMark = "#888888";

    private const string BaseStyle =
        "body{font-family:'Segoe UI',system-ui,sans-serif;font-size:10pt;color:#000;margin:0}" +
        "h1{font-size:16pt;font-weight:600;margin:0 0 2pt 0}" +
        ".sub{font-size:9pt;color:#555;margin:0 0 10pt 0}" +
        ".empty{color:#555;margin-top:12pt}";

    private const string AgendaStyle =
        "h2{font-size:11pt;font-weight:bold;margin:12pt 0 4pt 0;padding-bottom:2pt;border-bottom:1px solid #999;break-after:avoid;page-break-after:avoid}" +
        "table.day{width:100%;border-collapse:collapse;table-layout:fixed}" +
        "table.day td{vertical-align:top;padding:3pt 4pt}" +
        "table.day tr{break-inside:avoid;page-break-inside:avoid}" +
        "td.time{width:110px;color:#333}" +
        "td.event{border-left:3px solid " + NeutralMark + "}" +
        "td.cal{width:150px;text-align:right;font-size:9pt;color:#555}" +
        ".title{font-weight:600}" +
        ".state{display:block;font-size:9pt;color:#666}" +
        ".loc{font-size:9pt;color:#333}" +
        ".desc{font-size:9pt;color:#333;max-height:7.5em;overflow:hidden;margin-top:2pt}";

    private const string MonthStyle =
        "table.month{width:100%;border-collapse:collapse;table-layout:fixed}" +
        "table.month th{border:1px solid #999;font-size:9pt;font-weight:600;padding:2pt;text-align:left}" +
        "table.month td{border:1px solid #999;height:82px;vertical-align:top;padding:2pt;overflow:hidden}" +
        "table.month tr{break-inside:avoid;page-break-inside:avoid}" +
        ".num{font-size:9pt;font-weight:600;line-height:1.25}" +
        "td.other .num{color:#999}" +
        ".ev{font-size:8pt;line-height:1.25;white-space:nowrap;overflow:hidden;border-left:3px solid " + NeutralMark + ";padding-left:2pt;margin-top:1pt}" +
        ".more{font-size:8pt;line-height:1.25;color:#555;margin-top:1pt}" +
        ".page{break-before:page;page-break-before:always}";

    private const string EventStyle =
        "table.details{border-collapse:collapse;margin:0 0 10pt 0}" +
        "table.details td{vertical-align:top;padding:2pt 12pt 2pt 0}" +
        "td.label{color:#555;white-space:nowrap}" +
        ".body{border-top:1px solid #999;padding-top:8pt}";

    /// <summary>One section per day that has events, in date order; multi-day events appear on every day they touch.</summary>
    public static string BuildAgenda(
        IReadOnlyList<CalendarItemViewModel> items,
        DateOnly start,
        DateOnly end,
        CalendarPrintOptions options,
        CalendarSettings? settings,
        IReadOnlySet<Guid> declinedItemIds,
        string timeZoneName)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(declinedItemIds);

        var culture = settings?.CultureInfo ?? CultureInfo.CurrentCulture;
        var html = Begin(BaseStyle + AgendaStyle);
        AppendHeading(html, CalendarPrintLayout.Agenda, start, end, culture, timeZoneName);

        var showCalendar = items.Select(static item => item.CalendarItem.CalendarId).Distinct().Skip(1).Any();
        var dayPattern = DateTimeDisplayFormatter.GetWeekdayMonthDayPattern(culture);
        var printedAny = false;

        for (var date = start; date <= end; date = date.AddDays(1))
        {
            var dayItems = CalendarAgenda.ItemsOn(date, items);
            if (dayItems.Count == 0) continue;

            printedAny = true;
            html.Append("<h2>").Append(Encode(date.ToDateTime(TimeOnly.MinValue).ToString(dayPattern, culture))).Append("</h2>");
            html.Append("<table class=\"day\">");

            foreach (var item in dayItems)
            {
                html.Append("<tr><td class=\"time\">").Append(Encode(CalendarAgenda.TimeText(item, date, settings)));
                if (StateText(item, declinedItemIds) is { Length: > 0 } state)
                    html.Append("<span class=\"state\">").Append(Encode(state)).Append("</span>");

                html.Append("</td><td class=\"event\"").Append(MarkStyle(item, options.PrintInColor)).Append('>');
                html.Append("<div class=\"title\">").Append(Encode(Title(item))).Append("</div>");

                if (options.IncludeLocation && !string.IsNullOrWhiteSpace(item.Location))
                    html.Append("<div class=\"loc\">").Append(Encode(item.Location.Trim())).Append("</div>");

                if (options.IncludeDescription && !string.IsNullOrWhiteSpace(item.CalendarItem.Description))
                    html.Append("<div class=\"desc\">").Append(DescriptionHtml(item.CalendarItem.Description)).Append("</div>");

                html.Append("</td>");
                if (showCalendar)
                    html.Append("<td class=\"cal\">").Append(Encode(item.AssignedCalendar?.Name ?? string.Empty)).Append("</td>");

                html.Append("</tr>");
            }

            html.Append("</table>");
        }

        if (!printedAny)
            html.Append("<p class=\"empty\">").Append(Encode(Translator.CalendarPrint_NoEvents)).Append("</p>");

        return End(html);
    }

    /// <summary>One page per month: a weekday header and six week rows with up to <see cref="MonthCellEventLimit"/> events a day.</summary>
    public static string BuildMonth(
        IReadOnlyList<CalendarItemViewModel> items,
        DateOnly start,
        DateOnly end,
        CalendarPrintOptions options,
        CalendarSettings? settings,
        IReadOnlySet<Guid> declinedItemIds,
        string timeZoneName)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(declinedItemIds);

        var culture = settings?.CultureInfo ?? CultureInfo.CurrentCulture;
        var firstDayOfWeek = settings?.FirstDayOfWeek ?? culture.DateTimeFormat.FirstDayOfWeek;
        var html = Begin(BaseStyle + MonthStyle);
        AppendHeading(html, CalendarPrintLayout.Month, start, end, culture, timeZoneName);

        if (items.Count == 0)
            html.Append("<p class=\"empty\">").Append(Encode(Translator.CalendarPrint_NoEvents)).Append("</p>");

        var month = new DateOnly(start.Year, start.Month, 1);
        var isFirst = true;
        while (month <= end)
        {
            html.Append(isFirst ? "<div>" : "<div class=\"page\">");
            html.Append("<h1>").Append(Encode(month.ToDateTime(TimeOnly.MinValue).ToString("Y", culture))).Append("</h1>");
            html.Append("<table class=\"month\"><thead><tr>");
            for (var i = 0; i < 7; i++)
            {
                var day = (DayOfWeek)(((int)firstDayOfWeek + i) % 7);
                html.Append("<th>").Append(Encode(culture.DateTimeFormat.GetAbbreviatedDayName(day))).Append("</th>");
            }

            html.Append("</tr></thead><tbody>");

            var gridStart = month.AddDays(-(((int)month.DayOfWeek - (int)firstDayOfWeek + 7) % 7));
            for (var week = 0; week < 6; week++)
            {
                html.Append("<tr>");
                for (var weekday = 0; weekday < 7; weekday++)
                {
                    var date = gridStart.AddDays(week * 7 + weekday);
                    AppendMonthCell(html, date, date.Month == month.Month && date.Year == month.Year, items, options, settings, culture);
                }

                html.Append("</tr>");
            }

            html.Append("</tbody></table></div>");
            month = month.AddMonths(1);
            isFirst = false;
        }

        return End(html);
    }

    /// <summary>One event in full: when, calendar, location, organizer, show as, attendees and the description.</summary>
    public static string BuildEvent(CalendarItemViewModel item, CalendarSettings? settings, string timeZoneName)
    {
        ArgumentNullException.ThrowIfNull(item);

        var culture = settings?.CultureInfo ?? CultureInfo.CurrentCulture;
        var html = Begin(BaseStyle + EventStyle);
        html.Append("<h1>").Append(Encode(Title(item))).Append("</h1>");
        html.Append("<p class=\"sub\">").Append(Encode(EventWhenText(item, settings, culture)));
        if (!item.IsAllDayEvent)
            html.Append(" · ").Append(Encode(string.Format(Translator.CalendarPrint_TimeZoneNote, timeZoneName)));
        html.Append("</p>");

        html.Append("<table class=\"details\">");
        AppendDetail(html, Translator.CalendarPrint_DocumentTitle, item.AssignedCalendar?.Name);
        AppendDetail(html, Translator.CalendarEventCompose_Location, item.Location);

        var organizer = item.Attendees.FirstOrDefault(static attendee => attendee.IsOrganizer);
        var organizerText = organizer is not null
            ? PersonText(organizer.Name, organizer.Email)
            : PersonText(item.CalendarItem.OrganizerDisplayName, item.CalendarItem.OrganizerEmail);
        AppendDetail(html, Translator.CalendarEventDetails_Organizer, organizerText);
        AppendDetail(html, Translator.CalendarEventDetails_ShowAs, ShowAsText(item.ShowAs));

        var attendees = item.Attendees.Where(static attendee => !attendee.IsOrganizer).ToList();
        if (attendees.Count > 0)
        {
            html.Append("<tr><td class=\"label\">").Append(Encode(Translator.CalendarEventCompose_Attendees)).Append("</td><td>");
            foreach (var attendee in attendees)
            {
                html.Append("<div>").Append(Encode(PersonText(attendee.Name, attendee.Email)))
                    .Append(" – ").Append(Encode(CalendarEventDisplay.GetAttendeeStatusText(attendee.AttendenceStatus))).Append("</div>");
            }

            html.Append("</td></tr>");
        }

        html.Append("</table>");

        if (!string.IsNullOrWhiteSpace(item.CalendarItem.Description))
            html.Append("<div class=\"body\">").Append(DescriptionHtml(item.CalendarItem.Description)).Append("</div>");

        return End(html);
    }

    /// <summary>The title of a printout and the text of its top margin box: "Calendar · 23 – 29 November 2026".</summary>
    public static string DocumentTitle(CalendarPrintLayout layout, DateOnly start, DateOnly end, CultureInfo? culture)
        => $"{Translator.CalendarPrint_DocumentTitle} · {CalendarPrintRange.Describe(layout, start, end, culture)}";

    private static void AppendMonthCell(
        StringBuilder html,
        DateOnly date,
        bool isInMonth,
        IReadOnlyList<CalendarItemViewModel> items,
        CalendarPrintOptions options,
        CalendarSettings? settings,
        CultureInfo culture)
    {
        html.Append(isInMonth ? "<td>" : "<td class=\"other\">");
        html.Append("<div class=\"num\">").Append(date.Day.ToString(culture)).Append("</div>");

        if (isInMonth)
        {
            var dayItems = CalendarAgenda.ItemsOn(date, items);
            foreach (var item in dayItems.Take(MonthCellEventLimit))
            {
                var text = CalendarAgenda.IsAllDayOn(item, date)
                    ? Title(item)
                    : $"{CalendarAgenda.StartText(item, date, settings)} {Title(item)}";
                html.Append("<div class=\"ev\"").Append(MarkStyle(item, options.PrintInColor)).Append('>').Append(Encode(text)).Append("</div>");
            }

            var hidden = dayItems.Count - MonthCellEventLimit;
            if (hidden > 0)
            {
                var more = string.Format(hidden == 1 ? Translator.Calendar_MoreEvents_Singular : Translator.Calendar_MoreEvents_Plural, hidden);
                html.Append("<div class=\"more\">").Append(Encode(more)).Append("</div>");
            }
        }

        html.Append("</td>");
    }

    private static void AppendHeading(StringBuilder html, CalendarPrintLayout layout, DateOnly start, DateOnly end, CultureInfo culture, string timeZoneName)
    {
        if (layout == CalendarPrintLayout.Agenda)
            html.Append("<h1>").Append(Encode(Translator.CalendarPrint_DocumentTitle)).Append("</h1>");

        html.Append("<p class=\"sub\">").Append(Encode(CalendarPrintRange.Describe(layout, start, end, culture)))
            .Append(" · ").Append(Encode(string.Format(Translator.CalendarPrint_TimeZoneNote, timeZoneName))).Append("</p>");
    }

    private static void AppendDetail(StringBuilder html, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        html.Append("<tr><td class=\"label\">").Append(Encode(label)).Append("</td><td>").Append(Encode(value.Trim())).Append("</td></tr>");
    }

    private static string EventWhenText(CalendarItemViewModel item, CalendarSettings? settings, CultureInfo culture)
    {
        var datePattern = DateTimeDisplayFormatter.GetLongDatePattern(culture);
        var start = item.StartDate;
        var end = item.EndDate;

        if (item.IsAllDayEvent)
        {
            var lastDay = end > start ? end.AddTicks(-1) : start;
            return lastDay.Date == start.Date
                ? $"{start.ToString(datePattern, culture)} · {Translator.QuickEventDialog_IsAllDay}"
                : $"{start.ToString(datePattern, culture)} – {lastDay.ToString(datePattern, culture)} · {Translator.QuickEventDialog_IsAllDay}";
        }

        if (start.Date == end.Date)
            return $"{start.ToString(datePattern, culture)} · {CalendarAgenda.TimeRangeText(start, end, settings)}";

        return $"{start.ToString(datePattern, culture)} {TimeText(start, settings, culture)} – {end.ToString(datePattern, culture)} {TimeText(end, settings, culture)}";
    }

    private static string TimeText(DateTime value, CalendarSettings? settings, CultureInfo culture)
        => settings is null ? value.ToString("t", culture) : settings.GetTimeString(value.TimeOfDay);

    private static string? StateText(CalendarItemViewModel item, IReadOnlySet<Guid> declinedItemIds)
    {
        if (declinedItemIds.Contains(item.Id))
            return Translator.CalendarAttendeeStatus_Declined;

        return item.ShowAs switch
        {
            CalendarItemShowAs.Free => Translator.CalendarShowAs_Free,
            CalendarItemShowAs.Tentative => Translator.CalendarShowAs_Tentative,
            _ => null
        };
    }

    private static string ShowAsText(CalendarItemShowAs showAs) => showAs switch
    {
        CalendarItemShowAs.Free => Translator.CalendarShowAs_Free,
        CalendarItemShowAs.Tentative => Translator.CalendarShowAs_Tentative,
        CalendarItemShowAs.OutOfOffice => Translator.CalendarShowAs_OutOfOffice,
        CalendarItemShowAs.WorkingElsewhere => Translator.CalendarShowAs_WorkingElsewhere,
        _ => Translator.CalendarShowAs_Busy
    };

    private static string PersonText(string? name, string? email)
    {
        var trimmedName = name?.Trim();
        var trimmedEmail = email?.Trim();

        if (string.IsNullOrEmpty(trimmedName)) return trimmedEmail ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedEmail) || string.Equals(trimmedName, trimmedEmail, StringComparison.OrdinalIgnoreCase)) return trimmedName;
        return $"{trimmedName} <{trimmedEmail}>";
    }

    private static string Title(CalendarItemViewModel item)
        => string.IsNullOrWhiteSpace(item.Title) ? Translator.MailItemNoSubject : item.Title.Trim();

    private static string MarkStyle(CalendarItemViewModel item, bool printInColor)
    {
        var color = printInColor ? SafeColor(CalendarAgenda.ColorHex(item)) : null;
        return color is null ? string.Empty : $" style=\"border-left-color:{color}\"";
    }

    // Only a plain hex colour reaches the style attribute; a calendar colour comes from a server.
    private static string? SafeColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;

        var value = hex.Trim();
        if (!value.StartsWith('#')) value = "#" + value;
        if (value.Length is not (4 or 7 or 9)) return null;

        for (var i = 1; i < value.Length; i++)
        {
            if (!Uri.IsHexDigit(value[i])) return null;
        }

        return value.Length == 9 ? "#" + value[3..] : value;
    }

    private static string DescriptionHtml(string description)
        => description.Contains('<')
            ? description
            : Encode(description.Trim()).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "<br>", StringComparison.Ordinal);

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    private static StringBuilder Begin(string style)
        => new StringBuilder(4096)
            .Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>")
            .Append(style)
            .Append("</style></head><body>");

    private static string End(StringBuilder html) => html.Append("</body></html>").ToString();
}
