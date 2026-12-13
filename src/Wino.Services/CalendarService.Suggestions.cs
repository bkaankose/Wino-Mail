using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Calendar;

namespace Wino.Services;

public partial class CalendarService
{
    // Bounds the memory and load time of very large calendars; the newest titles and locations are kept.
    private const int SuggestionIndexLimit = 20000;

    public async Task<CalendarEventSuggestionIndex> LoadEventSuggestionIndexAsync(CancellationToken cancellationToken = default)
    {
        // SQLite returns the other columns of the row that holds MAX(StartDate), so each row describes the newest event
        // with the title in its calendar.
        var titles = await Connection.QueryAsync<EventTitleRow>(
            """
            SELECT
                c.Title AS Title,
                c.CalendarId AS CalendarId,
                ac.AccountId AS AccountId,
                COUNT(DISTINCT COALESCE(c.RecurringCalendarItemId, c.Id)) AS Occurrences,
                MAX(c.StartDate) AS StartDate,
                c.Id AS TemplateItemId,
                c.Location AS Location,
                c.DurationInSeconds AS DurationInSeconds
            FROM CalendarItem c
            INNER JOIN AccountCalendar ac ON ac.Id = c.CalendarId
            WHERE c.IsHidden = 0
              AND c.Title IS NOT NULL AND c.Title <> ''
            GROUP BY c.Title, c.CalendarId
            ORDER BY StartDate DESC
            LIMIT ?
            """,
            SuggestionIndexLimit).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        var locations = await Connection.QueryAsync<EventLocationRow>(
            """
            SELECT
                Location AS Location,
                COUNT(DISTINCT COALESCE(RecurringCalendarItemId, Id)) AS Occurrences,
                MAX(StartDate) AS StartDate
            FROM CalendarItem
            WHERE IsHidden = 0
              AND Location IS NOT NULL AND Location <> ''
            GROUP BY Location
            ORDER BY StartDate DESC
            LIMIT ?
            """,
            SuggestionIndexLimit).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        return new CalendarEventSuggestionIndex(
            titles.Select(row => new CalendarEventTitleUsage(
                row.Title,
                row.CalendarId,
                row.AccountId,
                row.Occurrences,
                row.StartDate,
                row.TemplateItemId,
                row.Location,
                row.DurationInSeconds)),
            locations.Select(row => new CalendarEventLocationUsage(row.Location, row.Occurrences, row.StartDate)));
    }

    private sealed class EventTitleRow
    {
        public string Title { get; set; }
        public Guid CalendarId { get; set; }
        public Guid AccountId { get; set; }
        public int Occurrences { get; set; }
        public DateTime StartDate { get; set; }
        public Guid TemplateItemId { get; set; }
        public string Location { get; set; }
        public double DurationInSeconds { get; set; }
    }

    private sealed class EventLocationRow
    {
        public string Location { get; set; }
        public int Occurrences { get; set; }
        public DateTime StartDate { get; set; }
    }
}
