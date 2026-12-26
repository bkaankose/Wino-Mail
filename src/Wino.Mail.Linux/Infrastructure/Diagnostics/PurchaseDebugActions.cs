#if DEBUG
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Linux.Views.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-purchase</c> (<c>as</c>): <c>['state', path]</c> writes the purchase capability, the Wino Account sign-in, the
/// pending checkout's product and, while Settings shows Manage accounts, its upsell state.
/// <c>['limit']</c>, <c>['plans', product]</c> and <c>['single', product]</c> show the purchase window for <c>PLUS</c>,
/// <c>PRO</c> or <c>PLUS_UPGRADE</c> with sample accounts and log the choice; nothing is bought. The channels and prices
/// are the real ones; <c>signed-in</c> behind them counts a Wino Account as signed in, <c>channels</c> adds the Microsoft
/// Store so that the "Pay with" list shows. <c>['completed', product]</c> shows the window after a store purchase,
/// with <c>pending</c> for one that is not in the Wino Account yet. <c>['focus', direction]</c> moves the active window's
/// focus as an arrow key or Tab does (a <see cref="Gtk.DirectionType"/>), because no agent can press keys on Wayland.
/// </summary>
internal static class PurchaseDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-purchase", GLib.VariantType.New("as"));
        action.OnActivate += (sender, args) =>
        {
            var parts = args.Parameter?.GetStrv(out _) ?? [];
            Observe(RunAsync(services, parts));
        };
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] parts)
    {
        var provider = services() ?? throw new InvalidOperationException("The app has not started.");
        var op = parts.Length > 0 ? parts[0] : string.Empty;
        switch (op)
        {
            case "state" when parts.Length > 1:
                await File.WriteAllTextAsync(parts[1], await DescribeAsync(provider) + Environment.NewLine);
                Serilog.Log.Information("Debug action: purchase state written to {Path}.", parts[1]);
                break;
            case "limit":
                await ShowAsync(provider, WinoPurchaseView.AccountLimit, WinoAddOnProductType.PLUS, parts);
                break;
            case "plans":
                await ShowAsync(provider, WinoPurchaseView.Plans, Product(parts), parts);
                break;
            case "single":
                await ShowAsync(provider, WinoPurchaseView.SingleOffer, Product(parts), parts);
                break;
            case "completed":
            {
                var addAccount = await provider.GetRequiredService<IMailDialogService>().ShowPurchaseCompletedAsync(
                    new WinoPurchaseCompletion(Product(parts), SampleAccounts(), parts.Contains("pending")));
                Serilog.Log.Information("Debug action: purchase completed result addAccount={AddAccount}.", addAccount);
                break;
            }
            case "focus" when parts.Length > 1 && Enum.TryParse<Gtk.DirectionType>(parts[1], true, out var direction):
            {
                if ((Gio.Application.GetDefault() as Gtk.Application)?.GetActiveWindow() is not { } window) throw new InvalidOperationException("There is no active window.");
                var before = Describe(window.GetFocus());
                var moved = window.ChildFocus(direction);
                Serilog.Log.Information("Debug action: purchase focus {Direction} moved={Moved} {Before} -> {After}.", direction, moved, before, Describe(window.GetFocus()));
                break;
            }
            default:
                throw new ArgumentException($"Unknown debug-purchase operation '{op}'.");
        }
    }

    private static async Task ShowAsync(IServiceProvider provider, WinoPurchaseView view, WinoAddOnProductType product, string[] parts)
    {
        var dialogs = provider.GetRequiredService<IMailDialogService>();
        var offer = WinoPlanPurchase.CreateOffer(view, product, SampleAccounts(), new WinoPlanPurchaseContext(
            WeakReferenceMessenger.Default, provider.GetRequiredService<IPlatformCapabilities>(), dialogs, provider.GetRequiredService<IWinoBillingService>(),
            provider.GetRequiredService<IWinoAccountProfileService>(), null, null, null));
        if (parts.Contains("signed-in") || parts.Contains("channels"))
        {
            UnlimitedAccountsPurchaseChannel[] channels = parts.Contains("channels")
                ? [UnlimitedAccountsPurchaseChannel.MicrosoftStore, UnlimitedAccountsPurchaseChannel.WinoAccount]
                : [UnlimitedAccountsPurchaseChannel.WinoAccount];
            offer = offer with { GetChannelsAsync = _ => Task.FromResult(new WinoPurchaseChannels(channels, true)) };
        }

        var choice = await dialogs.ShowPurchaseWindowAsync(offer);
        Serilog.Log.Information("Debug action: purchase window {View} result product={Product} channel={Channel}.",
            view, choice?.Product.ToString() ?? "null", choice?.Channel.ToString() ?? "null");
    }

    private static string Describe(Gtk.Widget? focus) => focus switch
    {
        null => "none",
        Gtk.CheckButton card => $"card(active={card.GetActive()})",
        Gtk.Button button => $"button({button.GetLabel()})",
        _ => focus.GetType().Name
    };

    private static WinoAddOnProductType Product(string[] parts)
        => parts.Length > 1 && Enum.TryParse<WinoAddOnProductType>(parts[1], true, out var product) ? product : WinoAddOnProductType.PLUS;

    private static MailAccount[] SampleAccounts() =>
    [
        new() { Name = "Outlook", ProviderType = MailProviderType.Outlook },
        new() { Name = "Gmail", ProviderType = MailProviderType.Gmail },
        new() { Name = "iCloud", ProviderType = MailProviderType.IMAP4, SpecialImapProvider = SpecialImapProvider.iCloud },
    ];

    private static async Task<string> DescribeAsync(IServiceProvider provider)
    {
        var capabilities = provider.GetRequiredService<IPlatformCapabilities>();
        var profile = provider.GetRequiredService<IWinoAccountProfileService>();
        var account = await profile.GetActiveAccountAsync();
        var pending = account is null ? null : provider.GetRequiredService<IWinoPendingCheckoutStore>().Get(account.Id);
        var line = $"purchases={capabilities.Purchases} microsoftStore={capabilities.MicrosoftStore} appleAppStore={capabilities.AppleAppStore} " +
                   $"signedIn={account is { SessionInvalidatedUtc: null }} pending={pending?.ToString() ?? "none"}";
        var dispatcher = provider.GetRequiredService<IDispatcher>();
        var page = string.Empty;
        await dispatcher.ExecuteOnUIThread(() =>
        {
            if (provider.GetRequiredService<SettingsWindowPresenter>().CurrentView is ManageAccountsPage { ViewModel: AccountManagementViewModel vm })
                page = $"\nmanageAccounts panelVisible={vm.IsPurchasePanelVisible} creationBlocked={vm.IsAccountCreationBlocked} used={vm.UsedAccountCount} " +
                       $"channels='{vm.PurchaseChannelsDescription}'";
        });
        return line + page;
    }

    private static async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-purchase failed."); }
    }
}
#endif
