using AVFoundation;
using Foundation;
using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.iOS.Services;

/// <summary>Speaks with the system voice and speed (Settings > Accessibility > Spoken Content).</summary>
public sealed class IOSReadAloudService(IDispatcher dispatcher) : IReadAloudService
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

                // Spoken audio plays with the ring switch on silent and lowers other audio while it speaks.
                var session = AVAudioSession.SharedInstance();
                session.SetCategory(AVAudioSessionCategory.Playback, AVAudioSessionMode.SpokenAudio,
                    AVAudioSessionRouteSharingPolicy.Default, AVAudioSessionCategoryOptions.DuckOthers, out _);
                session.SetActive(true, out _);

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
                    AVAudioSession.SharedInstance().SetActive(false, AVAudioSessionSetActiveOptions.NotifyOthersOnDeactivation, out _);
                }).ConfigureAwait(false);
        }
    }
}
