using System.Diagnostics;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;
using Wino.Mail.Controls.Core.VoiceBubble;
using Wino.Mail.Controls.Linux.VoiceBubble;
using Wino.Mail.ViewModels.Voice;
using Wino.Platform.Linux.Voice;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Infrastructure.Voice;

/// <summary>
/// The Linux window around the voice bubble: a small undecorated, non-resizable top-level window with a transparent
/// background that follows the bubble's natural size, transient for the main window while it is shown. Wayland lets no
/// client place a window, so <see cref="Show"/> ignores the position and the compositor decides.
///
/// The desktop owns the keys (GlobalShortcuts portal): <see cref="TrySetHotKey"/> only records whether a mode's
/// shortcut is on and binds the portal session once; an activation of a mode that is off is dropped. The same two
/// keys are application accelerators (<see cref="PressInApp"/>) so they also work while Wino has the focus without the
/// portal. Main thread only, except <see cref="Post"/>.
/// </summary>
internal sealed class LinuxVoiceBubbleHost : IVoiceBubbleHost, IDisposable
{
    private const uint FrameIntervalMilliseconds = 16;

    private readonly int _mainThreadId = Environment.CurrentManagedThreadId;
    private readonly LinuxGlobalShortcuts _shortcuts;
    private readonly Func<Gtk.Window?> _mainWindow;
    private readonly Action _shortcutsChanged;
    private readonly WinoVoiceBubble _bubble;
    private readonly Gtk.Window _window;
    private readonly Stopwatch _frameClock = new();
    private bool _voiceEnabled;
    private bool _textEnabled;
    private bool _bindRequested;
    private bool _wantsFrames;
    private uint _frameSource;
    private TimeSpan _lastFrame;
    private bool _disposed;

    /// <param name="shortcutsChanged">Runs on the main thread after the portal bound the shortcuts.</param>
    public LinuxVoiceBubbleHost(Gtk.Application application, Func<Gtk.Window?> mainWindow, LinuxGlobalShortcuts shortcuts, Action shortcutsChanged)
    {
        _shortcuts = shortcuts;
        _mainWindow = mainWindow;
        _shortcutsChanged = shortcutsChanged;
        _bubble = new WinoVoiceBubble(Program.ApplicationId);

        _window = Gtk.Window.New();
        _window.SetTitle(Translator.VoiceControlSettings_Title);
        _window.SetDecorated(false);
        _window.SetResizable(false);
        _window.AddCssClass(WinoVoiceBubble.WindowCssClass);
        _window.SetChild(_bubble.Root);
        _window.SetApplication(application);
        WinoA11y.Label(_window, Translator.VoiceControlSettings_Title);
        // The bubble ends itself (Escape, Cancel, the dismiss countdown); a compositor close would leave the controller
        // in a state no window shows, so the request is refused. The window lives as long as this host.
        _window.OnCloseRequest += static (_, _) => true;

        _shortcuts.Activated += ShortcutActivated;
    }

    private string? _activationToken;

    public IVoiceBubbleView Bubble => _bubble;

    public event EventHandler<VoiceBubbleInputMode>? HotKeyPressed;

    public event EventHandler<double>? FrameRendered;

    public bool IsShown => !_disposed && _window.GetVisible();

    public bool IsEnabled(VoiceBubbleInputMode mode) => mode == VoiceBubbleInputMode.Text ? _textEnabled : _voiceEnabled;

    public void Show(VoiceBubblePosition position)
    {
        if (_disposed) return;

        var main = _mainWindow();
        _window.SetTransientFor(main is not null && main.GetVisible() ? main : null);
        // Without the portal's activation token GNOME may show the bubble unfocused behind another app's window.
        if (_activationToken is { } token) _window.SetStartupId(token);
        _activationToken = null;
        _window.Present();
        UpdateFrameSource();
    }

    public void Hide()
    {
        if (_disposed) return;
        _window.SetVisible(false);
        UpdateFrameSource();
    }

    public bool CanRegisterHotKey(HotKeyGesture gesture) => true;

    public bool TrySetHotKey(VoiceBubbleInputMode mode, HotKeyGesture? gesture)
    {
        if (_disposed) return false;

        if (mode == VoiceBubbleInputMode.Text) _textEnabled = gesture is not null;
        else _voiceEnabled = gesture is not null;

        if (gesture is not null && !_bindRequested)
        {
            _bindRequested = true;
            _ = BindAsync();
        }
        return true;
    }

    /// <summary>The in-app accelerator or a Debug action pressed the shortcut of <paramref name="mode"/>.</summary>
    public void PressInApp(VoiceBubbleInputMode mode) => Press(mode, "application");

    public void StartFrames()
    {
        _wantsFrames = true;
        UpdateFrameSource();
    }

    public void StopFrames()
    {
        _wantsFrames = false;
        UpdateFrameSource();
    }

    public void Post(Action action)
    {
        if (Environment.CurrentManagedThreadId == _mainThreadId)
        {
            action();
            return;
        }

        GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_DEFAULT, () =>
        {
            try { action(); }
            catch (Exception exception) { Serilog.Log.Error(exception, "A voice bubble update failed."); }
            return false;
        });
    }

    public string Describe()
        => $"shown={IsShown} active={_window.IsActive} transient={_window.GetTransientFor() is not null} frames={_frameSource != 0} " +
           $"voiceKey={_voiceEnabled} textKey={_textEnabled} portal={_shortcuts.IsAvailable} bound={_shortcuts.IsBound} " +
           $"voiceTrigger={_shortcuts.TriggerDescription(LinuxGlobalShortcuts.VoiceShortcutId) ?? "-"} textTrigger={_shortcuts.TriggerDescription(LinuxGlobalShortcuts.TextShortcutId) ?? "-"} " +
           $"bubble[{_bubble.Describe()}]";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _shortcuts.Activated -= ShortcutActivated;
        _wantsFrames = false;
        RemoveFrameSource();
        _bubble.Dispose();
        _window.SetVisible(false);
        _window.Destroy();
    }

    private async Task BindAsync()
    {
        var bound = await _shortcuts.BindAsync();
        Post(() =>
        {
            if (_disposed) return;
            if (!bound) _bindRequested = false;
            _shortcutsChanged();
        });
    }

    /// <summary>The portal's Activated signal for <paramref name="id"/>; Debug actions call it to run the same path.</summary>
    internal void ShortcutActivated(string id, string? activationToken = null)
    {
        _activationToken = activationToken;
        if (id == LinuxGlobalShortcuts.VoiceShortcutId) Press(VoiceBubbleInputMode.Voice, "portal");
        else if (id == LinuxGlobalShortcuts.TextShortcutId) Press(VoiceBubbleInputMode.Text, "portal");
    }

    private void Press(VoiceBubbleInputMode mode, string source)
    {
        if (_disposed) return;
        if (!IsEnabled(mode))
        {
            Serilog.Log.Debug("The assistant shortcut for {Mode} ({Source}) is off; the press is ignored.", mode, source);
            return;
        }
        HotKeyPressed?.Invoke(this, mode);
    }

    private void UpdateFrameSource()
    {
        if (_wantsFrames && IsShown)
        {
            if (_frameSource != 0) return;
            _frameClock.Restart();
            _lastFrame = TimeSpan.Zero;
            _frameSource = GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, FrameIntervalMilliseconds, () =>
            {
                if (_disposed || _frameSource == 0) return false;
                var now = _frameClock.Elapsed;
                var elapsed = _lastFrame == TimeSpan.Zero ? 0 : (now - _lastFrame).TotalSeconds;
                _lastFrame = now;
                try { FrameRendered?.Invoke(this, elapsed); }
                catch (Exception exception) { Serilog.Log.Error(exception, "A voice bubble frame failed."); }
                return true;
            });
            return;
        }

        RemoveFrameSource();
    }

    private void RemoveFrameSource()
    {
        if (_frameSource == 0) return;
        GLib.Functions.SourceRemove(_frameSource);
        _frameSource = 0;
        _frameClock.Stop();
    }
}
