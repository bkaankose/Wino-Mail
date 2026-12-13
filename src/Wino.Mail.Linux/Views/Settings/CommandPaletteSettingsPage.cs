using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels.CommandPalette;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Settings › General › Command palette (Windows CommandPaletteSettingsPage, macOS CommandPaletteSettingsPageViewController):
/// the switch, the shortcut recorder with Reset and the reason a recorded shortcut was refused, and Clear history. The
/// recorder captures keys as the Keyboard shortcuts dialog does: application accelerators are taken away while it
/// listens, so the keys reach it, and given back before the shortcut is checked.
/// </summary>
internal sealed class CommandPaletteSettingsPage(CommandPaletteSettingsPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<CommandPaletteSettingsPageViewModel>(viewModel, services)
{
    private readonly Gtk.Button _recorder = Gtk.Button.New();
    private readonly Gtk.Stack _recorderState = Gtk.Stack.New();
    private readonly Gtk.Box _recorded = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
    private List<(string Action, string[] Accels)>? _suspendedAccels;
    private bool _listening;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var enabled = Settings.Switch(vm, Translator.CommandPaletteSettings_EnableTitle, Translator.CommandPaletteSettings_EnableDescription, WinoIconGlyph.Keyboard,
            nameof(vm.IsEnabled), static s => s.IsEnabled, static (s, v) => s.IsEnabled = v);

        var shortcut = WinoSettingsRows.Action(Translator.CommandPaletteSettings_ShortcutTitle, Translator.CommandPaletteSettings_ShortcutDescription);
        var reset = Settings.Button(Translator.CommandPaletteSettings_ResetShortcut, vm.ResetShortcutCommand);
        reset.SetValign(Gtk.Align.Center);
        Settings.Visible(reset, vm, nameof(vm.IsDefaultGesture), static s => !s.IsDefaultGesture);
        WinoSettingsRows.Suffix(shortcut, reset);
        WinoSettingsRows.Suffix(shortcut, BuildRecorder());
        shortcut.SetActivatableWidget(_recorder);
        Settings.Enabled(shortcut, vm, nameof(vm.IsEnabled), static s => s.IsEnabled);

        var error = WinoSettingsRows.Caption(null);
        error.RemoveCssClass("dim-label");
        error.AddCssClass("error");
        Settings.Bind(vm, nameof(vm.ShortcutError), static s => s.ShortcutError, text => error.SetText(text));
        var errorRow = WinoSettingsRows.Custom(error);
        Settings.Visible(errorRow, vm, nameof(vm.HasShortcutError), static s => s.HasShortcutError);

        AddGroup(null, enabled, shortcut, errorRow);

        var history = WinoSettingsRows.Action(Translator.CommandPaletteSettings_ClearHistoryTitle, Translator.CommandPaletteSettings_ClearHistoryDescription, WinoIconGlyph.History);
        var status = Settings.LabelSuffix(vm, nameof(vm.HistoryStatus), static s => s.HistoryStatus);
        status.AddCssClass("dim-label");
        WinoSettingsRows.Suffix(history, status);
        var clear = Settings.Button(Translator.CommandPaletteSettings_ClearHistoryButton, vm.ClearHistoryCommand);
        clear.SetValign(Gtk.Align.Center);
        WinoSettingsRows.Suffix(history, clear);
        AddGroup(null, history);

        Settings.Bind(vm, nameof(vm.Gesture), static s => s.Gesture, _ => ShowGesture());
        Settings.Own(new ActionDisposable(() => SetListening(false)));
#if DEBUG
        DebugCurrent = this;
        Settings.Own(new ActionDisposable(() =>
        {
            if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
        }));
#endif
    }

#if DEBUG
    internal static CommandPaletteSettingsPage? DebugCurrent { get; private set; }

    internal void DebugArm() => SetListening(true);

    internal string DebugState()
        => $"enabled={ViewModel.IsEnabled} gesture={ShortcutDisplay.Text(ViewModel.Gesture.Modifiers, ViewModel.Gesture.Key)} default={ViewModel.IsDefaultGesture} " +
           $"listening={_listening} error='{ViewModel.ShortcutError}' history='{ViewModel.HistoryStatus}'";
#endif

    /// <summary>The recorder's key path, also used by Debug actions: true when the key was consumed.</summary>
    internal bool HandleKey(uint keyval, Gdk.ModifierType state)
    {
        if (!_listening) return false;
        var modifiers = ShortcutKeys.Modifiers(state);
        var name = Gdk.Functions.KeyvalName(keyval);
        if (name == "Escape" && modifiers == ModifierKeys.None)
        {
            SetListening(false);
            ViewModel.ClearShortcutError();
            return true;
        }
        if (name is "Tab" or "ISO_Left_Tab" && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            SetListening(false);
            return false;
        }
        if (ShortcutKeys.KeyName(keyval) is not { } key) return true;

        SetListening(false);
        _ = RecordAsync(new HotKeyGesture(key, modifiers));
        return true;
    }

    private Gtk.Widget BuildRecorder()
    {
        _recorderState.AddNamed(Gtk.Label.New(Translator.CommandPaletteSettings_ShortcutRecordPrompt), "listening");
        _recorderState.AddNamed(_recorded, "recorded");
        _recorder.SetChild(_recorderState);
        _recorder.SetValign(Gtk.Align.Center);
        _recorder.SetSizeRequest(160, -1);

        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        _recorder.AddController(keys);
        Settings.Own(GtkSignals.Connect<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h,
            (_, args) => HandleKey(ShortcutKeys.LayoutIndependent(_recorder.GetDisplay(), args.Keyval, args.Keycode), args.State)));
        Settings.Own(GtkSignals.OnClicked(_recorder, () => SetListening(!_listening)));
        Settings.Own(GtkSignals.OnNotify(_recorder, "has-focus", () =>
        {
            if (!_recorder.HasFocus) SetListening(false);
        }));
        return _recorder;
    }

    private async Task RecordAsync(HotKeyGesture gesture)
    {
        try
        {
            if (!await ViewModel.TrySetGestureAsync(gesture))
                Serilog.Log.Information("The command palette shortcut {Shortcut} was refused.", ShortcutDisplay.Text(gesture.Modifiers, gesture.Key));
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Recording the command palette shortcut failed.");
        }
        if (!IsReleased) ShowGesture();
    }

    private void SetListening(bool listening)
    {
        if (_listening == listening) return;
        _listening = listening;
        if (listening)
        {
            _recorder.AddCssClass("suggested-action");
            SuspendAccelerators();
        }
        else
        {
            _recorder.RemoveCssClass("suggested-action");
            RestoreAccelerators();
        }
        ShowGesture();
    }

    private void ShowGesture()
    {
        if (_listening)
        {
            _recorderState.SetVisibleChildName("listening");
            WinoA11y.Label(_recorder, Translator.CommandPaletteSettings_ShortcutRecordPrompt);
            return;
        }
        var gesture = ViewModel.Gesture;
        while (_recorded.GetFirstChild() is { } child) _recorded.Remove(child);
        _recorded.Append(ShortcutDisplay.Create(gesture.Modifiers, gesture.Key));
        _recorderState.SetVisibleChildName("recorded");
        WinoA11y.Label(_recorder, $"{Translator.CommandPaletteSettings_ShortcutTitle}: {ShortcutDisplay.Text(gesture.Modifiers, gesture.Key)}");
    }

    private void SuspendAccelerators()
    {
        if (Gio.Application.GetDefault() is not Gtk.Application application || _suspendedAccels is not null) return;
        var suspended = new List<(string, string[])>();
        foreach (var action in application.ListActionDescriptions())
        {
            var accels = application.GetAccelsForAction(action);
            if (accels.Length == 0) continue;
            suspended.Add((action, accels));
            application.SetAccelsForAction(action, []);
        }
        _suspendedAccels = suspended;
    }

    private void RestoreAccelerators()
    {
        if (Gio.Application.GetDefault() is not Gtk.Application application || _suspendedAccels is not { } suspended) return;
        _suspendedAccels = null;
        foreach (var (action, accels) in suspended) application.SetAccelsForAction(action, accels);
    }
}
