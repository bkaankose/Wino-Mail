#nullable enable
using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Settings;

namespace Wino.Services.LocalAi;

/// <summary>
/// Combines the platform capability, the runtime, the AI Features switch and the entitlement. <see cref="StateChanged"/>
/// is raised on any thread.
/// </summary>
public sealed class LocalAiAvailability : ILocalAiAvailability, IDisposable
{
    private readonly IPreferencesService _preferences;
    private readonly ILocalAiEntitlement _entitlement;
    private readonly IPlatformCapabilities _capabilities;
    private readonly ILocalAiRuntimeState _runtime;
    private readonly Lock _gate = new();

    private bool? _entitled;
    private Task? _entitlementCheck;
    private LocalAiState? _reportedState;

    public LocalAiAvailability(
        IPreferencesService preferences,
        ILocalAiEntitlement entitlement,
        IPlatformCapabilities capabilities,
        ILocalAiRuntimeState runtime)
    {
        _preferences = preferences;
        _entitlement = entitlement;
        _capabilities = capabilities;
        _runtime = runtime;

        _preferences.PropertyChanged += PreferencesChanged;
        _runtime.StatusChanged += RuntimeStatusChanged;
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

        bool entitled;
        lock (_gate)
            entitled = _entitled == true;

        return entitled ? LocalAiState.Available : LocalAiState.NotEntitled;
    }

    private Task StartEntitlementCheck(bool force)
    {
        lock (_gate)
        {
            if (_entitlementCheck == null || (force && _entitlementCheck.IsCompleted))
                _entitlementCheck = Task.Run(CheckEntitlementAsync);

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

        lock (_gate)
            _entitled = entitled;

        NotifyIfChanged();
    }

    private void PreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IPreferencesService.IsLocalAiEnabled))
            return;

        if (!_preferences.IsLocalAiEnabled)
            _ = TrimAsync();

        NotifyIfChanged();
    }

    private void RuntimeStatusChanged(object? sender, EventArgs e) => NotifyIfChanged();

    private async Task TrimAsync()
    {
        try
        {
            await _runtime.TrimAsync().ConfigureAwait(false);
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
