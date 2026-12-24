#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Misc;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Synchronizers.CalDav;
using Wino.Services;

namespace Wino.Core.Services;

public sealed class AdditionalCalendarService : IAdditionalCalendarService, IDisposable
{
    private const string ManifestUrl = "https://download.winomail.app/holidayCalendars/manifest.json";
    private const int MaximumDownloadBytes = 5 * 1024 * 1024;

    // Occurrences of recurring events are stored three years ahead, and again when less than two are left.
    private const int ExpansionYears = 3;
    private const int MinimumExpansionYears = 2;

    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FailedCheckRetryDelay = TimeSpan.FromHours(1);
    private static readonly ILogger Logger = Log.ForContext<AdditionalCalendarService>();

    private readonly ICalendarService _calendarService;
    private readonly IAccountService _accountService;
    private readonly ICalendarIcsFileService _calendarIcsFileService;
    private readonly IApplicationConfiguration _applicationConfiguration;
    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _changeLock = new(1, 1);

    public AdditionalCalendarService(
        ICalendarService calendarService,
        IAccountService accountService,
        ICalendarIcsFileService calendarIcsFileService,
        IApplicationConfiguration applicationConfiguration)
    {
        _calendarService = calendarService;
        _accountService = accountService;
        _calendarIcsFileService = calendarIcsFileService;
        _applicationConfiguration = applicationConfiguration;

        // A redirect could lead away from the hosts a link was checked for.
        _httpClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = DownloadTimeout,
            MaxResponseContentBufferSize = MaximumDownloadBytes
        };
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        _changeLock.Dispose();
    }

    public Task<CalendarFile> ReadCalendarFileAsync(string fileName, byte[] content)
        => Task.Run(() =>
        {
            var text = Decode(content);
            var reader = CalendarFileReader.Load(text);
            _ = reader.GetEvents(GetExpansionEnd());

            return new CalendarFile(reader.Name ?? Path.GetFileNameWithoutExtension(fileName), text);
        });

    public async Task<AccountCalendar> ImportCalendarFileAsync(Guid accountId, CalendarFile file, CalendarFileImportChoice choice)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(choice);

        await _changeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(async () =>
            {
                var reader = CalendarFileReader.Load(file.Content);
                var calendar = await CreateCalendarAsync(accountId, choice.Name.Trim(), AddedCalendarKind.ImportedFile, isReadOnly: !choice.AllowChanges).ConfigureAwait(false);

                await StoreAsync(calendar, new AddedCalendarSource(), reader).ConfigureAwait(false);
                return calendar;
            }).ConfigureAwait(false);
        }
        finally
        {
            _changeLock.Release();
        }
    }

    public async Task<IReadOnlyList<HolidayCountry>> GetHolidayCountriesAsync(CancellationToken cancellationToken = default)
    {
        var manifest = await DownloadManifestAsync(cancellationToken).ConfigureAwait(false);

        return manifest.Countries
            .Select(country => new HolidayCountry(country.Code.ToUpperInvariant(), GetCountryName(country), country.Url))
            .OrderBy(country => country.DisplayName, StringComparer.Create(CultureInfo.CurrentUICulture, ignoreCase: true))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<string, Guid>> GetAddedHolidayCalendarsAsync(Guid accountId)
    {
        var calendars = await _calendarService.GetAccountCalendarsAsync(accountId).ConfigureAwait(false);
        var holidayIds = calendars
            .Where(calendar => calendar.AddedKind == AddedCalendarKind.PublicHolidays)
            .Select(calendar => calendar.Id)
            .ToHashSet();
        var sources = await _calendarService.GetAddedCalendarSourcesAsync().ConfigureAwait(false);

        return sources
            .Where(source => holidayIds.Contains(source.CalendarId))
            .DistinctBy(source => source.CountryCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(source => source.CountryCode, source => source.CalendarId, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<AccountCalendar> AddHolidayCalendarAsync(Guid accountId, HolidayCountry country, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(country);

        await _changeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var added = await GetAddedHolidayCalendarsAsync(accountId).ConfigureAwait(false);
            if (added.TryGetValue(country.Code, out var existingId) &&
                await _calendarService.GetAccountCalendarAsync(existingId).ConfigureAwait(false) is { } existing)
            {
                return existing;
            }

            var manifest = await DownloadManifestAsync(cancellationToken).ConfigureAwait(false);
            var reader = await DownloadHolidaysAsync(country.Url, manifest.ResolveLanguage(CultureInfo.CurrentUICulture), cancellationToken).ConfigureAwait(false);

            var calendar = await CreateCalendarAsync(accountId, reader.Name ?? country.DisplayName, AddedCalendarKind.PublicHolidays, isReadOnly: true).ConfigureAwait(false);
            var source = new AddedCalendarSource
            {
                CountryCode = country.Code,
                Url = country.Url,
                NextCheckUtc = DateTime.UtcNow.AddDays(1)
            };

            await StoreAsync(calendar, source, reader).ConfigureAwait(false);
            return calendar;
        }
        finally
        {
            _changeLock.Release();
        }
    }

    public async Task RemoveCalendarAsync(Guid calendarId)
    {
        await _changeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var calendar = await _calendarService.GetAccountCalendarAsync(calendarId).ConfigureAwait(false);
            if (calendar?.IsAdded != true)
                return;

            var items = await _calendarService.GetStoredCalendarItemsAsync(calendarId).ConfigureAwait(false);

            await _calendarService.DeleteAccountCalendarAsync(calendar).ConfigureAwait(false);
            await _calendarIcsFileService.DeleteCalendarIcsForCalendarAsync(calendar.AccountId, calendarId).ConfigureAwait(false);
            await Task.Run(() => DeleteAttachmentFolders(items)).ConfigureAwait(false);
        }
        finally
        {
            _changeLock.Release();
        }
    }

    public async Task UpdateCalendarsAsync(TimeSpan refreshInterval, CancellationToken cancellationToken = default)
    {
        var sources = await _calendarService.GetAddedCalendarSourcesAsync().ConfigureAwait(false);
        if (sources.Count == 0)
            return;

        HolidayCalendarManifest? manifest = null;
        var isManifestRequested = false;

        foreach (var calendarId in sources.Select(source => source.CalendarId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _changeLock.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var calendar = await _calendarService.GetAccountCalendarAsync(calendarId).ConfigureAwait(false);
                var source = await _calendarService.GetAddedCalendarSourceAsync(calendarId).ConfigureAwait(false);
                if (calendar == null || source == null)
                    continue;

                if (source.ExpandedUntilUtc < DateTime.UtcNow.AddYears(MinimumExpansionYears))
                    await ExtendSeriesAsync(source).ConfigureAwait(false);

                if (!IsCheckDue(source, refreshInterval))
                    continue;

                if (!isManifestRequested)
                {
                    isManifestRequested = true;
                    manifest = await TryDownloadManifestAsync(cancellationToken).ConfigureAwait(false);
                }

                await RefreshHolidaysAsync(calendar, source, manifest, refreshInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Logger.Warning(ex, "Could not update added calendar {CalendarId}", calendarId);
            }
            finally
            {
                _changeLock.Release();
            }
        }
    }

    // A next check further away than the interval means the device clock was wrong when it was written.
    private static bool IsCheckDue(AddedCalendarSource source, TimeSpan refreshInterval)
        => source.NextCheckUtc is { } next && (next <= DateTime.UtcNow || next > DateTime.UtcNow + refreshInterval);

    private async Task RefreshHolidaysAsync(AccountCalendar calendar, AddedCalendarSource source, HolidayCalendarManifest? manifest, TimeSpan refreshInterval, CancellationToken cancellationToken)
    {
        var url = manifest?.Countries.FirstOrDefault(country => string.Equals(country.Code, source.CountryCode, StringComparison.OrdinalIgnoreCase))?.Url ?? source.Url;
        CalendarFileReader reader;

        try
        {
            // Without the list the languages are unknown, and another language would replace every event.
            if (manifest == null)
                throw new HttpRequestException("The holiday calendar list is not available.");

            reader = await DownloadHolidaysAsync(url, manifest.ResolveLanguage(CultureInfo.CurrentUICulture), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or CalendarFileException ||
                                   (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            Logger.Information("Holiday calendar {CalendarId} was not updated: {Reason}", calendar.Id, ex.Message);

            source.NextCheckUtc = DateTime.UtcNow + FailedCheckRetryDelay;
            await _calendarService.ApplyCalendarItemChangesAsync(new CalendarItemChangeSet { Source = source }).ConfigureAwait(false);
            return;
        }

        source.Url = url;
        source.NextCheckUtc = DateTime.UtcNow + refreshInterval;

        var stored = await _calendarService.GetStoredCalendarItemsAsync(calendar.Id).ConfigureAwait(false);
        var account = await _accountService.GetAccountAsync(calendar.AccountId).ConfigureAwait(false);
        var changes = CreateChanges(stored, CreateRows(calendar, account, reader.GetEvents(source.ExpandedUntilUtc)));
        changes.Source = source;

        await _calendarService.ApplyCalendarItemChangesAsync(changes).ConfigureAwait(false);

        if (changes.HasEventChanges)
        {
            Logger.Information("Updated holiday calendar {CalendarId}: {Added} added, {Updated} changed, {Deleted} removed",
                calendar.Id, changes.Added.Count, changes.Updated.Count, changes.Deleted.Count);
        }
    }

    /// <summary>Compares by event id and content, so unchanged events keep their rows.</summary>
    private static CalendarItemChangeSet CreateChanges(List<CalendarItem> stored, List<CalendarItemRow> current)
    {
        var changes = new CalendarItemChangeSet();
        var storedById = stored
            .GroupBy(item => item.RemoteEventId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var keptIds = current
            .Where(row => storedById.ContainsKey(row.Item.RemoteEventId))
            .ToDictionary(row => row.Item.Id, row => storedById[row.Item.RemoteEventId].Id);

        foreach (var row in current)
        {
            if (row.Item.RecurringCalendarItemId is { } seriesId && keptIds.TryGetValue(seriesId, out var keptSeriesId))
                row.Item.RecurringCalendarItemId = keptSeriesId;

            if (!storedById.Remove(row.Item.RemoteEventId, out var existing))
            {
                changes.Added.Add(row);
                continue;
            }

            if (CalDavEventMapper.HasSameContent(existing, row.Item))
                continue;

            row.Item.Id = existing.Id;
            row.Item.CreatedAt = existing.CreatedAt;
            row.Attendees.ForEach(attendee => attendee.CalendarItemId = existing.Id);
            row.Reminders.ForEach(reminder => reminder.CalendarItemId = existing.Id);
            changes.Updated.Add(row);
        }

        changes.Deleted.AddRange(storedById.Values);
        return changes;
    }

    private async Task ExtendSeriesAsync(AddedCalendarSource source)
    {
        var until = GetExpansionEnd();
        var changes = new CalendarItemChangeSet();
        var stored = await _calendarService.GetStoredCalendarItemsAsync(source.CalendarId).ConfigureAwait(false);
        var storedIds = stored.Select(item => item.RemoteEventId).ToHashSet(StringComparer.Ordinal);

        foreach (var master in stored.Where(item => item.IsRecurringParent))
        {
            var occurrences = CalendarFileReader.ExpandSeries(master, source.ExpandedUntilUtc, until)
                .Where(item => storedIds.Add(item.RemoteEventId))
                .ToList();
            if (occurrences.Count == 0)
                continue;

            var attendees = await _calendarService.GetAttendeesAsync(master.Id).ConfigureAwait(false) ?? [];
            var reminders = await _calendarService.GetRemindersAsync(master.Id).ConfigureAwait(false) ?? [];
            changes.Added.AddRange(occurrences.Select(item => AddedCalendarSeries.CreateRow(item, attendees, reminders)));
        }

        source.ExpandedUntilUtc = until;
        changes.Source = source;
        await _calendarService.ApplyCalendarItemChangesAsync(changes).ConfigureAwait(false);
    }

    private async Task<AccountCalendar> CreateCalendarAsync(Guid accountId, string name, AddedCalendarKind kind, bool isReadOnly)
    {
        var usedColors = new List<string>();
        foreach (var account in await _accountService.GetAccountsAsync().ConfigureAwait(false))
            usedColors.AddRange((await _calendarService.GetAccountCalendarsAsync(account.Id).ConfigureAwait(false))
                .Select(item => item.BackgroundColorHex)
                .OfType<string>());

        var id = Guid.NewGuid();
        var color = ColorPalette.GetDistinctColor(usedColors);

        return new AccountCalendar
        {
            Id = id,
            AccountId = accountId,
            RemoteCalendarId = $"added:{id:N}",
            Name = name,
            AddedKind = kind,
            IsReadOnly = isReadOnly,
            IsSynchronizationEnabled = true,
            IsExtended = true,
            TimeZone = string.Empty,
            DefaultShowAs = kind == AddedCalendarKind.PublicHolidays ? CalendarItemShowAs.Free : CalendarItemShowAs.Busy,
            BackgroundColorHex = color,
            TextColorHex = ColorPalette.GetReadableTextColor(color)
        };
    }

    private async Task StoreAsync(AccountCalendar calendar, AddedCalendarSource source, CalendarFileReader reader)
    {
        source.CalendarId = calendar.Id;
        source.ExpandedUntilUtc = GetExpansionEnd();

        var account = await _accountService.GetAccountAsync(calendar.AccountId).ConfigureAwait(false);
        var events = reader.GetEvents(source.ExpandedUntilUtc);
        var rows = CreateRows(calendar, account, events);

        await _calendarService.InsertAddedCalendarAsync(calendar, source, rows).ConfigureAwait(false);

        if (calendar.AddedKind == AddedCalendarKind.ImportedFile)
            await StoreAttachmentsAsync(events, rows).ConfigureAwait(false);
    }

    private static List<CalendarItemRow> CreateRows(AccountCalendar calendar, MailAccount? account, IReadOnlyList<CalDavCalendarEvent> events)
    {
        var isHoliday = calendar.AddedKind == AddedCalendarKind.PublicHolidays;
        var rows = new Dictionary<string, CalendarItemRow>(StringComparer.Ordinal);

        // A series comes before its occurrences.
        foreach (var source in events)
        {
            var item = new CalendarItem { Id = Guid.NewGuid() };
            CalDavEventMapper.Apply(item, source, calendar, account);

            if (source.SeriesMasterRemoteEventId.Length > 0 && rows.TryGetValue(source.SeriesMasterRemoteEventId, out var series))
                item.RecurringCalendarItemId = series.Item.Id;

            if (isHoliday)
                item.ShowAs = CalendarItemShowAs.Free;

            rows.TryAdd(item.RemoteEventId, new CalendarItemRow(
                item,
                CalDavEventMapper.CreateAttendees(source, item.Id),
                isHoliday ? [] : CalDavEventMapper.CreateReminders(source, item.Id)));
        }

        return [.. rows.Values];
    }

    // Links to files on a server need the account of whoever made the file, so only files inside the calendar are kept.
    private async Task StoreAttachmentsAsync(IReadOnlyList<CalDavCalendarEvent> events, List<CalendarItemRow> rows)
    {
        var itemIds = rows.ToDictionary(row => row.Item.RemoteEventId, row => row.Item.Id, StringComparer.Ordinal);

        foreach (var source in events.Where(item => !item.IsRecurringInstance))
        {
            var attachments = source.Attachments.Where(attachment => attachment.IsInline).ToList();
            if (attachments.Count == 0)
                continue;

            try
            {
                await CalDavAttachmentRows.ReplaceAsync(
                    _calendarService,
                    itemIds[source.RemoteEventId],
                    attachments,
                    _applicationConfiguration.CalendarAttachmentsFolderPath,
                    storeInlineData: true).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Could not store the attachments of an imported event");
            }
        }
    }

    private void DeleteAttachmentFolders(List<CalendarItem> items)
    {
        var root = _applicationConfiguration.CalendarAttachmentsFolderPath;

        foreach (var item in items)
        {
            var folder = CalDavAttachmentRows.GetItemFolder(root, item.Id);

            try
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Information(ex, "Could not delete the attachments of a removed event");
            }
        }
    }

    private async Task<HolidayCalendarManifest?> TryDownloadManifestAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await DownloadManifestAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Logger.Information("Could not load the holiday calendar list: {Reason}", ex.Message);
            return null;
        }
    }

    private async Task<HolidayCalendarManifest> DownloadManifestAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ResolveManifestUrl());
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };

        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        return HolidayCalendarManifest.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
    }

    private async Task<CalendarFileReader> DownloadHolidaysAsync(string url, string language, CancellationToken cancellationToken)
    {
        if (!HolidayCalendarManifest.TryCreateLink(url, language, out var link))
            throw new HttpRequestException("The link of the holiday calendar is not accepted.");

        using var response = await _httpClient.GetAsync(link, cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode && language != HolidayCalendarManifest.DefaultLanguage)
            return await DownloadHolidaysAsync(url, HolidayCalendarManifest.DefaultLanguage, cancellationToken).ConfigureAwait(false);

        response.EnsureSuccessStatusCode();
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);

        return CalendarFileReader.Load(Encoding.UTF8.GetString(content));
    }

    /// <summary>
    /// The published list, except in a Debug build started with <c>WINO_HOLIDAY_MANIFEST_URL</c> naming a list on this
    /// machine. Only a loopback address is accepted, and Release builds never read the variable.
    /// </summary>
    private static string ResolveManifestUrl()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("WINO_HOLIDAY_MANIFEST_URL") is { Length: > 0 } local
            && Uri.TryCreate(local, UriKind.Absolute, out var uri) && uri.IsLoopback)
            return uri.AbsoluteUri;
#endif
        return ManifestUrl;
    }

    private static DateTime GetExpansionEnd() => DateTime.UtcNow.Date.AddYears(ExpansionYears);

    private static string GetCountryName(HolidayCalendarManifestCountry country)
    {
        if (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == HolidayCalendarManifest.DefaultLanguage && !string.IsNullOrWhiteSpace(country.Name))
            return country.Name;

        // RegionInfo has the country's name only in English and in the country's own language. A culture's name has it in
        // the app language, in brackets after the language: "Englisch (Polen)", "English (Myanmar [Burma])".
        try
        {
            var cultureName = new CultureInfo($"en-{country.Code}").DisplayName;
            var start = cultureName.IndexOfAny(['(', '\uFF08']);
            var end = cultureName.LastIndexOfAny([')', '\uFF09']);
            var name = start >= 0 && end > start ? cultureName[(start + 1)..end].Trim().Replace('[', '(').Replace(']', ')') : string.Empty;

            if (name.Length > 0 && !string.Equals(name, country.Code, StringComparison.OrdinalIgnoreCase))
                return name;
        }
        catch (CultureNotFoundException)
        {
            // The device does not know the code; the list has an English name.
        }

        return string.IsNullOrWhiteSpace(country.Name) ? country.Code : country.Name;
    }

    // iCalendar is UTF-8. Old exports without that are read byte by byte instead of losing characters.
    private static string Decode(byte[] content)
    {
        try
        {
            using var reader = new StreamReader(new MemoryStream(content), new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(content);
        }
    }
}
