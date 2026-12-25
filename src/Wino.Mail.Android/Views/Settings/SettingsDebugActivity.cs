#if DEBUG
using Android.App;
using Android.OS;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Personalization;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.ViewModels.Navigation;

namespace Wino.Mail.Android.Views.Settings;

/// <summary>
/// Debug-only Settings commands for emulator checks (the iOS SettingsDebug twin), for example
/// <c>adb shell am start -n com.winomail.android/com.winomail.android.SettingsDebug --es command page --es arg MessageListPage</c>.
/// Commands: <c>settings</c> (open the root list), <c>page X</c> (open the Settings page <see cref="WinoPage"/> X),
/// <c>accountpage X</c> (an account sub-page for the first account), <c>close</c>, <c>theme Name</c> (select a predefined theme), <c>mode light|dark|system</c>, <c>accent #RRGGBB</c> and
/// <c>dialog X</c> (<see cref="SettingsDebugDialogs"/>; opened without awaiting, cancel it on screen) and <c>intel signedout|notsub|sub</c>
/// (sample Wino Intelligence state on the open Wino Intelligence or Smart Labels page, the Mac debug bridge twin),
/// <c>intelsetup [folders]</c> (the setup sheet for the first account), <c>inteldisconnect</c> (the disconnect prompt) and
/// <c>intelmanage</c> (the first account's Wino Intelligence details page); <c>intelaccess on|off</c> opens the Intelligence sub-pages without a subscription; <c>intelquota 38|92|full|none</c> shows the monthly allowance at that state (none: no pool data). Results go to the log.
/// </summary>
[Activity(Name = "com.winomail.android.SettingsDebug", Exported = true, NoHistory = true, Theme = "@android:style/Theme.Translucent.NoTitleBar")]
public sealed class SettingsDebugActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var command = Intent?.GetStringExtra("command") ?? string.Empty;
        var argument = Intent?.GetStringExtra("arg") ?? string.Empty;
        Finish();
        _ = RunAsync(command, argument);
    }

    private static async Task RunAsync(string command, string argument)
    {
        try
        {
            if (MainApplication.Services is not { } services) return;
            var navigation = services.GetRequiredService<AndroidNavigationService>();
            var host = (INavigationHost)navigation;
            var theme = services.GetRequiredService<INewThemeService>();
            switch (command)
            {
                case "settings":
                    await host.ShowSettingsAsync(null, null);
                    break;
                case "page" when Enum.TryParse<WinoPage>(argument, out var page):
                    await host.ShowSettingsAsync(null, null);
                    await navigation.SelectSettingsRootPageAsync(page);
                    break;
                case "accountpage" when Enum.TryParse<WinoPage>(argument, out var accountPage):
                    // Account details first, then the sub-page with the first account's id (what AccountDetails sends).
                    var account = (await services.GetRequiredService<IAccountService>().GetAccountsAsync()).FirstOrDefault();
                    if (account is null) break;
                    await host.ShowSettingsAsync(null, null);
                    await navigation.SelectSettingsRootPageAsync(WinoPage.AccountDetailsPage, account.Id);
                    await host.ShowSettingsAsync(accountPage, account.Id);
                    break;
                case "close":
                    await host.CloseSettingsAsync();
                    break;
                case "theme":
                    var match = WinoThemeCatalog.PredefinedThemes.FirstOrDefault(item => string.Equals(item.Name, argument, StringComparison.OrdinalIgnoreCase));
                    if (match is not null) await theme.SelectThemeAsync(match.Id);
                    break;
                case "mode":
                    theme.RootTheme = argument switch
                    {
                        "light" => ApplicationElementTheme.Light,
                        "dark" => ApplicationElementTheme.Dark,
                        _ => ApplicationElementTheme.Default
                    };
                    break;
                case "accent":
                    theme.AccentColor = argument;
                    break;
                case "dialog":
                    SettingsDebugDialogs.Open(services, argument);
                    break;
                case "intel":
                    if (navigation.SettingsEntries.LastOrDefault()?.ViewModel is not Wino.Mail.ViewModels.Common.WinoAccountManagementPageViewModel intelligence) break;
                    var firstAccount = (await services.GetRequiredService<IAccountService>().GetAccountsAsync()).FirstOrDefault();
                    var firstState = firstAccount is null ? null : await services.GetRequiredService<IIntelligenceSetupService>().GetSetupStateAsync(firstAccount.Id);
                    await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() => ApplyIntelligenceSample(intelligence, argument, firstAccount, firstState));
                    break;
                case "intelsetup":
                    var setupAccount = (await services.GetRequiredService<IAccountService>().GetAccountsAsync()).FirstOrDefault();
                    if (setupAccount is null) break;
                    var folders = await services.GetRequiredService<IIntelligenceSetupService>().GetFolderChoicesAsync(setupAccount.Id);
                    var request = new Wino.Core.Domain.Models.Intelligence.IntelligenceSetupDialogRequest(setupAccount.Id, setupAccount.Address, folders, IsFoldersOnly: argument == "folders");
                    _ = services.GetRequiredService<IMailDialogService>().ShowIntelligenceSetupDialogAsync(request);
                    break;
                case "intelaccess":
                    AndroidNavigationService.DebugIntelligenceAccess = argument != "off";
                    break;
                case "inteldisconnect":
                    _ = services.GetRequiredService<IMailDialogService>().ShowIntelligenceDisconnectDialogAsync("demo@example.com");
                    break;
                case "intelmanage":
                    var manageAccount = (await services.GetRequiredService<IAccountService>().GetAccountsAsync()).FirstOrDefault();
                    if (manageAccount is null) break;
                    await host.ShowSettingsAsync(null, null);
                    await navigation.SelectSettingsRootPageAsync(WinoPage.WinoIntelligencePage);
                    await host.ShowSettingsAsync(WinoPage.WinoIntelligenceManagementPage, manageAccount.Id);
                    break;
                case "intelquota":
                    if (navigation.SettingsEntries.LastOrDefault()?.ViewModel is not Wino.Mail.ViewModels.Common.WinoAccountManagementPageViewModel quota) break;
                    await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() => ApplyAllowance(quota, argument));
                    break;
                default:
                    Serilog.Log.Warning("Unknown settings debug command {Command}.", command);
                    break;
            }
            Serilog.Log.Information("Settings debug command {Command} {Argument} done.", command, argument);
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Settings debug command {Command} failed.", command); }
    }

    /// <summary>Sets the allowance members the way the ViewModel does after a usage response, from invented values (Mac intelquota).</summary>
    private static void ApplyAllowance(Wino.Mail.ViewModels.Common.WinoAccountManagementPageViewModel vm, string state)
    {
        var resetsAt = DateTimeOffset.Now.AddDays(10);
        Wino.Core.Domain.Models.Intelligence.IntelligenceAllowance? allowance = state switch
        {
            "none" => null,
            "full" => new(100, Wino.Core.Domain.Models.Intelligence.IntelligenceAllowanceState.UsedUp, resetsAt),
            _ => int.TryParse(state, out var percent)
                ? new(Math.Clamp(percent, 0, 99),
                    percent >= Wino.Core.Domain.Models.Intelligence.IntelligenceAllowance.AlmostUsedPercent
                        ? Wino.Core.Domain.Models.Intelligence.IntelligenceAllowanceState.AlmostUsed
                        : Wino.Core.Domain.Models.Intelligence.IntelligenceAllowanceState.Normal, resetsAt)
                : null
        };
        vm.HasAllowance = allowance is not null;
        vm.IsIntelligenceUsageAvailable = vm.HasAllowance;
        vm.AllowanceUsedPercent = allowance?.UsedPercent ?? 0;
        vm.IntelligenceUsagePercentage = vm.AllowanceUsedPercent;
        vm.AllowanceState = allowance?.State ?? Wino.Core.Domain.Models.Intelligence.IntelligenceAllowanceState.Normal;
        vm.AllowanceRightText = allowance?.UsedText ?? string.Empty;
        vm.AllowanceDetailText = allowance?.DescribeDetail(null) ?? string.Empty;
        vm.IsLimitReached = allowance?.IsUsedUp == true;
    }

    /// <summary>Sample rows; the second row is the device's first account, so Setup, Disconnect and its page work for real.</summary>
    private static void ApplyIntelligenceSample(Wino.Mail.ViewModels.Common.WinoAccountManagementPageViewModel vm, string state,
        Wino.Core.Domain.Entities.Shared.MailAccount? account, Wino.Core.Domain.Models.Intelligence.IntelligenceSetupState? accountState)
    {
        bool subscribed = state is "sub" or "";
        vm.IsSignedIn = state != "signedout";
        vm.AiPackAddOn.IsPurchased = subscribed;
        vm.HasIntelligenceAccess = subscribed;
        vm.IsConsentGranted = subscribed;
        vm.PurchaseStatusMessage = string.Empty;
        vm.IntelligenceRefreshError = string.Empty;
        vm.IsIntelligenceRefreshing = false;
        if (!subscribed) return;

        vm.SubscriptionRenewalLine = string.Format(Wino.Core.Domain.Translator.WinoAccount_Management_AiPackActiveSubtitle, DateTime.Now.AddDays(10));
        vm.CanManageSubscription = true;
        vm.ConsentAcceptedText = string.Format(Wino.Core.Domain.Translator.WinoIntelligence_Policy_Accepted, DateTime.Now.AddDays(-20));
        ApplyAllowance(vm, "38");
        vm.IntelligenceMailboxes.Clear();
        var setUp = new Wino.Mail.ViewModels.Common.Data.WinoIntelligenceMailboxItemViewModel { MailboxId = Guid.NewGuid(), Address = "name@outlook.com", IntelligenceSummary = "8,412 indexed messages", ProviderType = MailProviderType.Outlook, LocalAccountId = Guid.NewGuid(), HasServerIntelligence = true, CanToggle = true, IsEnabled = true, IsInDailyBriefing = true, HasSetupAccess = true };
        setUp.ApplySetupState(new Wino.Core.Domain.Models.Intelligence.IntelligenceSetupState(setUp.MailboxId, true, true, true, 120, 640, DateTime.UtcNow.AddDays(-7)));
        vm.IntelligenceMailboxes.Add(setUp);
        var notSetUp = new Wino.Mail.ViewModels.Common.Data.WinoIntelligenceMailboxItemViewModel
        {
            MailboxId = Guid.NewGuid(), Address = account?.Address ?? "team@example.com", IntelligenceSummary = string.Empty, ProviderType = account?.ProviderType ?? MailProviderType.Gmail,
            LocalAccountId = account?.Id ?? Guid.NewGuid(), Account = account, CanToggle = true, HasSetupAccess = true,
            OpenCommand = vm.OpenMailClassificationAccountCommand, SetupCommand = vm.SetupIntelligenceMailboxCommand, DisconnectCommand = vm.DisconnectIntelligenceMailboxCommand
        };
        notSetUp.ApplySetupState(accountState ?? Wino.Core.Domain.Models.Intelligence.IntelligenceSetupState.NotSetUp(notSetUp.MailboxId, isInitialSyncDone: true));
        vm.IntelligenceMailboxes.Add(notSetUp);
        var waiting = new Wino.Mail.ViewModels.Common.Data.WinoIntelligenceMailboxItemViewModel { MailboxId = Guid.NewGuid(), Address = "name@icloud.com", IntelligenceSummary = string.Empty, ProviderType = MailProviderType.IMAP4, SpecialProvider = SpecialImapProvider.iCloud, LocalAccountId = Guid.NewGuid(), HasSetupAccess = true };
        waiting.ApplySetupState(Wino.Core.Domain.Models.Intelligence.IntelligenceSetupState.NotSetUp(waiting.MailboxId, isInitialSyncDone: false));
        vm.IntelligenceMailboxes.Add(waiting);
    }
}
#endif
