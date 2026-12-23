#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Models.Calendar;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Calendars the user adds to an account from an iCalendar file or the public holiday list. They exist only in Wino
/// (<see cref="AccountCalendar.IsAdded"/>).
/// </summary>
public interface IAdditionalCalendarService
{
    /// <summary>Checks a picked file. Throws <see cref="CalendarFileException"/> when it has no readable events.</summary>
    Task<CalendarFile> ReadCalendarFileAsync(string fileName, byte[] content);

    /// <summary>Stores every event of the file as a new calendar. A one-time copy: the file is not followed.</summary>
    Task<AccountCalendar> ImportCalendarFileAsync(Guid accountId, CalendarFile file, CalendarFileImportChoice choice);

    /// <summary>The countries with a holiday calendar, sorted by name. Throws when the list cannot be loaded.</summary>
    Task<IReadOnlyList<HolidayCountry>> GetHolidayCountriesAsync(CancellationToken cancellationToken = default);

    /// <summary>The holiday calendars the account already has, by country code.</summary>
    Task<IReadOnlyDictionary<string, Guid>> GetAddedHolidayCalendarsAsync(Guid accountId);

    /// <summary>Downloads the country's holidays and adds them as a read-only calendar. Throws when the download fails.</summary>
    Task<AccountCalendar> AddHolidayCalendarAsync(Guid accountId, HolidayCountry country, CancellationToken cancellationToken = default);

    /// <summary>Removes an added calendar with its events and files. Other calendars are left alone.</summary>
    Task RemoveCalendarAsync(Guid calendarId);

    /// <summary>
    /// Updates the holiday calendars that were last checked at least <paramref name="refreshInterval"/> ago, and stores
    /// further occurrences of recurring events in added calendars when the stored ones run out.
    /// </summary>
    Task UpdateCalendarsAsync(TimeSpan refreshInterval, CancellationToken cancellationToken = default);
}
