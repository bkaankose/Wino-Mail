#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Whether the local AI features can run: the platform supports them, the runtime started, the AI Features switch is
/// on and the user is entitled. A feature that is not available returns empty results and shows nothing.
/// </summary>
public interface ILocalAiAvailability
{
    /// <summary>The last known state. Until the entitlement was checked once it reports <see cref="LocalAiState.NotEntitled"/>.</summary>
    LocalAiState State { get; }

    bool IsAvailable { get; }

    event EventHandler? StateChanged;

    /// <summary>Returns the state, checking the entitlement first when it was not checked yet.</summary>
    ValueTask<LocalAiState> GetStateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Like <see cref="GetStateAsync"/>, but starts the native runtime first when the platform supports it and it was not
    /// started yet, so an unsupported or failed runtime shows. Only Settings calls it; features start the runtime on use.
    /// </summary>
    ValueTask<LocalAiState> ProbeAsync(CancellationToken cancellationToken = default);

    /// <summary>Checks the entitlement again, for example after the user's plan changed.</summary>
    ValueTask<LocalAiState> RefreshAsync(CancellationToken cancellationToken = default);
}
