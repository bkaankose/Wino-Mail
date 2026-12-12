#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Services.Organizations;

/// <summary>
/// Reads the Wino Business state on sign-in, when the shell asks and when the Business page opens, then applies it:
/// the policy holder, the company signature rows and <see cref="OrganizationStateChangedMessage"/>. A failed refresh
/// keeps the cached state, so policies never lapse because the API was unreachable. Inert on heads without
/// <see cref="IPlatformCapabilities.OrganizationSettings"/>.
/// </summary>
public sealed class WinoOrganizationService :
    IWinoOrganizationService,
    IRecipient<WinoAccountSignedInMessage>,
    IRecipient<WinoAccountSignedOutMessage>,
    IRecipient<WinoAccountProfileUpdatedMessage>,
    IRecipient<AccountCreatedMessage>,
    IRecipient<AccountRemovedMessage>,
    IDisposable
{
    private readonly OrganizationPolicyProvider _holder;
    private readonly IWinoAccountApiClient _apiClient;
    private readonly IWinoAccountSessionService _sessions;
    private readonly CompanySignatureSynchronizer _signatures;
    private readonly OrganizationTemplateSynchronizer _templates;
    private readonly OrganizationDirectory _directory;
    private readonly OrganizationDeviceReporter _reporter;
    private readonly OrganizationOffboardingStore _offboarding;
    private readonly IAppMetadataService _appMetadata;
    private readonly IMessenger _messenger;
    private readonly IServiceProvider? _services;
    private readonly bool _isEnabled;
    private IAppLockService? _appLock;
    private readonly ILogger _logger = Log.ForContext<WinoOrganizationService>();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private DateTimeOffset _lastSuccessUtc = DateTimeOffset.MinValue;
    private Task<OrganizationState>? _running;

    public WinoOrganizationService(
        OrganizationPolicyProvider holder,
        IWinoAccountApiClient apiClient,
        IWinoAccountSessionService sessions,
        CompanySignatureSynchronizer signatures,
        OrganizationTemplateSynchronizer templates,
        IAppMetadataService appMetadata,
        IPlatformCapabilities capabilities,
        IMessenger messenger,
        OrganizationDirectory directory,
        OrganizationDeviceReporter reporter,
        OrganizationOffboardingStore offboarding,
        IServiceProvider? services = null)
    {
        _services = services;
        _offboarding = offboarding;
        _directory = directory;
        _reporter = reporter;
        _templates = templates;
        _appMetadata = appMetadata;
        _holder = holder;
        _apiClient = apiClient;
        _sessions = sessions;
        _signatures = signatures;
        _messenger = messenger;
        _isEnabled = capabilities.OrganizationSettings;

        if (_isEnabled)
        {
            _messenger.Register<WinoAccountSignedInMessage>(this);
            _messenger.Register<WinoAccountSignedOutMessage>(this);
            _messenger.Register<WinoAccountProfileUpdatedMessage>(this);
            _messenger.Register<AccountCreatedMessage>(this);
            _messenger.Register<AccountRemovedMessage>(this);
        }
    }

    public OrganizationState Current => _holder.Current;

    public bool LastRefreshFailed { get; private set; }

    public DateTimeOffset? LastRefreshedUtc => _lastSuccessUtc == DateTimeOffset.MinValue ? null : _lastSuccessUtc;

    public OrganizationDeviceStatus? DeviceStatus => _reporter.LastStatus;

    public OrganizationPolicyChange? PendingPolicyChange { get; private set; }

    public void MarkPolicyChangeShown()
    {
        PendingPolicyChange = null;
        _policyChangeBaseline = null;
    }

    public OrganizationPolicyChange? LastPolicyChange { get; private set; }

    private bool _isOverdueInvoiceNoticeShown;

    public bool IsOverdueInvoiceNoticeDue => Current.OverdueInvoice is not null && !_isOverdueInvoiceNoticeShown;

    public void MarkOverdueInvoiceNoticeShown() => _isOverdueInvoiceNoticeShown = true;

    private Dictionary<string, bool>? _policyChangeBaseline;

    public Uri ManagementUri => ResolveWebsiteUri();

    /// <summary>The notice belongs to the Wino Account that left; another account signed in on this PC never sees it.</summary>
    public OrganizationOffboardingNotice? Offboarding
        => _isEnabled && _offboarding.Current is { } notice && notice.WinoAccountId == Current.WinoAccountId ? notice : null;

    public void DismissOffboarding()
    {
        if (_offboarding.Current is null)
            return;

        _offboarding.Set(null);
        _messenger.Send(new OrganizationStateChangedMessage(Current));
    }

    public void MarkOffboardingShown()
    {
        if (_offboarding.Current is not { IsShownInShell: false } notice)
            return;

        notice.IsShownInShell = true;
        _offboarding.Set(notice);
    }

    public Task<OrganizationState> RefreshAsync(bool force, CancellationToken cancellationToken = default)
    {
        if (!_isEnabled)
            return Task.FromResult(Current);

        var running = Volatile.Read(ref _running);
        if (!force && running is { IsCompleted: false })
            return running;

        var task = RefreshCoreAsync(cancellationToken);
        Volatile.Write(ref _running, task);
        return task;
    }

    public Task RefreshIfStaleAsync(TimeSpan maxAge, CancellationToken cancellationToken = default)
        => _isEnabled && DateTimeOffset.UtcNow - _lastSuccessUtc > maxAge
            ? RefreshAsync(false, cancellationToken)
            : Task.CompletedTask;

    public async Task<OrganizationJoinResult> JoinAsync(CancellationToken cancellationToken = default)
    {
        var envelope = await _apiClient.JoinOrganizationAsync(cancellationToken).ConfigureAwait(false);
        if (!envelope.IsSuccess)
            return JoinFailure(envelope.ErrorCode, envelope.Message, "join");

        var state = await RefreshAsync(force: true, cancellationToken).ConfigureAwait(false);
        return OrganizationJoinResult.Success(state, envelope.Result?.Status);
    }

    public async Task<OrganizationJoinResult> CancelJoinRequestAsync(CancellationToken cancellationToken = default)
    {
        var envelope = await _apiClient.CancelOrganizationJoinRequestAsync(cancellationToken).ConfigureAwait(false);
        if (!envelope.IsSuccess)
            return JoinFailure(envelope.ErrorCode, envelope.Message, "cancel the join request");

        return OrganizationJoinResult.Success(await RefreshAsync(force: true, cancellationToken).ConfigureAwait(false));
    }

    public async Task<OrganizationJoinResult> AcceptInviteAsync(Guid inviteId, CancellationToken cancellationToken = default)
    {
        var envelope = await _apiClient.AcceptOrganizationInviteAsync(inviteId, cancellationToken).ConfigureAwait(false);
        if (!envelope.IsSuccess)
            return JoinFailure(envelope.ErrorCode, envelope.Message, "accept the invitation");

        return OrganizationJoinResult.Success(await RefreshAsync(force: true, cancellationToken).ConfigureAwait(false));
    }

    private OrganizationJoinResult JoinFailure(string? errorCode, string? message, string action)
    {
        _logger.Warning("[Organization] Could not {Action}: {Error}.", action, errorCode ?? "no result");
        return OrganizationJoinResult.Failure(Current, errorCode, message);
    }

    public async Task<int> ApplyCompanySignatureToAllAccountsAsync(CancellationToken cancellationToken = default)
    {
        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Current.CompanySignatureHtml is null)
                return 0;

            await _signatures.SyncAsync(Current, cancellationToken).ConfigureAwait(false);
            return await _signatures.ApplyToAllAccountsAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task<OrganizationState> RefreshCoreAsync(CancellationToken cancellationToken)
    {
        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                var session = await _sessions.CaptureAsync(cancellationToken).ConfigureAwait(false);
                if (session is null)
                {
                    await ApplyAsync(OrganizationState.None, cancellationToken).ConfigureAwait(false);
                    LastRefreshFailed = false;
                    return Current;
                }

                var envelope = await _apiClient.GetOrganizationStateAsync(ClientDescriptor, cancellationToken).ConfigureAwait(false);
                if (!envelope.IsSuccess || envelope.Result is null)
                {
                    LastRefreshFailed = true;
                    _logger.Warning("[Organization] Refresh failed: {Error}.", envelope.ErrorCode ?? "no result");
                    return Current;
                }

                if (!await _sessions.IsCurrentAsync(session, cancellationToken).ConfigureAwait(false))
                    return Current;

                LastRefreshFailed = false;
                _lastSuccessUtc = DateTimeOffset.UtcNow;
                await ApplyAsync(new OrganizationState(session.AccountId, envelope.Result), cancellationToken).ConfigureAwait(false);

                // Reads and writes that failed earlier, and accounts restored since, are covered here; each step is a
                // no-op when nothing changed.
                await SyncSignaturesCoreSafelyAsync(Current, cancellationToken).ConfigureAwait(false);
                await SyncTemplatesSafelyAsync(Current, cancellationToken).ConfigureAwait(false);
                await SyncDirectorySafelyAsync(Current, cancellationToken).ConfigureAwait(false);
                EnsureAppLockSubscription();
                await _reporter.ReportIfNeededAsync(Current, cancellationToken).ConfigureAwait(false);
                return Current;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LastRefreshFailed = true;
                _logger.Warning(ex, "[Organization] Refresh failed.");
                return Current;
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task ApplyAsync(OrganizationState state, CancellationToken cancellationToken)
    {
        var previous = _holder.Current;
        if (!_holder.Update(state))
            return;

        _logger.Information("[Organization] State changed: member {Member}, active {Active}, role {Role}, revision {Revision}.",
            state.IsMember, state.IsActive, state.Role, state.Revision);

        UpdateOffboarding(previous, state);
        UpdatePolicyChange(previous, state);
        if (state.OverdueInvoice is null)
            _isOverdueInvoiceNoticeShown = false;

        if (previous.CompanySignatureHtml != state.CompanySignatureHtml || previous.SignatureIsDefault != state.SignatureIsDefault)
        {
            await SyncSignaturesCoreSafelyAsync(state, cancellationToken).ConfigureAwait(false);

            if (previous.SignatureIsDefault && !state.SignatureIsDefault && state.CompanySignatureHtml is not null)
            {
                try
                {
                    await _signatures.RestorePreviousChoicesAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.Warning(ex, "[Organization] The accounts' own signature choices could not be restored.");
                }
            }
        }

        await SyncTemplatesSafelyAsync(state, cancellationToken).ConfigureAwait(false);

        _messenger.Send(new OrganizationStateChangedMessage(state));
        if (previous.HasPro != state.HasPro || previous.HasUnlimitedAccounts != state.HasUnlimitedAccounts || previous.WinoAccountId != state.WinoAccountId)
            _messenger.Send(new ProEntitlementChanged());
    }

    /// <summary>
    /// Counts managed switches that changed while the same Wino Account stayed in the same active organization. Joining,
    /// leaving, signing in and a canceled subscription are not policy changes and clear any pending count.
    /// </summary>
    private void UpdatePolicyChange(OrganizationState previous, OrganizationState state)
    {
        if (!previous.IsActive
            || !state.IsActive
            || previous.WinoAccountId is null
            || previous.WinoAccountId != state.WinoAccountId
            || previous.Organization?.Id != state.Organization?.Id)
        {
            PendingPolicyChange = null;
            LastPolicyChange = null;
            _policyChangeBaseline = null;
            return;
        }

        var after = state.ManagedSettings();
        if (previous.ManagedSettings().SequenceEqual(after))
            return;

        // Compared with the values the member last saw, so a setting turned on and off again before the notice shows
        // is not listed.
        _policyChangeBaseline ??= previous.ManagedSettings().ToDictionary(setting => setting.Key, setting => setting.IsOn);

        var turnedOn = new List<string>();
        var turnedOff = new List<string>();
        foreach (var setting in after)
        {
            if (!_policyChangeBaseline.TryGetValue(setting.Key, out var before) || before == setting.IsOn)
                continue;

            (setting.IsOn ? turnedOn : turnedOff).Add(setting.Key);
        }

        if (turnedOn.Count == 0 && turnedOff.Count == 0)
        {
            PendingPolicyChange = null;
            LastPolicyChange = null;
            _policyChangeBaseline = null;
            return;
        }

        PendingPolicyChange = new OrganizationPolicyChange(
            state.OrganizationName,
            turnedOn.Count,
            turnedOff.Count,
            turnedOn,
            turnedOff,
            DateTimeOffset.Now);
        LastPolicyChange = PendingPolicyChange;
    }

    /// <summary>
    /// A notice is recorded only when the same Wino Account stops being a member. Sign-out applies a state without an
    /// account, and a canceled subscription keeps the membership, so neither is mistaken for leaving.
    /// </summary>
    private void UpdateOffboarding(OrganizationState previous, OrganizationState state)
    {
        try
        {
            if (state.WinoAccountId is { } accountId && _offboarding.Current is { } existing && existing.WinoAccountId != accountId)
            {
                _offboarding.Set(null);
                return;
            }

            if (state.IsMember && state.Organization is not null && _offboarding.Current?.OrganizationId == state.Organization.Id)
            {
                _offboarding.Set(null);
                return;
            }

            if (!previous.IsMember || state.IsMember || previous.Organization is null
                || state.WinoAccountId is null || state.WinoAccountId != previous.WinoAccountId)
                return;

            _offboarding.Set(new OrganizationOffboardingNotice
            {
                OrganizationId = previous.Organization.Id,
                OrganizationName = previous.OrganizationName,
                Domains = [.. previous.Payload?.Policies?.InternalDomains ?? []],
                WinoAccountId = state.WinoAccountId.Value,
                DetectedUtc = DateTimeOffset.UtcNow
            });

            _logger.Information("[Organization] This Wino Account left {Organization}; offering to remove its accounts.", previous.OrganizationName);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[Organization] The offboarding notice could not be updated.");
        }
    }

    /// <summary>Caller holds <see cref="_refreshGate"/>.</summary>
    private async Task SyncSignaturesCoreSafelyAsync(OrganizationState state, CancellationToken cancellationToken)
    {
        try
        {
            await _signatures.SyncAsync(state, cancellationToken).ConfigureAwait(false);
            if (state.SignatureIsDefault)
                await _signatures.ApplyToAllAccountsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Warning(ex, "[Organization] The company signature could not be synchronized.");
        }
    }

    private async Task SyncTemplatesSafelyAsync(OrganizationState state, CancellationToken cancellationToken)
    {
        try
        {
            await _templates.SyncAsync(state, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Warning(ex, "[Organization] Shared templates could not be synchronized.");
        }
    }

    private async Task SyncDirectorySafelyAsync(OrganizationState state, CancellationToken cancellationToken)
    {
        try
        {
            await _directory.SyncAsync(state, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Warning(ex, "[Organization] The company directory could not be synchronized.");
        }
    }

    public void Receive(WinoAccountSignedInMessage message) => _ = RefreshAsync(force: true);

    public void Receive(WinoAccountSignedOutMessage message) => _ = ClearAsync();

    public void Receive(WinoAccountProfileUpdatedMessage message) => _ = RefreshAsync(force: false);

    public void Receive(AccountCreatedMessage message)
    {
        if (Current.CompanySignatureHtml is not null)
            _ = SyncSignaturesSafelyAsync();

        if (Current.RestrictAccountDomains)
            _ = _reporter.ReportIfNeededAsync(Current);
    }

    public void Receive(AccountRemovedMessage message)
    {
        if (Current.RestrictAccountDomains)
            _ = _reporter.ReportIfNeededAsync(Current);
    }

    /// <summary>
    /// Hooks app lock changes once the first refresh ran: the app lock service sits above the organization services in
    /// the graph, so it is resolved late. A changed lock is reported at once so "needs attention" clears without waiting.
    /// </summary>
    private void EnsureAppLockSubscription()
    {
        if (_appLock is not null || _services is null)
            return;

        if (_services.GetService(typeof(IAppLockService)) is not IAppLockService appLock)
            return;

        _appLock = appLock;
        appLock.StateChanged += OnAppLockStateChanged;
    }

    private void OnAppLockStateChanged(object? sender, EventArgs e)
    {
        if (Current.IsActive)
            _ = _reporter.ReportIfNeededAsync(Current);
    }

    private async Task SyncSignaturesSafelyAsync()
    {
        try
        {
            await _refreshGate.WaitAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            await SyncSignaturesCoreSafelyAsync(Current, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task ClearAsync()
    {
        await _refreshGate.WaitAsync().ConfigureAwait(false);
        try
        {
            _lastSuccessUtc = DateTimeOffset.MinValue;
            LastRefreshFailed = false;
            _directory.Clear();
            _reporter.Reset();
            await ApplyAsync(OrganizationState.None, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "[Organization] Clearing the organization state failed.");
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private string ClientDescriptor
    {
        get
        {
            try
            {
                return $"{_appMetadata.PlatformDisplayName.ToLowerInvariant()}/{_appMetadata.AppVersion}";
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }
    }

    /// <summary>
    /// The production website, except in a Debug build started with <c>WINO_WEB_URL</c> naming a website on this machine.
    /// </summary>
    private static Uri ResolveWebsiteUri()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("WINO_WEB_URL") is { Length: > 0 } local
            && Uri.TryCreate(local, UriKind.Absolute, out var uri) && uri.IsLoopback)
            return new Uri(new Uri(uri.GetLeftPart(UriPartial.Authority) + "/"), "business");
#endif
        return new Uri(AppUrls.Business);
    }

    public void Dispose()
    {
        if (_appLock is not null)
            _appLock.StateChanged -= OnAppLockStateChanged;

        _messenger.UnregisterAll(this);
        _refreshGate.Dispose();
    }
}
