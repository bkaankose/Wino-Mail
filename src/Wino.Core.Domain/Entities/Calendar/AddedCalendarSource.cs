#nullable enable
using System;
using SQLite;

namespace Wino.Core.Domain.Entities.Calendar;

/// <summary>
/// What Wino needs to keep an added calendar up to date. Kept apart from <see cref="AccountCalendar"/> because pages
/// hold and write back whole calendar rows, which would restore old values here.
/// </summary>
[Preserve]
public class AddedCalendarSource
{
    [PrimaryKey]
    public Guid CalendarId { get; set; }

    /// <summary>The country code of a holiday calendar; empty for a file.</summary>
    public string CountryCode { get; set; } = string.Empty;

    /// <summary>The last known link of a holiday calendar, with its language placeholder; empty for a file.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>When the holiday calendar is due for its next check. Null for a file.</summary>
    public DateTime? NextCheckUtc { get; set; }

    /// <summary>Occurrences of recurring events are stored up to this time.</summary>
    public DateTime ExpandedUntilUtc { get; set; }
}
