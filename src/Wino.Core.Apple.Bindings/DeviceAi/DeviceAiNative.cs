using System.Runtime.InteropServices;

namespace Wino.Core.Apple.Bindings.DeviceAi;

/// <summary>P/Invoke surface of WinoDeviceAi.framework (Swift/WinoDeviceAi.swift).</summary>
internal static partial class DeviceAiNative
{
    private const string Library = "@rpath/WinoDeviceAi.framework/WinoDeviceAi";

    [LibraryImport(Library, EntryPoint = "wino_dai_state")]
    internal static partial int State();

    [LibraryImport(Library, EntryPoint = "wino_dai_language", StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static unsafe partial bool Language(string text, byte* buffer, int capacity);

    [LibraryImport(Library, EntryPoint = "wino_dai_generate", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial void Generate(ulong id, string instructions, string prompt, nint callback, nint context);

    [LibraryImport(Library, EntryPoint = "wino_dai_cancel")]
    internal static partial void Cancel(ulong id);

    internal static unsafe nint ReplyCallback => (nint)(delegate* unmanaged<nint, nint, void>)&OnReply;

    [UnmanagedCallersOnly]
    private static void OnReply(nint context, nint json)
    {
        var handle = GCHandle.FromIntPtr(context);
        var reply = handle.Target as TaskCompletionSource<string>;
        handle.Free();
        reply?.TrySetResult(Marshal.PtrToStringUTF8(json) ?? string.Empty);
    }
}
