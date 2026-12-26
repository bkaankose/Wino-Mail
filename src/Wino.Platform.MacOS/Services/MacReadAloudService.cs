using AVFoundation;
using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.MacOS.Services;

/// <summary>Speaks with the default macOS voice and speed.</summary>
public sealed class MacReadAloudService(IDispatcher dispatcher) : IReadAloudService
{
    private readonly Lock _lock = new();
    private CancellationTokenSource? _current;

    public async Task SpeakAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        using var reading = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        lock (_lock)
        {
            _current?.Cancel();
            _current = reading;
        }

        try
        {
            await SpeakToEndAsync(text, reading.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                if (ReferenceEquals(_current, reading))
                    _current = null;
            }
        }
    }

    private async Task SpeakToEndAsync(string text, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AVSpeechSynthesizer? synthesizer = null;

        try
        {
            await dispatcher.ExecuteOnUIThread(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                synthesizer = new AVSpeechSynthesizer();
                synthesizer.DidFinishSpeechUtterance += (_, _) => completion.TrySetResult();
                synthesizer.DidCancelSpeechUtterance += (_, _) => completion.TrySetCanceled(cancellationToken);
                synthesizer.SpeakUtterance(new AVSpeechUtterance(text));
            }).ConfigureAwait(false);

            using var cancellation = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
            await completion.Task.ConfigureAwait(false);
        }
        finally
        {
            if (synthesizer is not null)
                await dispatcher.ExecuteOnUIThread(() =>
                {
                    synthesizer.StopSpeaking(AVSpeechBoundary.Immediate);
                    synthesizer.Dispose();
                }).ConfigureAwait(false);
        }
    }
}
