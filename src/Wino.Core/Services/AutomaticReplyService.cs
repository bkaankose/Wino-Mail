#nullable enable
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.AutomaticReplies;
using Wino.Services.Interfaces;
using Wino.Services.Logging;

namespace Wino.Core.Services;

/// <summary>
/// Calls the account synchronizer directly, like provider mail filters: the automatic reply is not a stored entity, so
/// it never enters the request pipeline, and nothing changes in Wino before the server answered.
/// </summary>
public sealed class AutomaticReplyService(
    ISynchronizerFactory synchronizerFactory,
    IAccountService accountService,
    IAccountProviderFeatureService featureService,
    IProviderFeatureAuthorizationService featureAuthorizationService,
    IMailProviderRegistry providers,
    IMessenger messenger) : IAutomaticReplyService
{
    private static readonly TimeSpan RefreshFailureLogWindow = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<Guid, AutomaticReplySettings> _cache = new();
    private readonly ThrottledLog _refreshFailureLog = new(RefreshFailureLogWindow);
    private readonly ILogger _logger = Log.ForContext<AutomaticReplyService>();

    public async Task<AutomaticReplyAvailability> GetAvailabilityAsync(MailAccount account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        var traits = providers.GetTraits(account);

        if (!string.IsNullOrWhiteSpace(traits.AutomaticRepliesWebSettingsUri))
            return AutomaticReplyAvailability.ManagedOnWeb;

        if (!traits.SupportsAutomaticReplies || !account.IsMailAccessGranted)
            return AutomaticReplyAvailability.NotSupported;

        if (traits.AutomaticRepliesRequiredFeature is not { } requiredFeature)
            return AutomaticReplyAvailability.Available;

        var feature = await featureService.GetFeatureAsync(account.Id, requiredFeature, cancellationToken).ConfigureAwait(false);

        return feature?.AuthorizationState switch
        {
            null => AutomaticReplyAvailability.NeedsPermission,
            ProviderFeatureAuthorizationState.ReauthorizationRequired => AutomaticReplyAvailability.ReauthorizationRequired,
            _ => AutomaticReplyAvailability.Available
        };
    }

    public Task RequestPermissionAsync(MailAccount account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);

        return providers.GetTraits(account).AutomaticRepliesRequiredFeature is { } requiredFeature
            ? featureAuthorizationService.EnableAsync(account.Id, requiredFeature, cancellationToken)
            : Task.CompletedTask;
    }

    public async Task<AutomaticReplySettings> GetAsync(MailAccount account, CancellationToken cancellationToken = default)
    {
        var synchronizer = await GetSynchronizerAsync(account, cancellationToken).ConfigureAwait(false);
        var settings = await ExecuteAsync(account, () => synchronizer.GetAutomaticRepliesAsync(cancellationToken)).ConfigureAwait(false);

        UpdateCache(account.Id, settings);
        return settings;
    }

    public async Task<AutomaticReplySettings> SaveAsync(MailAccount account, AutomaticReplyUpdate update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);

        if (update.Status == AutomaticReplyStatus.Scheduled && (update.ScheduledStartUtc is null || update.ScheduledEndUtc is null))
            throw new ArgumentException("A scheduled automatic reply needs a start and an end.", nameof(update));

        var synchronizer = await GetSynchronizerAsync(account, cancellationToken).ConfigureAwait(false);
        var settings = await ExecuteAsync(account, () => synchronizer.SetAutomaticRepliesAsync(update, cancellationToken)).ConfigureAwait(false);

        UpdateCache(account.Id, settings);
        return settings;
    }

    public Task<AutomaticReplySettings> TurnOffAsync(MailAccount account, CancellationToken cancellationToken = default)
        => SaveAsync(account, new AutomaticReplyUpdate(AutomaticReplyStatus.Disabled), cancellationToken);

    public bool TryGetCachedSettings(Guid accountId, out AutomaticReplySettings? settings)
    {
        var found = _cache.TryGetValue(accountId, out var cached);
        settings = cached;
        return found;
    }

    public async Task RefreshCachedStateAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        try
        {
            var account = await accountService.GetAccountAsync(accountId).ConfigureAwait(false);
            if (account == null)
            {
                RemoveFromCache(accountId);
                return;
            }

            if (await GetAvailabilityAsync(account, cancellationToken).ConfigureAwait(false) != AutomaticReplyAvailability.Available)
            {
                RemoveFromCache(accountId);
                return;
            }

            await GetAsync(account, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (_refreshFailureLog.ShouldWrite(accountId.ToString("N", CultureInfo.InvariantCulture), out var suppressed))
                _logger.Warning("Automatic replies of account {AccountId} could not be refreshed ({Suppressed} more since last line): {Message}", accountId, suppressed, ex.Message);
        }
    }

    public Uri? GetWebSettingsUri(MailAccount account)
    {
        var format = providers.GetTraits(account).AutomaticRepliesWebSettingsUri;
        if (string.IsNullOrWhiteSpace(format))
            return null;

        var address = Uri.EscapeDataString(account.Address ?? string.Empty);
        return Uri.TryCreate(string.Format(CultureInfo.InvariantCulture, format, address), UriKind.Absolute, out var uri) ? uri : null;
    }

    private async Task<IProviderAutomaticReplySynchronizer> GetSynchronizerAsync(MailAccount account, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);

        var availability = await GetAvailabilityAsync(account, cancellationToken).ConfigureAwait(false);
        if (availability != AutomaticReplyAvailability.Available)
            throw new InvalidOperationException($"Automatic replies are not available for this account ({availability}).");

        var synchronizer = await synchronizerFactory.GetAccountSynchronizerAsync(account.Id).ConfigureAwait(false);
        return synchronizer as IProviderAutomaticReplySynchronizer
            ?? throw new NotSupportedException("The account synchronizer does not support automatic replies.");
    }

    private async Task<AutomaticReplySettings> ExecuteAsync(MailAccount account, Func<Task<AutomaticReplySettings>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (Exception ex) when (ProviderAuthorizationFailure.Is(providers, account, ex))
        {
            if (providers.GetTraits(account).AutomaticRepliesRequiredFeature is { } requiredFeature)
            {
                await featureAuthorizationService
                    .MarkReauthorizationRequiredAsync(account.Id, requiredFeature)
                    .ConfigureAwait(false);
            }

            RemoveFromCache(account.Id);
            throw;
        }
    }

    private void UpdateCache(Guid accountId, AutomaticReplySettings settings)
    {
        var previous = _cache.TryGetValue(accountId, out var cached) ? cached : null;
        _cache[accountId] = settings;

        if (previous != settings)
            messenger.Send(new AutomaticReplyStateChanged(accountId));
    }

    private void RemoveFromCache(Guid accountId)
    {
        if (_cache.TryRemove(accountId, out _))
            messenger.Send(new AutomaticReplyStateChanged(accountId));
    }
}
