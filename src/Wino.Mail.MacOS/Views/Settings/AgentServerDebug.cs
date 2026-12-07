#if DEBUG
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Debug bridge command for the MCP server: <c>agentserver on|off</c> writes the setting the page's switch writes,
/// <c>agentserver click</c> clicks the open page's switch, and
/// <c>agentserver</c> alone prints the controller's status, endpoint and activity count. The token is never printed.
/// </summary>
internal static class AgentServerDebug
{
    public static void Register()
    {
        MacDebugBridge.Register("agentserver", async args =>
        {
            var settings = MacDebugBridge.Get<IAgentServerSettings>();
            var controller = MacDebugBridge.Get<IAgentServerController>();
            if (args.Length > 0 && args[0].Equals("click", StringComparison.OrdinalIgnoreCase))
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
