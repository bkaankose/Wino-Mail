using AppKit;
#if DEBUG
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Debug bridge commands for the Intelligence pages: <c>intel signedout|notsub|sub</c> forces a hub state
/// with sample rows, <c>intelquota 38|92|full|none</c> shows the monthly allowance at that state (none: no pool data), <c>intelcmd NAME</c> runs the visible
/// Intelligence page's NAMECommand (OpenDailyBriefing, OpenMailClassification, ...), <c>intelmanage</c> opens the first mailbox's
/// details page and <c>intelsetup [folders]</c> opens the setup sheet for the first account. Sample data only lives in the page.
/// </summary>
internal static class WinoIntelligenceDebug
{
    public static WinoAccountManagementPageViewModel? Current { get; set; }

    private static IServiceProvider Services => typeof(MacDebugBridge).GetField("_services", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as IServiceProvider
        ?? throw new InvalidOperationException("no service provider");

    public static void Register()
    {
        MacDebugBridge.Register("intel", args => Task.FromResult(Apply(args.Length > 0 ? args[0] : "sub")));
        MacDebugBridge.Register("infobar", args =>
        {
            var type = args.Length > 0 ? Enum.Parse<InfoBarMessageType>(args[0], true) : InfoBarMessageType.Success;
            Services.GetRequiredService<IMailDialogService>().InfoBarMessage(Translator.GeneralTitle_Info, Translator.WinoIntelligence_Updating, type);
            return Task.FromResult("ok");
        });
        // Shows the consent policy sheet over the Settings window; accepting does nothing.
        MacDebugBridge.Register("consentsheet", args =>
        {
            var window = AppWindows.All().FirstOrDefault(w => w.IsVisible && w.GetType().Name.Contains("Settings"))
                ?? NSApplication.SharedApplication.KeyWindow;
            if (window is null) return Task.FromResult("no window");
            _ = IntelligenceConsentPolicySheet.PresentAsync(window, new Uri("https://www.winomail.app/privacy"), () => Task.FromResult(false));
            return Task.FromResult("ok");
        });
        MacDebugBridge.Register("intelcmd", args =>
        {
            if (Current is not { } vm) return Task.FromResult("no page");
            var command = vm.GetType().GetProperty(args[0] + "Command")?.GetValue(vm) as System.Windows.Input.ICommand;
            if (command is null) return Task.FromResult("no command " + args[0]);
            if (!command.CanExecute(null)) return Task.FromResult("cannot execute");
            command.Execute(null);
            return Task.FromResult("ok");
        });
        MacDebugBridge.Register("intelquota", args => Task.FromResult(ApplyAllowance(args.Length > 0 ? args[0] : "38")));
        MacDebugBridge.Register("intelmanage", async _ =>
        {
            var accounts = await Services.GetRequiredService<IAccountService>().GetAccountsAsync();
            // Without accounts the page opens on an unknown id and shows its load error state.
            var id = accounts.Count == 0 ? Guid.NewGuid() : accounts[0].Id;
            return Services.GetRequiredService<AppKitNavigationService>().Navigate(WinoPage.WinoIntelligenceManagementPage, id) ? "ok" : "refused";
        });
        MacDebugBridge.Register("intelsetup", async args =>
        {
            var accounts = await Services.GetRequiredService<IAccountService>().GetAccountsAsync();
            if (accounts.Count == 0) return "no account";
            var account = accounts[0];
            var setup = Services.GetRequiredService<IIntelligenceSetupService>();
            var folders = await setup.GetFolderChoicesAsync(account.Id);
            var request = new IntelligenceSetupDialogRequest(account.Id, account.Address, folders, IsFoldersOnly: args.Length > 0 && args[0] == "folders");
            var shown = Services.GetRequiredService<IMailDialogService>().ShowIntelligenceSetupDialogAsync(request);
            await Task.WhenAny(shown, Task.Delay(1500));
            return shown.IsFaulted ? "error: " + shown.Exception : "ok";
        });
        MacDebugBridge.Register("intelaccess", args =>
        {
            SettingsWindowPresenter.DebugIntelligenceAccess = args.Length == 0 || args[0] != "off";
            return Task.FromResult("ok");
        });
        MacDebugBridge.Register("inteldisconnect", args =>
        {
            _ = Services.GetRequiredService<IMailDialogService>().ShowIntelligenceDisconnectDialogAsync("demo@example.com");
            return Task.FromResult("ok");
        });
    }

    private static string Apply(string state)
    {
        if (Current is not { } vm) return "no page";
        vm.IsSignedIn = state != "signedout";
        vm.AiPackAddOn.IsPurchased = state == "sub";
        vm.HasIntelligenceAccess = state == "sub";
        vm.IsConsentGranted = state == "sub";
        vm.IntelligenceConsentStatusText = state == "sub" ? Translator.WinoAccount_IntelligenceConsentGranted : Translator.WinoAccount_IntelligenceConsentNotGranted;
        vm.PurchaseStatusMessage = string.Empty;
        vm.IntelligenceRefreshError = string.Empty;
        vm.IsIntelligenceRefreshing = false;
        if (state != "sub") return "ok";

        vm.AiPackRenewalOrCancellationText = "Renews 1 November 2026";
        vm.SubscriptionRenewalLine = string.Format(Translator.WinoAccount_Management_AiPackActiveSubtitle, DateTime.Now.AddDays(10));
        vm.MailClassificationSummary = string.Format(Translator.WinoIntelligence_MailClassification_Summary, 1, 3);
        vm.CanManageSubscription = true;
        ApplyAllowance("38");
        vm.IntelligenceMailboxes.Clear();
        var setUp = new WinoIntelligenceMailboxItemViewModel { MailboxId = Guid.NewGuid(), Address = "name@outlook.com", IntelligenceSummary = "8,412 indexed messages • Updated 09:12", ProviderType = MailProviderType.Outlook, LocalAccountId = Guid.NewGuid(), HasServerIntelligence = true, CanToggle = true, IsEnabled = true, HasSetupAccess = true };
        setUp.ApplySetupState(new IntelligenceSetupState(setUp.MailboxId, true, true, true, 120, 640, DateTime.UtcNow.AddDays(-7)));
        vm.IntelligenceMailboxes.Add(setUp);
        var notSetUp = new WinoIntelligenceMailboxItemViewModel { MailboxId = Guid.NewGuid(), Address = "team@example.com", IntelligenceSummary = Translator.WinoAccount_Management_NoIntelligenceData, ProviderType = MailProviderType.Gmail, LocalAccountId = Guid.NewGuid(), CanToggle = true, HasSetupAccess = true };
        notSetUp.ApplySetupState(IntelligenceSetupState.NotSetUp(notSetUp.MailboxId, isInitialSyncDone: true));
        vm.IntelligenceMailboxes.Add(notSetUp);
        vm.IntelligenceMailboxes.Add(new WinoIntelligenceMailboxItemViewModel { MailboxId = Guid.NewGuid(), Address = "name@icloud.com", IntelligenceSummary = Translator.WinoAccount_Management_IntelligenceManageUnavailable, ProviderType = MailProviderType.IMAP4, SpecialProvider = SpecialImapProvider.iCloud });
        return "ok";
    }

    /// <summary>Sets the allowance members the way the ViewModel does after a usage response, from invented values.</summary>
    private static string ApplyAllowance(string state)
    {
        if (Current is not { } vm) return "no page";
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
}
#endif
