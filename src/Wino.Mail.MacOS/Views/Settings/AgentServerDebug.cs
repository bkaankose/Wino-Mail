#if DEBUG
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Debug bridge command for the MCP server: <c>agentserver on|off</c> writes the setting the page's switch writes,
/// <c>agentserver click</c> clicks the open page's switch, and
/// <c>agentserver</c> alone prints the controller's status, endpoint and activity count. The token is never printed.
/// <c>agentserver port N</c> types N into the open page's port field and ends editing, <c>agentserver access 0|1</c>
/// clicks the Read only or Read and organize radio, <c>agentserver send</c> clicks the sending switch, and
/// <c>agentserver page</c> prints what the open page shows: section enabled states, status, error bar, address and activity rows.
/// </summary>
internal static class AgentServerDebug
{
    public static void Register()
    {
        MacDebugBridge.Register("agentserver", async args =>
        {
            var settings = MacDebugBridge.Get<IAgentServerSettings>();
            var controller = MacDebugBridge.Get<IAgentServerController>();
            var sub = args.Length > 0 ? args[0].ToLowerInvariant() : string.Empty;
            if (sub is "port" or "access" or "send" or "page")
            {
                var result = string.Empty;
                await MacDebugBridge.Get<IDispatcher>().ExecuteOnUIThread(() => result = PageCommand(sub, args.Length > 1 ? args[1] : string.Empty));
                await Task.Delay(400);
                return result;
            }
            if (sub == "click")
            {
                var target = !settings.IsEnabled;
                var clicked = false;
                await MacDebugBridge.Get<IDispatcher>().ExecuteOnUIThread(() => clicked = ClickSwitch("AgentServerEnableToggle"));
                if (!clicked) return "no visible MCP server switch";
                for (var attempt = 0; attempt < 20 && (controller.Status == Core.Domain.Enums.AgentServerStatus.Running) != target; attempt++)
                    await Task.Delay(100);
            }
            else if (args.Length > 0)
            {
                var on = args[0].Equals("on", StringComparison.OrdinalIgnoreCase);
                await MacDebugBridge.Get<IDispatcher>().ExecuteOnUIThread(() => settings.IsEnabled = on);
                for (var attempt = 0; attempt < 20 && (controller.Status == Core.Domain.Enums.AgentServerStatus.Running) != on; attempt++)
                    await Task.Delay(100);
            }
            return $"enabled={settings.IsEnabled} status={controller.Status} endpoint={controller.Endpoint} activity={controller.RecentActivity.Count} error={controller.LastError}";
        });
    }

    private static string PageCommand(string sub, string value)
    {
        var root = AppKit.NSApplication.SharedApplication.DangerousWindows.ToArray().Where(w => w.IsVisible && w.ContentView is not null)
            .Select(w => w.ContentView!).FirstOrDefault(v => Find<AppKit.NSSwitch>(v, s => s.Identifier == "AgentServerEnableToggle") is not null);
        if (root is null) return "no visible MCP page";
        switch (sub)
        {
            case "port":
                if (Find<AppKit.NSTextField>(root, f => f.Identifier == "AgentServerPortField") is not { } field) return "no port field";
                field.StringValue = value;
                field.SendAction(field.Action, field.Target);
                return "port field=" + field.StringValue;
            case "access":
                var id = value == "1" ? "AgentServerAccessOrganize" : "AgentServerAccessReadOnly";
                if (Find<AppKit.NSButton>(root, b => b.Identifier == id) is not { } radio) return "no radio";
                radio.PerformClick(radio);
                return "clicked " + id;
            case "send":
                if (Find<AppKit.NSSwitch>(root, s => s.Identifier == "AgentServerSendingToggle") is not { } send) return "no sending switch";
                if (!send.Enabled) return "sending switch disabled";
                send.PerformClick(send);
                return "clicked sending switch";
            default:
                var parts = new List<string>();
                foreach (var name in new[] { "AgentServerAccessExpander", "AgentServerConnectionExpander", "AgentServerActivityExpander" })
                    parts.Add($"{name}={(Find<Wino.Mail.Controls.AppKit.Settings.WinoSettingsExpander>(root, e => e.AccessibilityIdentifier == name)?.IsEnabled.ToString() ?? "missing")}");
                parts.Add($"sendingCard={Find<Wino.Mail.Controls.AppKit.Settings.WinoSettingsCard>(root, c => c.AccessibilityIdentifier == "AgentServerSendingCard")?.IsEnabled.ToString() ?? "missing"}");
                parts.Add($"sendingSwitch={Find<AppKit.NSSwitch>(root, s => s.Identifier == "AgentServerSendingToggle") is { } sw && sw.State == (nint)(long)AppKit.NSCellStateValue.On}");
                parts.Add($"readOnly={Find<AppKit.NSButton>(root, b => b.Identifier == "AgentServerAccessReadOnly")?.State} organize={Find<AppKit.NSButton>(root, b => b.Identifier == "AgentServerAccessOrganize")?.State}");
                parts.Add($"status='{Find<AppKit.NSTextField>(root, f => f.Identifier == "AgentServerStatusText")?.StringValue}'");
                parts.Add($"address='{Find<AppKit.NSTextField>(root, f => f.Identifier == "AgentServerAddressText")?.StringValue}'");
                parts.Add($"port='{Find<AppKit.NSTextField>(root, f => f.Identifier == "AgentServerPortField")?.StringValue}'");
                var bar = FindAny(root, v => v.AccessibilityIdentifier == "AgentServerErrorInfoBar");
                parts.Add($"errorBar={(bar is null ? "missing" : bar.Hidden ? "hidden" : "shown '" + (bar as Wino.Mail.Controls.AppKit.Common.WinoInfoBar)?.Message + "'")}");
                var list = FindAny(root, v => v.AccessibilityIdentifier == "AgentServerActivityList") as AppKit.NSStackView;
                var rows = list?.ArrangedSubviews ?? [];
                parts.Add($"activityRows={rows.Length}");
                parts.AddRange(rows.Take(25).Select(r => "row: " +r.AccessibilityLabel));
                return string.Join(" | ", parts);
        }
    }

    private static T? Find<T>(AppKit.NSView view, Func<T, bool> match) where T : AppKit.NSView
        => FindAny(view, v => v is T typed && match(typed)) as T;

    private static AppKit.NSView? FindAny(AppKit.NSView view, Func<AppKit.NSView, bool> match)
    {
        if (match(view)) return view;
        foreach (var child in view.Subviews)
            if (FindAny(child, match) is { } found) return found;
        return null;
    }

    /// <summary>Clicks the page's switch as a user does, so the click goes through the page's binding.</summary>
    private static bool ClickSwitch(string identifier)
    {
        static AppKit.NSSwitch? Find(AppKit.NSView view, string identifier)
        {
            if (view is AppKit.NSSwitch candidate && candidate.Identifier == identifier) return candidate;
            foreach (var child in view.Subviews.Where(child => !child.Hidden))
                if (Find(child, identifier) is { } found) return found;
            return null;
        }

        foreach (var window in AppKit.NSApplication.SharedApplication.DangerousWindows.ToArray())
        {
            if (!window.IsVisible || window.ContentView is null || Find(window.ContentView, identifier) is not { } toggle) continue;
            toggle.PerformClick(toggle);
            return true;
        }
        return false;
    }
}
#endif
