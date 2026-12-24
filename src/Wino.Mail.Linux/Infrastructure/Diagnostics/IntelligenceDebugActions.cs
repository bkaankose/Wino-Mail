#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Linux.Views.Settings;
using Wino.Mail.Linux.Views.Settings.Intelligence;
using Wino.Mail.ViewModels.Activation;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-intelligence</c> (<c>as</c>), the Linux twin of the macOS intel bridge commands:
/// <c>['open', 'home'|'classification'|'manage']</c> opens a page in Settings (manage: the first account's details page);
/// <c>['access', 'on'|'off']</c> lets the sub-pages open without an entitlement; <c>['fake', 'signedout'|'notsub'|'sub']</c>
/// forces a hub state with sample rows on the open page's ViewModel (the real views render it; nothing reaches the
/// backend); <c>['consent', 'ok'|'fail']</c> opens the consent dialog over Settings with an accept that answers the
/// parameter; <c>['consent-ack', 'on'|'off']</c>, <c>['consent-accept']</c>, <c>['consent-close']</c>; <c>['expand']</c>
/// opens the expanders of the home page and the details page; <c>['setup', 'new'|'folders']</c> opens the setup wizard over sample folders (folders:
/// Change folders), <c>['setup-primary']</c>, <c>['setup-back']</c>, <c>['setup-start', i]</c>, <c>['setup-close']</c>;
/// <c>['disconnect']</c> opens the Disconnect alert for a sample address; <c>['state', path]</c> writes the open page's state.
/// </summary>
internal static class IntelligenceDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-intelligence", GLib.VariantType.New("as"));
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
        var dispatcher = provider.GetRequiredService<IDispatcher>();
        var presenter = provider.GetRequiredService<SettingsWindowPresenter>();
        var shell = provider.GetRequiredService<IApplicationShellHost>();
        var op = parts.Length > 0 ? parts[0] : string.Empty;
        var value = parts.Length > 1 ? parts[1] : string.Empty;
        var result = "ok";
        switch (op)
        {
            case "open":
                switch (value)
                {
                    case "home": await shell.ShowSettingsAsync(WinoPage.WinoIntelligencePage, null); break;
                    case "classification": await shell.ShowSettingsAsync(WinoPage.MailClassificationPage, null); break;
                    case "manage":
                    {
                        var accounts = await provider.GetRequiredService<IAccountService>().GetAccountsAsync();
                        // Without accounts the page opens on an unknown id and shows its load error state.
                        await shell.ShowSettingsAsync(WinoPage.WinoIntelligenceManagementPage, accounts.Count == 0 ? Guid.NewGuid() : accounts[0].Id);
                        break;
                    }
                    default: throw new ArgumentException($"Unknown page '{value}'.");
                }
                break;
            case "access":
                await dispatcher.ExecuteOnUIThread(() => presenter.DebugIntelligenceAccess = value == "on");
                break;
            case "fake":
                await dispatcher.ExecuteOnUIThread(() => result = presenter.CurrentView?.AssociatedViewModel is WinoAccountManagementPageViewModel vm ? Apply(vm, value) : "no page");
                break;
            case "consent":
                await dispatcher.ExecuteOnUIThread(() =>
                {
                    if (presenter.Window?.Window is not { } window) { result = "no window"; return; }
                    var ok = value == "ok";
                    Observe(LogAsync(IntelligenceConsentDialog.PresentAsync(window, new Uri(AppUrls.PrivacyPolicy),
                        provider.GetRequiredService<IExternalLauncher>(), () => Task.FromResult(ok))));
                });
                break;
            case "expand":
                await dispatcher.ExecuteOnUIThread(() =>
                {
                    WinoIntelligencePage.Current?.DebugExpandAll();
                    IntelligenceAccountPage.Current?.DebugExpandAll();
                });
                break;
            case "consent-ack":
                await dispatcher.ExecuteOnUIThread(() => IntelligenceConsentDialog.Acknowledgement?.SetActive(value == "on"));
                break;
            case "consent-accept":
                await dispatcher.ExecuteOnUIThread(() =>
                {
                    // Activate would emit clicked on an insensitive button too; a user cannot, so neither may the action.
                    if (IntelligenceConsentDialog.Current?.GetDefaultWidget() is Gtk.Button accept) result = accept.GetSensitive() && accept.Activate() ? "activated" : "insensitive";
                    else result = "no dialog";
                });
                break;
            case "consent-close":
                await dispatcher.ExecuteOnUIThread(() => IntelligenceConsentDialog.Current?.Close());
                break;
            case "setup":
                await dispatcher.ExecuteOnUIThread(() =>
                {
                    if (presenter.Window?.Window is not { } window) { result = "no window"; return; }
                    Observe(LogAsync(Views.Dialogs.IntelligenceSetupDialog.PresentAsync(window, provider.GetRequiredService<IIntelligenceSetupService>(), SampleSetup(value == "folders"))));
                });
                break;
            case "setup-primary":
                await dispatcher.ExecuteOnUIThread(() => Views.Dialogs.IntelligenceSetupDialog.Current?.DebugPrimary());
                break;
            case "setup-back":
                await dispatcher.ExecuteOnUIThread(() => Views.Dialogs.IntelligenceSetupDialog.Current?.DebugSecondary());
                break;
            case "setup-start" when int.TryParse(value, out var index):
                await dispatcher.ExecuteOnUIThread(() =>
                {
                    if (Views.Dialogs.IntelligenceSetupDialog.Current is { } dialog) dialog.Wizard.SelectedStartIndex = index;
                });
                break;
            case "setup-close":
                await dispatcher.ExecuteOnUIThread(() => Views.Dialogs.IntelligenceSetupDialog.Current?.DebugClose());
                break;
            case "disconnect":
                await dispatcher.ExecuteOnUIThread(() =>
                {
                    if (presenter.Window?.Window is not { } window) { result = "no window"; return; }
                    Observe(LogAsync(Views.Dialogs.IntelligenceDisconnectDialog.PresentAsync(window, "name@example.com")));
                });
                break;
            case "state" when value.Length > 0:
            {
                var text = string.Empty;
                await dispatcher.ExecuteOnUIThread(() => text = presenter.CurrentView switch
                {
                    WinoIntelligencePage page => "home " + page.Describe(),
                    MailClassificationPage page => "classification " + page.Describe(),
                    IntelligenceAccountPage page => "manage " + page.Describe(),
                    _ => $"page={presenter.CurrentPage?.ToString() ?? "-"}"
                } + $"\naccess={presenter.DebugIntelligenceAccess} consentDialog={IntelligenceConsentDialog.Current is not null}"
                    + $"\nsetup={Views.Dialogs.IntelligenceSetupDialog.Current?.Describe() ?? "-"}");
                await File.WriteAllTextAsync(value, text + Environment.NewLine);
                break;
            }
            default:
                throw new ArgumentException($"Unknown debug-intelligence operation '{op}'.");
        }
        Serilog.Log.Information("Debug action: intelligence {Operation} {Value}: {Result}.", op, value, result);
    }

    private static async Task LogAsync<T>(Task<T> dialog)
        => Serilog.Log.Information("Debug action: intelligence dialog result={Result}.", await dialog);

    /// <summary>Port of the macOS sample state: ViewModel properties only, so every row is drawn by the real page.</summary>
    private static string Apply(WinoAccountManagementPageViewModel vm, string state)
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

        vm.AiPackRenewalOrCancellationText = "Renews 1 December 2026";
        vm.SubscriptionRenewalLine = "Renews and usage resets on 1 December 2026";
        vm.MailClassificationSummary = string.Format(Translator.WinoIntelligence_MailClassification_Summary, 1, 3);
        vm.ExhaustedBucketsText = string.Format(Translator.WinoIntelligence_QuotaExhaustedInfo, Translator.WinoIntelligence_UsageBucketTranslate, DateTime.Now.AddDays(10));
        vm.HasExhaustedBuckets = true;
        vm.IsLimitReached = true;
        vm.IsIntelligenceUsageAvailable = true;
        vm.IntelligenceResetText = "Resets 1 December";
        vm.IntelligenceUsageItems.Clear();
        vm.IntelligenceUsageItems.Add(new IntelligenceUsageItem("intelligence", Translator.WinoIntelligence_UsageBucketIntelligence, 1284, 5000));
        vm.IntelligenceUsageItems.Add(new IntelligenceUsageItem("summarize", Translator.WinoIntelligence_UsageBucketSummarize, 36, 200));
        vm.IntelligenceUsageItems.Add(new IntelligenceUsageItem("rewrite", Translator.WinoIntelligence_UsageBucketRewrite, 12, 200));
        vm.IntelligenceUsageItems.Add(new IntelligenceUsageItem("translate", Translator.WinoIntelligence_UsageBucketTranslate, 300, 300));
        vm.IntelligenceMailboxes.Clear();
        vm.IntelligenceMailboxes.Add(new WinoIntelligenceMailboxItemViewModel { MailboxId = Guid.NewGuid(), Address = "name@outlook.com", IntelligenceSummary = string.Empty, ProviderType = MailProviderType.Outlook, LocalAccountId = Guid.NewGuid(), HasServerIntelligence = true, HasSetupAccess = true, IsSetUp = true, IsInitialSyncDone = true });
        vm.IntelligenceMailboxes.Add(new WinoIntelligenceMailboxItemViewModel { MailboxId = Guid.NewGuid(), Address = "team@example.com", IntelligenceSummary = string.Empty, ProviderType = MailProviderType.Gmail, LocalAccountId = Guid.NewGuid(), HasSetupAccess = true, IsInitialSyncDone = true });
        vm.IntelligenceMailboxes.Add(new WinoIntelligenceMailboxItemViewModel { MailboxId = Guid.NewGuid(), Address = "name@icloud.com", IntelligenceSummary = string.Empty, ProviderType = MailProviderType.IMAP4, SpecialProvider = SpecialImapProvider.iCloud, LocalAccountId = Guid.NewGuid(), HasSetupAccess = true });
        return "ok";
    }

    /// <summary>Invented folders for the setup wizard; the estimate counts nothing on an unknown account.</summary>
    private static IntelligenceSetupDialogRequest SampleSetup(bool foldersOnly)
        => new(Guid.NewGuid(), "name@example.com",
        [
            new IntelligenceFolderChoice("inbox", "Inbox", SpecialFolderType.Inbox, true, true),
            new IntelligenceFolderChoice("sent", "Sent Items", SpecialFolderType.Sent, true, true),
            new IntelligenceFolderChoice("archive", "Archive", SpecialFolderType.Archive, true, false),
            new IntelligenceFolderChoice("projects", "Projects", SpecialFolderType.Other, false, false),
            new IntelligenceFolderChoice("receipts", "Receipts", SpecialFolderType.Other, true, true),
        ], foldersOnly);

    private static async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-intelligence failed."); }
    }
}
#endif
