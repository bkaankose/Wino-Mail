using AppKit;
using CoreGraphics;
using Wino.Core.Domain.Models;
using Wino.Mail.MacOS.Infrastructure.Overlay;
using Wino.Mail.MacOS.Views.CommandPalette;
using Wino.Mail.ViewModels.CommandPalette;

namespace Wino.Mail.MacOS.Infrastructure.CommandPalette;

/// <summary>
/// The Mac window of the command palette: the assistant's overlay panel, centred near the top of the key Wino window,
/// shown and hidden without animation. It closes when it stops being the key window (light dismiss); the menu of an
/// inline list does not take the key window, so choosing a value keeps it open.
/// </summary>
internal sealed class MacCommandPaletteHost : ICommandPaletteHost, IDisposable
{
    private const double TopOffset = 120;
    private const double ScreenMargin = 12;

    private readonly CommandPaletteViewController _view;
    private readonly OverlayPanel _panel;
    private readonly Func<bool> _canOpen;
    private readonly Func<NSWindow?> _mainWindow;
    private readonly Func<NSMenuItem?> _ownMenuItem;
    private CGRect _anchor;
    private bool _disposed;

    public MacCommandPaletteHost(CommandPaletteViewModel viewModel, Func<bool> canOpen, Func<NSWindow?> mainWindow, Func<NSMenuItem?> ownMenuItem)
    {
        _canOpen = canOpen;
        _mainWindow = mainWindow;
        _ownMenuItem = ownMenuItem;
        _view = new CommandPaletteViewController(viewModel);
        _panel = new OverlayPanel(_view.View, new CGSize(CommandPaletteViewController.PanelWidth, 300))
        {
            KeyDownFilter = _view.HandleKeyDown
        };
        _panel.KeyResigned += PanelKeyResigned;
        _view.PreferredHeightChanged += PreferredHeightChanged;
    }

    public event EventHandler? Deactivated;

    public bool CanOpen => !_disposed && _canOpen();

    public bool IsVisible => !_disposed && _panel.IsVisible;

    internal CommandPaletteViewController View => _view;

    internal NSPanel Panel => _panel;

    public void Show()
    {
        if (_disposed) return;

        var anchorWindow = NSApplication.SharedApplication.KeyWindow is { } key && key != _panel && key.IsVisible ? key : _mainWindow();
        _anchor = anchorWindow?.Frame ?? NSScreen.MainScreen?.VisibleFrame ?? new CGRect(0, 0, 1440, 900);
        _view.PrepareToShow();
        _panel.AlphaValue = 1;
        _panel.Present(FrameFor(_view.PreferredHeight));
        _view.FocusSearch();
    }

    public void Hide()
    {
        if (_disposed) return;
        _view.CancelChoiceMenu();
        _panel.OrderOut(null);
    }

    /// <summary>The title of a main menu item whose key equivalent is <paramref name="gesture"/>, other than the palette's own.</summary>
    public string? FindPlatformConflict(HotKeyGesture gesture)
    {
        if (!AppDelegate.TryGetKeyEquivalent(gesture.Key, gesture.Modifiers, out var key, out var mask, allowOptionOnly: true)) return null;
        string? owner = null;
        NSApplication.SharedApplication.InvokeOnMainThread(() => owner = FindMenuItem(NSApplication.SharedApplication.MainMenu, key, mask, _ownMenuItem()));
        return owner;
    }

    private static string? FindMenuItem(NSMenu? menu, string key, NSEventModifierMask mask, NSMenuItem? exclude)
    {
        if (menu is null) return null;
        const NSEventModifierMask relevant = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask |
                                             NSEventModifierMask.AlternateKeyMask | NSEventModifierMask.ShiftKeyMask;
        foreach (var item in menu.Items)
        {
            if (item.Submenu is { } submenu && FindMenuItem(submenu, key, mask, exclude) is { } nested) return nested;
            if (item.IsSeparatorItem || string.IsNullOrEmpty(item.KeyEquivalent) || ReferenceEquals(item, exclude)) continue;

            var itemKey = item.KeyEquivalent;
            var itemMask = item.KeyEquivalentModifierMask & relevant;
            if (itemKey.Length == 1 && char.IsUpper(itemKey[0]))
            {
                itemKey = itemKey.ToLowerInvariant();
                itemMask |= NSEventModifierMask.ShiftKeyMask;
            }

            if (string.Equals(itemKey, key, StringComparison.Ordinal) && itemMask == (mask & relevant))
                return item.Title;
        }

        return null;
    }

    private void PanelKeyResigned(object? sender, EventArgs e)
    {
        if (_panel.IsVisible) Deactivated?.Invoke(this, EventArgs.Empty);
    }

    private void PreferredHeightChanged(object? sender, EventArgs e)
    {
        if (_disposed || !_panel.IsVisible) return;
        var frame = FrameFor(_view.PreferredHeight);
        if (frame != _panel.Frame)
        {
            _panel.SetFrame(frame, true);
            _panel.InvalidateShadow();
        }
    }

    /// <summary>Centred on the anchor window, its top edge fixed near the window's top and kept on the window's screen.</summary>
    private CGRect FrameFor(double height)
    {
        var width = CommandPaletteViewController.PanelWidth;
        var x = _anchor.GetMidX() - (width / 2);
        var top = _anchor.GetMaxY() - TopOffset;
        var screen = NSScreen.Screens.FirstOrDefault(candidate => candidate.Frame.Contains(new CGPoint(_anchor.GetMidX(), _anchor.GetMidY()))) ?? NSScreen.MainScreen;
        if (screen?.VisibleFrame is { } area)
        {
            height = Math.Min(height, area.Height - (2 * ScreenMargin));
            x = Math.Clamp(x, area.X + ScreenMargin, Math.Max(area.X + ScreenMargin, area.GetMaxX() - width - ScreenMargin));
            top = Math.Clamp(top, area.Y + ScreenMargin + height, area.GetMaxY() - ScreenMargin);
        }

        return new CGRect(Math.Round(x), Math.Round(top - height), width, Math.Round(height));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _panel.KeyResigned -= PanelKeyResigned;
        _view.PreferredHeightChanged -= PreferredHeightChanged;
        _panel.KeyDownFilter = null;
        _panel.OrderOut(null);
        _panel.Close();
    }
}
