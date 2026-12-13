using AppKit;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.MacOS.Infrastructure.CommandPalette;
using Wino.Mail.ViewModels.CommandPalette;

namespace Wino.Mail.MacOS;

/// <summary>
/// The command palette for every user: View › Command Palette carries the in-app shortcut (⇧⌘O unless the user chose
/// another one) and sends <see cref="CommandPaletteToggleRequested"/>; the shared <see cref="CommandPaletteController"/>
/// opens and closes <see cref="MacCommandPaletteHost"/>. It opens only over a visible main window that has no sheet
/// or modal dialog and while the app is not locked.
/// </summary>
public sealed partial class AppDelegate
{
    private readonly object _paletteRecipient = new();
    private MacCommandPaletteHost? _paletteHost;
    private CommandPaletteController? _paletteController;
    private NSMenuItem? _paletteMenuItem;

    partial void CommandPaletteServicesReady()
    {
        if (_services is not { } services) return;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() => StartCommandPalette(services));
    }

    partial void CommandPaletteStopping()
    {
        _services?.GetService<IMessenger>()?.UnregisterAll(_paletteRecipient);
        try
        {
            _paletteController?.Dispose();
            _paletteHost?.Dispose();
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Command palette cleanup failed.");
        }

        _paletteController = null;
        _paletteHost = null;
    }

    private void StartCommandPalette(IServiceProvider services)
    {
        if (_terminating || _paletteController is not null) return;

        try
        {
            _paletteHost = new MacCommandPaletteHost(services.GetRequiredService<CommandPaletteViewModel>(), CanOpenCommandPalette,
                () => _shellWindow ? _window : null, () => _paletteMenuItem);
            _paletteController = new CommandPaletteController(_paletteHost, services);
            _paletteController.Start();
#if DEBUG
            Views.CommandPalette.CommandPaletteDebug.Register(() => _paletteHost, () => _paletteController, () => _paletteMenuItem, () => _window);
#endif
            services.GetRequiredService<IMessenger>().Register<PreferenceChangedMessage>(_paletteRecipient, (_, message) =>
            {
                if (message.PropertyName is nameof(IPreferencesService.IsCommandPaletteEnabled)
                    or nameof(IPreferencesService.CommandPaletteHotKeyKey)
                    or nameof(IPreferencesService.CommandPaletteHotKeyModifiers))
                    NSApplication.SharedApplication.BeginInvokeOnMainThread(ApplyCommandPaletteShortcut);
            });
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Failed to start the command palette. Continuing without it.");
            CommandPaletteStopping();
        }

        ApplyCommandPaletteShortcut();
    }

    private bool CanOpenCommandPalette()
    {
        if (_terminating || !_shellWindow || _window is not { IsVisible: true, IsMiniaturized: false } window) return false;
        if (window.AttachedSheet is not null || NSApplication.SharedApplication.ModalWindow is not null) return false;
        return _services?.GetService<IAppLockService>() is not { IsLocked: true };
    }

    /// <summary>View › Command Palette. Only the installed menu keeps the item; a menu built for retitling gets a copy.</summary>
    private NSMenuItem CommandPaletteMenuItem(bool install)
    {
        var item = new NSMenuItem(Translator.CommandPalette_Title, (_, _) => ToggleCommandPalette()) { Hidden = _paletteController is null };
        if (install) _paletteMenuItem = item;
        return item;
    }

    private void ToggleCommandPalette()
    {
        if (_paletteController is not null) _services?.GetService<IMessenger>()?.Send(new CommandPaletteToggleRequested());
    }

    /// <summary>Shows the item with the palette's shortcut while the palette is on; hides it and frees the keys while it is off.</summary>
    private void ApplyCommandPaletteShortcut()
    {
        if (_terminating || _paletteMenuItem is not { } item) return;

        var palette = _paletteController is null ? null : _services?.GetService<ICommandPaletteService>();
        var key = string.Empty;
        NSEventModifierMask mask = 0;
        if (palette is { IsEnabled: true } && TryGetKeyEquivalent(palette.Gesture.Key, palette.Gesture.Modifiers, out var paletteKey, out var paletteMask, allowOptionOnly: true))
        {
            key = paletteKey;
            mask = paletteMask;
        }

        item.Hidden = palette is not { IsEnabled: true };
        if (item.KeyEquivalent != key) item.KeyEquivalent = key;
        if (item.KeyEquivalentModifierMask != mask) item.KeyEquivalentModifierMask = mask;
    }
}
