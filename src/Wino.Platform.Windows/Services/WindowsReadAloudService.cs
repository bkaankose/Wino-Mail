#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;
using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.Windows.Services;

/// <summary>
/// Speaks with the default Windows voice. The text is synthesized in passages, so a long message starts at once and its
/// audio is never held in memory as a whole.
/// </summary>
public sealed partial class WindowsReadAloudService : IReadAloudService
{
    private const int PassageLength = 800;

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
            await SpeakPassagesAsync(CreatePassages(text), reading.Token).ConfigureAwait(false);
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

    private static async Task SpeakPassagesAsync(List<string> passages, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var synthesizer = new SpeechSynthesizer();
        using var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Speech };

        // Without this the message shows up as a track in the system media controls and answers the media keys.
        player.CommandManager.IsEnabled = false;

        foreach (var passage in passages)
        {
            using var stream = await synthesizer.SynthesizeTextToStreamAsync(passage).AsTask(cancellationToken).ConfigureAwait(false);
            await PlayAsync(player, stream, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task PlayAsync(MediaPlayer player, SpeechSynthesisStream stream, CancellationToken cancellationToken)
    {
        // The player must not be released inside its own event, so the waiting code continues on another thread.
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TypedEventHandler<MediaPlayer, object> ended = (_, _) => completion.TrySetResult();
        TypedEventHandler<MediaPlayer, MediaPlayerFailedEventArgs> failed = (_, args) => completion.TrySetException(
            args.ExtendedErrorCode ?? new InvalidOperationException($"Speech playback failed: {args.Error}."));

        player.MediaEnded += ended;
        player.MediaFailed += failed;

        try
        {
            using var source = MediaSource.CreateFromStream(stream, stream.ContentType);
            using var cancellation = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));

            player.Source = source;
            player.Play();

            try
            {
                await completion.Task.ConfigureAwait(false);
            }
            finally
            {
                player.Source = null;
            }
        }
        finally
        {
            player.MediaEnded -= ended;
            player.MediaFailed -= failed;
        }
    }

    private static List<string> CreatePassages(string text)
    {
        var passages = new List<string>();
        var passage = new StringBuilder();

        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (passage.Length > 0 && passage.Length + line.Length > PassageLength)
            {
                passages.Add(passage.ToString());
                passage.Clear();
            }

            passage.Append(line).Append('\n');
        }

        if (passage.Length > 0)
            passages.Add(passage.ToString());

        return passages;
    }
}
