#if DEBUG
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-a11y</c> <c>as</c>: state (the effective options, whether any option is on, the offer's answer and whether a screen
/// reader runs now), set name on|off (mode: the screen reader set, start, folder, removal, panes, announce, enter, offer-answered; arrows focus|open),
/// announce text (through the screen reader announcer), offer (runs the one-time offer as the shell does). One log line
/// <c>Debug action debug-a11y &lt;verb&gt;: &lt;result&gt;</c>; a last argument ending in .txt also receives it.
/// </summary>
internal static class AccessibilityDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-a11y", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) => _ = RunAsync(services, args.Parameter?.GetStrv(out _) ?? []);
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] arguments)
    {
        var verb = arguments.Length > 0 ? arguments[0] : string.Empty;
        string? path = arguments.Length > 1 && arguments[^1].EndsWith(".txt", StringComparison.Ordinal) ? arguments[^1] : null;
        var count = path is null ? arguments.Length : arguments.Length - 1;
        string result;
        try
        {
            var provider = services() ?? throw new InvalidOperationException("no services");
            var preferences = provider.GetRequiredService<IPreferencesService>();
            switch (verb)
            {
                case "set":
                    if (count < 3) throw new ArgumentException("set needs a name and a value.");
                    Set(preferences, arguments[1], arguments[2]);
                    result = State(provider, preferences);
                    break;
                case "announce":
                    provider.GetRequiredService<IScreenReaderAnnouncer>().Announce(count > 1 ? arguments[1] : "Wino test announcement");
                    result = "announced";
                    break;
                case "offer":
                    result = "shown=" + await provider.GetRequiredService<AccessibilityModeOffer>().OfferIfNeededAsync() + " " + State(provider, preferences);
                    break;
                default:
                    result = State(provider, preferences);
                    break;
            }
        }
        catch (Exception exception)
        {
            result = "error: " + exception.Message;
        }

        Serilog.Log.Information("Debug action debug-a11y {Verb}: {Result}", verb, result);
        if (path is not null) DebugActions.WriteText(path, result + "\n");
    }

    private static void Set(IPreferencesService preferences, string name, string value)
    {
        var on = value == "on";
        switch (name)
        {
            case "mode": AccessibilityBehavior.SetScreenReaderOptions(preferences, on); break;
            case "start": preferences.IsAccessibilityStartInListEnabled = on; break;
            case "folder": preferences.IsAccessibilityFocusListAfterFolderEnabled = on; break;
            case "removal": preferences.IsAccessibilityKeepFocusAfterRemovalEnabled = on; break;
            case "panes": preferences.IsAccessibilityPaneKeysEnabled = on; break;
            case "announce": preferences.IsAccessibilityAnnounceResultsEnabled = on; break;
            case "enter": preferences.IsAccessibilityEnterOpensMessageTextEnabled = on; break;
            case "offer-answered": preferences.IsAccessibilityModeOfferAnswered = on; break;
            case "arrows":
                preferences.AccessibilityMailListArrowKeyBehavior = value == "open" ? MailListArrowKeyBehavior.OpenMessage : MailListArrowKeyBehavior.MoveFocusOnly;
                break;
            default: throw new ArgumentException($"Unknown option '{name}'.");
        }
    }

    private static string State(IServiceProvider provider, IPreferencesService preferences)
    {
        var behavior = provider.GetRequiredService<AccessibilityBehavior>();
        var reader = provider.GetRequiredService<IScreenReaderDetector>().IsScreenReaderActive();
        return string.Create(CultureInfo.InvariantCulture,
            $"anyOption={AccessibilityBehavior.IsAnyOptionOn(preferences)} offerAnswered={preferences.IsAccessibilityModeOfferAnswered} screenReader={reader} " +
            $"start={behavior.StartInMainList} folder={behavior.FocusListAfterFolderChoice} removal={behavior.KeepFocusAfterRemoval} " +
            $"panes={behavior.PaneAndItemKeys} announce={behavior.AnnounceResults} focusArrows={behavior.ArrowKeysMoveFocusOnly} " +
            $"enter={behavior.EnterOpensMessageText} focusedItem={behavior.KeysActOnFocusedItem}");
    }
}
#endif
