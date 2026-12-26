#nullable enable
using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Settings;

namespace Wino.Services.LocalAi;

/// <summary>
/// Combines the platform capability, the runtime, the AI Features switch and the entitlement. <see cref="StateChanged"/>
/// is raised on any thread. The entitlement is checked again whenever <see cref="ProEntitlementChanged"/> arrives.
/// </summary>
public sealed class LocalAiAvailability : ILocalAiAvailability, IDisposable
{
    private readonly IMessenger _messenger;
    private readonly IPreferencesService _preferences;
    private readonly ILocalAiEntitlement _entitlement;
    private readonly IPlatformCapabilities _capabilities;
    private readonly ILocalAiRuntimeState _runtime;
    private readonly Lock _gate = new();

    private bool? _entitled;
    private Task? _entitlementCheck;
    private bool _recheckRequested;
    private LocalAiState? _reportedState;

    public LocalAiAvailability(
        IMessenger messenger,
        IPreferencesService preferences,
        ILocalAiEntitlement entitlement,
        IPlatformCapabilities capabilities,
        ILocalAiRuntimeState runtime)
    {
        _preferences = preferences;
        _entitlement = entitlement;
        _capabilities = capabilities;
        _runtime = runtime;
        _messenger = messenger;

        _preferences.PropertyChanged += PreferencesChanged;
        _runtime.StatusChanged += RuntimeStatusChanged;
        _messenger.Register<LocalAiAvailability, ProEntitlementChanged>(this, static (availability, message) => availability.StartRefresh());
    }

    public event EventHandler? StateChanged;

    public LocalAiState State
    {
        get
        {
            if (!HasEntitlement)
                StartEntitlementCheck(force: false);

            return Evaluate();
        }
    }

    public bool IsAvailable => State == LocalAiState.Available;

    public bool IsEntitled
    {
        get
        {
#if DEBUG
            // Debug builds skip the Pro check so the local models can be tested without an entitled account.
            return true;
#else
            lock (_gate)
                return _entitled == true;
#endif
        }
    }

    public async ValueTask<LocalAiState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        if (!HasEntitlement)
            await StartEntitlementCheck(force: false).WaitAsync(cancellationToken).ConfigureAwait(false);

        return Evaluate();
    }

    public async ValueTask<LocalAiState> ProbeAsync(CancellationToken cancellationToken = default)
    {
        if (SettingAvailability.IsAvailable(PlatformSetting.LocalAi, _capabilities) && _runtime.Status == LocalAiRuntimeStatus.Unknown)
        {
            try
            {
                await _runtime.ProbeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Local AI runtime probe failed");
            }
        }

        return await GetStateAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<LocalAiState> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await StartEntitlementCheck(force: true).WaitAsync(cancellationToken).ConfigureAwait(false);
        return Evaluate();
    }

    public void Dispose()
    {
        _messenger.Unregister<ProEntitlementChanged>(this);
        _preferences.PropertyChanged -= PreferencesChanged;
        _runtime.StatusChanged -= RuntimeStatusChanged;
    }

    private bool HasEntitlement
    {
        get
        {
            lock (_gate)
                return _entitled.HasValue;
        }
    }

    private LocalAiState Evaluate()
    {
        if (!SettingAvailability.IsAvailable(PlatformSetting.LocalAi, _capabilities))
            return LocalAiState.Unsupported;

        switch (_runtime.Status)
        {
            case LocalAiRuntimeStatus.Unsupported:
                return LocalAiState.Unsupported;
            case LocalAiRuntimeStatus.Failed:
                return LocalAiState.RuntimeFailed;
        }

        if (!_preferences.IsLocalAiEnabled)
            return LocalAiState.TurnedOff;

        return IsEntitled ? LocalAiState.Available : LocalAiState.NotEntitled;
    }

    private void StartRefresh() => _ = RefreshSafelyAsync();

    private async Task RefreshSafelyAsync()
    {
        try
        {
            await RefreshAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Local AI entitlement refresh failed");
        }
    }

    private Task StartEntitlementCheck(bool force)
    {
        lock (_gate)
        {
            if (_entitlementCheck == null || (force && _entitlementCheck.IsCompleted))
                _entitlementCheck = Task.Run(CheckEntitlementAsync);
            else if (force)
            {
                // A check already running may have read the plan before the change that asked for this one.
                if (!_recheckRequested)
                {
                    _recheckRequested = true;
                    _entitlementCheck = _entitlementCheck.ContinueWith(_ =>
                    {
                        lock (_gate)
                            _recheckRequested = false;
                        return CheckEntitlementAsync();
                    }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
                }
            }

            return _entitlementCheck;
        }
    }

    private async Task CheckEntitlementAsync()
    {
        bool entitled;
        try
        {
            entitled = await _entitlement.IsEntitledAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Local AI entitlement check failed");
            entitled = false;
        }

        bool lost;
        lock (_gate)
        {
            lost = _entitled == true && !entitled;
            _entitled = entitled;
        }

        if (lost)
            await TrimAsync().ConfigureAwait(false);

        NotifyIfChanged();
    }

    private void PreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IPreferencesService.IsLocalAiEnabled))
            return;

        // First the state, which stops running analyses, then the unload.
        NotifyIfChanged();

        if (!_preferences.IsLocalAiEnabled)
            _ = TrimAsync();
    }

    private void RuntimeStatusChanged(object? sender, EventArgs e) => NotifyIfChanged();

    private async Task TrimAsync()
    {
        try
        {
            // The unload compacts the heap; the switch raises this on the UI thread.
            await Task.Run(async () => await _runtime.TrimAsync().ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Local AI models could not be unloaded");
        }
    }

    private void NotifyIfChanged()
    {
        var state = Evaluate();
        lock (_gate)
        {
            if (_reportedState == state)
                return;

            _reportedState = state;
        }

        Log.Information("Local AI is {State}", state);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
