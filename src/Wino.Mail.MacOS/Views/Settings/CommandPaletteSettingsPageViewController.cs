using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.CommandPalette;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings › General › Command palette (Windows CommandPaletteSettingsPage): the on/off switch, the shortcut
/// recorder with its reset button and the reason a recorded shortcut was refused, and clearing the history.
/// The shortcut is in-app (a main menu key equivalent), so recording needs no system hotkey to be suspended.
/// </summary>
public sealed class CommandPaletteSettingsPageViewController(CommandPaletteSettingsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<CommandPaletteSettingsPageViewModel>(viewModel, dispatcher, logger)
{
    private HotKeyRecorderView _recorder = null!;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var enabled = Bind.Switch(vm, nameof(vm.IsEnabled), s => s.IsEnabled, (s, v) => s.IsEnabled = v, Translator.CommandPaletteSettings_EnableTitle);
        var enableCard = Card(Translator.CommandPaletteSettings_EnableTitle, Translator.CommandPaletteSettings_EnableDescription, WinoIconGlyph.Keyboard, enabled);

        _recorder = new HotKeyRecorderView();
        _recorder.WidthAnchor.ConstraintEqualTo(240).Active = true;
        WinoAccessibility.Label(_recorder, Translator.CommandPaletteSettings_ShortcutTitle);
        _recorder.CaptureStarted += RecorderCaptureStarted;
        _recorder.CaptureCanceled += RecorderCaptureCanceled;
        _recorder.Committed += RecorderCommitted;
        _recorder.Cleared += RecorderCleared;
        Bindings.Own(new ActionDisposable(() =>
        {
            _recorder.CaptureStarted -= RecorderCaptureStarted;
            _recorder.CaptureCanceled -= RecorderCaptureCanceled;
            _recorder.Committed -= RecorderCommitted;
            _recorder.Cleared -= RecorderCleared;
        }));
        _recorder.SetGesture(vm.Gesture);

        var reset = Bind.Button(Translator.CommandPaletteSettings_ResetShortcut, () => vm.ResetShortcutCommand.Execute(null));
        reset.ToolTip = $"{Translator.CommandPaletteSettings_ResetShortcut}: {vm.DefaultGestureText}";
        var shortcutCard = Card(Translator.CommandPaletteSettings_ShortcutTitle, Translator.CommandPaletteSettings_ShortcutDescription, WinoIconGlyph.None,
            Row(_recorder, reset));

        var error = InfoBar(WinoInfoBarSeverity.Error, null, null);
        error.IsClosable = false;
        Bind.Bind(vm, nameof(vm.ShortcutError), s => s.ShortcutError, message =>
        {
            error.Message = message;
            error.Hidden = string.IsNullOrEmpty(message);
        });

        Bind.Bind(vm, nameof(vm.GestureText), s => s.GestureText, _ =>
        {
            if (!_recorder.IsRecording && !vm.HasShortcutError) _recorder.SetGesture(vm.Gesture);
            reset.Enabled = vm.IsEnabled && !vm.IsDefaultGesture;
        });
        Bind.Bind(vm, nameof(vm.IsEnabled), s => s.IsEnabled, isEnabled =>
        {
            _recorder.IsEnabled = isEnabled;
            reset.Enabled = isEnabled && !vm.IsDefaultGesture;
            if (!isEnabled) vm.ClearShortcutError();
        });

        AddGroup(null, enableCard, shortcutCard, error);

        var status = Bind.Label(vm, nameof(vm.HistoryStatus), s => s.HistoryStatus, WinoStyle.Caption, WinoStyle.SecondaryText);
        var clear = Bind.Button(Translator.CommandPaletteSettings_ClearHistoryButton, vm.ClearHistoryCommand);
        AddGroup(null, Card(Translator.CommandPaletteSettings_ClearHistoryTitle, Translator.CommandPaletteSettings_ClearHistoryDescription, WinoIconGlyph.History,
            Row(status, clear)));
    }

    private void RecorderCaptureStarted(object? sender, EventArgs args) => ViewModel.ClearShortcutError();

    private void RecorderCaptureCanceled(object? sender, EventArgs args)
    {
        ViewModel.ClearShortcutError();
        _recorder.SetGesture(ViewModel.Gesture);
    }

    private async void RecorderCommitted(object? sender, HotKeyGesture gesture)
    {
        try
        {
            if (await ViewModel.TrySetGestureAsync(gesture)) _recorder.SetGesture(ViewModel.Gesture);
            else _recorder.ShowRefused(gesture.Normalize());
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    /// <summary>The ✕ in the recorder turns the palette off, as it turns off the companion's shortcut; the shortcut is kept.</summary>
    private void RecorderCleared(object? sender, EventArgs args)
    {
        _recorder.SetGesture(ViewModel.Gesture);
        ViewModel.IsEnabled = false;
    }
}
