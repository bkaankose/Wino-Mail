#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Models.Calendar;
using IcalCalendar = Ical.Net.Calendar;

namespace Wino.Services;

/// <summary>A loaded iCalendar file, for calendars that are stored completely.</summary>
public sealed partial class CalendarFileReader
{
    private readonly List<CalendarEvent> _events;

    /// <summary>The name the file gives its calendar (X-WR-CALNAME), or null.</summary>
    public string? Name { get; }

    private CalendarFileReader(string? name, List<CalendarEvent> events)
    {
        Name = name;
        _events = events;
    }

    /// <summary>Loads iCalendar text. Throws <see cref="CalendarFileException"/> when it is not one or has no events.</summary>
    public static CalendarFileReader Load(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (!content.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            throw new CalendarFileException(isEmpty: false);

        try
        {
            // One file can hold several calendars, for example an export of a whole account.
            var calendars = CalendarCollection.Load(ReplaceUnknownTimeZones(Unfold(content))).ToList();
            var events = Identify(calendars.SelectMany(calendar => calendar.Events).Where(item => item?.Start != null).ToList());

            if (events.Count == 0)
                throw new CalendarFileException(isEmpty: true);

            var name = calendars
                .SelectMany(calendar => calendar.Properties)
                .Where(property => string.Equals(property.Name, "X-WR-CALNAME", StringComparison.OrdinalIgnoreCase))
                .Select(property => Unescape(property.Value as string))
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

            return new CalendarFileReader(name, events);
        }
        catch (Exception ex) when (ex is not CalendarFileException)
        {
            throw new CalendarFileException(isEmpty: false, ex);
        }
    }

    /// <summary>Every event of the file, and the occurrences of its series up to <paramref name="expandUntilUtc"/>.</summary>
    public IReadOnlyList<CalDavCalendarEvent> GetEvents(DateTime expandUntilUtc)
    {
        try
        {
            return GetEvents(_events, expandUntilUtc);
        }
        catch (Exception ex)
        {
            throw new CalendarFileException(isEmpty: false, ex);
        }
    }

    /// <summary>
    /// The occurrences of a stored series that start in the given period, built from its stored values. Occurrences the
    /// user or the file changed are not known here. Rows have no id of a stored event.
    /// </summary>
    public static IReadOnlyList<CalendarItem> ExpandSeries(CalendarItem master, DateTime fromUtc, DateTime untilUtc)
    {
        ArgumentNullException.ThrowIfNull(master);

        if (string.IsNullOrWhiteSpace(master.Recurrence))
            return [];

        var lines = new List<string>
        {
            "BEGIN:VCALENDAR", "VERSION:2.0", "BEGIN:VEVENT", "UID:series",
            FormatDate("DTSTART", master.StartDate, master.StartTimeZone, master.IsAllDayEvent),
            FormatDate("DTEND", master.EndDate, string.IsNullOrWhiteSpace(master.EndTimeZone) ? master.StartTimeZone : master.EndTimeZone, master.IsAllDayEvent)
        };
        lines.AddRange(master.Recurrence.Split(
            [Constants.CalendarEventRecurrenceRuleSeperator, "\r\n", "\n"],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        lines.AddRange(["END:VEVENT", "END:VCALENDAR"]);

        var calendar = IcalCalendar.Load(string.Join("\r\n", lines))!;

        return GetEvents(calendar.Events.ToList(), untilUtc)
            .Where(occurrence => occurrence.IsRecurringInstance && occurrence.Start.UtcDateTime >= fromUtc)
            .Select(occurrence => CreateOccurrence(master, occurrence))
            .ToList();
    }

    private static CalendarItem CreateOccurrence(CalendarItem master, CalDavCalendarEvent occurrence)
    {
        // The key is taken over from the generated id; everything but the time comes from the series.
        var row = new CalendarItem();
        CalDavEventMapper.Apply(row, occurrence, new AccountCalendar { Id = master.CalendarId }, null);

        row.RemoteEventId = $"{master.RemoteEventId}{occurrence.RemoteEventId["series".Length..]}";
        row.RecurringCalendarItemId = master.Id;
        row.Recurrence = string.Empty;
        row.StartTimeZone = master.StartTimeZone;
        row.EndTimeZone = master.EndTimeZone;
        row.Title = master.Title;
        row.Description = master.Description;
        row.Location = master.Location;
        row.Status = master.Status;
        row.Visibility = master.Visibility;
        row.ShowAs = master.ShowAs;
        row.IsHidden = master.IsHidden;
        row.DirectJoinLink = master.DirectJoinLink;
        row.OrganizerDisplayName = master.OrganizerDisplayName;
        row.OrganizerEmail = master.OrganizerEmail;
        row.AssignedCalendar = master.AssignedCalendar;

        return row;
    }

    private static List<CalDavCalendarEvent> GetEvents(List<CalendarEvent> events, DateTime expandUntilUtc)
    {
        // Two days cover every time zone offset.
        var firstStart = events.Min(item => item.Start!.Value);
        var windowStart = firstStart > DateTime.MinValue.AddDays(2) ? firstStart.AddDays(-2) : DateTime.MinValue;

        return CalDavClient.ParseEvents(
            events,
            string.Empty,
            string.Empty,
            string.Empty,
            new DateTimeOffset(DateTime.SpecifyKind(windowStart, DateTimeKind.Utc)),
            new DateTimeOffset(DateTime.SpecifyKind(expandUntilUtc, DateTimeKind.Utc)),
            isWholeFile: true);
    }

    private static string FormatDate(string name, DateTime value, string? timeZoneId, bool isDate)
    {
        if (isDate)
            return $"{name};VALUE=DATE:{value.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}";

        var text = value.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
        var tzId = CalDavTimeZones.ToIcsTimeZoneId(timeZoneId);

        return tzId switch
        {
            null => $"{name}:{text}",
            CalDavTimeZones.UtcTzId => $"{name}:{text}Z",
            _ => $"{name};TZID={tzId}:{text}"
        };
    }

    /// <summary>
    /// Gives every event an id that is unique among the masters of the file. Files written by hand or merged from
    /// several exports have events without a UID, or different events with the same one; all of them are kept. The ids
    /// depend only on the content, so a later version of the file gets the same ones.
    /// </summary>
    private static List<CalendarEvent> Identify(List<CalendarEvent> events)
    {
        foreach (var item in events.Where(item => string.IsNullOrWhiteSpace(item.Uid)))
        {
            var text = $"{item.Summary}|{item.Start}|{item.End}|{item.RecurrenceRule}";
            item.Uid = $"wino-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32]}";
        }

        var removed = new HashSet<CalendarEvent>(ReferenceEqualityComparer.Instance);

        foreach (var group in events.Where(item => item.RecurrenceIdentifier == null).GroupBy(item => item.Uid, StringComparer.OrdinalIgnoreCase))
        {
            var distinct = new List<CalendarEvent>();

            foreach (var item in group.OrderByDescending(item => item.Sequence))
            {
                if (distinct.Any(kept => Equals(kept.Start, item.Start) && kept.Summary == item.Summary))
                    removed.Add(item);
                else
                    distinct.Add(item);
            }

            for (var index = 1; index < distinct.Count; index++)
                distinct[index].Uid = $"{group.Key}#{index + 1}";
        }

        return events.Where(item => !removed.Contains(item)).ToList();
    }

    private static string Unfold(string content)
        => content.Replace("\r\n", "\n").Replace("\n ", string.Empty).Replace("\n\t", string.Empty);

    private static string? Unescape(string? value)
        => value?.Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\").Trim();

    [GeneratedRegex(@"(?<=^(?:DTSTART|DTEND|RECURRENCE-ID|EXDATE|RDATE)[^:\n]*;TZID=)(?:""(?<id>[^""\n]*)""|(?<id>[^;:""\n]*))", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex TimeZoneReferenceRegex();

    [GeneratedRegex(@"BEGIN:VTIMEZONE\n.*?END:VTIMEZONE", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TimeZoneDefinitionRegex();

    [GeneratedRegex(@"BEGIN:(?<kind>STANDARD|DAYLIGHT)\n.*?^TZOFFSETTO:(?<sign>[+-])(?<hours>\d\d)(?<minutes>\d\d)", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex TimeZoneOffsetRegex();

    /// <summary>
    /// Writes a known time zone id for every one the events use. Outlook, old Lotus Notes and Evolution exports name
    /// zones in their own way and describe them in a VTIMEZONE, which the iCalendar library does not read.
    /// </summary>
    private static string ReplaceUnknownTimeZones(string content)
    {
        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);

        return TimeZoneReferenceRegex().Replace(content, match =>
        {
            var id = match.Groups["id"].Value;
            if (!resolved.TryGetValue(id, out var known))
                resolved[id] = known = ResolveTimeZone(id, content);

            return known;
        });
    }

    private static string ResolveTimeZone(string id, string content)
    {
        if (CalDavTimeZones.ToIcsTimeZoneId(id) is { } known)
            return known;

        // "/freeassociation.sourceforge.net/Europe/Warsaw"
        var segments = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var count = Math.Min(3, segments.Length - 1); count >= 2; count--)
        {
            if (CalDavTimeZones.ToIcsTimeZoneId(string.Join('/', segments[^count..])) is { } suffix)
                return suffix;
        }

        var zones = TimeZoneInfo.GetSystemTimeZones();
        var match = zones.FirstOrDefault(zone =>
            string.Equals(zone.DisplayName, id, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(zone.StandardName, id, StringComparison.OrdinalIgnoreCase));

        match ??= FindByOffsets(id, content, zones) ?? TimeZoneInfo.Local;

        return CalDavTimeZones.ToIcsTimeZoneId(match.Id) ?? CalDavTimeZones.UtcTzId;
    }

    private static TimeZoneInfo? FindByOffsets(string id, string content, IReadOnlyCollection<TimeZoneInfo> zones)
    {
        var definition = TimeZoneDefinitionRegex().Matches(content)
            .Select(match => match.Value)
            .FirstOrDefault(text => text.Split('\n').Any(line =>
                line.StartsWith("TZID", StringComparison.OrdinalIgnoreCase) &&
                line[(line.IndexOf(':') + 1)..].Trim().Trim('"') == id));

        if (definition == null)
            return null;

        // The last rule of each kind is the one in force.
        var offsets = TimeZoneOffsetRegex().Matches(definition)
            .GroupBy(match => match.Groups["kind"].Value.ToUpperInvariant())
            .ToDictionary(group => group.Key, group => ParseOffset(group.Last()));

        if (!offsets.TryGetValue("STANDARD", out var standard) && !offsets.TryGetValue("DAYLIGHT", out standard))
            return null;

        var daylight = offsets.GetValueOrDefault("DAYLIGHT", standard);
        var year = DateTime.UtcNow.Year;

        return zones
            .Prepend(TimeZoneInfo.Local)
            .FirstOrDefault(zone =>
            {
                var january = zone.GetUtcOffset(new DateTime(year, 1, 15, 12, 0, 0, DateTimeKind.Utc));
                var july = zone.GetUtcOffset(new DateTime(year, 7, 15, 12, 0, 0, DateTimeKind.Utc));

                return (january < july ? january : july) == (standard < daylight ? standard : daylight) &&
                       (january < july ? july : january) == (standard < daylight ? daylight : standard);
            });
    }

    private static TimeSpan ParseOffset(Match match)
    {
        var value = new TimeSpan(
            int.Parse(match.Groups["hours"].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["minutes"].Value, CultureInfo.InvariantCulture),
            0);

        return match.Groups["sign"].Value == "-" ? -value : value;
    }
}
