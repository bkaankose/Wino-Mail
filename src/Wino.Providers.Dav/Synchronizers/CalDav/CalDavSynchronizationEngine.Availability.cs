#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Calendar.Scheduling;
using Wino.Services;

namespace Wino.Providers.Dav.Synchronizers.CalDav;

/// <summary>
/// Free and busy times of other people, asked from the server on demand. Discovery recorded where the scheduling
/// outbox is and who owns each calendar; the answers are never stored.
/// </summary>
public sealed partial class CalDavSynchronizationEngine
{
    public async Task<IReadOnlyList<PersonAvailability>> GetAvailabilityAsync(
        MailAccount account,
        IReadOnlyList<string> addresses,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        var state = await _stateStore.GetAsync(account.Id, cancellationToken).ConfigureAwait(false);
        var organizer = ResolveOrganizerAddress(state, account);

        if (string.IsNullOrWhiteSpace(state.ScheduleOutboxHref) || organizer.Length == 0)
            return [.. addresses.Select(PersonAvailability.NotAvailable)];

        var connection = await CalDavConnection.CreateRequiredSettingsAsync(account, _autoDiscoveryService, _davEndpoints, cancellationToken, _oauthAuthenticationProvider).ConfigureAwait(false);

        return await _client
            .RequestFreeBusyAsync(connection, state.ScheduleOutboxHref, organizer, addresses, start, end, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetSharedCalendarOwnersAsync(MailAccount account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var state = await _stateStore.GetAsync(account.Id, cancellationToken).ConfigureAwait(false);
        var ownPrincipal = NormalizePrincipalPath(state.PrincipalHref);

        // Remote calendar id to the owner's principal, which can be empty.
        var principals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var calendar in state.Calendars.Values)
        {
            var owner = NormalizePrincipalPath(calendar.OwnerHref);
            if (ownPrincipal.Length > 0 && owner.Length > 0 && !string.Equals(owner, ownPrincipal, StringComparison.OrdinalIgnoreCase))
                principals[calendar.RemoteCalendarId] = calendar.OwnerHref;
        }

        var connection = await CalDavConnection.CreateRequiredSettingsAsync(account, _autoDiscoveryService, _davEndpoints, cancellationToken, _oauthAuthenticationProvider).ConfigureAwait(false);

        try
        {
            foreach (var (calendarId, principal) in await _client.GetSharedCalendarPrincipalsAsync(connection, state.CalendarHomeHrefs, cancellationToken).ConfigureAwait(false))
                principals.TryAdd(calendarId, principal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Debug("Shared CalDAV calendars could not be listed: {Message}", ex.Message);
        }

        foreach (var calendars in principals.GroupBy(pair => pair.Value, StringComparer.Ordinal))
        {
            var address = calendars.Key.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                ? CalDavUserIdentity.ExtractEmail(calendars.Key)
                : string.Empty;

            if (address.Length == 0 && calendars.Key.Length > 0)
            {
                try
                {
                    address = await _client.GetPrincipalMailAddressAsync(connection, ToPrincipalHref(calendars.Key), cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Many servers hide other principals. The calendar is still shared, only its owner stays unknown.
                    Logger.Debug("The owner of a shared CalDAV calendar could not be read: {Message}", ex.Message);
                }
            }

            foreach (var (calendarId, _) in calendars)
                owners[calendarId] = address;
        }

        return owners;
    }

    private static string ToPrincipalHref(string href) => href.EndsWith('/') ? href : href + "/";

    private static string ResolveOrganizerAddress(CalDavAccountState state, MailAccount account)
        => CalDavUserIdentity.Resolve(state.CalendarUserAddresses, account.Address).OrganizerAddress;

    private static string NormalizePrincipalPath(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
            return string.Empty;

        var path = Uri.TryCreate(href, UriKind.Absolute, out var uri) && uri.Scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? uri.AbsolutePath
            : href;

        return Uri.UnescapeDataString(path).TrimEnd('/');
    }
}
