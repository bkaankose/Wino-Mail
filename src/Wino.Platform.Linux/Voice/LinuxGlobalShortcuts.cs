using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Platform.Linux.Native;

namespace Wino.Platform.Linux.Voice;

/// <summary>
/// The Wino Assistant shortcuts through the GlobalShortcuts portal. The desktop owns the keys: Wino proposes a trigger
/// for each id once, and the user accepts or changes it in the desktop's dialog or settings. One session binds both ids
/// for the life of the process. Without the portal <see cref="IsAvailable"/> is false and <see cref="BindAsync"/>
/// returns false; nothing throws.
/// </summary>
public sealed class LinuxGlobalShortcuts(IDispatcher dispatcher, string applicationId)
{
    public const string VoiceShortcutId = "assistant-voice";
    public const string TextShortcutId = "assistant-text";

    private static readonly TimeSpan SessionTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan BindTimeout = TimeSpan.FromMinutes(5);

    private readonly Lazy<uint?> _version = new(() =>
    {
        GlobalShortcutsPortal.HostApplicationId = applicationId;
        return GlobalShortcutsPortal.ReadVersion();
    });
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _triggersLock = new();
    private Dictionary<string, string> _triggers = new(StringComparer.Ordinal);
    private string? _session;
    private bool _bound;

    /// <summary>Raised on the GTK main thread with the shortcut id.</summary>
    public event Action<string, string?>? Activated;

    /// <summary>Raised on the GTK main thread when the desktop reports new triggers.</summary>
    public event Action? TriggersChanged;

    /// <summary>Whether the portal offers global shortcuts. The first read asks the portal and may block briefly.</summary>
    public bool IsAvailable => _version.Value is not null;

    /// <summary>Whether the portal can open the desktop's shortcut settings (interface version 2).</summary>
    public bool CanConfigure => _version.Value >= 2;

    public bool IsBound => _bound;

    /// <summary>The desktop's description of the keys bound to <paramref name="id"/>, or null when none are bound.</summary>
    public string? TriggerDescription(string id)
    {
        lock (_triggersLock)
            return _triggers.TryGetValue(id, out var trigger) ? trigger : null;
    }

    /// <summary>Creates the session and binds both shortcuts; the desktop may ask the user first. True once bound.</summary>
    public async Task<bool> BindAsync()
    {
        try
        {
            if (!await Task.Run(() => IsAvailable).ConfigureAwait(false)) return false;
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_bound) return true;
                if (_session is null && !await CreateSessionAsync().ConfigureAwait(false)) return false;
                if (_session is not { } session) return false;
                var response = await GlobalShortcutsPortal.RequestAsync(dispatcher, "BindShortcuts", token => GLib.Variant.NewTuple(
                [
                    GLib.Variant.NewObjectPath(session),
                    GLib.Variant.NewArray(GLib.VariantType.New("(sa{sv})"),
                    [
                        Shortcut(VoiceShortcutId, Translator.Linux_Keymap_AssistantVoice, "CTRL+ALT+p"),
                        Shortcut(TextShortcutId, Translator.Linux_Keymap_AssistantText, "CTRL+ALT+a"),
                    ]),
                    GLib.Variant.NewString(string.Empty),
                    GlobalShortcutsPortal.Options(GlobalShortcutsPortal.Entry("handle_token", GLib.Variant.NewString(token))),
                ]), BindTimeout).ConfigureAwait(false);

                if (response is not { Code: 0 } bound)
                {
                    Serilog.Log.Information("The desktop did not bind the assistant shortcuts (response {Code}).", response?.Code.ToString() ?? "none");
                    return false;
                }

                var shortcuts = bound.Results.LookupValue("shortcuts", GLib.VariantType.New("a(sa{sv})"));
                if (shortcuts is not null) SetTriggers(GlobalShortcutsPortal.ReadTriggers(shortcuts));
                _bound = true;
                Serilog.Log.Information("Assistant shortcuts bound: voice {Voice}, typing {Text}.",
                    TriggerDescription(VoiceShortcutId) ?? "-", TriggerDescription(TextShortcutId) ?? "-");
                return true;
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "The assistant shortcuts could not be bound.");
            return false;
        }
    }

    /// <summary>Opens the desktop's settings for these shortcuts when <see cref="CanConfigure"/>; otherwise does nothing.</summary>
    public void Configure()
    {
        if (!CanConfigure || _session is not { } session) return;
        _ = ConfigureAsync(session);
    }

    private async Task ConfigureAsync(string session)
    {
        try
        {
            await GlobalShortcutsPortal.CallAsync("ConfigureShortcuts", GLib.Variant.NewTuple(
                [GLib.Variant.NewObjectPath(session), GLib.Variant.NewString(string.Empty), GlobalShortcutsPortal.Options()])).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning("The desktop's shortcut settings could not be opened: {Error}", exception.Message);
        }
    }

    private async Task<bool> CreateSessionAsync()
    {
        var sessionToken = "wino" + Guid.NewGuid().ToString("N");
        var response = await GlobalShortcutsPortal.RequestAsync(dispatcher, "CreateSession", token => GLib.Variant.NewTuple(
        [
            GlobalShortcutsPortal.Options(
                GlobalShortcutsPortal.Entry("handle_token", GLib.Variant.NewString(token)),
                GlobalShortcutsPortal.Entry("session_handle_token", GLib.Variant.NewString(sessionToken))),
        ]), SessionTimeout).ConfigureAwait(false);

        if (response is not { Code: 0 } created || GlobalShortcutsPortal.LookupString(created.Results, "session_handle") is not { Length: > 0 } session)
        {
            Serilog.Log.Warning("The global shortcuts session could not be created (response {Code}).", response?.Code.ToString() ?? "none");
            return false;
        }

        _session = session;
        await dispatcher.ExecuteOnUIThread(() =>
        {
            GlobalShortcutsPortal.Subscribe("Activated", OnActivated);
            GlobalShortcutsPortal.Subscribe("ShortcutsChanged", OnShortcutsChanged);
        }).ConfigureAwait(false);
        return true;
    }

    private static GLib.Variant Shortcut(string id, string description, string preferredTrigger) => GLib.Variant.NewTuple(
    [
        GLib.Variant.NewString(id),
        GlobalShortcutsPortal.Options(
            GlobalShortcutsPortal.Entry("description", GLib.Variant.NewString(description)),
            GlobalShortcutsPortal.Entry("preferred_trigger", GLib.Variant.NewString(preferredTrigger))),
    ]);

    private void SetTriggers(Dictionary<string, string> triggers)
    {
        lock (_triggersLock)
            _triggers = triggers;
    }

    private bool IsOwnSession(GLib.Variant parameters) => string.Equals(parameters.GetChildValue(0).GetString(out _), _session, StringComparison.Ordinal);

    private void OnActivated(GLib.Variant parameters)
    {
        try
        {
            if (!IsOwnSession(parameters)) return;
            var id = parameters.GetChildValue(1).GetString(out _);
            if (!string.IsNullOrEmpty(id)) Activated?.Invoke(id, ActivationToken(parameters));
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "A global shortcut activation could not be handled.");
        }
    }

    private static string? ActivationToken(GLib.Variant parameters)
    {
        if (parameters.NChildren() < 4) return null;
        var token = parameters.GetChildValue(3).LookupValue("activation_token", null);
        return token is null ? null : token.GetString(out _);
    }

    private void OnShortcutsChanged(GLib.Variant parameters)
    {
        try
        {
            if (!IsOwnSession(parameters)) return;
            SetTriggers(GlobalShortcutsPortal.ReadTriggers(parameters.GetChildValue(1)));
            TriggersChanged?.Invoke();
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Changed global shortcuts could not be read.");
        }
    }
}
