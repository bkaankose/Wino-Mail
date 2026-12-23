#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar.Scheduling;
using Wino.Services.Interfaces;

namespace Wino.Core.Services;

/// <summary>
/// Calls the account synchronizer directly, like automatic replies: other people's time is never stored, so it does
/// not enter the request pipeline or a synchronization.
/// </summary>
public sealed class CalendarAvailabilityService(
    ISynchronizerFactory synchronizerFactory,
    ICalendarService calendarService) : ICalendarAvailabilityService
{
    // The event page waits for the answer, so a slow server counts as one that does not answer.
    private static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(10);

    private readonly ILogger _logger = Log.ForContext<CalendarAvailabilityService>();

    public async Task<IReadOnlyList<PersonAvailability>> GetAvailabilityAsync(
        MailAccount account,
        IReadOnlyList<string> addresses,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(addresses);

        IReadOnlyList<PersonAvailability> answers = [];

        if (addresses.Count > 0)
        {
            answers = await CallProviderAsync(
                account,
                (synchronizer, token) => synchronizer.GetAvailabilityAsync(addresses, start, end, token),
                answers,
                cancellationToken).ConfigureAwait(false);
        }

        var byAddress = new Dictionary<string, PersonAvailability>(StringComparer.OrdinalIgnoreCase);
        foreach (var answer in answers)
            byAddress.TryAdd(answer.Address, answer);

        return addresses
            .Select(address => byAddress.TryGetValue(address, out var answer) ? answer : PersonAvailability.NotAvailable(address))
            .ToList();
    }

    public async Task<IReadOnlyList<SharedCalendarInfo>> GetSharedCalendarsAsync(MailAccount account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        IReadOnlyDictionary<string, string> owners = new Dictionary<string, string>();
        owners = await CallProviderAsync(
            account,
            static (synchronizer, token) => synchronizer.GetSharedCalendarOwnersAsync(token),
            owners,
            cancellationToken).ConfigureAwait(false);

        if (owners.Count == 0)
            return [];

        var calendars = await calendarService.GetAccountCalendarsAsync(account.Id).ConfigureAwait(false);

        return calendars
            .Where(calendar => calendar.IsSynchronizationEnabled && calendar.RemoteCalendarId != null && owners.ContainsKey(calendar.RemoteCalendarId))
            .Select(calendar => new SharedCalendarInfo(calendar, owners[calendar.RemoteCalendarId]))
            .ToList();
    }

    private async Task<T> CallProviderAsync<T>(
        MailAccount account,
        Func<IProviderAvailabilitySynchronizer, CancellationToken, Task<T>> call,
        T fallback,
        CancellationToken cancellationToken)
    {
        if (!account.IsCalendarAccessGranted || account.GetEffectiveCalendarIntegrationSource() == AccountIntegrationSource.Local)
            return fallback;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(LookupTimeout);

        try
        {
            var synchronizer = await synchronizerFactory.GetAccountSynchronizerAsync(account.Id).WaitAsync(timeout.Token).ConfigureAwait(false);

            return synchronizer is IProviderAvailabilitySynchronizer availabilitySynchronizer
                ? await call(availabilitySynchronizer, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false)
                : fallback;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Information("Availability for account {AccountId} could not be read: {ErrorType} {Message}", account.Id, ex.GetType().Name, ex.Message);
            return fallback;
        }
    }
}
