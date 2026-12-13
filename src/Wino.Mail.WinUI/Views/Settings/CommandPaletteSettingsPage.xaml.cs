using System;
using Serilog;
using Windows.System;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;
using Wino.Mail.Controls.HotKeyInput;
using Wino.Mail.WinUI.Views.Abstract;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class CommandPaletteSettingsPage : CommandPaletteSettingsPageAbstract
{
    public CommandPaletteSettingsPage()
    {
        InitializeComponent();
    }

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();

        Bindings.Update();
    }

    public static VirtualKey ToVirtualKey(HotKeyGesture gesture)
        => Enum.TryParse(gesture.Key, true, out VirtualKey key) ? key : VirtualKey.None;

    public static VirtualKeyModifiers ToVirtualModifiers(HotKeyGesture gesture)
    {
        var result = VirtualKeyModifiers.None;
        if (gesture.Modifiers.HasFlag(ModifierKeys.Control))
            result |= VirtualKeyModifiers.Control;
        if (gesture.Modifiers.HasFlag(ModifierKeys.Alt))
            result |= VirtualKeyModifiers.Menu;
        if (gesture.Modifiers.HasFlag(ModifierKeys.Shift))
            result |= VirtualKeyModifiers.Shift;
        if (gesture.Modifiers.HasFlag(ModifierKeys.Windows))
            result |= VirtualKeyModifiers.Windows;
        return result;
    }

    private void ShortcutInput_CaptureStarted(object? sender, EventArgs e) => ViewModel.ClearShortcutError();

    private void ShortcutInput_CaptureCanceled(object? sender, EventArgs e) => ViewModel.ClearShortcutError();

    private async void ShortcutInput_HotKeyCommitted(object? sender, HotKeyCommittedEventArgs e)
    {
        try
        {
            await ViewModel.TrySetGestureAsync(new HotKeyGesture(e.Key.ToString(), ToDomainModifiers(e.Modifiers)));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not save the command palette shortcut.");
        }
    }

    private static ModifierKeys ToDomainModifiers(VirtualKeyModifiers modifiers)
    {
        var result = ModifierKeys.None;
        if (modifiers.HasFlag(VirtualKeyModifiers.Control))
            result |= ModifierKeys.Control;
        if (modifiers.HasFlag(VirtualKeyModifiers.Menu))
            result |= ModifierKeys.Alt;
        if (modifiers.HasFlag(VirtualKeyModifiers.Shift))
            result |= ModifierKeys.Shift;
        if (modifiers.HasFlag(VirtualKeyModifiers.Windows))
            result |= ModifierKeys.Windows;
        return result;
    }
}
