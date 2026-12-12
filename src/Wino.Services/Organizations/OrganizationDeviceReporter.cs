#nullable enable
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Services.Organizations;

/// <summary>
/// Tells the organization what this installation runs: platform, version, the policy revision it applied, whether app
/// lock is set and how many mail accounts are outside the allowed domains. Never addresses, names or mail. Best
/// effort: a failed report is logged and the next refresh tries again.
/// </summary>
public sealed class OrganizationDeviceReporter
{
    private const string InstallationIdKey = "OrganizationInstallationId";
    private static readonly TimeSpan ResendAfter = TimeSpan.FromHours(24);

    private readonly IWinoAccountApiClient _apiClient;
    private readonly IConfigurationService _configuration;
    private readonly IAppMetadataService _appMetadata;
    private readonly IMessenger _messenger;

    // Resolved per report: the account and app lock services sit above the organization services in the graph.
    private readonly IServiceProvider _services;
    private readonly ILogger _logger = Log.ForContext<OrganizationDeviceReporter>();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string _lastReportHash = string.Empty;
    private DateTimeOffset _lastReportUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _rateLimitedUntilUtc = DateTimeOffset.MinValue;

    public OrganizationDeviceReporter(
        IWinoAccountApiClient apiClient,
        IConfigurationService configuration,
        IAppMetadataService appMetadata,
        IServiceProvider services,
        IMessenger messenger)
    {
        _messenger = messenger;
        _apiClient = apiClient;
        _configuration = configuration;
        _appMetadata = appMetadata;
        _services = services;
    }

    public async Task ReportIfNeededAsync(OrganizationState state, CancellationToken cancellationToken = default)
    {
        if (!state.IsActive)
            return;

        // A Wino Team has no device compliance: the API stores nothing, so nothing is built or sent.
        if (!state.HasFeature(OrganizationFeatures.DeviceCompliance))
        {
            LastStatus = null;
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (DateTimeOffset.UtcNow < _rateLimitedUntilUtc)
                return;

            var request = await BuildRequestAsync(state).ConfigureAwait(false);
            var hash = Hash(state, request);
            if (hash == _lastReportHash && DateTimeOffset.UtcNow - _lastReportUtc < ResendAfter)
                return;

            var result = await _apiClient.PostOrganizationDeviceReportAsync(request, cancellationToken).ConfigureAwait(false);
            if (result == OrganizationDeviceReportResult.RateLimited)
            {
                // The API caps reports per member per day. Hold every report back for a day instead of asking
                // again on every refresh or change; nothing is shown to the user.
                _rateLimitedUntilUtc = DateTimeOffset.UtcNow + ResendAfter;
                _logger.Information("[Organization] The device report was rate limited; reports are held for 24 hours.");
                return;
            }

            if (result != OrganizationDeviceReportResult.Accepted)
            {
                _logger.Warning("[Organization] The device report was not accepted.");
                return;
            }

            _lastReportHash = hash;
            _lastReportUtc = DateTimeOffset.UtcNow;
            LastStatus = new OrganizationDeviceStatus(
                request.Platform ?? string.Empty,
                request.AppVersion ?? string.Empty,
                request.AppLock ?? OrganizationDeviceAppLock.Unsupported,
                request.DisallowedAccountCount,
                _lastReportUtc);
            _messenger.Send(new OrganizationDeviceReportedMessage(LastStatus));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Warning(ex, "[Organization] The device report failed.");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The last report the API accepted; null until one was, and again after sign-out.</summary>
    public OrganizationDeviceStatus? LastStatus { get; private set; }

    public void Reset()
    {
        _lastReportHash = string.Empty;
        _lastReportUtc = DateTimeOffset.MinValue;
        _rateLimitedUntilUtc = DateTimeOffset.MinValue;
        LastStatus = null;
    }

    private async Task<OrganizationDeviceReportRequest> BuildRequestAsync(OrganizationState state)
    {
        var appLock = _services.GetService<IAppLockService>();
        var appLockState = appLock is null || !appLock.IsSupported
            ? OrganizationDeviceAppLock.Unsupported
            : appLock.IsEnabled ? OrganizationDeviceAppLock.Enabled : OrganizationDeviceAppLock.NotSet;

        var disallowed = 0;
        if (state.RestrictAccountDomains && _services.GetService<IAccountService>() is { } accountService)
        {
            var accounts = await accountService.GetAccountsAsync().ConfigureAwait(false);
            disallowed = accounts.Count(account => !state.IsAccountAddressAllowed(account.Address));
        }

        return new OrganizationDeviceReportRequest
        {
            InstallationId = GetInstallationId(),
            Platform = Safe(() => _appMetadata.PlatformDisplayName.ToLowerInvariant()),
            AppVersion = Safe(() => _appMetadata.AppVersion),
            AppliedRevision = state.Revision,
            AppLock = appLockState,
            DisallowedAccountCount = disallowed
        };
    }

    private Guid GetInstallationId()
    {
        var stored = _configuration.Get<string>(InstallationIdKey, string.Empty);
        if (Guid.TryParse(stored, out var id))
            return id;

        id = Guid.NewGuid();
        _configuration.Set(InstallationIdKey, id.ToString("D"));
        return id;
    }

    private static string Safe(Func<string> read)
    {
        try
        {
            return read() ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static string Hash(OrganizationState state, OrganizationDeviceReportRequest request)
    {
        var text = string.Join('|', state.Organization?.Id.ToString("N"), request.InstallationId.ToString("N"), request.Platform,
            request.AppVersion, request.AppliedRevision, request.AppLock, request.DisallowedAccountCount);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
