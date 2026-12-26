using Android.Content;
using Android.Speech.Tts;
using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.Android.Services;

/// <summary>
/// Speaks with the system text-to-speech engine, voice and speed. Each reading gets its own engine, released when the
/// reading ends, so no engine stays bound while nothing is read. The engine takes a limited length per call, so a long
/// message is queued in passages split at line or word ends.
/// </summary>
public sealed class AndroidReadAloudService(Context context) : IReadAloudService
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
        var started = new TaskCompletionSource<OperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var initialization = new InitListener(status => started.TrySetResult(status));
        var engine = new TextToSpeech(context, initialization);

        try
        {
            using (cancellationToken.Register(() => started.TrySetCanceled(cancellationToken)))
            {
                if (await started.Task.ConfigureAwait(false) != OperationResult.Success)
                    throw new InvalidOperationException("The text-to-speech engine could not start.");
            }

            var passages = Split(text, TextToSpeech.MaxSpeechInputLength);
            if (passages.Count == 0)
                return;

            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var lastId = (passages.Count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            engine.SetOnUtteranceProgressListener(new ProgressListener(
                id => { if (id == lastId) finished.TrySetResult(); },
                () => finished.TrySetException(new InvalidOperationException("The text-to-speech engine could not read the message."))));

            for (var index = 0; index < passages.Count; index++)
            {
                if (engine.Speak(passages[index], QueueMode.Add, null, index.ToString(System.Globalization.CultureInfo.InvariantCulture)) != OperationResult.Success)
                    throw new InvalidOperationException("The text-to-speech engine could not read the message.");
            }

            using (cancellationToken.Register(() => finished.TrySetCanceled(cancellationToken)))
                await finished.Task.ConfigureAwait(false);
        }
        finally
        {
            // The engine can still report its start after Shutdown, so neither it nor the listener is disposed here.
            engine.Stop();
            engine.Shutdown();
        }
    }

    private static List<string> Split(string text, int maximum)
    {
        var passages = new List<string>();
        var rest = text.AsSpan().Trim();
        while (rest.Length > 0)
        {
            if (rest.Length <= maximum)
            {
                passages.Add(rest.ToString());
                break;
            }

            var window = rest[..maximum];
            var end = window.LastIndexOf('\n');
            if (end < maximum / 2) end = window.LastIndexOf(' ');
            if (end <= 0) end = maximum;
            passages.Add(rest[..end].ToString());
            rest = rest[end..].TrimStart();
        }

        return passages;
    }

    private sealed class InitListener(Action<OperationResult> initialized) : Java.Lang.Object, TextToSpeech.IOnInitListener
    {
        public void OnInit(OperationResult status) => initialized(status);
    }

    private sealed class ProgressListener(Action<string?> done, Action failed) : UtteranceProgressListener
    {
        public override void OnStart(string? utteranceId) { }

        public override void OnDone(string? utteranceId) => done(utteranceId);

        [Obsolete("Required override of the deprecated callback.")]
        public override void OnError(string? utteranceId) => failed();

        public override void OnError(string? utteranceId, TextToSpeechError errorCode) => failed();
    }
}
