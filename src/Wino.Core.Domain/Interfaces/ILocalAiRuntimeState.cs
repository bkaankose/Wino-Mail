#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Interfaces;

/// <summary>The state of the local inference runtime, as <see cref="ILocalAiAvailability"/> reads it.</summary>
public interface ILocalAiRuntimeState
{
    LocalAiRuntimeStatus Status { get; }

    event EventHandler? StatusChanged;

    /// <summary>
    /// Checks whether this device can run the runtime, without loading it or a model. <see cref="Status"/> becomes
    /// Unsupported when it cannot; a runtime that fails to load is known only after the first request.
    /// </summary>
    ValueTask ProbeAsync(CancellationToken cancellationToken = default);

    /// <summary>Unloads every model that is not running (memory pressure, the switch turned off).</summary>
    ValueTask TrimAsync();
}
