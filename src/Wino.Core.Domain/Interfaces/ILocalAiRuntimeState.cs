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

    /// <summary>Starts the native runtime when it was not started yet, so a failure is known. Loads no text model.</summary>
    ValueTask ProbeAsync(CancellationToken cancellationToken = default);

    /// <summary>Unloads every model that is not running (memory pressure, the switch turned off).</summary>
    ValueTask TrimAsync();
}
