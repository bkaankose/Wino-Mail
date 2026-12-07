using System.Runtime.InteropServices;

namespace Wino.Platform.Linux.Native;

/// <summary>
/// D-Bus signal subscriptions through <c>g_dbus_connection_signal_subscribe</c> with a function pointer. Gir.Core's
/// <c>Gio.DBusConnection.SignalSubscribe</c> fails when a signal arrives (its callback marshals the parameters as a
/// SafeHandle from native code, which throws and ends the process), so portal code subscribes here. The callback runs on
/// the main context of the thread that subscribed.
/// </summary>
internal static unsafe partial class DBusSignals
{
    private const string Library = "libgio-2.0.so.0";

    public static uint Subscribe(Gio.DBusConnection connection, string? sender, string? interfaceName, string? member, string? objectPath,
        Action<GLib.Variant> callback)
    {
        var handle = GCHandle.Alloc(callback);
        return g_dbus_connection_signal_subscribe(connection.Handle.DangerousGetHandle(), sender, interfaceName, member, objectPath, null, 0,
            &OnSignal, GCHandle.ToIntPtr(handle), &OnFree);
    }

    public static void Unsubscribe(Gio.DBusConnection connection, uint subscription)
    {
        if (subscription != 0) g_dbus_connection_signal_unsubscribe(connection.Handle.DangerousGetHandle(), subscription);
    }

    [UnmanagedCallersOnly]
    private static void OnSignal(IntPtr connection, IntPtr sender, IntPtr objectPath, IntPtr interfaceName, IntPtr member, IntPtr parameters, IntPtr userData)
    {
        try
        {
            if (GCHandle.FromIntPtr(userData).Target is Action<GLib.Variant> callback)
                callback(new GLib.Variant(new GLib.Internal.VariantUnownedHandle(parameters).OwnedCopy()));
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "A D-Bus signal could not be handled.");
        }
    }

    [UnmanagedCallersOnly]
    private static void OnFree(IntPtr userData) => GCHandle.FromIntPtr(userData).Free();

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    private static partial uint g_dbus_connection_signal_subscribe(IntPtr connection, string? sender, string? interfaceName, string? member,
        string? objectPath, string? arg0, int flags,
        delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void> callback, IntPtr userData,
        delegate* unmanaged<IntPtr, void> userDataFreeFunc);

    [LibraryImport(Library)]
    private static partial void g_dbus_connection_signal_unsubscribe(IntPtr connection, uint subscription);
}
