using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Wino.Platform.Linux.Native;

/// <summary>
/// The PulseAudio client libraries, which PipeWire serves through pipewire-pulse. Capture uses the blocking simple API;
/// the device list uses a short-lived main loop and context. Only non-variadic functions are bound.
/// </summary>
internal static unsafe partial class PulseAudio
{
    private const string Library = "libpulse.so.0";
    private const string SimpleLibrary = "libpulse-simple.so.0";

    public const int StreamRecord = 2;
    public const int SampleS16Le = 3;
    public const int ContextNoAutospawn = 1;
    public const int ContextReady = 4;
    public const int ContextFailed = 5;
    public const int ContextTerminated = 6;
    public const int OperationRunning = 0;
    public const int ErrorAccess = 1;
    public const int ErrorNoEntity = 5;

    private static readonly Lazy<bool> Loadable = new(static () =>
        NativeLibrary.TryLoad(SimpleLibrary, out _) && NativeLibrary.TryLoad(Library, out _));

    public static bool IsAvailable
    {
        get
        {
#if DEBUG
            if (Environment.GetEnvironmentVariable("WINO_NO_PULSE") == "1") return false;
#endif
            return Loadable.Value;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SampleSpec
    {
        public int Format;
        public uint Rate;
        public byte Channels;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BufferAttributes
    {
        public uint MaxLength;
        public uint TargetLength;
        public uint Prebuffer;
        public uint MinimumRequest;
        public uint FragmentSize;
    }

    // Only the leading fields of pa_source_info: its tail (volumes, ports, formats) changed between versions, so the
    // struct is only ever read through a pointer and never allocated or sized here.
    [StructLayout(LayoutKind.Sequential)]
    public struct SourceInfo
    {
        public byte* Name;
        public uint Index;
        public byte* Description;
    }

    // The leading fields of pa_server_info, which have not changed since PulseAudio 0.9.
    [StructLayout(LayoutKind.Sequential)]
    public struct ServerInfo
    {
        public byte* UserName;
        public byte* HostName;
        public byte* ServerVersion;
        public byte* ServerName;
        public SampleSpec SampleSpec;
        public byte* DefaultSinkName;
        public byte* DefaultSourceName;
    }

    public static string Error(int code)
    {
        try { return Marshal.PtrToStringUTF8(pa_strerror(code)) ?? code.ToString(System.Globalization.CultureInfo.InvariantCulture); }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException) { return code.ToString(System.Globalization.CultureInfo.InvariantCulture); }
    }

    [LibraryImport(SimpleLibrary, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint pa_simple_new(string? server, string name, int direction, string? device, string streamName,
        SampleSpec* sampleSpec, nint channelMap, BufferAttributes* attributes, out int error);

    [LibraryImport(SimpleLibrary)]
    public static partial int pa_simple_read(nint simple, byte* data, nuint bytes, out int error);

    [LibraryImport(SimpleLibrary)]
    public static partial void pa_simple_free(nint simple);

    [LibraryImport(Library)]
    public static partial nint pa_strerror(int error);

    [LibraryImport(Library)]
    public static partial nint pa_mainloop_new();

    [LibraryImport(Library)]
    public static partial nint pa_mainloop_get_api(nint mainloop);

    [LibraryImport(Library)]
    public static partial int pa_mainloop_prepare(nint mainloop, int timeoutMicroseconds);

    [LibraryImport(Library)]
    public static partial int pa_mainloop_poll(nint mainloop);

    [LibraryImport(Library)]
    public static partial int pa_mainloop_dispatch(nint mainloop);

    [LibraryImport(Library)]
    public static partial void pa_mainloop_free(nint mainloop);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial nint pa_context_new(nint api, string name);

    [LibraryImport(Library)]
    public static partial int pa_context_connect(nint context, nint server, int flags, nint spawnApi);

    [LibraryImport(Library)]
    public static partial int pa_context_get_state(nint context);

    [LibraryImport(Library)]
    public static partial int pa_context_errno(nint context);

    [LibraryImport(Library)]
    public static partial void pa_context_disconnect(nint context);

    [LibraryImport(Library)]
    public static partial void pa_context_unref(nint context);

    [LibraryImport(Library)]
    public static partial nint pa_context_get_source_info_list(nint context,
        delegate* unmanaged[Cdecl]<nint, SourceInfo*, int, nint, void> callback, nint userData);

    [LibraryImport(Library)]
    public static partial nint pa_context_get_server_info(nint context,
        delegate* unmanaged[Cdecl]<nint, ServerInfo*, nint, void> callback, nint userData);

    [LibraryImport(Library)]
    public static partial int pa_operation_get_state(nint operation);

    [LibraryImport(Library)]
    public static partial void pa_operation_unref(nint operation);

    public static string? Utf8(byte* text) => text is null ? null : Marshal.PtrToStringUTF8((nint)text);

    /// <summary>
    /// The sources and the default source name, from one connection to the sound server. Monitors of outputs are
    /// skipped. Null when the server cannot be reached within <paramref name="timeout"/>.
    /// </summary>
    public static (List<(string Name, string Description)> Sources, string? DefaultSource)? ListSources(TimeSpan timeout)
    {
        var mainloop = pa_mainloop_new();
        if (mainloop == 0) return null;
        var context = nint.Zero;
        var listing = new SourceListing();
        var handle = GCHandle.Alloc(listing);
        try
        {
            context = pa_context_new(pa_mainloop_get_api(mainloop), "Wino Mail");
            if (context == 0 || pa_context_connect(context, 0, ContextNoAutospawn, 0) < 0) return null;

            var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
            while (true)
            {
                var state = pa_context_get_state(context);
                if (state == ContextReady) break;
                if (state is ContextFailed or ContextTerminated || !Step(mainloop, deadline))
                {
                    Serilog.Log.Debug("The sound server could not be reached: {Error}.", Error(pa_context_errno(context)));
                    return null;
                }
            }

            var userData = GCHandle.ToIntPtr(handle);
            var sources = pa_context_get_source_info_list(context, &OnSource, userData);
            var server = pa_context_get_server_info(context, &OnServer, userData);
            try
            {
                while ((sources != 0 && pa_operation_get_state(sources) == OperationRunning) || (server != 0 && pa_operation_get_state(server) == OperationRunning))
                {
                    if (!Step(mainloop, deadline)) return null;
                }
            }
            finally
            {
                if (sources != 0) pa_operation_unref(sources);
                if (server != 0) pa_operation_unref(server);
            }

            return (listing.Sources, listing.DefaultSource);
        }
        finally
        {
            if (context != 0)
            {
                pa_context_disconnect(context);
                pa_context_unref(context);
            }
            pa_mainloop_free(mainloop);
            handle.Free();
        }
    }

    private static bool Step(nint mainloop, long deadline)
    {
        if (Environment.TickCount64 > deadline) return false;
        // prepare takes microseconds; the poll then waits at most that long, so a silent server cannot hang the caller.
        return pa_mainloop_prepare(mainloop, 20_000) >= 0 && pa_mainloop_poll(mainloop) >= 0 && pa_mainloop_dispatch(mainloop) >= 0;
    }

    private sealed class SourceListing
    {
        public List<(string Name, string Description)> Sources { get; } = [];

        public string? DefaultSource { get; set; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnSource(nint context, SourceInfo* info, int endOfList, nint userData)
    {
        try
        {
            if (endOfList != 0 || info is null || GCHandle.FromIntPtr(userData).Target is not SourceListing listing) return;
            var name = Utf8(info->Name);
            // PulseAudio and pipewire-pulse both name the monitor of an output "<sink>.monitor".
            if (string.IsNullOrEmpty(name) || name.EndsWith(".monitor", StringComparison.Ordinal)) return;
            listing.Sources.Add((name, Utf8(info->Description) ?? name));
        }
        catch (Exception exception)
        {
            Serilog.Log.Debug(exception, "A sound source could not be read.");
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnServer(nint context, ServerInfo* info, nint userData)
    {
        try
        {
            if (info is null || GCHandle.FromIntPtr(userData).Target is not SourceListing listing) return;
            listing.DefaultSource = Utf8(info->DefaultSourceName);
        }
        catch (Exception exception)
        {
            Serilog.Log.Debug(exception, "The sound server information could not be read.");
        }
    }
}
