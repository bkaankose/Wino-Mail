using System;

namespace Wino.Core.Domain.Models.Calendar;

/// <summary>
/// A past event title offered while a new event is typed. Events with the same title are one match;
/// <see cref="TemplateItemId"/> is the event whose details the new event takes.
/// </summary>
/// <param name="Occurrences">How many events or series carry the title; a recurring series counts once.</param>
/// <param name="LastStartDate">The latest start of an event with the title, as stored.</param>
public sealed record CalendarEventTitleMatch(
    string Title,
    Guid TemplateItemId,
    Guid CalendarId,
    Guid AccountId,
    int Occurrences,
    DateTime LastStartDate,
    string Location,
    double DurationInSeconds,
    bool IsAllDay);
