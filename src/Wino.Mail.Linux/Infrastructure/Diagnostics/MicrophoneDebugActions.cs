#if DEBUG
using System.Buffers.Binary;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Platform.Linux.Voice;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

internal static partial class ReaderDebugActions
{
    static partial void RegisterMicrophone(Adw.Application application, Func<IServiceProvider?> services)
        => MicrophoneDebugActions.Register(application, services);
}

/// <summary>
/// <c>debug-mic</c> <c>as</c>: devices, access, level &lt;seconds&gt; (peak and mean level), capture &lt;seconds&gt;
/// &lt;file.wav&gt; [device] (16 kHz mono through the capture path), portal (GlobalShortcuts state), bind (binds the
/// assistant shortcuts and logs each activation). One log line <c>Debug action debug-mic &lt;verb&gt;: &lt;result&gt;</c>; a last argument ending
/// in .txt also receives it.
/// </summary>
internal static class MicrophoneDebugActions
{
    private const int CaptureSampleRate = 16000;
    private static bool _loggingActivations;

    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-mic", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => _ = RunAsync(services, args.Parameter?.GetStrv(out _) ?? []);
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] arguments)
    {
        var verb = arguments.Length > 0 ? arguments[0] : string.Empty;
        string? path = arguments.Length > 1 && arguments[^1].EndsWith(".txt", StringComparison.Ordinal) ? arguments[^1] : null;
        var rest = arguments.Length > 1 ? arguments[1..(path is null ? arguments.Length : arguments.Length - 1)] : [];
        string result;
        try
        {
            var provider = services() ?? throw new InvalidOperationException("no services");
            var microphone = provider.GetRequiredService<IMicrophoneService>();
            result = verb switch
            {
                "devices" => await DevicesAsync(microphone),
                "access" => microphone.GetAccessStatus().ToString(),
                "level" => await LevelAsync(microphone, Seconds(rest)),
                "capture" => await CaptureAsync(microphone, Seconds(rest), rest.Length > 1 ? rest[1] : throw new ArgumentException("A WAV path is required."),
                    rest.Length > 2 ? rest[2] : null),
                "portal" => Portal(provider.GetRequiredService<LinuxGlobalShortcuts>()),
                "bind" => await BindAsync(provider.GetRequiredService<LinuxGlobalShortcuts>()),
                _ => "verbs: devices, access, level <seconds>, capture <seconds> <file.wav> [device], portal, bind",
            };
        }
        catch (Exception exception)
        {
            result = "error: " + exception.Message;
            Serilog.Log.Error(exception, "Debug action debug-mic {Verb} failed.", verb);
        }
        Serilog.Log.Information("Debug action debug-mic {Verb}: {Result}", verb, result);
        if (path is not null) DebugActions.WriteText(path, result);
    }

    private static double Seconds(string[] rest)
        => rest.Length > 0 && double.TryParse(rest[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0 ? Math.Min(seconds, 60) : 3;

    private static async Task<string> DevicesAsync(IMicrophoneService microphone)
    {
        var devices = await microphone.GetDevicesAsync();
        if (devices.Count == 0) return $"none (access {microphone.GetAccessStatus()})";
        return string.Join(" | ", devices.Select(static device => $"{(device.IsDefault ? "*" : string.Empty)}{device.Id} = {device.Name}"));
    }

    private static async Task<string> LevelAsync(IMicrophoneService microphone, double seconds)
    {
        var gate = new Lock();
        double peak = 0, sum = 0;
        var count = 0;
        var opened = await microphone.StartLevelMonitorAsync(null, level =>
        {
            lock (gate)
            {
                peak = Math.Max(peak, level);
                sum += level;
                count++;
            }
        });
        if (opened.Session is not { } session) return $"access {opened.Access}";
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        session.Dispose();
        lock (gate)
            return string.Create(CultureInfo.InvariantCulture, $"reports={count} ({count / seconds:0.0}/s) peak={peak:0.000} mean={(count == 0 ? 0 : sum / count):0.000}");
    }

    private static async Task<string> CaptureAsync(IMicrophoneService microphone, double seconds, string file, string? device)
    {
        var gate = new Lock();
        var audio = new MemoryStream();
        var chunks = new List<int>();
        var levels = 0;
        var opened = await microphone.StartCaptureAsync(device, CaptureSampleRate, chunk =>
        {
            lock (gate)
            {
                audio.Write(chunk.Span);
                chunks.Add(chunk.Length);
            }
        }, _ => Interlocked.Increment(ref levels));
        if (opened.Session is not { } session) return $"access {opened.Access}";
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        session.Dispose();

        byte[] samples;
        int[] sizes;
        lock (gate)
        {
            samples = audio.ToArray();
            sizes = [.. chunks];
        }
        WriteWave(file, samples);
        var last = sizes.Length > 0 ? sizes[^1] : 0;
        var typical = sizes.Length > 1 ? sizes[0] : last;
        return string.Create(CultureInfo.InvariantCulture,
            $"{samples.Length} bytes ({samples.Length / 2.0 / CaptureSampleRate:0.00} s) in {sizes.Length} chunks of {typical} bytes ({typical / 2.0 / CaptureSampleRate * 1000:0} ms), last {last}, levels={levels}, written to {file}");
    }

    private static void WriteWave(string file, byte[] samples)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(file));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var header = new byte[44];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 36 + samples.Length);
        "WAVEfmt "u8.CopyTo(header.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(24), CaptureSampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(28), CaptureSampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(34), 16);
        "data"u8.CopyTo(header.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(40), samples.Length);
        using var stream = File.Create(file);
        stream.Write(header);
        stream.Write(samples);
    }

    private static string Portal(LinuxGlobalShortcuts shortcuts)
        => $"available={shortcuts.IsAvailable} canConfigure={shortcuts.CanConfigure} bound={shortcuts.IsBound} " +
           $"voice={shortcuts.TriggerDescription(LinuxGlobalShortcuts.VoiceShortcutId) ?? "-"} text={shortcuts.TriggerDescription(LinuxGlobalShortcuts.TextShortcutId) ?? "-"}";

    private static async Task<string> BindAsync(LinuxGlobalShortcuts shortcuts)
    {
        if (!_loggingActivations)
        {
            _loggingActivations = true;
            shortcuts.Activated += static (id, token) => Serilog.Log.Information("Debug action debug-mic: shortcut {Id} activated (token {HasToken}).", id, token is not null);
        }
        var bound = await shortcuts.BindAsync();
        return $"bind={bound} {Portal(shortcuts)}";
    }
}
#endif
