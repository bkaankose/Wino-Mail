using Wino.Core.Domain.Interfaces;

namespace Wino.Platform.Linux.Services;

/// <summary>
/// A screen reader is running when the AT-SPI status on the session bus says so (<c>org.a11y.Status.ScreenReaderEnabled</c>,
/// which the desktops set when their screen reader switch is turned on), when GNOME's screen reader switch is on, or when
/// Orca's bus name has an owner: Orca started by hand or from another desktop's settings sets neither of the first two.
/// Only the standard <c>NameHasOwner</c> call is made; Orca's own interface is not used. The answer is never stored or logged.
/// </summary>
public sealed class LinuxScreenReaderDetector : IScreenReaderDetector
{
    private const string GnomeApplicationsSchema = "org.gnome.desktop.a11y.applications";
    private const string GnomeScreenReaderKey = "screen-reader-enabled";
    private const string OrcaBusName = "org.gnome.Orca.Service";

    public bool IsScreenReaderActive() => ReadAtSpiStatus() || ReadGnomeSwitch() || IsOrcaRunning();

    private static bool IsOrcaRunning()
    {
        try
        {
            var connection = Gio.Functions.BusGetSync(Gio.BusType.Session, null);
            var reply = connection.CallSync("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner",
                GLib.Variant.NewTuple([GLib.Variant.NewString(OrcaBusName)]), GLib.VariantType.New("(b)"), Gio.DBusCallFlags.None, 1000, null);
            return reply.GetChildValue(0).GetBoolean();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool ReadAtSpiStatus()
    {
        try
        {
            var connection = Gio.Functions.BusGetSync(Gio.BusType.Session, null);
            var reply = connection.CallSync("org.a11y.Bus", "/org/a11y/bus", "org.freedesktop.DBus.Properties", "Get",
                GLib.Variant.NewTuple([GLib.Variant.NewString("org.a11y.Status"), GLib.Variant.NewString("ScreenReaderEnabled")]),
                GLib.VariantType.New("(v)"), Gio.DBusCallFlags.None, 1000, null);
            return reply.GetChildValue(0).GetVariant().GetBoolean();
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Other desktops have no such schema; Gio.Settings.New aborts the process for a schema that is not installed.
    private static bool ReadGnomeSwitch()
    {
        try
        {
            if (Gio.SettingsSchemaSource.GetDefault()?.Lookup(GnomeApplicationsSchema, true) is not { } schema || !schema.HasKey(GnomeScreenReaderKey))
                return false;
            return Gio.Settings.New(GnomeApplicationsSchema).GetBoolean(GnomeScreenReaderKey);
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>
/// Hands a result text to the screen reader through <c>gtk_accessible_announce</c> on the window in front. GTK sends it
/// over AT-SPI as an announcement; nothing is spoken when no screen reader listens.
/// </summary>
public sealed class LinuxScreenReaderAnnouncer(IDispatcher dispatcher, Func<Gtk.Window?> currentWindow) : IScreenReaderAnnouncer
{
    public void Announce(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        _ = dispatcher.ExecuteOnUIThread(() =>
        {
            if (currentWindow() is not { } window) return;
            window.Announce(message, Gtk.AccessibleAnnouncementPriority.Medium);
            Serilog.Log.Debug("Accessibility announcement raised ({Length} characters).", message.Length);
        });
    }
}
