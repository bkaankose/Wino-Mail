using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.Linux.Native;

/// <summary>
/// <c>org.freedesktop.portal.GlobalShortcuts</c> over the session bus. Requests answer through the <c>Response</c>
/// signal of their request object, subscribed on the predicted path before the call, as in <see cref="BackgroundPortal"/>.
/// Signals are delivered on the main context of the thread that subscribed, so subscriptions are made on the GTK main thread.
/// </summary>
internal static class GlobalShortcutsPortal
{
    public const string Interface = "org.freedesktop.portal.GlobalShortcuts";
    private const string Destination = "org.freedesktop.portal.Desktop";
    private const string ObjectPath = "/org/freedesktop/portal/desktop";

    private static readonly Lock ConnectionLock = new();
    private static Gio.DBusConnection? _connection;

    /// <summary>Set before the first portal call: an unsandboxed app registers it on its own connection.</summary>
    public static string? HostApplicationId { get; set; }

    // xdg-desktop-portal ties a connection to an app id on its first portal call. GTK uses portals on the shared session
    // connection before Wino can register, which leaves it with an empty id that GlobalShortcuts refuses, so this portal
    // gets a private connection that registers the id first.
    public static Gio.DBusConnection Connection()
    {
        lock (ConnectionLock)
        {
            if (_connection is not null) return _connection;
            var address = Gio.Functions.DbusAddressGetForBusSync(Gio.BusType.Session, null);
            _connection = Gio.DBusConnection.NewForAddressSync(address,
                Gio.DBusConnectionFlags.AuthenticationClient | Gio.DBusConnectionFlags.MessageBusConnection, null, null);
            if (HostApplicationId is { Length: > 0 } applicationId) TryRegisterHostApp(_connection, applicationId);
            return _connection;
        }
    }

    /// <summary>The interface version, or null when the portal or the interface is missing.</summary>
    public static uint? ReadVersion()
    {
        try
        {
            var reply = Connection().CallSync(Destination, ObjectPath, "org.freedesktop.DBus.Properties", "Get",
                GLib.Variant.NewTuple([GLib.Variant.NewString(Interface), GLib.Variant.NewString("version")]),
                GLib.VariantType.New("(v)"), Gio.DBusCallFlags.None, 3000, null);
            return reply.GetChildValue(0).GetVariant().GetUint32();
        }
        catch (Exception exception)
        {
            Serilog.Log.Information("Global shortcuts are not available: {Error}", exception.Message);
            return null;
        }
    }

    private static void TryRegisterHostApp(Gio.DBusConnection connection, string applicationId)
    {
        if (BackgroundPortal.IsSandboxed) return;
        try
        {
            connection.CallSync(Destination, ObjectPath, "org.freedesktop.host.portal.Registry", "Register",
                GLib.Variant.NewTuple([GLib.Variant.NewString(applicationId), Options()]), GLib.VariantType.New("()"),
                Gio.DBusCallFlags.None, 3000, null);
        }
        catch (Exception exception)
        {
            Serilog.Log.Debug("The host portal registry did not register the app: {Error}", exception.Message);
        }
    }

    /// <returns>The response code (0 = success) and the results, or null when the call failed or timed out.</returns>
    public static async Task<(uint Code, GLib.Variant Results)?> RequestAsync(IDispatcher dispatcher, string method,
        Func<string, GLib.Variant> parameters, TimeSpan timeout)
    {
        var answer = new TaskCompletionSource<(uint, GLib.Variant)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Gio.DBusConnection? connection = null;
        uint subscription = 0;
        await dispatcher.ExecuteOnUIThread(() =>
        {
            try
            {
                connection = Connection();
                var token = "wino" + Guid.NewGuid().ToString("N");
                var sender = (connection.GetUniqueName() ?? string.Empty).TrimStart(':').Replace('.', '_');
                subscription = DBusSignals.Subscribe(connection, Destination, "org.freedesktop.portal.Request", "Response",
                    $"{ObjectPath}/request/{sender}/{token}",
                    response => answer.TrySetResult((response.GetChildValue(0).GetUint32(), response.GetChildValue(1))));
                connection.CallSync(Destination, ObjectPath, Interface, method, parameters(token), GLib.VariantType.New("(o)"),
                    Gio.DBusCallFlags.None, 10000, null);
            }
            catch (Exception exception)
            {
                Serilog.Log.Warning("The global shortcuts request {Method} failed: {Error}", method, exception.Message);
                answer.TrySetResult(null);
            }
        });

        using var cancellation = new CancellationTokenSource(timeout);
        await using (cancellation.Token.Register(() => answer.TrySetResult(null)))
        {
            var result = await answer.Task;
            await dispatcher.ExecuteOnUIThread(() =>
            {
                if (connection is not null) DBusSignals.Unsubscribe(connection, subscription);
            });
            return result;
        }
    }

    public static uint Subscribe(string member, Action<GLib.Variant> callback)
        => DBusSignals.Subscribe(Connection(), Destination, Interface, member, ObjectPath, callback);

    public static void Unsubscribe(uint subscription) => DBusSignals.Unsubscribe(Connection(), subscription);

    public static Task<GLib.Variant> CallAsync(string method, GLib.Variant parameters)
        => Connection().CallAsync(Destination, ObjectPath, Interface, method, parameters);

    public static GLib.Variant Options(params GLib.Variant[] entries) => GLib.Variant.NewArray(GLib.VariantType.New("{sv}"), entries);

    public static GLib.Variant Entry(string key, GLib.Variant value) => GLib.Variant.NewDictEntry(GLib.Variant.NewString(key), GLib.Variant.NewVariant(value));

    /// <summary>A string or object path from an <c>a{sv}</c> dictionary, whichever type the implementation sent.</summary>
    public static string? LookupString(GLib.Variant dictionary, string key)
    {
        for (nuint index = 0; index < dictionary.NChildren(); index++)
        {
            var entry = dictionary.GetChildValue(index);
            if (entry.GetChildValue(0).GetString(out _) != key) continue;
            var value = entry.GetChildValue(1).GetVariant();
            return value.GetTypeString() is "s" or "o" ? value.GetString(out _) : null;
        }
        return null;
    }

    /// <summary>The <c>trigger_description</c> of each shortcut in an <c>a(sa{sv})</c> list.</summary>
    public static Dictionary<string, string> ReadTriggers(GLib.Variant shortcuts)
    {
        var triggers = new Dictionary<string, string>(StringComparer.Ordinal);
        for (nuint index = 0; index < shortcuts.NChildren(); index++)
        {
            var shortcut = shortcuts.GetChildValue(index);
            var id = shortcut.GetChildValue(0).GetString(out _);
            var trigger = LookupString(shortcut.GetChildValue(1), "trigger_description");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrWhiteSpace(trigger)) triggers[id] = trigger;
        }
        return triggers;
    }
}
