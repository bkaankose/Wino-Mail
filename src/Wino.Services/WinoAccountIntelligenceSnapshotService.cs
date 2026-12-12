#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Contracts.Intelligence;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Services;

public sealed class WinoAccountIntelligenceSnapshotService :
    IWinoAccountIntelligenceSnapshotService,
    IRecipient<WinoAccountSignedInMessage>,
    IRecipient<WinoAccountSignedOutMessage>,
    IRecipient<WinoAccountProfileUpdatedMessage>,
    IRecipient<WinoIntelligenceEntitlementChanged>,
    IDisposable
{
    private readonly IWinoBillingService billingService;
    private readonly IWinoAccountApiClient apiClient;
    private readonly IMailIntelligenceStore localStore;
    private readonly IWinoAccountSessionService sessions;
    private readonly IMessenger _messenger;
    private readonly IOrganizationPolicyProvider _organizationPolicy;
    private readonly ConcurrentDictionary<(Guid, long), Lazy<Task<WinoAccountIntelligenceRefreshResult?>>> _refreshes = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly SemaphoreSlim _entitlementRefreshLock = new(1, 1);
    private WinoIntelligenceEntitlementSnapshot _currentEntitlement =
        WinoIntelligenceEntitlementSnapshot.SignedOut(DateTimeOffset.UtcNow);
    private OrganizationLimitReport? _organizationLimit;
    private SeatState? _lastSeat;

    public WinoAccountIntelligenceSnapshotService(
        IWinoBillingService billingService,
        IWinoAccountApiClient apiClient,
        IMailIntelligenceStore localStore,
        IWinoAccountSessionService sessions,
        IMessenger messenger,
        IOrganizationPolicyProvider organizationPolicy)
    {
        this.billingService = billingService;
        this.apiClient = apiClient;
        this.localStore = localStore;
        this.sessions = sessions;
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _messenger.Register<WinoAccountSignedInMessage>(this);
        _messenger.Register<WinoAccountSignedOutMessage>(this);
        _messenger.Register<WinoAccountProfileUpdatedMessage>(this);
        _messenger.Register<WinoIntelligenceEntitlementChanged>(this);
        _organizationPolicy = organizationPolicy;
        _lastSeat = SeatOf(_organizationPolicy.Current);
        _organizationPolicy.Changed += OrganizationPolicyChanged;
    }

    private void OrganizationPolicyChanged(object? sender, EventArgs e)
    {
        // The plan or the allowance window may have changed; the next refusal names the reason again.
        Volatile.Write(ref _organizationLimit, null);

        // A seat turned on or off changes the billing status the API answers: the cached one would still describe the old seat.
        var seat = SeatOf(_organizationPolicy.Current);
        if (Interlocked.Exchange(ref _lastSeat, seat) != seat)
            _ = RefreshEntitlementAsync();
        else
            _ = GetEntitlementAsync();
    }

    private static SeatState? SeatOf(OrganizationState state)
        => state.Intelligence is { } seat ? new SeatState(seat.Provided) : null;

    private sealed record SeatState(bool Provided);

    public void ReportOrganizationLimit(string? reason)
    {
        // The used-up monthly allowance is the only limit an organization seat has; a refusal from an API that names no
        // reason means it too.
        Volatile.Write(ref _organizationLimit, new OrganizationLimitReport(reason ?? OrganizationAiLimitReasons.AllowanceUsed, DateTimeOffset.UtcNow));

        _ = RefreshEntitlementAsync();
    }

    /// <summary>A reason reported before the period the usage belongs to started is stale.</summary>
    private void ForgetEarlierPeriodLimit(AiUsageStatusDto? usage)
    {
        var limit = Volatile.Read(ref _organizationLimit);
        if (limit is not null && usage?.CurrentPeriodStartUtc > limit.ReportedAtUtc)
            Interlocked.CompareExchange(ref _organizationLimit, null, limit);
    }

    private WinoIntelligenceEntitlementSnapshot WithOrganizationLimit(WinoIntelligenceEntitlementSnapshot snapshot)
        => snapshot with
        {
            OrganizationLimitReason = snapshot.IsProvidedByOrganization ? Volatile.Read(ref _organizationLimit)?.Reason : null,
        };

    private sealed record OrganizationLimitReport(string Reason, DateTimeOffset ReportedAtUtc);

    /// <summary>
    /// An organization that turned AI off hides Intelligence at once, before the next billing status (which the API
    /// already answers without access) arrives. Never authoritative: a cached policy must not remove the device result key.
    /// </summary>
    private WinoIntelligenceEntitlementSnapshot ApplyOrganizationPolicy(WinoIntelligenceEntitlementSnapshot snapshot)
        => _organizationPolicy.Current.IsAiDisabled && snapshot.State is not WinoIntelligenceEntitlementState.SignedOut
            ? snapshot with { State = WinoIntelligenceEntitlementState.NoSubscription, IsAuthoritative = false }
            : snapshot;

    #region Entitlement

    public WinoIntelligenceEntitlementSnapshot CurrentEntitlement => Volatile.Read(ref _currentEntitlement);

    public async Task<WinoIntelligenceEntitlementSnapshot> GetEntitlementAsync(CancellationToken cancellationToken = default)
    {
        var session = await sessions.CaptureAsync(cancellationToken).ConfigureAwait(false);
        if (session is null)
            return SetCurrentEntitlement(WinoIntelligenceEntitlementSnapshot.SignedOut(DateTimeOffset.UtcNow));

        var cached = await GetCachedAsync(session.AccountId, cancellationToken).ConfigureAwait(false);
        ForgetEarlierPeriodLimit(cached?.Usage);
        var evaluated = ApplyOrganizationPolicy(WinoIntelligenceEntitlementSnapshot.Evaluate(
            session.AccountId, cached?.Billing, cached?.Usage, DateTimeOffset.UtcNow, isFreshBilling: false,
            cached?.BillingUpdatedAtUtc));
        if (!await sessions.IsCurrentAsync(session, cancellationToken).ConfigureAwait(false))
            return CurrentEntitlement;

        return SetCurrentEntitlement(evaluated);
    }

    public async Task<WinoIntelligenceEntitlementSnapshot> RefreshEntitlementAsync(CancellationToken cancellationToken = default)
    {
        await _entitlementRefreshLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var session = await sessions.CaptureAsync(cancellationToken).ConfigureAwait(false);
            if (session is null)
                return SetCurrentEntitlement(WinoIntelligenceEntitlementSnapshot.SignedOut(DateTimeOffset.UtcNow));

            var result = await RefreshAsync(cancellationToken).ConfigureAwait(false);
            if (!await sessions.IsCurrentAsync(session, cancellationToken).ConfigureAwait(false))
                return CurrentEntitlement;

            var billingIsFresh = result?.BillingRefreshed == true;
            ForgetEarlierPeriodLimit(result?.Snapshot.Usage);
            var evaluated = ApplyOrganizationPolicy(WinoIntelligenceEntitlementSnapshot.Evaluate(
                session.AccountId, result?.Snapshot.Billing, result?.Snapshot.Usage,
                DateTimeOffset.UtcNow, billingIsFresh, result?.Snapshot.BillingUpdatedAtUtc));
            return SetCurrentEntitlement(evaluated);
        }
        finally
        {
            _entitlementRefreshLock.Release();
        }
    }

    public void SetSignedOut()
        => SetCurrentEntitlement(WinoIntelligenceEntitlementSnapshot.SignedOut(DateTimeOffset.UtcNow));

    private WinoIntelligenceEntitlementSnapshot SetCurrentEntitlement(WinoIntelligenceEntitlementSnapshot value)
    {
        value = WithOrganizationLimit(value);
        var previous = Interlocked.Exchange(ref _currentEntitlement, value);
        // A fresh answer that confirms a cached state is still news: only an authoritative
        // snapshot may move the device result key.
        if (previous.State != value.State ||
            previous.Source != value.Source ||
            previous.QuotaReason != value.QuotaReason ||
            previous.OrganizationLimitReason != value.OrganizationLimitReason ||
            previous.WinoAccountId != value.WinoAccountId ||
            (value.IsAuthoritative && !previous.IsAuthoritative))
            _messenger.Send(new WinoIntelligenceEntitlementChanged(value));

        return value;
    }

    public void Receive(WinoAccountSignedInMessage message)
    {
        Volatile.Write(ref _organizationLimit, null);
        _ = RefreshEntitlementAsync();
    }

    public void Receive(WinoAccountSignedOutMessage message)
    {
        Volatile.Write(ref _organizationLimit, null);
        SetSignedOut();
    }

    public void Receive(WinoAccountProfileUpdatedMessage message) => _ = RefreshEntitlementAsync();

    public void Receive(WinoIntelligenceEntitlementChanged message)
        => Interlocked.Exchange(ref _currentEntitlement, WithOrganizationLimit(message.Entitlement));

    public void Dispose()
    {
        _messenger.UnregisterAll(this);
        _organizationPolicy.Changed -= OrganizationPolicyChanged;
        _refreshLock.Dispose();
        _entitlementRefreshLock.Dispose();
    }

    #endregion

    public async Task<WinoAccountIntelligenceSnapshot?> GetCachedAsync(Guid winoAccountId, CancellationToken cancellationToken = default)
    {
        var session = await sessions.CaptureAsync(cancellationToken).ConfigureAwait(false);
        if (session?.AccountId != winoAccountId) return null;

        WinoAccountIntelligenceSnapshot? snapshot = null;
        await sessions.CommitAsync(session, async () =>
        {
            var payload = await localStore.GetAccountSnapshotJsonAsync(winoAccountId, cancellationToken).ConfigureAwait(false);
            snapshot = Deserialize(payload);
        }, cancellationToken).ConfigureAwait(false);
        return snapshot is null ? null : snapshot with { Session = session };
    }

    public async Task<WinoAccountIntelligenceRefreshResult?> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var session = await sessions.CaptureAsync(cancellationToken).ConfigureAwait(false);
        if (session is null) return null;

        var key = (session.AccountId, session.Generation);
        var entry = _refreshes.GetOrAdd(key, _ => new(() => RefreshSerializedAsync(session, false), LazyThreadSafetyMode.ExecutionAndPublication));
        var task = entry.Value;
        _ = task.ContinueWith(completed =>
            _refreshes.TryRemove(new KeyValuePair<(Guid, long), Lazy<Task<WinoAccountIntelligenceRefreshResult?>>>(key, entry)),
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<WinoAccountIntelligenceRefreshResult?> RefreshPurchasesAsync(CancellationToken cancellationToken = default)
    {
        var session = await sessions.CaptureAsync(cancellationToken).ConfigureAwait(false);
        if (session is null) return null;

        return await RefreshSerializedAsync(session, true, cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveAsync(WinoAccountIntelligenceSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        var session = snapshot.Session ?? await sessions.CaptureAsync(cancellationToken).ConfigureAwait(false);
        if (session?.AccountId != snapshot.WinoAccountId) return;

        await sessions.CommitAsync(session, () => SaveSnapshotAsync(snapshot, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
        => localStore.DeleteAccountSnapshotsAsync(cancellationToken);

    private Task SaveSnapshotAsync(WinoAccountIntelligenceSnapshot snapshot, CancellationToken cancellationToken)
        => localStore.SaveAccountSnapshotJsonAsync(
            snapshot.WinoAccountId,
            JsonSerializer.Serialize(snapshot, MailIntelligenceSnapshotJsonContext.Default.WinoAccountIntelligenceSnapshot),
            cancellationToken);

    private static WinoAccountIntelligenceSnapshot? Deserialize(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(payload, MailIntelligenceSnapshotJsonContext.Default.WinoAccountIntelligenceSnapshot);
        }
        catch (JsonException)
        {
            // A snapshot written by an older build is simply re-fetched.
            return null;
        }
    }

    private async Task<WinoAccountIntelligenceRefreshResult?> RefreshSerializedAsync(
        WinoAccountSession session, bool purchasesOnly, CancellationToken cancellationToken = default)
    {
        // Optional metadata must not hold an explicit purchase refresh behind the API's long timeout.
        using var backgroundTimeout = new CancellationTokenSource();
        if (!purchasesOnly) backgroundTimeout.CancelAfter(TimeSpan.FromSeconds(15));

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, session.CancellationToken, backgroundTimeout.Token);
        await _refreshLock.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            return await RefreshCoreAsync(session, purchasesOnly, linked.Token).ConfigureAwait(false);
        }
        finally { _refreshLock.Release(); }
    }

    private async Task<WinoAccountIntelligenceRefreshResult?> RefreshCoreAsync(WinoAccountSession session, bool purchasesOnly, CancellationToken cancellationToken)
    {
        var accountId = session.AccountId;
        var existing = await GetCachedAsync(accountId, cancellationToken).ConfigureAwait(false)
            ?? WinoAccountIntelligenceSnapshot.Empty(accountId);
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        var errors = new List<string>();
        var changed = false;
        var billingRefreshed = false;
        var billing = existing.Billing;
        var consent = existing.Consent;
        var usage = existing.Usage;
        DateTimeOffset? billingAt = existing.BillingUpdatedAtUtc, consentAt = existing.ConsentUpdatedAtUtc,
            usageAt = existing.UsageUpdatedAtUtc;

        var billingTask = billingService.GetStatusAsync(cancellationToken);
        try
        {
            var result = await billingTask.ConfigureAwait(false);
            if (result.IsSuccess && result.Result is not null) { billing = result.Result; billingAt = now; changed = true; billingRefreshed = true; }
            else errors.Add(result.ErrorCode ?? "Billing status could not be refreshed.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) { errors.Add(ex.Message); }
        if (!purchasesOnly)
        {
            try
            {
                consent = await apiClient.GetIntelligenceConsentAsync(cancellationToken).ConfigureAwait(false);
                consentAt = now;
                changed = true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex) { errors.Add(ex.Message); }

            if (billing?.AiPack?.HasAccess == true)
            {
                try
                {
                    var result = await apiClient.GetAiUsageAsync(cancellationToken).ConfigureAwait(false);
                    if (result.IsSuccess && result.Result is not null)
                    {
                        usage = result.Result;
                        usageAt = now;
                        changed = true;
                    }
                    else errors.Add(result.ErrorCode ?? "Usage could not be refreshed.");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex) { errors.Add(ex.Message); }

            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var snapshot = new WinoAccountIntelligenceSnapshot(
            accountId, billing, consent, usage,
            billingAt, consentAt, usageAt,
            changed ? now : existing.LastSuccessfulRefreshUtc)
        {
            Session = session,
        };
        if (changed)
        {
            if (!await sessions.CommitAsync(session, async () =>
            {
                await SaveSnapshotAsync(snapshot, cancellationToken).ConfigureAwait(false);
                if (billingRefreshed)
                {
                    ForgetEarlierPeriodLimit(snapshot.Usage);
                    _messenger.Send(new WinoIntelligenceEntitlementChanged(
                        WithOrganizationLimit(ApplyOrganizationPolicy(WinoIntelligenceEntitlementSnapshot.Evaluate(
                            accountId,
                            snapshot.Billing,
                            snapshot.Usage,
                            now,
                            isFreshBilling: true)))));
                }
                _messenger.Send(new WinoIntelligenceAccessChanged());
            }, cancellationToken).ConfigureAwait(false)) return null;
        }
        return new(snapshot, changed, errors.FirstOrDefault()) { BillingRefreshed = billingRefreshed };
    }
}

[JsonSerializable(typeof(WinoAccountIntelligenceSnapshot))]
internal sealed partial class MailIntelligenceSnapshotJsonContext : JsonSerializerContext;
