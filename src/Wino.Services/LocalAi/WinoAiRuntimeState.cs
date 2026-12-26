#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.AI;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Services.LocalAi;

/// <summary>Reports the Wino.AI runtime to <see cref="ILocalAiAvailability"/>. The first request that runs a model loads it.</summary>
public sealed class WinoAiRuntimeState : ILocalAiRuntimeState, IDisposable
{
    private readonly IAiRuntime _runtime;

    public WinoAiRuntimeState(IAiRuntime runtime)
    {
        _runtime = runtime;
        _runtime.StateChanged += RuntimeStateChanged;
    }

    public LocalAiRuntimeStatus Status => _runtime.State switch
    {
        AiRuntimeState.Ready => LocalAiRuntimeStatus.Ready,
        AiRuntimeState.Unsupported => LocalAiRuntimeStatus.Unsupported,
        AiRuntimeState.Failed => LocalAiRuntimeStatus.Failed,
        _ => LocalAiRuntimeStatus.Unknown
    };

    public event EventHandler? StatusChanged;

    public async ValueTask ProbeAsync(CancellationToken cancellationToken = default)
        => await _runtime.CheckAsync(cancellationToken).ConfigureAwait(false);

    public ValueTask TrimAsync() => _runtime.TrimAsync();

    public void Dispose() => _runtime.StateChanged -= RuntimeStateChanged;

    private void RuntimeStateChanged(object? sender, EventArgs e) => StatusChanged?.Invoke(this, EventArgs.Empty);
}
