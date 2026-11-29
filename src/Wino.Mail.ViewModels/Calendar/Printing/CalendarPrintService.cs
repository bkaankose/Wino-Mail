#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Itenso.TimePeriod;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Printing;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.ViewModels.Calendar.Printing;

/// <summary>
/// Reads the events of the calendars shown in Calendar from the database for a printout and builds its HTML. Nothing
/// is synchronized. Cancelled events are left out; events the account declined only when the user asks for them.
/// </summary>
public sealed class CalendarPrintService(ICalendarService calendarService, IPreferencesService preferencesService)
{
    /// <summary>The layout and Include choices of the last printout, kept for this session only.</summary>
    public CalendarPrintOptions? LastOptions { get; set; }

    public static CalendarPrintOptions DefaultOptions(DateOnly from, DateOnly to)
        => new(CalendarPrintLayout.Agenda, CalendarPrintRangeKind.CurrentView, from, to,
            IncludeLocation: true, IncludeDescription: false, IncludeDeclined: false, PrintInColor: true);

    public async Task<HtmlPrintRequest> BuildCalendarAsync(
        IReadOnlyList<AccountCalendarViewModel> calendars,
        CalendarPrintOptions options,
        DateOnly start,
        DateOnly end,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(calendars);
        ArgumentNullException.ThrowIfNull(options);

        var settings = preferencesService.GetCurrentCalendarSettings();
        var rangeStart = start.ToDateTime(TimeOnly.MinValue);
        var rangeEnd = end.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var period = new TimeRange(rangeStart, rangeEnd);
        var items = new Dictionary<Guid, CalendarItemViewModel>();
        var declined = new HashSet<Guid>();

        foreach (var calendar in calendars)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var address = calendar.Account?.Address?.Trim();
            var events = await calendarService.GetCalendarEventsAsync(calendar, period).ConfigureAwait(false) ?? [];
            foreach (var item in events)
            {
                if (item.IsRecurringParent || items.ContainsKey(item.Id))
                    continue;

                if (item.LocalEndDate <= rangeStart || item.LocalStartDate >= rangeEnd)
                    continue;

                var attendees = await calendarService.GetAttendeesAsync(item.EventTrackingId).ConfigureAwait(false) ?? [];
                var isDeclined = !string.IsNullOrEmpty(address) && attendees.Any(attendee =>
                    attendee.AttendenceStatus == AttendeeStatus.Declined &&
                    string.Equals(attendee.Email?.Trim(), address, StringComparison.OrdinalIgnoreCase));

                if (isDeclined)
                {
                    if (!options.IncludeDeclined)
                        continue;

                    declined.Add(item.Id);
                }
                else if (item.Status == CalendarItemStatus.Cancelled || item.IsHidden)
                {
                    continue;
                }

                item.AssignedCalendar ??= calendar;
                var viewModel = new CalendarItemViewModel(item) { CalendarSettings = settings };
                foreach (var attendee in attendees)
                    viewModel.Attendees.Add(attendee);

                items.Add(item.Id, viewModel);
            }
        }

        var ordered = items.Values
            .OrderBy(static item => item.StartDate)
            .ThenBy(static item => item.EndDate)
            .ThenBy(static item => item.Id)
            .ToList();

        var timeZone = TimeZoneInfo.Local.DisplayName;
        var html = options.Layout == CalendarPrintLayout.Month
            ? CalendarPrintHtmlBuilder.BuildMonth(ordered, start, end, options, settings, declined, timeZone)
            : CalendarPrintHtmlBuilder.BuildAgenda(ordered, start, end, options, settings, declined, timeZone);

        return new HtmlPrintRequest(
            CalendarPrintHtmlBuilder.DocumentTitle(options.Layout, start, end, settings?.CultureInfo),
            html,
            PrintDateText(settings?.CultureInfo),
            options.Layout == CalendarPrintLayout.Month,
            options.PrintInColor);
    }

    public HtmlPrintRequest BuildEvent(CalendarItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var settings = preferencesService.GetCurrentCalendarSettings();
        var title = string.IsNullOrWhiteSpace(item.Title) ? Translator.MailItemNoSubject : item.Title.Trim();
        var html = CalendarPrintHtmlBuilder.BuildEvent(item, settings, TimeZoneInfo.Local.DisplayName);
        return new HtmlPrintRequest(title, html, PrintDateText(settings?.CultureInfo), Landscape: false, PrintBackgrounds: true);
    }

    /// <summary>"Calendar 2026-11-23 to 2026-11-29.pdf", without characters a file name cannot hold.</summary>
    public static string PdfFileName(DateOnly start, DateOnly end)
    {
        var name = string.Format(
            Translator.CalendarPrint_PdfFileNameFormat,
            start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        foreach (var invalid in System.IO.Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');

        return name + ".pdf";
    }

    private static string PrintDateText(CultureInfo? culture)
    {
        var c = culture ?? CultureInfo.CurrentCulture;
        return DateTime.Now.ToString(DateTimeDisplayFormatter.GetDatePattern(c), c);
    }
}
