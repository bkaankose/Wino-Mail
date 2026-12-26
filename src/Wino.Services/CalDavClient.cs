using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.CardDav;
using Wino.Services.Dav;
using CultureInfo = System.Globalization.CultureInfo;

namespace Wino.Services;

/// <summary>
/// CalDAV protocol requests (RFC 4791). Split by feature into partial files: discovery, sync and
/// downloads live in CalDavClient.Sync.cs. Holds no state; the synchronization engine decides
/// what to request.
/// </summary>
public sealed partial class CalDavClient : ICalDavClient
{
    private static readonly XNamespace DavNamespace = "DAV:";
    private static readonly XNamespace CalDavNamespace = "urn:ietf:params:xml:ns:caldav";
    private static readonly XNamespace CalendarServerNamespace = "http://calendarserver.org/ns/";
    private static readonly XNamespace AppleCalendarNamespace = "http://apple.com/ns/ical/";
    private static readonly HttpMethod PropFindMethod = new("PROPFIND");
    private static readonly HttpMethod ReportMethod = new("REPORT");
    private static readonly HttpMethod PutMethod = HttpMethod.Put;
    private static readonly HttpMethod DeleteMethod = HttpMethod.Delete;
    private const string XmlDeclaration = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n";
    private static readonly ILogger Logger = Log.ForContext<CalDavClient>();

    private readonly IDavTransport _davTransport;
    private readonly IDavResponseHandler _responseHandler;

    public CalDavClient(HttpClient httpClient = null)
        : this(new DavTransport(httpClient: httpClient), new DavResponseHandler())
    {
    }

    public CalDavClient(IDavTransport davTransport, IDavResponseHandler responseHandler = null)
    {
        _davTransport = davTransport ?? throw new ArgumentNullException(nameof(davTransport));
        _responseHandler = responseHandler ?? new DavResponseHandler();
    }

    public async Task VerifyAccessAsync(
        CalDavConnectionSettings connectionSettings,
        CancellationToken cancellationToken = default)
    {
        ValidateConnectionSettings(connectionSettings);

        var principalUri = await DiscoverPrincipalUriAsync(connectionSettings, cancellationToken).ConfigureAwait(false);
        await DiscoverCalendarHomeSetUrisAsync(connectionSettings, principalUri, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CalDavCalendar>> DiscoverCalendarsAsync(
        CalDavConnectionSettings connectionSettings,
        CancellationToken cancellationToken = default)
    {
        ValidateConnectionSettings(connectionSettings);

        var principalUri = await DiscoverPrincipalUriAsync(connectionSettings, cancellationToken).ConfigureAwait(false);
        var homeSetUris = await DiscoverCalendarHomeSetUrisAsync(connectionSettings, principalUri, cancellationToken).ConfigureAwait(false);

        var body = CalendarCollectionPropFindBody;

        var calendars = new List<CalDavCalendar>();
        foreach (var homeSetUri in homeSetUris)
        {
            var responseXml = await SendXmlAsync(
                connectionSettings,
                PropFindMethod,
                homeSetUri,
                depth: "1",
                body,
                cancellationToken).ConfigureAwait(false);

            calendars.AddRange(ParseCalendarCollection(responseXml, homeSetUri));
        }

        return calendars
            .GroupBy(c => c.RemoteCalendarId, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();
    }

    public async Task<IReadOnlyList<CalDavCalendarEvent>> GetCalendarEventsAsync(
        CalDavConnectionSettings connectionSettings,
        CalDavCalendar calendar,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken cancellationToken = default)
    {
        ValidateConnectionSettings(connectionSettings);

        if (calendar == null || string.IsNullOrWhiteSpace(calendar.RemoteCalendarId))
            return [];

        var calendarUri = new Uri(calendar.RemoteCalendarId);
        var startString = startUtc.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'");
        var endString = endUtc.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'");

        var body = $"""
            <C:calendar-query xmlns:D="DAV:" xmlns:C="urn:ietf:params:xml:ns:caldav">
              <D:prop>
                <D:getetag />
                <C:calendar-data />
              </D:prop>
              <C:filter>
                <C:comp-filter name="VCALENDAR">
                  <C:comp-filter name="VEVENT">
                    <C:time-range start="{startString}" end="{endString}" />
                  </C:comp-filter>
                </C:comp-filter>
              </C:filter>
            </C:calendar-query>
            """;

        var responseXml = await SendXmlAsync(
            connectionSettings,
            ReportMethod,
            calendarUri,
            depth: "1",
            body,
            cancellationToken).ConfigureAwait(false);

        var eventResponses = ParseEventResponses(responseXml, calendarUri);
        var result = new List<CalDavCalendarEvent>();

        foreach (var eventResponse in eventResponses)
        {
            try
            {
                result.AddRange(ParseCalendarData(
                    eventResponse.CalendarData,
                    eventResponse.Href,
                    eventResponse.ETag,
                    startUtc,
                    endUtc));
            }
            catch (CalDavCalendarDataException ex)
            {
                Logger.Warning(ex.InnerException, "Skipping CalDAV resource {Href}: its calendar data could not be read", ex.ResourceHref);
            }
        }

        // Ensure recurring parents are saved before child occurrences/exceptions.
        return result
            .OrderByDescending(e => e.IsSeriesMaster)
            .ThenBy(e => e.Start)
            .ToList();
    }

    public async Task<CalDavWriteResult> UpsertCalendarEventAsync(
        CalDavConnectionSettings connectionSettings,
        CalDavCalendar calendar,
        CalDavWriteRequest writeRequest,
        CancellationToken cancellationToken = default)
    {
        ValidateConnectionSettings(connectionSettings);

        if (calendar == null || string.IsNullOrWhiteSpace(calendar.RemoteCalendarId))
            throw new ArgumentException("Calendar remote ID is required for CalDAV writes.");

        if (writeRequest == null)
            throw new ArgumentNullException(nameof(writeRequest));

        if (string.IsNullOrWhiteSpace(writeRequest.RemoteEventId))
            throw new ArgumentException("Remote event ID is required for CalDAV writes.");

        if (string.IsNullOrWhiteSpace(writeRequest.IcsContent))
            throw new ArgumentException("ICS content is required for CalDAV writes.");

        if (!writeRequest.CreateOnly && string.IsNullOrWhiteSpace(writeRequest.ExactHref))
            throw new ArgumentException("The exact CalDAV resource href is required for updates.");

        if (!writeRequest.CreateOnly && string.IsNullOrWhiteSpace(writeRequest.ETag))
            throw new ArgumentException("The current CalDAV ETag is required for updates.");

        var resourceUri = string.IsNullOrWhiteSpace(writeRequest.ExactHref)
            ? BuildEventResourceUri(calendar.RemoteCalendarId, writeRequest.RemoteEventId)
            : new Uri(writeRequest.ExactHref, UriKind.Absolute);

        using var request = new HttpRequestMessage(PutMethod, resourceUri)
        {
            Content = new StringContent(writeRequest.IcsContent, Encoding.UTF8, "text/calendar")
        };

        if (writeRequest.CreateOnly)
            request.Headers.TryAddWithoutValidation("If-None-Match", "*");
        else
            request.Headers.TryAddWithoutValidation("If-Match", writeRequest.ETag);

        using var response = await SendAsync(connectionSettings, request, cancellationToken).ConfigureAwait(false);
        var resultHref = response.Headers.Location == null
            ? resourceUri
            : Dav.DavUri.Resolve(resourceUri, response.Headers.Location);
        var eTag = response.Headers.ETag?.ToString() ?? string.Empty;

        return new CalDavWriteResult
        {
            ExactHref = resultHref.ToString(),
            ETag = eTag,
            RequiresRefetch = string.IsNullOrWhiteSpace(eTag)
        };
    }

    public async Task DeleteCalendarEventAsync(
        CalDavConnectionSettings connectionSettings,
        string exactHref,
        string eTag,
        CancellationToken cancellationToken = default)
    {
        ValidateConnectionSettings(connectionSettings);

        if (string.IsNullOrWhiteSpace(exactHref))
            throw new ArgumentException("The exact CalDAV resource href is required for deletes.");

        if (string.IsNullOrWhiteSpace(eTag))
            throw new ArgumentException("The current CalDAV ETag is required for deletes.");

        using var request = new HttpRequestMessage(DeleteMethod, new Uri(exactHref, UriKind.Absolute));
        request.Headers.TryAddWithoutValidation("If-Match", eTag);

        using var response = await _davTransport.SendAsync(
            request,
            CreateAuthentication(connectionSettings),
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound)
            return;

        await _responseHandler.EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private static void ValidateConnectionSettings(CalDavConnectionSettings connectionSettings)
    {
        if (connectionSettings?.ServiceUri == null)
            throw new ArgumentException("Service URI is required for CalDAV.");

        if (connectionSettings.Authentication is { Kind: DavAuthenticationKind.Bearer } bearer)
        {
            if (string.IsNullOrWhiteSpace(bearer.BearerToken))
                throw new ArgumentException("An access token is required for CalDAV.");

            return;
        }

        if (string.IsNullOrWhiteSpace(connectionSettings.Username))
            throw new ArgumentException("Username is required for CalDAV.");

        if (string.IsNullOrWhiteSpace(connectionSettings.Password))
            throw new ArgumentException("Password is required for CalDAV.");
    }

    /// <summary>
    /// The user's principal (RFC 5397) from the configured URL. When that URL is not a DAV resource
    /// (404, 405, a non-multistatus answer), the well-known URI of its host is tried, as RFC 6764
    /// section 5 describes for a server that only knows its domain. Hrefs resolve against the URL
    /// that answered after redirects, which becomes the context path.
    /// </summary>
    private async Task<Uri> DiscoverPrincipalUriAsync(CalDavConnectionSettings connectionSettings, CancellationToken cancellationToken)
    {
        var body = """
            <D:propfind xmlns:D="DAV:">
              <D:prop>
                <D:current-user-principal />
              </D:prop>
            </D:propfind>
            """;

        XDocument responseXml;
        Uri contextUri;
        try
        {
            (responseXml, contextUri) = await SendXmlWithFinalUriAsync(connectionSettings, PropFindMethod, connectionSettings.ServiceUri, "0", body, cancellationToken).ConfigureAwait(false);
        }
        catch (DavRequestException ex) when (IsNotADavContext(ex) && TryGetWellKnownUri(connectionSettings.ServiceUri, out var wellKnownUri))
        {
            Logger.Information("CalDAV URL answered {StatusCode}; trying the well-known URI of its host", ex.StatusCode);
            try
            {
                (responseXml, contextUri) = await SendXmlWithFinalUriAsync(connectionSettings, PropFindMethod, wellKnownUri, "0", body, cancellationToken).ConfigureAwait(false);
            }
            catch (DavRequestException wellKnownException)
            {
                Logger.Information("The well-known CalDAV URI answered {StatusCode}", wellKnownException.StatusCode);
                throw ex;
            }
        }

        var principalHref = GetSuccessProps(responseXml)
            .Select(prop => prop.Element(DavNamespace + "current-user-principal")?.Element(DavNamespace + "href")?.Value)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

        return string.IsNullOrWhiteSpace(principalHref)
            ? contextUri
            : CreateAbsoluteUri(contextUri, principalHref.Trim());
    }

    /// <summary>Answers that mean the URL is not a CalDAV context path, as opposed to refused credentials or a server failure.</summary>
    private static bool IsNotADavContext(DavRequestException exception)
        => exception.StatusCode is (>= 200 and < 300) or 404 or 405 or 410 or 501;

    /// <summary>"/.well-known/caldav" on the configured origin (RFC 6764 section 5), unless that is the URL already.</summary>
    private static bool TryGetWellKnownUri(Uri serviceUri, out Uri wellKnownUri)
    {
        wellKnownUri = new Uri(new Uri(serviceUri.GetLeftPart(UriPartial.Authority)), "/.well-known/caldav");
        return !string.Equals(serviceUri.AbsolutePath.TrimEnd('/'), wellKnownUri.AbsolutePath, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<IReadOnlyList<Uri>> DiscoverCalendarHomeSetUrisAsync(
        CalDavConnectionSettings connectionSettings,
        Uri principalUri,
        CancellationToken cancellationToken)
    {
        var body = """
            <D:propfind xmlns:D="DAV:" xmlns:C="urn:ietf:params:xml:ns:caldav">
              <D:prop>
                <C:calendar-home-set />
              </D:prop>
            </D:propfind>
            """;

        var responseXml = await SendXmlAsync(
            connectionSettings,
            PropFindMethod,
            principalUri,
            depth: "0",
            body,
            cancellationToken).ConfigureAwait(false);

        var homeSetUris = GetSuccessProps(responseXml)
            .SelectMany(prop => prop.Elements(CalDavNamespace + "calendar-home-set"))
            .SelectMany(homeSet => homeSet.Elements(DavNamespace + "href"))
            .Select(href => href.Value)
            .Where(href => !string.IsNullOrWhiteSpace(href))
            .Select(href => CreateAbsoluteUri(principalUri, href))
            .DistinctBy(uri => uri.AbsoluteUri, StringComparer.Ordinal)
            .ToList();

        return homeSetUris.Count == 0 ? [principalUri] : homeSetUris;
    }

    private async Task<XDocument> SendXmlAsync(
        CalDavConnectionSettings connectionSettings,
        HttpMethod method,
        Uri uri,
        string depth,
        string body,
        CancellationToken cancellationToken)
        => (await SendXmlWithFinalUriAsync(connectionSettings, method, uri, depth, body, cancellationToken).ConfigureAwait(false)).Document;

    /// <summary>The multistatus answer and the URL that produced it once redirects were followed.</summary>
    private async Task<(XDocument Document, Uri FinalUri)> SendXmlWithFinalUriAsync(
        CalDavConnectionSettings connectionSettings,
        HttpMethod method,
        Uri uri,
        string depth,
        string body,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, uri);

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xml"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/xml"));
        request.Headers.Add("Depth", depth);

        // RFC 8144: leave out properties the server does not have. Servers that ignore it answer as before.
        if (method == PropFindMethod || method == ReportMethod)
            request.Headers.TryAddWithoutValidation("Prefer", "return=minimal");

        // Zimbra rejects CalDAV REPORT bodies without an XML declaration (400 with an empty body).
        request.Content = new StringContent(XmlDeclaration + body, Encoding.UTF8, "application/xml");

        using var response = await _davTransport.SendAsync(
            request,
            CreateAuthentication(connectionSettings),
            cancellationToken).ConfigureAwait(false);

        await _responseHandler.EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.MultiStatus)
            throw new DavRequestException((int)response.StatusCode, Translator.DavError_InvalidResponse);

        var finalUri = response.RequestMessage?.RequestUri ?? uri;
        if (response.Content == null)
            return (new XDocument(new XElement("empty")), finalUri);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        });

        return (await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken).ConfigureAwait(false), finalUri);
    }

    private async Task<HttpResponseMessage> SendAsync(
        CalDavConnectionSettings connectionSettings,
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var response = await _davTransport.SendAsync(
            request,
            CreateAuthentication(connectionSettings),
            cancellationToken).ConfigureAwait(false);

        try
        {
            await _responseHandler.EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static DavAuthenticationProfile CreateAuthentication(CalDavConnectionSettings settings)
        => settings.Authentication ?? new DavAuthenticationProfile
        {
            Kind = DavAuthenticationKind.Basic,
            Username = settings.Username,
            Password = settings.Password,
            EndpointTrust = settings.EndpointTrust
        };

    /// <summary>Calendar collections that accept VEVENT; collections for other components are left out.</summary>
    private static List<CalDavCalendar> ParseCalendarCollection(XDocument xml, Uri baseUri)
        => ParseCalendarCollections(xml, baseUri, includeNonEventCalendars: false);

    private static IEnumerable<CalDavEventResponse> ParseEventResponses(XDocument xml, Uri baseUri)
    {
        foreach (var response in xml.Descendants(DavNamespace + "response"))
        {
            var href = response.Element(DavNamespace + "href")?.Value;
            if (string.IsNullOrWhiteSpace(href))
                continue;

            foreach (var prop in GetSuccessProps(response))
            {
                var calendarData = prop.Element(CalDavNamespace + "calendar-data")?.Value;
                if (string.IsNullOrWhiteSpace(calendarData))
                    continue;

                var eTag = prop.Element(DavNamespace + "getetag")?.Value ?? string.Empty;

                yield return new CalDavEventResponse(
                    CreateAbsoluteUri(EnsureCollectionUri(baseUri), href).ToString(),
                    eTag,
                    calendarData);
            }
        }
    }

    private static IEnumerable<XElement> GetSuccessProps(XElement response)
    {
        foreach (var propstat in response.Elements(DavNamespace + "propstat"))
        {
            var status = propstat.Element(DavNamespace + "status")?.Value ?? string.Empty;
            if (!status.Contains(" 200 ", StringComparison.Ordinal))
                continue;

            var prop = propstat.Element(DavNamespace + "prop");
            if (prop != null)
                yield return prop;
        }
    }

    private static IEnumerable<XElement> GetSuccessProps(XDocument document)
        => document.Descendants(DavNamespace + "response").SelectMany(GetSuccessProps);

    private static List<CalDavCalendarEvent> ParseCalendarData(
        string icsContent,
        string resourceHref,
        string eTag,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc)
    {
        try
        {
            var calendar = Calendar.Load(icsContent);
            if (calendar?.Events == null || calendar.Events.Count == 0)
                return [];

            return ParseEvents(calendar.Events.ToList(), icsContent, resourceHref, eTag, windowStartUtc, windowEndUtc);
        }
        catch (Exception ex)
        {
            throw new CalDavCalendarDataException(resourceHref, ex);
        }
    }

    /// <summary>The events, series masters and occurrences of one iCalendar object.</summary>
    /// <param name="isWholeFile">
    /// For a calendar file that is stored completely: the window limits only the occurrences of a series, a series gets
    /// at most <see cref="MaximumFileOccurrences"/> of them, and EXDATE and RDATE keep the value type of DTSTART.
    /// </param>
    internal static List<CalDavCalendarEvent> ParseEvents(
        List<CalendarEvent> allEvents,
        string icsContent,
        string resourceHref,
        string eTag,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        bool isWholeFile = false)
    {
        bool IsInWindow(DateTimeOffset start, DateTimeOffset end)
            => isWholeFile || Overlaps(start, end, windowStartUtc, windowEndUtc);

        var result = new List<CalDavCalendarEvent>();

        var masters = allEvents
            .Where(e => e != null && !string.IsNullOrWhiteSpace(e.Uid) && GetRecurrenceId(e) == null)
            .GroupBy(e => e.Uid, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        var mastersByUid = masters.ToDictionary(m => m.Uid, StringComparer.OrdinalIgnoreCase);

        var exceptionsByUid = allEvents
            .Where(e => e != null && !string.IsNullOrWhiteSpace(e.Uid) && GetRecurrenceId(e) != null)
            .GroupBy(e => e.Uid, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var rangeExceptions = allEvents
            .Where(e => e?.RecurrenceIdentifier?.Range == RecurrenceRange.ThisAndFuture &&
                        !string.IsNullOrWhiteSpace(e.Uid) && GetRecurrenceId(e) != null)
            .GroupBy(e => e.Uid, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(value => ToDateTimeOffset(GetRecurrenceId(value))).ToList(),
                StringComparer.OrdinalIgnoreCase);

        var consumedExceptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var master in masters)
        {
            var masterRemoteId = BuildRemoteEventId(master.Uid, null);
            var hasRecurrence = HasRecurrence(master);

            if (hasRecurrence)
            {
                result.Add(CreateCalendarEvent(
                    sourceEvent: master,
                    start: ToDateTimeOffset(master.Start),
                    end: GetEffectiveEventEnd(master),
                    remoteEventId: masterRemoteId,
                    resourceHref: resourceHref,
                    eTag: eTag,
                    icsContent: icsContent,
                    isSeriesMaster: true,
                    isRecurringInstance: false,
                    seriesMasterRemoteEventId: string.Empty,
                    recurrence: BuildRecurrenceString(master, isWholeFile)));

                // Exception keys are normalized to the master's value type (see CalDavOccurrenceKey).
                var exceptionMap = new Dictionary<string, CalendarEvent>(StringComparer.OrdinalIgnoreCase);
                if (exceptionsByUid.TryGetValue(master.Uid, out var masterExceptions))
                {
                    foreach (var exception in masterExceptions)
                        exceptionMap.TryAdd($"{master.Uid}|{GetOccurrenceKey(GetRecurrenceId(exception), master.Start)}", exception);
                }

                var occurrences = master
                    .GetOccurrences(
                        new CalDateTime(windowStartUtc.UtcDateTime, true),
                        new Ical.Net.Evaluation.EvaluationOptions())
                    .TakeWhile(o => ToDateTimeOffset(o.Period.StartTime) < windowEndUtc)
                    .Where(o => Overlaps(
                        ToDateTimeOffset(o.Period.StartTime),
                        ToDateTimeOffset(o.Period.EffectiveEndTime ?? o.Period.StartTime),
                        windowStartUtc,
                        windowEndUtc));

                if (isWholeFile)
                    occurrences = occurrences.Take(MaximumEvaluatedOccurrences).TakeLast(MaximumFileOccurrences);

                foreach (var occurrence in occurrences)
                {
                    var key = GetOccurrenceKey(occurrence.Period.StartTime, master.Start);
                    var mapKey = $"{master.Uid}|{key}";

                    exceptionMap.TryGetValue(mapKey, out var exceptionEvent);
                    var rangeException = exceptionEvent == null
                        ? FindApplicableRangeException(rangeExceptions, master.Uid, occurrence.Period.StartTime)
                        : null;
                    var sourceEvent = exceptionEvent ?? rangeException ?? master;

                    if (exceptionEvent != null)
                        consumedExceptions.Add(mapKey);

                    var occurrenceStart = ToDateTimeOffset(occurrence.Period.StartTime);
                    var occurrenceEnd = ToDateTimeOffset(occurrence.Period.EffectiveEndTime ?? occurrence.Period.StartTime);
                    if (exceptionEvent != null)
                    {
                        occurrenceStart = ToDateTimeOffset(exceptionEvent.Start);
                        occurrenceEnd = GetEffectiveEventEnd(exceptionEvent);
                    }
                    else if (rangeException != null)
                    {
                        var rangeStart = ToDateTimeOffset(rangeException.Start);
                        var rangeRecurrenceStart = ToDateTimeOffset(GetRecurrenceId(rangeException));
                        var rangeDuration = GetEffectiveEventEnd(rangeException) - rangeStart;
                        occurrenceStart += rangeStart - rangeRecurrenceStart;
                        occurrenceEnd = occurrenceStart + rangeDuration;
                    }

                    if (!IsInWindow(occurrenceStart, occurrenceEnd))
                        continue;

                    result.Add(CreateCalendarEvent(
                        sourceEvent: sourceEvent,
                        start: occurrenceStart,
                        end: occurrenceEnd,
                        remoteEventId: BuildRemoteEventId(master.Uid, key),
                        resourceHref: resourceHref,
                        eTag: eTag,
                        icsContent: icsContent,
                        isSeriesMaster: false,
                        isRecurringInstance: true,
                        seriesMasterRemoteEventId: masterRemoteId,
                        recurrence: string.Empty));
                }
            }
            else
            {
                var start = ToDateTimeOffset(master.Start);
                var end = GetEffectiveEventEnd(master);

                if (!IsInWindow(start, end))
                    continue;

                result.Add(CreateCalendarEvent(
                    sourceEvent: master,
                    start: start,
                    end: end,
                    remoteEventId: masterRemoteId,
                    resourceHref: resourceHref,
                    eTag: eTag,
                    icsContent: icsContent,
                    isSeriesMaster: false,
                    isRecurringInstance: false,
                    seriesMasterRemoteEventId: string.Empty,
                    recurrence: string.Empty));
            }
        }

        foreach (var exceptionEvent in allEvents.Where(e => e != null && GetRecurrenceId(e) != null && !string.IsNullOrWhiteSpace(e.Uid)))
        {
            var recurrenceId = GetRecurrenceId(exceptionEvent);
            mastersByUid.TryGetValue(exceptionEvent.Uid, out var exceptionMaster);
            var occurrenceKey = GetOccurrenceKey(recurrenceId, exceptionMaster?.Start);
            var key = $"{exceptionEvent.Uid}|{occurrenceKey}";
            if (consumedExceptions.Contains(key))
                continue;

            var start = ToDateTimeOffset(exceptionEvent.Start);
            var end = GetEffectiveEventEnd(exceptionEvent);

            if (!IsInWindow(start, end))
                continue;

            var masterRemoteId = BuildRemoteEventId(exceptionEvent.Uid, null);

            result.Add(CreateCalendarEvent(
                sourceEvent: exceptionEvent,
                start: start,
                end: end,
                remoteEventId: BuildRemoteEventId(exceptionEvent.Uid, occurrenceKey),
                resourceHref: resourceHref,
                eTag: eTag,
                icsContent: icsContent,
                isSeriesMaster: false,
                isRecurringInstance: true,
                seriesMasterRemoteEventId: masterRemoteId,
                recurrence: string.Empty));
        }

        return result;
    }

    // Bounds for rules without an end that repeat very often. The latest occurrences are kept.
    private const int MaximumEvaluatedOccurrences = 200_000;
    private const int MaximumFileOccurrences = 20_000;

    private static bool HasRecurrence(CalendarEvent calendarEvent)
        => calendarEvent.RecurrenceRule != null
           || (calendarEvent.RecurrenceDates?.GetAllPeriods().Any() ?? false);

    private static string BuildRemoteEventId(string uid, string occurrenceKey)
        => string.IsNullOrWhiteSpace(occurrenceKey) ? uid : $"{uid}::{occurrenceKey}";

    private static CalDateTime GetRecurrenceId(CalendarEvent calendarEvent)
        => calendarEvent?.RecurrenceIdentifier?.StartTime;

    private static string GetOccurrenceKey(CalDateTime dateTime, CalDateTime masterStart)
        => CalDavOccurrenceKey.Create(dateTime, masterStart);

    private static DateTimeOffset ToDateTimeOffset(CalDateTime dateTime)
    {
        if (dateTime == null)
            return default;

        if (dateTime.IsFloating)
        {
            var floatingValue = DateTime.SpecifyKind(dateTime.Value, DateTimeKind.Unspecified);
            return new DateTimeOffset(floatingValue, TimeSpan.Zero);
        }

        return new DateTimeOffset(DateTime.SpecifyKind(dateTime.AsUtc, DateTimeKind.Utc));
    }

    private static bool Overlaps(DateTimeOffset start, DateTimeOffset end, DateTimeOffset windowStart, DateTimeOffset windowEnd)
    {
        if (end < start)
            end = start;

        if (end == start)
            return start >= windowStart && start < windowEnd;

        return start < windowEnd && end > windowStart;
    }

    private static DateTimeOffset GetEffectiveEventEnd(CalendarEvent calendarEvent)
    {
        var start = ToDateTimeOffset(calendarEvent?.Start);
        if (calendarEvent?.End != null)
            return ToDateTimeOffset(calendarEvent.End);

        if (calendarEvent?.Duration is { } duration)
            return start.Add(duration.ToTimeSpanUnspecified());

        return calendarEvent?.IsAllDay == true ? start.AddDays(1) : start;
    }

    private static CalendarEvent FindApplicableRangeException(
        IReadOnlyDictionary<string, List<CalendarEvent>> rangeExceptions,
        string uid,
        CalDateTime occurrenceStart)
    {
        if (!rangeExceptions.TryGetValue(uid, out var candidates))
            return null;

        var occurrence = ToDateTimeOffset(occurrenceStart);
        return candidates.LastOrDefault(value => ToDateTimeOffset(GetRecurrenceId(value)) <= occurrence);
    }

    private static CalDavCalendarEvent CreateCalendarEvent(
        CalendarEvent sourceEvent,
        DateTimeOffset start,
        DateTimeOffset end,
        string remoteEventId,
        string resourceHref,
        string eTag,
        string icsContent,
        bool isSeriesMaster,
        bool isRecurringInstance,
        string seriesMasterRemoteEventId,
        string recurrence)
    {
        if (end < start)
            end = start;

        var status = MapStatus(sourceEvent.Status);
        var organizerEmail = NormalizeCalendarEmail(sourceEvent.Organizer?.Value);
        var organizerDisplayName = NormalizeOrganizerDisplayName(sourceEvent.Organizer?.CommonName, organizerEmail);
        var attendees = sourceEvent.Attendees?
            .Where(a => a != null && a.Value != null)
            .Select(a => new CalDavEventAttendee
            {
                Email = NormalizeCalendarEmail(a.Value),
                Name = NormalizeAttendeeName(a.CommonName, NormalizeCalendarEmail(a.Value)),
                AttendenceStatus = MapAttendeeStatus(a.ParticipationStatus),
                IsOrganizer = string.Equals(a.Role, "CHAIR", StringComparison.OrdinalIgnoreCase),
                IsOptionalAttendee = string.Equals(a.Role, "OPT-PARTICIPANT", StringComparison.OrdinalIgnoreCase)
            })
            .Where(a => !string.IsNullOrWhiteSpace(a.Email))
            .ToList() ?? [];

        // A Wino reminder is seconds before the start, so a trigger after the start is negative and
        // one at the start is zero. Triggers relative to the end stay in the stored ICS only.
        var reminders = sourceEvent.Alarms?
            .Where(a => a?.Trigger != null && a.Trigger.IsRelative && a.Trigger.Duration.HasValue)
            .Where(a => !string.Equals(a.Trigger.Related?.ToString(), "END", StringComparison.OrdinalIgnoreCase))
            .Where(a => !string.Equals(a.Action, "NONE", StringComparison.OrdinalIgnoreCase))
            .Select(a => new CalDavEventReminder
            {
                DurationInSeconds = (int)Math.Clamp(-a.Trigger.Duration.Value.ToTimeSpanUnspecified().TotalSeconds, int.MinValue, int.MaxValue),
                ReminderType = string.Equals(a.Action, "EMAIL", StringComparison.OrdinalIgnoreCase)
                    ? CalendarItemReminderType.Email
                    : CalendarItemReminderType.Popup
            })
            .ToList() ?? [];

        return new CalDavCalendarEvent
        {
            RemoteEventId = remoteEventId,
            RemoteResourceHref = resourceHref,
            ETag = eTag,
            IcsContent = icsContent,
            Uid = sourceEvent.Uid ?? string.Empty,
            SeriesMasterRemoteEventId = seriesMasterRemoteEventId,
            IsSeriesMaster = isSeriesMaster,
            IsRecurringInstance = isRecurringInstance,
            Title = sourceEvent.Summary ?? string.Empty,
            Description = CalDavEventDescription.Read(sourceEvent),
            Location = sourceEvent.Location ?? string.Empty,
            Start = start,
            End = end,
            StartIsFloating = sourceEvent.Start?.IsFloating == true,
            EndIsFloating = (sourceEvent.End ?? sourceEvent.Start)?.IsFloating == true,
            StartTimeZone = ResolveTimeZoneId(sourceEvent.Start, start),
            EndTimeZone = ResolveTimeZoneId(sourceEvent.End ?? sourceEvent.Start, end),
            Recurrence = recurrence,
            OrganizerDisplayName = organizerDisplayName,
            OrganizerEmail = organizerEmail,
            Status = status,
            Visibility = MapVisibility(sourceEvent.Class),
            ShowAs = MapShowAs(sourceEvent.Transparency),
            IsHidden = status == CalendarItemStatus.Cancelled,
            Attendees = attendees,
            Reminders = reminders,
            Attachments = ParseAttachments(sourceEvent)
        };
    }

    private static string ResolveTimeZoneId(CalDateTime sourceDateTime, DateTimeOffset parsedDateTime)
    {
        var explicitTimeZoneId = sourceDateTime?.TzId;
        if (!string.IsNullOrWhiteSpace(explicitTimeZoneId))
            return explicitTimeZoneId;

        if (sourceDateTime?.IsFloating == true)
            return string.Empty;

        // Explicit UTC values usually don't carry TZID in CalDAV payloads.
        // Preserve UTC so downstream local-time conversion stays correct.
        if (parsedDateTime != default && parsedDateTime.Offset == TimeSpan.Zero)
            return TimeZoneInfo.Utc.Id;

        // Floating times without TZID should remain floating.
        return string.Empty;
    }

    private static string BuildRecurrenceString(CalendarEvent sourceEvent, bool keepValueTypes)
    {
        var recurrenceLines = new List<string>();

        if (sourceEvent.RecurrenceRule != null)
        {
            recurrenceLines.Add($"RRULE:{sourceEvent.RecurrenceRule}");
        }

        if (sourceEvent.ExceptionDates != null)
        {
            AddDates("EXDATE", sourceEvent.ExceptionDates.GetAllDates());
        }

        if (sourceEvent.RecurrenceDates != null)
        {
            AddDates("RDATE", sourceEvent.RecurrenceDates.GetAllPeriods().Select(p => p.StartTime));
        }

        return recurrenceLines.Count == 0
            ? string.Empty
            : string.Join(Constants.CalendarEventRecurrenceRuleSeperator, recurrenceLines);

        void AddDates(string name, IEnumerable<CalDateTime> values)
        {
            foreach (var group in values.Where(d => d != null).GroupBy(d => (IsDate: keepValueTypes && !d.HasTime, IsFloating: keepValueTypes && d.IsFloating)))
            {
                var (parameter, format) = group.Key switch
                {
                    { IsDate: true } => (";VALUE=DATE", "yyyyMMdd"),
                    { IsFloating: true } => (string.Empty, "yyyyMMdd'T'HHmmss"),
                    _ => (string.Empty, "yyyyMMdd'T'HHmmss'Z'")
                };

                var dates = group.Select(d => (group.Key.IsDate || group.Key.IsFloating ? d.Value : d.AsUtc).ToString(format, CultureInfo.InvariantCulture));
                recurrenceLines.Add($"{name}{parameter}:{string.Join(",", dates)}");
            }
        }
    }

    private static CalendarItemStatus MapStatus(string status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return CalendarItemStatus.Accepted;

        if (string.Equals(status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
            return CalendarItemStatus.Cancelled;

        if (string.Equals(status, "TENTATIVE", StringComparison.OrdinalIgnoreCase))
            return CalendarItemStatus.Tentative;

        return CalendarItemStatus.Accepted;
    }

    private static CalendarItemVisibility MapVisibility(string classValue)
    {
        if (string.IsNullOrWhiteSpace(classValue))
            return CalendarItemVisibility.Default;

        return classValue.ToUpperInvariant() switch
        {
            "PUBLIC" => CalendarItemVisibility.Public,
            "PRIVATE" => CalendarItemVisibility.Private,
            "CONFIDENTIAL" => CalendarItemVisibility.Confidential,
            _ => CalendarItemVisibility.Default
        };
    }

    private static CalendarItemShowAs MapShowAs(string transparency)
    {
        if (string.Equals(transparency, "TRANSPARENT", StringComparison.OrdinalIgnoreCase))
            return CalendarItemShowAs.Free;

        return CalendarItemShowAs.Busy;
    }

    private static AttendeeStatus MapAttendeeStatus(string participationStatus)
    {
        if (string.IsNullOrWhiteSpace(participationStatus))
            return AttendeeStatus.NeedsAction;

        return participationStatus.ToUpperInvariant() switch
        {
            "ACCEPTED" => AttendeeStatus.Accepted,
            "DECLINED" => AttendeeStatus.Declined,
            "TENTATIVE" => AttendeeStatus.Tentative,
            _ => AttendeeStatus.NeedsAction
        };
    }

    private static string NormalizeCalendarEmail(Uri emailUri)
    {
        if (emailUri == null)
            return string.Empty;

        var value = emailUri.OriginalString?.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        if (value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            value = value[7..].Trim();

        // CalDAV providers may use non-mail identifiers (urn:uuid, principal paths, etc.) here.
        // Keep only valid email-like values.
        if (!value.Contains('@'))
            return string.Empty;

        return value;
    }

    private static string NormalizeAttendeeName(string attendeeName, string attendeeEmail)
    {
        var normalizedName = NormalizeOrganizerDisplayName(attendeeName, attendeeEmail);
        return string.IsNullOrWhiteSpace(normalizedName) ? attendeeEmail : normalizedName;
    }

    private static string NormalizeOrganizerDisplayName(string organizerDisplayName, string organizerEmail)
    {
        var normalizedName = organizerDisplayName?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(normalizedName))
            return organizerEmail ?? string.Empty;

        if (LooksLikeOpaqueIdentifier(normalizedName))
            return organizerEmail ?? normalizedName;

        return normalizedName;
    }

    private static bool LooksLikeOpaqueIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        if (Guid.TryParse(value, out _))
            return true;

        if (value.StartsWith("urn:", StringComparison.OrdinalIgnoreCase))
            return true;

        if (value.Contains("/", StringComparison.Ordinal) && !value.Contains('@'))
            return true;

        return false;
    }

    private static bool IsCalendarReadOnly(XElement prop)
    {
        var privilegeSet = prop.Element(DavNamespace + "current-user-privilege-set");
        if (privilegeSet == null)
            return false;

        var privilegeNames = privilegeSet
            .Elements(DavNamespace + "privilege")
            .SelectMany(e => e.Elements())
            .Select(e => e.Name)
            .ToHashSet();

        return !privilegeNames.Contains(DavNamespace + "all")
               && !privilegeNames.Contains(DavNamespace + "write")
               && !privilegeNames.Contains(DavNamespace + "write-content");
    }

    private static CalendarItemShowAs GetDefaultShowAs(XElement prop)
    {
        var transparency = prop.Element(CalDavNamespace + "schedule-calendar-transp");
        if (transparency?.Element(CalDavNamespace + "transparent") != null)
            return CalendarItemShowAs.Free;

        return CalendarItemShowAs.Busy;
    }

    private static double? ParseCalendarOrder(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return double.TryParse(value.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var result)
            ? result
            : null;
    }

    private static string ExtractCalendarTimeZoneId(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var unfoldedValue = UnfoldIcsText(TrimCommonIndentation(value));
        foreach (var rawLine in unfoldedValue.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var separatorIndex = line.IndexOf(':');
            if (separatorIndex <= 0)
                continue;

            var propertyName = line[..separatorIndex];
            var propertyValue = line[(separatorIndex + 1)..].Trim();

            if (propertyName.StartsWith("TZID", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(propertyValue))
                return propertyValue;

            if (propertyName.StartsWith("X-WR-TIMEZONE", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(propertyValue))
                return propertyValue;
        }

        return value.Trim();
    }

    private static string UnfoldIcsText(string value)
    {
        var normalizedValue = value
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        var unfoldedLines = new List<string>();

        foreach (var rawLine in normalizedValue.Split('\n'))
        {
            if ((rawLine.StartsWith(' ') || rawLine.StartsWith('\t')) && unfoldedLines.Count > 0)
            {
                unfoldedLines[^1] += rawLine.TrimStart(' ', '\t');
                continue;
            }

            unfoldedLines.Add(rawLine);
        }

        return string.Join("\n", unfoldedLines);
    }

    private static string TrimCommonIndentation(string value)
    {
        var normalizedValue = value
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        var lines = normalizedValue.Split('\n');
        var nonEmptyLines = lines
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToList();

        if (nonEmptyLines.Count == 0)
            return normalizedValue;

        var commonIndentation = nonEmptyLines
            .Select(line => line.TakeWhile(ch => ch is ' ' or '\t').Count())
            .Min();

        if (commonIndentation <= 0)
            return normalizedValue;

        return string.Join(
            "\n",
            lines.Select(line =>
            {
                if (string.IsNullOrWhiteSpace(line))
                    return string.Empty;

                return line.Length >= commonIndentation
                    ? line[commonIndentation..]
                    : line.TrimStart(' ', '\t');
            }));
    }

    private static string NormalizeCalendarColor(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var color = value.Trim();
        if (color.StartsWith('#'))
        {
            color = color[1..];
        }

        if (color.Length == 8)
        {
            color = color[..6];
        }
        else if (color.Length == 3)
        {
            color = string.Concat(color.Select(c => $"{c}{c}"));
        }

        if (color.Length != 6 || !int.TryParse(color, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out _))
            return string.Empty;

        return $"#{color.ToUpperInvariant()}";
    }

    private static Uri CreateAbsoluteUri(Uri baseUri, string href) => Dav.DavUri.Resolve(baseUri, href);

    private static Uri EnsureCollectionUri(Uri uri)
        => uri.AbsoluteUri.EndsWith("/", StringComparison.Ordinal)
            ? uri
            : new Uri($"{uri.AbsoluteUri}/");

    private static Uri BuildEventResourceUri(string remoteCalendarId, string remoteEventId)
    {
        var calendarUri = new Uri($"{remoteCalendarId.TrimEnd('/')}/");
        var normalizedEventId = remoteEventId.Split(new[] { "::" }, StringSplitOptions.None)[0];
        var safeEventId = Uri.EscapeDataString(normalizedEventId);
        var fileName = safeEventId.EndsWith(".ics", StringComparison.OrdinalIgnoreCase)
            ? safeEventId
            : $"{safeEventId}.ics";

        return new Uri(calendarUri, fileName);
    }

    private sealed record CalDavEventResponse(string Href, string ETag, string CalendarData);
}

/// <summary>
/// The calendar data of a resource could not be read (Ical.Net refused it or could not expand it).
/// The caller keeps what it stored for the resource instead of treating it as empty.
/// </summary>
public sealed class CalDavCalendarDataException : FormatException
{
    public CalDavCalendarDataException(string resourceHref, Exception innerException)
        : base($"The calendar data of {resourceHref} could not be read: {innerException?.Message}", innerException)
    {
        ResourceHref = resourceHref ?? string.Empty;
    }

    public string ResourceHref { get; }
}

