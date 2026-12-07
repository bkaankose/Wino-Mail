using System;

namespace Wino.Core.Domain.Models.PersonHub;

public sealed record PersonHubMeeting(Guid CalendarItemId, Guid AccountId, string CalendarName, string Title, string Location,
    DateTime LocalStart, DateTime LocalEnd, bool IsAllDay, bool IsPersonOrganizer, bool IsUpcoming);
