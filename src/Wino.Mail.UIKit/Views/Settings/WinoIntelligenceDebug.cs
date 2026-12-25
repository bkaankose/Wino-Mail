#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Debug bridge commands for the Wino Intelligence pages (the Mac WinoIntelligenceDebug): <c>intel signedout|notsub|sub</c>
/// forces the visible Intelligence or Smart Labels page into a state with sample rows, and <c>intelcmd NAME</c> runs that
/// page's NAMECommand, <c>intelquota 38|92|full|none</c> sets an invented monthly allowance, (OpenMailClassification, OpenDailyBriefing, OpenIntelligencePage, OpenConsentPolicy, RefreshPurchases), and
/// <c>intelsmartlabels</c> pushes the Smart Labels page without the access check, <c>intelaccess on|off</c> lets the router open
/// the Intelligence sub-pages, <c>intelmanage</c> opens the first account's details page, <c>intelsetup [folders]</c> opens the
/// setup sheet for the first account and <c>inteldisconnect</c> the disconnect question. With <c>intel sub</c> the first two rows
/// are the device's first accounts (set up and not set up) with the page's real commands. Sample data only lives in the page.
/// </summary>
internal static class WinoIntelligenceDebug
{
    public static void Register(IServiceProvider services)
    {
        var dispatcher = services.GetRequiredService<IDispatcher>();
        UIKitDebugBridge.Register("intel", async args =>
        {
            var result = "no page";
            var accounts = await services.GetRequiredService<IAccountService>().GetAccountsAsync();
            await dispatcher.ExecuteOnUIThread(() =>
            {
                if (VisibleViewModel(services) is { } vm) result = Apply(vm, args.Length > 0 ? args[0] : "sub", accounts);
            });
            return result;
        });
        UIKitDebugBridge.Register("intelquota", async args =>
        {
            var result = "no page";
            await dispatcher.ExecuteOnUIThread(() =>
            {
                if (VisibleViewModel(services) is { } vm) result = ApplyAllowance(vm, args.Length > 0 ? args[0] : "38");
            });
            return result;
        });
        UIKitDebugBridge.Register("intelsmartlabels", _ => PushSmartLabelsAsync(services));
        UIKitDebugBridge.Register("intelaccess", args =>
        {
            UIKitNavigationService.DebugIntelligenceAccess = args.Length == 0 || args[0] != "off";
            return Task.FromResult("ok");
        });
        UIKitDebugBridge.Register("intelmanage", async _ =>
        {
            var accounts = await services.GetRequiredService<IAccountService>().GetAccountsAsync();
            if (accounts.Count == 0) return "no account";
            UIKitNavigationService.DebugIntelligenceAccess = true;
            var navigated = false;
            await dispatcher.ExecuteOnUIThread(() =>
                navigated = services.GetRequiredService<INavigationService>().Navigate(WinoPage.WinoIntelligenceManagementPage, accounts[0].Id));
            return navigated ? "ok" : "refused";
        });
        UIKitDebugBridge.Register("intelsetup", async args =>
        {
            var accounts = await services.GetRequiredService<IAccountService>().GetAccountsAsync();
            if (accounts.Count == 0) return "no account";
            var account = accounts[0];
            var folders = await services.GetRequiredService<IIntelligenceSetupService>().GetFolderChoicesAsync(account.Id);
            var request = new IntelligenceSetupDialogRequest(account.Id, account.Address, folders, IsFoldersOnly: args.Length > 0 && args[0] == "folders");
            var shown = services.GetRequiredService<IMailDialogService>().ShowIntelligenceSetupDialogAsync(request);
            await Task.WhenAny(shown, Task.Delay(1500));
            return shown.IsCompleted ? "closed: " + (shown.IsFaulted ? shown.Exception?.GetBaseException().Message : shown.Result?.Folders.Count.ToString()) : "ok";
        });
        UIKitDebugBridge.Register("inteldisconnect", _ =>
        {
            var shown = services.GetRequiredService<IMailDialogService>().ShowIntelligenceDisconnectDialogAsync("demo@example.com");
            return Task.FromResult("ok");
        });
        UIKitDebugBridge.Register("intelcmd", async args =>
        {
            if (args.Length == 0) return "usage: intelcmd NAME";
            var result = "no page";
            await dispatcher.ExecuteOnUIThread(() =>
            {
                if (VisibleViewModel(services) is not { } vm) return;
                System.Windows.Input.ICommand? command = args[0] switch
                {
                    "OpenMailClassification" => vm.OpenMailClassificationCommand,
                    "OpenDailyBriefing" => vm.OpenDailyBriefingCommand,
                    "OpenIntelligencePage" => vm.OpenIntelligencePageCommand,
                    "OpenConsentPolicy" => vm.OpenConsentPolicyCommand,
                    "RefreshPurchases" => vm.RefreshPurchasesCommand,
                    _ => null
                };
                if (command is null) { result = "no command " + args[0]; return; }
                if (!command.CanExecute(null)) { result = "cannot execute"; return; }
                command.Execute(null);
                result = "ok";
            });
            return result;
        });
    }

    /// <summary>Pushes the Smart Labels page past the router's access check, so the page can be checked without a subscription.</summary>
    private static async Task<string> PushSmartLabelsAsync(IServiceProvider services)
    {
        IWinoViewController? routed = null;
        await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
        {
            if (services.GetRequiredService<IUIKitShellHost>().TopViewController is not global::UIKit.UINavigationController sheet) return;
            var page = services.GetRequiredService<MailClassificationPageViewController>();
            sheet.PushViewController(page, true);
            routed = page;
        });
        if (routed is null) return "no settings sheet";
        await routed.ActivateAsync(Wino.Core.Domain.Models.Navigation.NavigationMode.New, null);
        return "ok";
    }

    private static WinoAccountManagementPageViewModel? VisibleViewModel(IServiceProvider services)
    {
        var top = services.GetRequiredService<IUIKitShellHost>().TopViewController;
        var page = top is global::UIKit.UINavigationController navigation ? navigation.TopViewController : top;
        return (page as IViewModelHost)?.AssociatedViewModel as WinoAccountManagementPageViewModel;
    }

    /// <summary>Sets the allowance members the way the ViewModel does after a usage response, from invented values.</summary>
    private static string ApplyAllowance(WinoAccountManagementPageViewModel vm, string state)
    {
        var resetsAt = DateTimeOffset.Now.AddDays(10);
        IntelligenceAllowance? allowance = state switch
        {
            "none" => null,
            "full" => new IntelligenceAllowance(100, IntelligenceAllowanceState.UsedUp, resetsAt),
            _ => int.TryParse(state, out var percent)
                ? new IntelligenceAllowance(Math.Clamp(percent, 0, 99),
                    percent >= IntelligenceAllowance.AlmostUsedPercent ? IntelligenceAllowanceState.AlmostUsed : IntelligenceAllowanceState.Normal, resetsAt)
                : null
        };
        if (allowance is null && state != "none") return "bad state " + state;

        vm.HasAllowance = allowance is not null;
        vm.IsIntelligenceUsageAvailable = vm.HasAllowance;
        vm.AllowanceUsedPercent = allowance?.UsedPercent ?? 0;
        vm.IntelligenceUsagePercentage = vm.AllowanceUsedPercent;
        vm.AllowanceState = allowance?.State ?? IntelligenceAllowanceState.Normal;
        vm.AllowanceRightText = allowance?.UsedText ?? string.Empty;
        vm.AllowanceDetailText = allowance?.DescribeDetail(null) ?? string.Empty;
        vm.IsLimitReached = allowance?.IsUsedUp == true;
        return "ok";
    }

    private static string Apply(WinoAccountManagementPageViewModel vm, string state, IReadOnlyList<Wino.Core.Domain.Entities.Shared.MailAccount> accounts)
    {
        vm.IsSignedIn = state != "signedout";
        vm.AiPackAddOn.IsPurchased = state == "sub";
        vm.HasIntelligenceAccess = state == "sub";
        vm.IsConsentGranted = state == "sub";
        vm.IntelligenceConsentStatusText = state == "sub" ? Translator.WinoAccount_IntelligenceConsentGranted : Translator.WinoAccount_IntelligenceConsentNotGranted;
        vm.PurchaseStatusMessage = string.Empty;
        vm.IntelligenceRefreshError = string.Empty;
        vm.IsIntelligenceRefreshing = false;
        if (state != "sub") return "ok";

        vm.ConsentAcceptedText = "Accepted on 1 October 2026";
        vm.AiPackRenewalOrCancellationText = "Renews 1 December 2026";
        vm.SubscriptionRenewalLine = "Renews and usage resets on 1 December 2026";
        vm.CanManageSubscription = true;
        ApplyAllowance(vm, "38");
        vm.IntelligenceMailboxes.Clear();
        WinoIntelligenceMailboxItemViewModel Mailbox(int index, string address, MailProviderType provider)
        {
            var account = index < accounts.Count ? accounts[index] : null;
            return new WinoIntelligenceMailboxItemViewModel
            {
                MailboxId = Guid.NewGuid(), Address = account?.Address ?? address, IntelligenceSummary = string.Empty,
                ProviderType = account?.ProviderType ?? provider, Account = account, LocalAccountId = account?.Id ?? Guid.NewGuid(),
                CanToggle = true, HasSetupAccess = true,
                OpenCommand = vm.OpenMailClassificationAccountCommand,
                SetupCommand = vm.SetupIntelligenceMailboxCommand,
                DisconnectCommand = vm.DisconnectIntelligenceMailboxCommand
            };
        }
        var setUp = Mailbox(0, "name@outlook.com", MailProviderType.Outlook);
        setUp.ApplySetupState(new IntelligenceSetupState(setUp.MailboxId, true, true, true, 120, 640, DateTime.UtcNow.AddDays(-7)));
        vm.IntelligenceMailboxes.Add(setUp);
        var notSetUp = Mailbox(1, "team@example.com", MailProviderType.Gmail);
        notSetUp.ApplySetupState(IntelligenceSetupState.NotSetUp(notSetUp.MailboxId, isInitialSyncDone: true));
        vm.IntelligenceMailboxes.Add(notSetUp);
        var waiting = Mailbox(2, "name@icloud.com", MailProviderType.IMAP4);
        waiting.ApplySetupState(IntelligenceSetupState.NotSetUp(waiting.MailboxId, isInitialSyncDone: false));
        vm.IntelligenceMailboxes.Add(waiting);
        return "ok";
    }
}
#endif
