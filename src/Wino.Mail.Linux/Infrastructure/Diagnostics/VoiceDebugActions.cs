#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Core.VoiceBubble;
using Wino.Mail.Linux.Infrastructure.Voice;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

internal static partial class ReaderDebugActions
{
    static partial void RegisterVoice(Adw.Application application, Func<IServiceProvider?> services) => VoiceDebugActions.Register(application, services);
}

/// <summary>
/// <c>debug-voice</c> <c>as</c> drives the running Wino Assistant: <c>status</c> (window, shortcuts, triggers and what
/// gates them), <c>open voice|text</c> (the settings page's path), <c>hotkey-fire &lt;id&gt;</c> (a portal activation of
/// <c>assistant-voice</c> or <c>assistant-text</c>, dropped while its switch is off), <c>app-key voice|text</c> (the in-app
/// accelerator), <c>type &lt;text&gt;</c> (types the request into the bubble and sends it, so a typed request runs without
/// keys) and <c>confirm</c> (the plan's Yes). One log line <c>Debug action debug-voice &lt;verb&gt;: &lt;result&gt;</c>; a last
/// argument ending in .txt also receives it.
/// </summary>
internal static class VoiceDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-voice", GLib.VariantType.New("as"));
        action.OnActivate += (_, args) => Run(services, args.Parameter?.GetStrv(out var _) ?? []);
        application.AddAction(action);
    }

    private static void Run(Func<IServiceProvider?> services, string[] arguments)
    {
        var verb = arguments.Length > 0 ? arguments[0] : string.Empty;
        string? path = arguments.Length > 1 && arguments[^1].EndsWith(".txt", StringComparison.Ordinal) ? arguments[^1] : null;
        var rest = arguments.Length > 1 ? arguments[1..(path is null ? arguments.Length : arguments.Length - 1)] : [];
        string result;
        try
        {
            var provider = services() ?? throw new InvalidOperationException("no services");
            var coordinator = provider.GetRequiredService<LinuxVoiceCoordinator>();
            var access = provider.GetRequiredService<LinuxVoiceHotKeyAccess>();
            switch (verb)
            {
                case "status":
                    result = Status(provider, coordinator, access);
                    break;
                case "open":
                    access.Open(Mode(rest));
                    result = Status(provider, coordinator, access);
                    break;
                case "hotkey-fire":
                    (coordinator.Host ?? throw new InvalidOperationException("Wino Assistant is not running.")).ShortcutActivated(rest.Length > 0 ? rest[0] : string.Empty);
                    result = Status(provider, coordinator, access);
                    break;
                case "app-key":
                    coordinator.PressShortcut(Mode(rest));
                    result = Status(provider, coordinator, access);
                    break;
                case "type":
                    var text = string.Join(' ', rest);
                    if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Text is required.");
                    (coordinator.Controller ?? throw new InvalidOperationException("Wino Assistant is not running.")).DebugSendTyped(text, null);
                    result = "sent: " + text;
                    break;
                case "confirm":
                    (coordinator.Controller ?? throw new InvalidOperationException("Wino Assistant is not running.")).DebugConfirm();
                    result = "confirmed";
                    break;
                default:
                    result = "verbs: status, open voice|text, hotkey-fire assistant-voice|assistant-text, app-key voice|text, type <text>, confirm";
                    break;
            }
        }
        catch (Exception exception)
        {
            result = "error: " + exception.Message;
            Serilog.Log.Error(exception, "Debug action debug-voice {Verb} failed.", verb);
        }
        Serilog.Log.Information("Debug action debug-voice {Verb}: {Result}", verb, result);
        if (path is not null) DebugActions.WriteText(path, result);
    }

    private static VoiceBubbleInputMode Mode(string[] rest)
        => rest.Length > 0 && rest[0] == "text" ? VoiceBubbleInputMode.Text : VoiceBubbleInputMode.Voice;

    private static string Status(IServiceProvider provider, LinuxVoiceCoordinator coordinator, LinuxVoiceHotKeyAccess access)
    {
        var preferences = provider.GetRequiredService<IPreferencesService>();
        var entitlement = provider.GetRequiredService<IWinoAccountIntelligenceSnapshotService>().CurrentEntitlement;
        var host = coordinator.Host?.Describe() ?? "no voice host";
        return $"{host} running={access.IsActive} intelligence={entitlement.CanAccessSurfaces} enabled={preferences.IsVoiceControlEnabled} " +
               $"voiceSwitch={preferences.IsVoiceHotKeyEnabled} textSwitch={preferences.IsVoiceTextHotKeyEnabled} canConfigure={access.CanOpenSystemSettings}";
    }
}
#endif
