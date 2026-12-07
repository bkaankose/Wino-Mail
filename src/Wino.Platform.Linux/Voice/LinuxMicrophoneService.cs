using System.Buffers.Binary;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Voice;
using Wino.Platform.Linux.Native;

namespace Wino.Platform.Linux.Voice;

/// <summary>
/// Microphones through the PulseAudio client libraries, which also serve PipeWire desktops through pipewire-pulse.
/// The sound server converts to 16-bit mono at the requested rate, so no resampling happens here. A missing library
/// reports <see cref="MicrophoneAccess.Unavailable"/>; nothing here throws. <see cref="DevicesChanged"/> is never raised.
/// </summary>
public sealed class LinuxMicrophoneService : IMicrophoneService
{
    private const int MonitorSampleRate = 16000;
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(3);

    public event EventHandler? DevicesChanged
    {
        add { }
        remove { }
    }

    public Task<IReadOnlyList<MicrophoneDevice>> GetDevicesAsync(CancellationToken cancellationToken = default)
    {
        if (!PulseAudio.IsAvailable) return Task.FromResult<IReadOnlyList<MicrophoneDevice>>([]);
        return Task.Run<IReadOnlyList<MicrophoneDevice>>(() =>
        {
            try
            {
                if (PulseAudio.ListSources(ListTimeout) is not { } listing) return [];
                var devices = new List<MicrophoneDevice>(listing.Sources.Count);
                foreach (var (name, description) in listing.Sources)
                    devices.Add(new MicrophoneDevice(name, description, string.Equals(name, listing.DefaultSource, StringComparison.Ordinal)));
                return devices;
            }
            catch (Exception exception)
            {
                Serilog.Log.Warning(exception, "Could not list the microphones.");
                return [];
            }
        }, cancellationToken);
    }

    public MicrophoneAccess GetAccessStatus() => PulseAudio.IsAvailable ? MicrophoneAccess.Allowed : MicrophoneAccess.Unavailable;

    public Task<MicrophoneSessionResult> StartLevelMonitorAsync(string? deviceId, Action<double> levelChanged, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(levelChanged);
        return OpenAsync(deviceId, MonitorSampleRate, null, levelChanged, cancellationToken);
    }

    public Task<MicrophoneSessionResult> StartCaptureAsync(string? deviceId, int sampleRate, Action<ReadOnlyMemory<byte>> audioAvailable,
        Action<double> levelChanged, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(audioAvailable);
        ArgumentNullException.ThrowIfNull(levelChanged);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 8000);
        return OpenAsync(deviceId, sampleRate, audioAvailable, levelChanged, cancellationToken);
    }

    private static async Task<MicrophoneSessionResult> OpenAsync(string? deviceId, int sampleRate, Action<ReadOnlyMemory<byte>>? audioAvailable,
        Action<double> levelChanged, CancellationToken cancellationToken)
    {
        if (!PulseAudio.IsAvailable) return MicrophoneSessionResult.Failed(MicrophoneAccess.Unavailable);
        try
        {
            return await Task.Run(() => CaptureSession.Start(deviceId, sampleRate, audioAvailable, levelChanged), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Could not open the microphone.");
            return MicrophoneSessionResult.Failed(MicrophoneAccess.Unavailable);
        }
    }

    /// <summary>
    /// One open record stream read on its own thread in thirds of a chunk, so the level is reported about 30 times a
    /// second while audio leaves in chunks of about 100 ms.
    /// </summary>
    private sealed unsafe class CaptureSession : IDisposable
    {
        private const double ChunkSeconds = 0.1;
        private const double ReleasePerSecond = 1.6;
        private const int ReadsPerChunk = 3;

        private readonly nint _stream;
        private readonly Action<ReadOnlyMemory<byte>>? _audioAvailable;
        private readonly Action<double> _levelChanged;
        private readonly int _readBytes;
        private readonly double _readSeconds;
        private readonly byte[] _chunk;
        private readonly Thread _thread;
        private int _chunkLength;
        private double _level;
        private volatile bool _stopping;

        private CaptureSession(nint stream, int sampleRate, Action<ReadOnlyMemory<byte>>? audioAvailable, Action<double> levelChanged)
        {
            _stream = stream;
            _audioAvailable = audioAvailable;
            _levelChanged = levelChanged;
            var readFrames = Math.Max(1, (int)(sampleRate * ChunkSeconds) / ReadsPerChunk);
            _readBytes = readFrames * sizeof(short);
            _readSeconds = (double)readFrames / sampleRate;
            _chunk = new byte[_readBytes * ReadsPerChunk];
            _thread = new Thread(Run) { IsBackground = true, Name = "Wino microphone" };
        }

        public static MicrophoneSessionResult Start(string? deviceId, int sampleRate, Action<ReadOnlyMemory<byte>>? audioAvailable, Action<double> levelChanged)
        {
            var device = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
            var stream = Open(device, sampleRate, out var error);
            if (stream == 0 && device is not null && error == PulseAudio.ErrorNoEntity)
            {
                Serilog.Log.Debug("The selected microphone is no longer available. Using the system default.");
                stream = Open(null, sampleRate, out error);
            }

            if (stream == 0)
            {
                Serilog.Log.Warning("Could not open the microphone: {Error}.", PulseAudio.Error(error));
                return MicrophoneSessionResult.Failed(error switch
                {
                    PulseAudio.ErrorAccess => MicrophoneAccess.Denied,
                    PulseAudio.ErrorNoEntity => MicrophoneAccess.NoDevice,
                    _ => MicrophoneAccess.Unavailable,
                });
            }

            var session = new CaptureSession(stream, sampleRate, audioAvailable, levelChanged);
            session._thread.Start();
            return new MicrophoneSessionResult(MicrophoneAccess.Allowed, session);
        }

        private static nint Open(string? device, int sampleRate, out int error)
        {
            var spec = new PulseAudio.SampleSpec { Format = PulseAudio.SampleS16Le, Rate = (uint)sampleRate, Channels = 1 };
            var readBytes = (uint)(Math.Max(1, (int)(sampleRate * ChunkSeconds) / ReadsPerChunk) * sizeof(short));
            var attributes = new PulseAudio.BufferAttributes
            {
                MaxLength = uint.MaxValue,
                TargetLength = uint.MaxValue,
                Prebuffer = uint.MaxValue,
                MinimumRequest = uint.MaxValue,
                FragmentSize = readBytes,
            };
            return PulseAudio.pa_simple_new(null, "Wino Mail", PulseAudio.StreamRecord, device, "Wino Assistant", &spec, 0, &attributes, out error);
        }

        private void Run()
        {
            var read = new byte[_readBytes];
            try
            {
                while (!_stopping)
                {
                    int result, error;
                    fixed (byte* buffer = read)
                        result = PulseAudio.pa_simple_read(_stream, buffer, (nuint)read.Length, out error);
                    if (result < 0)
                    {
                        Serilog.Log.Warning("The microphone stopped: {Error}.", PulseAudio.Error(error));
                        break;
                    }
                    if (_stopping && _audioAvailable is null) break;

                    var peak = 0;
                    for (var offset = 0; offset < read.Length; offset += sizeof(short))
                        peak = Math.Max(peak, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(read.AsSpan(offset))));

                    // Apple's curve: a speaking voice peaks well below full scale, so normal speech fills most of the meter.
                    _level = Math.Max(Math.Clamp(Math.Sqrt(peak / 32768.0) * 1.4, 0, 1), _level - ReleasePerSecond * _readSeconds);
                    if (!_stopping) Report(_level);

                    if (_audioAvailable is null) continue;
                    read.CopyTo(_chunk, _chunkLength);
                    _chunkLength += read.Length;
                    if (_chunkLength == _chunk.Length) Deliver(TakeChunk());
                }

                if (_audioAvailable is not null && _chunkLength > 0) Deliver(TakeChunk());
            }
            catch (Exception exception)
            {
                Serilog.Log.Warning(exception, "The microphone thread failed.");
            }
            finally
            {
                PulseAudio.pa_simple_free(_stream);
            }
        }

        private byte[] TakeChunk()
        {
            var bytes = _chunk.AsSpan(0, _chunkLength).ToArray();
            _chunkLength = 0;
            return bytes;
        }

        /// <summary>Stops after the read in progress (about 33 ms), delivers the last partial chunk and closes the stream.</summary>
        public void Dispose()
        {
            if (_stopping) return;
            _stopping = true;
            if (Thread.CurrentThread != _thread && !_thread.Join(TimeSpan.FromSeconds(1)))
                Serilog.Log.Debug("The microphone thread did not stop within a second; it closes the stream when its read returns.");
        }

        private void Deliver(byte[] chunk)
        {
            try { _audioAvailable?.Invoke(chunk); }
            catch (Exception exception) { Serilog.Log.Debug(exception, "A microphone audio handler failed."); }
        }

        private void Report(double level)
        {
            try { _levelChanged(level); }
            catch (Exception exception) { Serilog.Log.Debug(exception, "A microphone level handler failed."); }
        }
    }
}
