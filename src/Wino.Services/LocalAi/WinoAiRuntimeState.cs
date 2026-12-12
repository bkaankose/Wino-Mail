#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Wino.AI;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Services.LocalAi;

/// <summary>Reports the Wino.AI runtime to <see cref="ILocalAiAvailability"/>. The runtime probes itself once per process.</summary>
public sealed class WinoAiRuntimeState : ILocalAiRuntimeState, IDisposable
{
    private readonly IAiRuntime _runtime;
    private readonly IContentTypeClassifier _classifier;

    public WinoAiRuntimeState(IAiRuntime runtime, IContentTypeClassifier classifier)
    {
        _runtime = runtime;
        _classifier = classifier;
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
    {
        if (_runtime.State != AiRuntimeState.NotLoaded)
            return;

        // Wino.AI starts its runtime on the first request. An empty file is classified without running the model, so
        // this loads the native runtime and the small Magika tables only.
        // The native load runs on the caller's thread inside Wino.AI, so keep it off the UI thread.
        await Task.Run(async () =>
        {
            using var empty = new MemoryStream([], writable: false);
            await _classifier.ClassifyAsync(empty, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    public ValueTask TrimAsync() => _runtime.TrimAsync();

    public void Dispose() => _runtime.StateChanged -= RuntimeStateChanged;

    private void RuntimeStateChanged(object? sender, EventArgs e) => StatusChanged?.Invoke(this, EventArgs.Empty);
}
