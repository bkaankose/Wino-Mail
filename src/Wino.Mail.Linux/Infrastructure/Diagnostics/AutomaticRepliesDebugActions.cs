#if DEBUG
using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Views.Mail;
using Wino.Mail.Linux.Views.Settings;
using Wino.Mail.Linux.Views.Settings.Accounts;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-automatic-replies</c> (<c>as</c>), an account is its index in the account list or its address:
/// <c>['open', account]</c> (Settings on the page); <c>['entry']</c> (the entry row of the open account Mail page);
/// <c>['page', path]</c> (the open page and its ViewModel); <c>['entries', path]</c> (per account: availability, whether
/// the entry row shows, the known state, and the open Mail page's row); <c>['set', field, value]</c> on the open page
/// (<c>enabled</c>|<c>scheduled</c> on/off, <c>internal</c>|<c>external</c> text, <c>audience</c> 0-2,
/// <c>start</c>|<c>end</c> <c>yyyy-MM-ddTHH:mm</c>); <c>['press', 'save'|'discard'|'retry'|'grant'|'web']</c>;
/// <c>['banner', path]</c> (the notice over the mail list); <c>['banner-turn-off']</c>; <c>['banner-close']</c>.
/// </summary>
internal static class AutomaticRepliesDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-automatic-replies", GLib.VariantType.New("as"));
        action.OnActivate += (_, args) => Observe(RunAsync(services, args.Parameter?.GetStrv(out var _) ?? []));
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] parts)
    {
        var provider = services() ?? throw new InvalidOperationException("The app has not started.");
        switch (parts)
        {
            case ["open", var selector]:
                await provider.GetRequiredService<ISettingsWindowPresenter>().ShowAsync(WinoPage.AutomaticRepliesPage, (await AccountAsync(provider, selector)).Id);
                break;
            case ["entry"]:
            {
                var page = IAccountAppPageDebug.Current as AccountMailSettingsPage ?? throw new InvalidOperationException("No account Mail page is open.");
                var command = page.ViewModel.ManageAutomaticRepliesCommand;
                if (!command.CanExecute(null)) throw new InvalidOperationException("The entry cannot be used.");
                command.Execute(null);
                break;
            }
            case ["page", var path]:
                DebugActions.WriteText(path, AutomaticRepliesPage.DebugCurrent?.DebugDescribe() ?? "no page\n");
                break;
            case ["entries", var path]:
                DebugActions.WriteText(path, await DescribeEntriesAsync(provider));
                break;
            case ["set", var field, var value]:
                Page().DebugSet(field, value);
                break;
            case ["press", var button]:
                Page().DebugPress(button);
                break;
            case ["banner", var path]:
                DebugActions.WriteText(path, (MailListView.DebugCurrent?.DebugAutomaticRepliesState() ?? "no mail list") + "\n");
                break;
            case ["banner-turn-off"]:
                List().DebugAutomaticRepliesTurnOff();
                break;
            case ["banner-close"]:
                List().DebugAutomaticRepliesClose();
                break;
            default:
                throw new ArgumentException($"Unknown debug-automatic-replies operation '{string.Join(' ', parts)}'.");
        }
        Serilog.Log.Information("Debug action: automatic replies {Operation}.", string.Join(' ', parts));
    }

    private static AutomaticRepliesPage Page()
        => AutomaticRepliesPage.DebugCurrent ?? throw new InvalidOperationException("The automatic replies page is not open.");

    private static MailListView List()
        => MailListView.DebugCurrent ?? throw new InvalidOperationException("No mail list is shown.");

    private static async Task<MailAccount> AccountAsync(IServiceProvider provider, string selector)
    {
        var accounts = await provider.GetRequiredService<IAccountService>().GetAccountsAsync();
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            return index >= 0 && index < accounts.Count ? accounts[index] : throw new InvalidOperationException($"No account #{index}.");
        return accounts.FirstOrDefault(account => string.Equals(account.Address, selector, StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidOperationException($"No account '{selector}'.");
    }

    private static async Task<string> DescribeEntriesAsync(IServiceProvider provider)
    {
        var service = provider.GetRequiredService<IAutomaticReplyService>();
        var accounts = await provider.GetRequiredService<IAccountService>().GetAccountsAsync();
        var text = new StringBuilder();
        for (var index = 0; index < accounts.Count; index++)
        {
            var account = accounts[index];
            string availability;
            try { availability = (await service.GetAvailabilityAsync(account)).ToString(); }
            catch (Exception exception) { availability = "error:" + exception.Message; }
            var visible = availability != nameof(AutomaticReplyAvailability.NotSupported) && !availability.StartsWith("error:", StringComparison.Ordinal);
            var cached = service.TryGetCachedSettings(account.Id, out var settings) && settings is not null
                ? $"{settings.Status} start={settings.ScheduledStartUtc:o} end={settings.ScheduledEndUtc:o} active={settings.IsActiveAt(DateTimeOffset.UtcNow)}"
                : "unknown";
            text.AppendLine($"{index}|{account.Address}|{account.ProviderType}|availability={availability}|entryVisible={visible}|cached={cached}");
        }
        if (IAccountAppPageDebug.Current is AccountMailSettingsPage page)
        {
            var vm = page.ViewModel;
            text.AppendLine($"openMailPage={vm.Account?.Address}|entryVisible={vm.IsAutomaticRepliesEntryVisible}|status='{vm.AutomaticRepliesStatusText}'|canOpen={vm.ManageAutomaticRepliesCommand.CanExecute(null)}");
        }
        else text.AppendLine("openMailPage=none");
        return text.ToString();
    }

    private static async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-automatic-replies failed."); }
    }
}
#endif
