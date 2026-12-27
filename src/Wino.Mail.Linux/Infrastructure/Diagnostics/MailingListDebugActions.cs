#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Views.Settings;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-mailing-lists</c> <c>as</c>: <c>['open']</c>, <c>['state', path]</c>, <c>['tab', 'receiving'|'unsubscribed']</c>,
/// <c>['scan']</c>,
/// <c>['all']</c> (the select all check button) and <c>['select', sender name]</c>; check buttons and toggles have no AT-SPI action.
/// </summary>
internal static class MailingListDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-mailing-lists", GLib.VariantType.New("as"));
        action.OnActivate += (_, args) => RunAsync(services, args.Parameter?.GetStrv(out var _) ?? []).ConfigureAwait(false);
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] arguments)
    {
        try
        {
            if (arguments is ["open"])
            {
                var provider = services() ?? throw new InvalidOperationException("The services are not ready.");
                await provider.GetRequiredService<ISettingsWindowPresenter>().ShowAsync(WinoPage.MailingListsPage, null);
                return;
            }

            var vm = (MailingListsPage.DebugCurrent ?? throw new InvalidOperationException("The page is not open.")).DebugViewModel;
            switch (arguments)
            {
                case ["state", var path]:
                    DebugActions.WriteText(path, $"unsubscribedTab={vm.IsUnsubscribedTab} selected={vm.SelectedCount} all={vm.AllSelected} bulk={vm.IsBulkRunning} scan={vm.ScanText} notice={vm.DownloadNotice}\n"
                        + string.Join('\n', vm.Receiving.Concat(vm.Unsubscribed).Select(static row => $"{row.Name} [{row.Caption}] {row.StatusText} {row.PrimaryText}/{row.SecondaryText}")));
                    break;
                case ["tab", var tab]:
                    vm.IsUnsubscribedTab = tab == "unsubscribed";
                    break;
                case ["scan"]:
                    vm.ToggleScanCommand.Execute(null);
                    break;
                case ["all"]:
                    vm.ToggleSelectAll();
                    break;
                case ["select", var name]:
                    var row = vm.Receiving.First(row => row.Name == name);
                    row.IsSelected = !row.IsSelected;
                    break;
                default:
                    throw new ArgumentException($"Unknown debug-mailing-lists arguments: {string.Join(' ', arguments)}");
            }
            Serilog.Log.Information("Debug action debug-mailing-lists {Verb} done.", arguments[0]);
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-mailing-lists failed."); }
    }
}
#endif
