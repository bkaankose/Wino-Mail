#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Serialization;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Calendar.Scheduling;
using IcalCalendar = Ical.Net.Calendar;

namespace Wino.Services;

/// <summary>Free and busy times of other calendar users through the scheduling outbox (RFC 6638 section 5).</summary>
public sealed partial class CalDavClient
{
    private const string MailtoPrefix = "mailto:";
    private static readonly XNamespace OwnCloudNamespace = "http://owncloud.org/ns";

    public async Task<IReadOnlyList<PersonAvailability>> RequestFreeBusyAsync(
        CalDavConnectionSettings connectionSettings,
        string scheduleOutboxHref,
        string organizerAddress,
        IReadOnlyList<string> addresses,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default)
    {
        ValidateConnectionSettings(connectionSettings);
        ArgumentException.ThrowIfNullOrWhiteSpace(scheduleOutboxHref);
        ArgumentException.ThrowIfNullOrWhiteSpace(organizerAddress);

        if (addresses.Count == 0)
            return [];

        using var request = new HttpRequestMessage(HttpMethod.Post, CreateAbsoluteUri(connectionSettings.ServiceUri, scheduleOutboxHref));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xml"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/xml"));

        // RFC 6638 draft servers took the participants from these headers; current ones ignore them.
        request.Headers.TryAddWithoutValidation("Originator", MailtoPrefix + organizerAddress);
        foreach (var address in addresses)
            request.Headers.TryAddWithoutValidation("Recipient", MailtoPrefix + address);

        request.Content = new StringContent(
            BuildFreeBusyRequest(organizerAddress, addresses, start, end),
            Encoding.UTF8,
            new MediaTypeHeaderValue("text/calendar") { CharSet = "utf-8", Parameters = { new NameValueHeaderValue("method", "REQUEST") } });

        using var response = await SendAsync(connectionSettings, request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NoContent)
            return [.. addresses.Select(PersonAvailability.NotAvailable)];

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        });

        var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken).ConfigureAwait(false);
        return ParseFreeBusyResponse(document, addresses);
    }

    public async Task<string> GetPrincipalMailAddressAsync(
        CalDavConnectionSettings connectionSettings,
        string principalHref,
        CancellationToken cancellationToken = default)
    {
        ValidateConnectionSettings(connectionSettings);

        const string body = """
            <d:propfind xmlns:d="DAV:" xmlns:c="urn:ietf:params:xml:ns:caldav">
              <d:prop>
                <c:calendar-user-address-set />
              </d:prop>
            </d:propfind>
            """;

        var document = await SendXmlAsync(
            connectionSettings,
            PropFindMethod,
            CreateAbsoluteUri(connectionSettings.ServiceUri, principalHref),
            "0",
            body,
            cancellationToken).ConfigureAwait(false);

        return document.Descendants(CalDavNamespace + "calendar-user-address-set")
            .Elements(DavNamespace + "href")
            .Select(href => href.Value.Trim())
            .Where(value => value.StartsWith(MailtoPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(CalDavUserIdentity.ExtractEmail)
            .FirstOrDefault(address => address.Length > 0) ?? string.Empty;
    }

    public async Task<IReadOnlyDictionary<string, string>> GetSharedCalendarPrincipalsAsync(
        CalDavConnectionSettings connectionSettings,
        IReadOnlyList<string> calendarHomeHrefs,
        CancellationToken cancellationToken = default)
    {
        ValidateConnectionSettings(connectionSettings);

        const string body = """
            <d:propfind xmlns:d="DAV:" xmlns:o="http://owncloud.org/ns">
              <d:prop>
                <d:resourcetype />
                <d:invite />
                <o:owner-principal />
              </d:prop>
            </d:propfind>
            """;

        var principals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var homeHref in calendarHomeHrefs.Where(href => !string.IsNullOrWhiteSpace(href)))
        {
            var homeUri = new Uri(homeHref, UriKind.Absolute);
            var listing = await SendXmlAsync(connectionSettings, PropFindMethod, homeUri, "1", body, cancellationToken).ConfigureAwait(false);

            foreach (var response in TopLevelResponses(listing))
            {
                var href = response.Element(DavNamespace + "href")?.Value?.Trim();
                var properties = GetSuccessProps(response).SelectMany(prop => prop.Elements()).ToList();
                var types = properties.Where(property => property.Name == DavNamespace + "resourcetype").Elements().ToList();

                if (string.IsNullOrWhiteSpace(href)
                    || types.All(type => type.Name != CalDavNamespace + "calendar")
                    || types.All(type => type.Name != CalendarServerNamespace + "shared"))
                    continue;

                // The owner is the sharee without a share (draft-pot-webdav-resource-sharing, section 4.4).
                var principal = properties.FirstOrDefault(property => property.Name == OwnCloudNamespace + "owner-principal")?.Value
                    ?? properties.Where(property => property.Name == DavNamespace + "invite")
                        .Elements(DavNamespace + "sharee")
                        .FirstOrDefault(sharee => sharee.Elements(DavNamespace + "share-access").Elements(DavNamespace + "not-shared").Any())
                        ?.Element(DavNamespace + "href")?.Value;

                var remoteCalendarId = CreateAbsoluteUri(EnsureCollectionUri(homeUri), href).ToString().TrimEnd('/');
                principals[remoteCalendarId] = principal?.Trim() ?? string.Empty;
            }
        }

        return principals;
    }

    private static string BuildFreeBusyRequest(string organizerAddress, IReadOnlyList<string> addresses, DateTimeOffset start, DateTimeOffset end)
    {
        var freeBusy = new FreeBusy
        {
            Uid = Guid.NewGuid().ToString("D"),
            DtStamp = new CalDateTime(DateTime.UtcNow, true),
            DtStart = new CalDateTime(start.UtcDateTime, true),
            DtEnd = new CalDateTime(end.UtcDateTime, true),
            Organizer = new Organizer(MailtoPrefix + organizerAddress)
        };

        foreach (var address in addresses)
            freeBusy.Attendees.Add(new Attendee(MailtoPrefix + address));

        var calendar = new IcalCalendar { Method = "REQUEST" };
        calendar.FreeBusy.Add(freeBusy);

        return new CalendarSerializer().SerializeToString(calendar) ?? string.Empty;
    }

    private static List<PersonAvailability> ParseFreeBusyResponse(XDocument document, IReadOnlyList<string> addresses)
    {
        var answers = new Dictionary<string, PersonAvailability>(StringComparer.OrdinalIgnoreCase);

        foreach (var response in document.Descendants(CalDavNamespace + "response"))
        {
            var recipient = CalDavUserIdentity.ExtractEmail(response.Element(CalDavNamespace + "recipient")?.Value);
            var status = response.Element(CalDavNamespace + "request-status")?.Value?.Trim() ?? string.Empty;
            var calendarData = response.Element(CalDavNamespace + "calendar-data")?.Value;

            // Class 2 is success (RFC 5545 section 3.8.8.3). Success without data says nothing about the person.
            if (recipient.Length == 0 || !status.StartsWith("2.", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(calendarData))
                continue;

            if (TryParseBusyPeriods(calendarData) is { } periods)
                answers[recipient] = new PersonAvailability { Address = recipient, IsKnown = true, BusyPeriods = periods };
        }

        return addresses
            .Select(address => answers.TryGetValue(address, out var answer)
                ? new PersonAvailability { Address = address, IsKnown = true, BusyPeriods = answer.BusyPeriods }
                : PersonAvailability.NotAvailable(address))
            .ToList();
    }

    // Ical.Net reads a FREEBUSY property without FBTYPE as free, but the default is BUSY (RFC 5545 section 3.2.9), and
    // most servers leave FBTYPE out. The values are always UTC (section 3.8.2.6), so they are read here.
    private static List<CalendarBusyPeriod>? TryParseBusyPeriods(string calendarData)
    {
        var unfolded = calendarData.ReplaceLineEndings("\n").Replace("\n ", string.Empty, StringComparison.Ordinal).Replace("\n\t", string.Empty, StringComparison.Ordinal);
        if (!unfolded.Contains("BEGIN:VFREEBUSY", StringComparison.OrdinalIgnoreCase))
            return null;

        var periods = new List<CalendarBusyPeriod>();

        foreach (var line in unfolded.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = line.IndexOf(':');
            if (separator < 0)
                continue;

            var property = line[..separator].Split(';');
            if (!property[0].Equals("FREEBUSY", StringComparison.OrdinalIgnoreCase))
                continue;

            var type = property
                .FirstOrDefault(parameter => parameter.StartsWith("FBTYPE=", StringComparison.OrdinalIgnoreCase))?["FBTYPE=".Length..]
                .Trim('"')
                .ToUpperInvariant();

            if (type == "FREE")
                continue;

            var showAs = type switch
            {
                "BUSY-TENTATIVE" => CalendarItemShowAs.Tentative,
                "BUSY-UNAVAILABLE" => CalendarItemShowAs.OutOfOffice,
                _ => CalendarItemShowAs.Busy
            };

            foreach (var value in line[(separator + 1)..].Split(',', StringSplitOptions.TrimEntries))
            {
                var parts = value.Split('/');
                if (parts.Length != 2 || !TryParseUtc(parts[0], out var start))
                    continue;

                if (!TryParseUtc(parts[1], out var end))
                {
                    if (!parts[1].StartsWith('P') || Duration.Parse(parts[1]) is not { } duration)
                        continue;

                    end = start + duration.ToTimeSpanUnspecified();
                }

                if (end > start)
                    periods.Add(new CalendarBusyPeriod(start, end, showAs));
            }
        }

        return periods;
    }

    private static bool TryParseUtc(string value, out DateTimeOffset result)
        => DateTimeOffset.TryParseExact(
            value,
            "yyyyMMdd'T'HHmmss'Z'",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out result);
}
