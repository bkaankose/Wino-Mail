using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Mail.Linux.Infrastructure.Overlay;
using Wino.Mail.Linux.Views.CommandPalette;
using Wino.Mail.ViewModels.CommandPalette;

namespace Wino.Mail.Linux.Infrastructure.CommandPalette;

/// <summary>
/// The palette's window on Linux: an <see cref="OverlayWindow"/> around <see cref="CommandPaletteView"/>, transient for
/// the main window and placed by the compositor. It is not an application window, so no application accelerator fires
/// while it has the focus; the view closes it with the palette's own shortcut. Losing the focus to another window closes
/// it (light dismiss); the view's own popovers keep the window active. Main thread only.
/// </summary>
internal sealed class LinuxCommandPaletteHost : ICommandPaletteHost, IDisposable
{
    private readonly IServiceProvider _services;
    private readonly IAppLockService _appLock;
    private readonly OverlayWindow _window;
    private bool _disposed;

    public LinuxCommandPaletteHost(IServiceProvider services)
    {
        _services = services;
        _appLock = services.GetRequiredService<IAppLockService>();
        View = new CommandPaletteView(services.GetRequiredService<CommandPaletteViewModel>(), services.GetRequiredService<ICommandPaletteService>(),
            services.GetRequiredService<IMessenger>(), services.GetRequiredService<IDispatcher>());
        _window = new OverlayWindow(Translator.CommandPalette_Title, CommandPaletteStyle.Window, View.Root, application: null, () => MainWindow);
        _window.Deactivated += WindowDeactivated;
    }

    public event EventHandler? Deactivated;

    internal CommandPaletteView View { get; }

    internal OverlayWindow Window => _window;

    public bool IsShown => _window.IsShown;

    public bool CanOpen
        => !_disposed
           && !_appLock.IsLocked
           && _services.GetService<AppLockCoordinator>()?.IsLocked != true
           && MainWindow is { } main && main.GetVisible();

    private Gtk.Window? MainWindow => _services.GetService<GtkNavigationService>()?.MainWindow?.Window;

    public void Show()
    {
        if (_disposed) return;
        _window.Show();
        View.Shown();
    }

    public void Hide()
    {
        if (_disposed) return;
        _window.Hide();
    }

    public string? FindPlatformConflict(HotKeyGesture gesture)
    {
        if (ShortcutKeys.Accelerator(gesture.Modifiers, gesture.Key) is not { } accelerator
            || !ShortcutKeys.TryParseAccelerator(accelerator, out var keyval, out var state)) return null;

        if (LinuxKeymap.Match(keyval, state, includeGlobal: true) is { } fixedKey) return fixedKey.Title();

        if (Gio.Application.GetDefault() is not Gtk.Application application) return null;
        var own = AppActions.Detailed(AppActions.CommandPalette);
        foreach (var action in application.GetActionsForAccel(accelerator))
        {
            if (action == own) continue;
            var name = action.StartsWith("app.", StringComparison.Ordinal) ? action[4..] : action;
            return LinuxKeymap.Find(name)?.Title() ?? name;
        }
        return null;
    }

    public string Describe()
        => $"shown={IsShown} active={_window.IsActive} canOpen={CanOpen} transient={_window.Window.GetTransientFor() is not null} " +
           $"width={_window.Window.GetWidth()} height={_window.Window.GetHeight()}";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _window.Deactivated -= WindowDeactivated;
        _window.Dispose();
        View.Dispose();
        Deactivated = null;
    }

    private void WindowDeactivated() => Deactivated?.Invoke(this, EventArgs.Empty);
}
