#nullable enable
using System;
using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.PersonHub;

namespace Wino.Mail.ViewModels.Data;

public sealed class PersonHubMeetingRowViewModel
{
    public PersonHubMeetingRowViewModel(PersonHubMeeting meeting)
    {
        ArgumentNullException.ThrowIfNull(meeting);

        Source = meeting;
        CalendarItemId = meeting.CalendarItemId;
        Title = meeting.Title ?? string.Empty;
        Location = meeting.Location ?? string.Empty;
        CalendarName = meeting.CalendarName ?? string.Empty;
        LocalStart = meeting.LocalStart;
        LocalEnd = meeting.LocalEnd;
        IsAllDay = meeting.IsAllDay;
        IsUpcoming = meeting.IsUpcoming;
        IsPersonOrganizer = meeting.IsPersonOrganizer;
        GroupTitle = IsUpcoming ? Translator.PersonHub_MeetingsUpcoming : Translator.PersonHub_MeetingsRecent;
        WhenText = FormatWhen(LocalStart, LocalEnd, IsAllDay);
    }

    internal PersonHubMeeting Source { get; }

    public Guid Id => CalendarItemId;

    public Guid CalendarItemId { get; }

    public string Title { get; }

    public string Location { get; }

    public string CalendarName { get; }

    public DateTime LocalStart { get; }

    public DateTime LocalEnd { get; }

    public bool IsAllDay { get; }

    public string WhenText { get; }

    public bool IsUpcoming { get; }

    /// <summary><see cref="Translator.PersonHub_MeetingsUpcoming"/> or <see cref="Translator.PersonHub_MeetingsRecent"/>.</summary>
    public string GroupTitle { get; }

    public bool IsPersonOrganizer { get; }

    private static string FormatWhen(DateTime start, DateTime end, bool isAllDay)
    {
        var culture = CultureInfo.CurrentCulture;

        if (isAllDay)
            return start.ToString("d", culture);

        return start.Date == end.Date
            ? $"{start.ToString("g", culture)} – {end.ToString("t", culture)}"
            : $"{start.ToString("g", culture)} – {end.ToString("g", culture)}";
    }

    public override string ToString() => $"{Title}, {WhenText}";
}
