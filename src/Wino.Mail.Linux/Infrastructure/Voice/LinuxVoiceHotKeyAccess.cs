using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Mail.Controls.Core.VoiceBubble;
using Wino.Mail.ViewModels.Voice;
using Wino.Platform.Linux.Voice;

namespace Wino.Mail.Linux.Infrastructure.Voice;

/// <summary>
/// What the Voice Control settings page needs from the assistant shortcuts. The desktop owns the keys through the
/// GlobalShortcuts portal, so there is no recorder: the page shows the desktop's trigger, a switch per shortcut and a
/// way into the desktop's settings. The coordinator attaches the controller while Wino Assistant runs; before that a
/// switch is accepted and applied when it starts. Main thread only.
/// </summary>
public sealed class LinuxVoiceHotKeyAccess
{
    private readonly LinuxGlobalShortcuts _shortcuts;
    private readonly IPreferencesService _preferences;
    private VoiceBubbleController? _controller;

    public LinuxVoiceHotKeyAccess(LinuxGlobalShortcuts shortcuts, IPreferencesService preferences)
    {
        _shortcuts = shortcuts;
        _preferences = preferences;
        _shortcuts.TriggersChanged += () => Changed?.Invoke();
    }

    /// <summary>Raised on the main thread when the triggers, the portal state or the running assistant changed.</summary>
    public event Action? Changed;

    /// <summary>Whether the desktop offers global shortcuts. The first read asks the portal and may block briefly.</summary>
    public bool PortalAvailable => _shortcuts.IsAvailable;

    /// <summary>Whether <see cref="OpenSystemSettings"/> can open the desktop's settings for these shortcuts.</summary>
    public bool CanOpenSystemSettings => _shortcuts.CanConfigure && _shortcuts.IsBound;

    /// <summary>Whether Wino Assistant runs (the entitlement grants it); the shortcuts act only then.</summary>
    public bool IsActive => _controller is not null;

    /// <summary>The desktop's description of the keys for <paramref name="mode"/>, or null when it bound none.</summary>
    public string? TriggerDescription(VoiceBubbleInputMode mode) => _shortcuts.TriggerDescription(ShortcutId(mode));

    /// <summary>Turns the shortcut of <paramref name="mode"/> on or off; false when it could not be applied.</summary>
    public bool TryConfigure(VoiceBubbleInputMode mode, bool enabled)
    {
        var result = _controller?.TryConfigureHotKey(mode, enabled, Gesture(mode)) ?? true;
        Changed?.Invoke();
        return result;
    }

    /// <summary>Opens the desktop's settings for the assistant shortcuts when the portal can; otherwise does nothing.</summary>
    public void OpenSystemSettings() => _shortcuts.Configure();

    /// <summary>Opens the bubble for speaking or typing, as the shortcut does.</summary>
    public void Open(VoiceBubbleInputMode mode) => _controller?.Open(mode);

    internal void Attach(VoiceBubbleController? controller)
    {
        _controller = controller;
        Changed?.Invoke();
    }

    internal void RaiseChanged() => Changed?.Invoke();

    internal static string ShortcutId(VoiceBubbleInputMode mode)
        => mode == VoiceBubbleInputMode.Text ? LinuxGlobalShortcuts.TextShortcutId : LinuxGlobalShortcuts.VoiceShortcutId;

    private HotKeyGesture Gesture(VoiceBubbleInputMode mode) => mode == VoiceBubbleInputMode.Text
        ? new HotKeyGesture(_preferences.VoiceTextHotKeyKey, _preferences.VoiceTextHotKeyModifiers)
        : new HotKeyGesture(_preferences.VoiceHotKeyKey, _preferences.VoiceHotKeyModifiers);
}
