using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.Linux.Services;

/// <summary>
/// Speaks through Speech Dispatcher, the freedesktop speech service, with the voice and speed the user configured there.
/// It talks SSIP over the service's Unix socket instead of running <c>spd-say</c>: a closed connection does not stop the
/// speech, only a CANCEL does, and command-line text is visible to other users. The text goes out in passages, so that
/// a screen reader gets its turn between them.
/// </summary>
public sealed class LinuxReadAloudService : IReadAloudService
{
    private const int PassageLength = 300;
    private static readonly byte[] CancelCommand = "CANCEL SELF\r\n"u8.ToArray();

    private readonly string _dispatcherPath;
    private readonly Lock _lock = new();
    private CancellationTokenSource? _current;

    public LinuxReadAloudService(string dispatcherPath)
    {
        _dispatcherPath = dispatcherPath;
        // The service would speak the rest of the passage after the app quit.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();
    }

    /// <summary>The path of the speech-dispatcher executable; null when it is not installed.</summary>
    public static string? FindDispatcher()
        => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(static folder => Path.Combine(folder, "speech-dispatcher"))
            .FirstOrDefault(File.Exists);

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
            await Task.Run(() => SpeakPassagesAsync(text, reading.Token), reading.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && reading.IsCancellationRequested)
        {
            throw new OperationCanceledException(exception.Message, exception, reading.Token);
        }
        finally
        {
            lock (_lock)
            {
                if (ReferenceEquals(_current, reading)) _current = null;
            }
        }
    }

    private void Stop()
    {
        lock (_lock) _current?.Cancel();
    }

    private async Task SpeakPassagesAsync(string text, CancellationToken cancellationToken)
    {
        using var socket = await ConnectAsync(cancellationToken).ConfigureAwait(false);
        await using var stream = new NetworkStream(socket);
        using var reader = new StreamReader(stream, new UTF8Encoding(false));
        // Synchronous, so that the command is on its way before the caller goes on, or the process ends.
        await using var cancellation = cancellationToken.Register(() =>
        {
            try { socket.Send(CancelCommand); }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException) { }
        });

        await CommandAsync(stream, reader, "SET SELF CLIENT_NAME user:wino-mail:read-aloud", cancellationToken).ConfigureAwait(false);
        await CommandAsync(stream, reader, "SET SELF NOTIFICATION END ON", cancellationToken).ConfigureAwait(false);
        await CommandAsync(stream, reader, "SET SELF NOTIFICATION CANCEL ON", cancellationToken).ConfigureAwait(false);
        await CommandAsync(stream, reader, "SET SELF PRIORITY MESSAGE", cancellationToken).ConfigureAwait(false);

        foreach (var passage in CreatePassages(text))
        {
            await CommandAsync(stream, reader, "SPEAK", cancellationToken).ConfigureAwait(false);
            var id = await CommandAsync(stream, reader, passage + "\r\n.", cancellationToken).ConfigureAwait(false);
            await WaitForEndAsync(reader, id, cancellationToken).ConfigureAwait(false);
        }
        await CommandAsync(stream, reader, "QUIT", cancellationToken).ConfigureAwait(false);
    }

    private async Task<Socket> ConnectAsync(CancellationToken cancellationToken)
    {
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (string.IsNullOrEmpty(runtime)) throw new InvalidOperationException("XDG_RUNTIME_DIR is not set.");
        var endPoint = new UnixDomainSocketEndPoint(Path.Combine(runtime, "speech-dispatcher", "speechd.sock"));
        try
        {
            return await OpenAsync(endPoint, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            // Without systemd socket activation the first client starts the service, as libspeechd does.
            using var process = Process.Start(new ProcessStartInfo(_dispatcherPath, "--spawn") { UseShellExecute = false })
                                ?? throw new InvalidOperationException("Speech Dispatcher did not start.");
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return await OpenAsync(endPoint, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<Socket> OpenAsync(UnixDomainSocketEndPoint endPoint, CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(endPoint, cancellationToken).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>Sends one command and returns the data line of its reply, which is the message id for spoken text.</summary>
    private static async Task<string> CommandAsync(NetworkStream stream, StreamReader reader, string command, CancellationToken cancellationToken)
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(command + "\r\n"), cancellationToken).ConfigureAwait(false);
        var (code, data) = await ReadAsync(reader, cancellationToken).ConfigureAwait(false);
        return code < 300 ? data : throw new InvalidOperationException($"Speech Dispatcher refused a command ({code}).");
    }

    private static async Task WaitForEndAsync(StreamReader reader, string id, CancellationToken cancellationToken)
    {
        while (true)
        {
            var (code, data) = await ReadAsync(reader, cancellationToken).ConfigureAwait(false);
            if (data != id) continue;
            if (code == 702) return;
            if (code == 703) throw new OperationCanceledException("Another program stopped the speech.");
        }
    }

    /// <summary>One reply or event: lines "NNN-data" and a last line "NNN text". Returns the first data line.</summary>
    private static async Task<(int Code, string Data)> ReadAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        string? data = null;
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)
                       ?? throw new IOException("Speech Dispatcher closed the connection.");
            if (line.Length < 4 || !int.TryParse(line.AsSpan(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out var code))
                throw new IOException("Speech Dispatcher sent an unreadable reply.");
            if (line[3] != '-') return (code, data ?? string.Empty);
            data ??= line[4..];
        }
    }

    private static List<string> CreatePassages(string text)
    {
        var passages = new List<string>();
        var passage = new StringBuilder();
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (passage.Length > 0 && passage.Length + line.Length > PassageLength)
            {
                passages.Add(passage.ToString());
                passage.Clear();
            }
            if (passage.Length > 0) passage.Append("\r\n");
            // A line with a single dot ends the text in SSIP, so a leading dot is doubled.
            if (line[0] == '.') passage.Append('.');
            passage.Append(line);
        }
        if (passage.Length > 0) passages.Add(passage.ToString());
        return passages;
    }
}
