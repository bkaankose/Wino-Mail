#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Whether the local AI features can run: the platform supports them, the runtime is not known to fail, the AI Features switch is
/// on and the user is entitled. A feature that is not available returns empty results and shows nothing.
/// </summary>
public interface ILocalAiAvailability
{
    /// <summary>The last known state. Until the entitlement was checked once it reports <see cref="LocalAiState.NotEntitled"/>.</summary>
    LocalAiState State { get; }

    bool IsAvailable { get; }

    /// <summary>The last known answer to whether the user's plan has the features, whatever the switch says.</summary>
    bool IsEntitled { get; }

    event EventHandler? StateChanged;

    /// <summary>Returns the state, checking the entitlement first when it was not checked yet.</summary>
    ValueTask<LocalAiState> GetStateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Like <see cref="GetStateAsync"/>, but first checks whether the device can run the native runtime, so an unsupported
    /// one shows. Nothing is loaded: only Settings calls it, and the first feature that runs a model loads the runtime.
    /// </summary>
    ValueTask<LocalAiState> ProbeAsync(CancellationToken cancellationToken = default);

    /// <summary>Checks the entitlement again, for example after the user's plan changed.</summary>
    ValueTask<LocalAiState> RefreshAsync(CancellationToken cancellationToken = default);
}
