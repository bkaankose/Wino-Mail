using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Infrastructure.Overlay;

/// <summary>
/// The undecorated, non-resizable top-level window that Wino Assistant's bubble and the command palette float in: it
/// follows its content's natural size, is transient for the main window while it is shown, and appears and hides
/// without animation. Wayland lets no client place a window, so the compositor decides where it shows. A close request
/// from the compositor is refused: the owner hides the window, and it lives as long as the owner. Main thread only.
/// </summary>
internal sealed class OverlayWindow : IDisposable
{
    // GTK can report the window inactive for a moment while focus moves into one of its own popovers.
    private const uint DeactivationCheckMilliseconds = 120;

    private readonly Func<Gtk.Window?> _mainWindow;
    private readonly IDisposable _activeChanged;
    private uint _deactivationCheck;
    private bool _wasActive;
    private bool _disposed;

    /// <param name="application">The application the window joins, so application accelerators fire in it; null keeps them out.</param>
    public OverlayWindow(string title, string cssClass, Gtk.Widget child, Gtk.Application? application, Func<Gtk.Window?> mainWindow)
    {
        _mainWindow = mainWindow;
        Window = Gtk.Window.New();
        Window.SetTitle(title);
        Window.SetDecorated(false);
        Window.SetResizable(false);
        Window.AddCssClass(cssClass);
        Window.SetChild(child);
        if (application is not null) Window.SetApplication(application);
        WinoA11y.Label(Window, title);
        Window.OnCloseRequest += static (_, _) => true;
        _activeChanged = GtkSignals.OnNotify(Window, "is-active", ActiveChanged);
    }

    public Gtk.Window Window { get; }

    public bool IsShown => !_disposed && Window.GetVisible();

    public bool IsActive => !_disposed && Window.IsActive;

    /// <summary>The shown window lost the focus to another window (light dismiss); not raised by <see cref="Hide"/>.</summary>
    public event Action? Deactivated;

    /// <param name="activationToken">The startup id that lets the compositor focus a window shown from outside the app.</param>
    public void Show(string? activationToken = null)
    {
        if (_disposed) return;
        var main = _mainWindow();
        Window.SetTransientFor(main is not null && main.GetVisible() ? main : null);
        if (activationToken is not null) Window.SetStartupId(activationToken);
        Window.Present();
    }

    public void Hide()
    {
        if (_disposed) return;
        CancelDeactivationCheck();
        _wasActive = false;
        Window.SetVisible(false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Deactivated = null;
        CancelDeactivationCheck();
        _activeChanged.Dispose();
        Window.SetVisible(false);
        Window.Destroy();
    }

    private void ActiveChanged()
    {
        if (_disposed) return;
        if (Window.IsActive)
        {
            _wasActive = true;
            CancelDeactivationCheck();
            return;
        }
        if (!_wasActive || !Window.GetVisible() || _deactivationCheck != 0) return;
        _deactivationCheck = GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, DeactivationCheckMilliseconds, () =>
        {
            _deactivationCheck = 0;
            if (_disposed || Window.IsActive || !Window.GetVisible()) return false;
            _wasActive = false;
            try { Deactivated?.Invoke(); }
            catch (Exception exception) { Serilog.Log.Error(exception, "An overlay window deactivation handler failed."); }
            return false;
        });
    }

    private void CancelDeactivationCheck()
    {
        if (_deactivationCheck == 0) return;
        GLib.Functions.SourceRemove(_deactivationCheck);
        _deactivationCheck = 0;
    }
}
