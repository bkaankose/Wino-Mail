#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Infrastructure.Mcp;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.Linux.Views.Settings;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-mcp</c> <c>as</c>. The page: <c>['open']</c>, <c>['page', path]</c>, <c>['enable'|'disable']</c>, <c>['access', 'read'|'change']</c>,
/// <c>['menu']</c>, <c>['snap-page', png]</c>, <c>['connect', 'claude-code'|'claude-desktop'|'chatgpt'|'other']</c>, <c>['remove', app name]</c>, and <c>['key', path]</c>,
/// which adds an app and writes its key to a file only the user can read. The approval window: <c>['state', path]</c>, <c>['accept']</c>,
/// <c>['decline']</c>, <c>['close']</c>, <c>['edit']</c>, <c>['separate']</c>, <c>['attach', file]</c>, <c>['pin', digits]</c>,
/// <c>['present']</c> (the notification's action), <c>['snap', png]</c>.
/// </summary>
internal static class McpDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-mcp", GLib.VariantType.New("as"));
        action.OnActivate += (_, args) => RunAsync(application, services, args.Parameter?.GetStrv(out var _) ?? []).ConfigureAwait(false);
        application.AddAction(action);
    }

    private static async Task RunAsync(Adw.Application application, Func<IServiceProvider?> services, string[] arguments)
    {
        try
        {
            var provider = services() ?? throw new InvalidOperationException("The services are not ready.");
            if (!await RunPageAsync(provider, arguments)) RunApproval(application, provider, arguments);
            // Never the arguments: a PIN or a path of the user may be among them.
            Serilog.Log.Information("Debug action debug-mcp {Verb} done.", arguments[0]);
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-mcp failed."); }
    }

    private static async Task<bool> RunPageAsync(IServiceProvider provider, string[] arguments)
    {
        switch (arguments)
        {
            case ["open"]:
                await provider.GetRequiredService<ISettingsWindowPresenter>().ShowAsync(WinoPage.McpServerPage, null);
                return true;
            case ["key", var path]:
                var key = provider.GetRequiredService<IMcpServerSettings>().AddApp("Debug check");
                using (var file = new FileStream(path, new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite }))
                    file.Write(System.Text.Encoding.ASCII.GetBytes(key));
                return true;
            case ["page" or "enable" or "disable" or "access" or "menu" or "connect" or "remove" or "snap-page", ..]:
                break;
            default:
                return false;
        }

        var page = McpServerPage.DebugCurrent ?? throw new InvalidOperationException("The page is not open.");
        var vm = page.DebugViewModel;
        switch (arguments)
        {
            case ["page", var path]:
                DebugActions.WriteText(path, $"plan={vm.HasPlan} known={vm.IsPlanKnown} enabled={vm.IsEnabled} access={vm.AccessIndex} status={provider.GetRequiredService<IMcpServerController>().Status} error='{vm.ErrorText}'\n"
                    + $"accounts: {string.Join("; ", vm.Accounts.Select(static account => $"{account.Name}={account.IsShared}"))}\n"
                    + $"apps: {string.Join("; ", vm.Apps.Select(static app => app.Name))}\n"
                    + string.Join('\n', vm.RecentChanges.Select(static change => $"{change.Time} {change.Text} [{change.Detail}]")));
                break;
            case ["enable" or "disable"]:
                vm.IsEnabled = arguments[0] == "enable";
                break;
            case ["access", var access]:
                vm.AccessIndex = access == "change" ? 1 : 0;
                break;
            case ["snap-page", var path]:
                DebugActions.Capture((Gtk.Widget?)(page.Root.GetRoot() as Gtk.Window) ?? page.Root, path);
                break;
            case ["menu"]:
                page.DebugOpenConnectMenu();
                break;
            case ["connect", var app]:
                (app switch
                {
                    "claude-code" => vm.ConnectClaudeCodeCommand,
                    "claude-desktop" => vm.ConnectClaudeDesktopCommand,
                    "chatgpt" => vm.ConnectChatGptCommand,
                    _ => vm.ConnectOtherAppCommand,
                }).Execute(null);
                break;
            case ["remove", var name]:
                vm.RemoveAppCommand.Execute(vm.Apps.First(app => app.Name == name));
                break;
        }
        return true;
    }

    private static void RunApproval(Adw.Application application, IServiceProvider provider, string[] arguments)
    {
        var coordinator = provider.GetRequiredService<LinuxMcpApprovalCoordinator>();
        var vm = coordinator.ViewModel ?? throw new InvalidOperationException("The approval service is not running.");
        var window = coordinator.Window;
        switch (arguments)
        {
            case ["state", var path]:
                DebugActions.WriteText(path, $"request={vm.HasRequest} shown={window?.IsShown} active={window?.Window.IsActive} notified={coordinator.IsNotified} size={window?.Window.GetWidth()}x{window?.Window.GetHeight()} focus={window?.Window.GetFocus()?.GetType().Name}\n"
                    + $"title='{vm.Title}' detail='{vm.Detail}' accept='{vm.AcceptText}' decline='{vm.DeclineText}' canAccept={vm.CanAccept}\n"
                    + $"to='{vm.ToText}' cc='{vm.CcText}' bcc='{vm.BccText}' subject='{vm.Mail?.Subject}' separately={vm.CanSendSeparately}/{vm.SendsSeparately}\n"
                    + $"facts: {string.Join("; ", vm.Facts.Select(static fact => $"{fact.Label}={fact.Value}"))}\n"
                    + $"warnings: {string.Join("; ", vm.Warnings.Select(static warning => $"{warning.Title} [{warning.Detail}] attach={warning.CanAttach}"))}\n"
                    + $"attachments: {string.Join("; ", vm.Attachments)}\n"
                    + $"unlocking={vm.IsUnlocking} pin={vm.IsPinVisible} unlockText='{(vm.IsUnlocking ? vm.UnlockText : string.Empty)}' error='{vm.ErrorText}'");
                break;
            case ["accept"]:
                if (vm.AcceptCommand.CanExecute(null)) vm.AcceptCommand.Execute(null);
                break;
            case ["decline"]:
                vm.DeclineCommand.Execute(null);
                break;
            case ["close"]:
                window?.Window.Close();
                break;
            case ["edit"]:
                vm.EditInWinoCommand.Execute(null);
                break;
            case ["separate"]:
                vm.SendsSeparately = !vm.SendsSeparately;
                break;
            case ["attach", var file]:
                FilePickers.DebugNext.Enqueue(file);
                vm.AttachFileCommand.Execute(null);
                break;
            case ["pin", var digits]:
                vm.Pin = digits;
                if (vm.AcceptCommand.CanExecute(null)) vm.AcceptCommand.Execute(null);
                break;
            case ["present"]:
                application.ActivateAction(LinuxMcpApprovalCoordinator.ShowActionName, null);
                break;
            case ["snap", var path]:
                DebugActions.Capture(window?.Window ?? throw new InvalidOperationException("The approval window is not open."), path);
                break;
            default:
                throw new ArgumentException($"Unknown debug-mcp verb: {arguments.FirstOrDefault()}");
        }
    }
}
#endif
