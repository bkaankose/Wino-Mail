#if DEBUG
using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Apple.Bindings.StoreKit2;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Platform.Apple.Services;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Debug bridge commands for the Wino Account sheets and page. The sheets open without waiting, so
/// the bridge stays free for <c>snap</c>; <c>dlg-result</c> reads how the last one ended.
/// <list type="bullet">
/// <item><c>dlg-purchase limit|plans|plus|pro|upgrade [ACCOUNTS]</c>: the purchase sheet with sample accounts and the build's real channel rules; it buys nothing, <c>dlg-result</c> has the choice. <c>dlg-purchase done-plus|done-pro [pending]</c> is the sheet after a purchase. <c>channel INDEX</c>, <c>select plus|pro</c>, <c>compare</c>, <c>key left|right|space|tab|return|escape</c>, <c>state</c>, <c>texts</c> and <c>close</c> drive and read the open sheet.</item>
/// <item><c>appstore-sim USA|DEU|unknown|off</c>: the storefront App Store builds see, with fixed prices (App Store builds only).</item>
/// <item><c>dlg-secret new|existing|legacy|rejected</c>: the sync secret sheet (the entered value is never reported).</item>
/// <item><c>dlg-cert [dangerous] &lt;pem-or-der-path&gt;</c>: the certificate trust sheet with a sample prompt (normal, or dangerous with the acknowledgement).</item>
/// <item><c>winoacct-state</c>: the open Wino Account page's ViewModel flags.</item>
/// <item><c>winoacct-checkout</c>: opens the page as the billing return does (CheckoutCompleted).</item>
/// <item><c>winoacct-benefit &lt;index&gt;</c>: selects a signed-out offer.</item>
/// <item><c>sk2-storefront</c>, <c>sk2-products &lt;id&gt;...</c>, <c>sk2-entitlements</c>: StoreKit 2 bindings round trips.</item>
/// </list>
/// </summary>
internal static class WinoAccountDebug
{
    private static string _lastResult = "none";

    public static WeakReference<WinoAccountManagementPageViewModel>? Current { get; set; }

    private static IServiceProvider Services => typeof(MacDebugBridge).GetField("_services", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as IServiceProvider
        ?? throw new InvalidOperationException("no service provider");

    private static IMailDialogService Dialogs => Services.GetRequiredService<IMailDialogService>();

    public static void Register()
    {
        MacDebugBridge.Register("dlg-result", _ => Task.FromResult(_lastResult));
        MacDebugBridge.Register("dlg-purchase", args => Task.FromResult(Purchase(args)));
#if WINO_APPSTORE
        MacDebugBridge.Register("appstore-sim", args =>
        {
            SimulatedAppStoreClient.Storefront = args.Length == 0 || args[0] == "off" ? null : args[0];
            return Task.FromResult("storefront " + (SimulatedAppStoreClient.Storefront ?? "real"));
        });
#endif
        MacDebugBridge.Register("dlg-secret", args =>
        {
            var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "existing";
            var request = mode switch
            {
                "new" => new SyncSnapshotSecretRequest(IsPassphrase: true, WasRejected: false, IsNewBackup: true),
                "legacy" => new SyncSnapshotSecretRequest(IsPassphrase: false, WasRejected: false),
                "rejected" => new SyncSnapshotSecretRequest(IsPassphrase: true, WasRejected: true),
                _ => new SyncSnapshotSecretRequest(IsPassphrase: true, WasRejected: false)
            };
            // Only whether a value came back is reported; the secret itself is dropped here.
            return Run("secret " + mode, async () => await Dialogs.ShowWinoAccountSyncSecretDialogAsync(request) is null ? "cancelled" : "entered");
        });
        MacDebugBridge.Register("dlg-cert", args =>
        {
            var dangerous = args.Length > 0 && args[0] == "dangerous";
            var pathArgs = dangerous ? args[1..] : args;
            if (pathArgs.Length == 0) return Task.FromResult("usage: dlg-cert [dangerous] <pem-or-der-path>");
            var path = string.Join(' ', pathArgs);
            if (!File.Exists(path)) return Task.FromResult("no file: " + path);
            var raw = LoadCertificateBytes(path);
            using var certificate = X509CertificateLoader.LoadCertificate(raw);
            var prompt = ServerCertificateTrustPrompt.From(SampleFailure(certificate, dangerous));
            return Run("cert", async () => await Dialogs.ShowServerCertificateTrustDialogAsync(prompt) ? "trusted" : "cancelled");
        });
        MacDebugBridge.Register("winoacct-state", _ => Task.FromResult(State()));
        MacDebugBridge.Register("winoacct-checkout", _ =>
            Task.FromResult(Services.GetRequiredService<AppKitNavigationService>().Navigate(WinoPage.WinoAccountManagementPage, WinoAccountManagementActivationReason.CheckoutCompleted) ? "ok" : "refused"));
        MacDebugBridge.Register("winoacct-benefit", args =>
        {
            if (Current?.TryGetTarget(out var vm) != true || vm is null) return Task.FromResult("no page");
            var index = args.Length > 0 && int.TryParse(args[0], out var value) ? value : 0;
            if (index < 0 || index >= vm.Benefits.Count) return Task.FromResult("out of range");
            vm.SelectedBenefit = vm.Benefits[index];
            return Task.FromResult("ok");
        });
        MacDebugBridge.Register("sk2-storefront", async _ =>
            await StoreKit2Client.GetStorefrontAsync() is { } storefront ? $"{storefront.CountryCode} ({storefront.Id})" : "no storefront");
        MacDebugBridge.Register("sk2-products", async args =>
            string.Join(Environment.NewLine, (await StoreKit2Client.GetProductsAsync(args)).Select(product => product.ToString())) is { Length: > 0 } products ? products : "no products");
        MacDebugBridge.Register("sk2-entitlements", async _ =>
            string.Join(Environment.NewLine, (await StoreKit2Client.GetCurrentEntitlementsAsync()).Select(t => $"{t.ProductId} {t.Id} verified={t.IsVerified}")) is { Length: > 0 } entitlements ? entitlements : "no entitlements");
    }

    private static string Purchase(string[] args)
    {
        var verb = args.Length > 0 ? args[0].ToLowerInvariant() : "limit";
        var argument = args.Length > 1 ? args[1].ToLowerInvariant() : string.Empty;
        if (verb == "key") return SendPurchaseKey(argument);
        if (verb == "texts") return AppWindows.All().FirstOrDefault(item => item.IsVisible && item.SheetParent is not null) is { ContentView: { } content } window
            ? window.Title + Environment.NewLine + string.Join(Environment.NewLine, Texts(content)) : "no sheet";
        if (verb == "close")
        {
            if (AppWindows.All().FirstOrDefault(item => item.IsVisible && item.SheetParent is not null) is not { } sheet) return "no sheet";
            sheet.SheetParent!.EndSheet(sheet);
            return "ok";
        }
        if (verb is "channel" or "select" or "compare" or "state")
        {
            if (Account.PurchaseSheet.DebugCurrent?.DebugViewModel is not { } viewModel) return "no purchase sheet";
            if (verb == "channel") viewModel.SelectedChannelIndex = int.Parse(argument, System.Globalization.CultureInfo.InvariantCulture);
            if (verb == "select" && argument == "plus") viewModel.SelectPlus();
            if (verb == "select" && argument == "pro") viewModel.SelectPro();
            if (verb == "compare") viewModel.ComparePlansCommand.Execute(null);
            return $"view={viewModel.View} selected={viewModel.SelectedItem.Product} channels={string.Join(',', viewModel.Channels)} channel={viewModel.SelectedChannel} button=\"{viewModel.PrimaryButtonText}\"";
        }

        var accounts = SampleAccounts();
        if (verb is "done-plus" or "done-pro")
        {
            var completion = new WinoPurchaseCompletion(verb == "done-plus" ? WinoAddOnProductType.PLUS : WinoAddOnProductType.PRO, accounts, argument == "pending");
            return Start(verb, async () => (await Dialogs.ShowPurchaseCompletedAsync(completion)).ToString());
        }

        (WinoPurchaseView View, WinoAddOnProductType Product)? offer = verb switch
        {
            "limit" => (WinoPurchaseView.AccountLimit, WinoAddOnProductType.PLUS),
            "plans" => (WinoPurchaseView.Plans, WinoAddOnProductType.PLUS),
            "plus" => (WinoPurchaseView.SingleOffer, WinoAddOnProductType.PLUS),
            "pro" => (WinoPurchaseView.SingleOffer, WinoAddOnProductType.PRO),
            "upgrade" => (WinoPurchaseView.SingleOffer, WinoAddOnProductType.PLUS_UPGRADE),
            _ => null
        };
        if (offer is not { } shown) return "usage: dlg-purchase limit|plans|plus|pro|upgrade|done-plus|done-pro|channel|select|compare|key|state|texts|close";
        var context = new WinoPlanPurchaseContext(
            CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger.Default,
            Services.GetRequiredService<IPlatformCapabilities>(),
            Dialogs,
            Services.GetRequiredService<IWinoBillingService>(),
            Services.GetRequiredService<IWinoAccountProfileService>(),
            Services.GetService<IMicrosoftStoreService>(),
            Services.GetService<IWinoAppStorePurchaseService>(),
            Services.GetService<IWinoLogger>());
        return Start(verb, async () => (await Dialogs.ShowPurchaseWindowAsync(WinoPlanPurchase.CreateOffer(shown.View, shown.Product, accounts, context)))?.ToString() ?? "null");
    }

    private static MailAccount[] SampleAccounts() =>
    [
        new() { Id = Guid.NewGuid(), Name = "Outlook", ProviderType = MailProviderType.Outlook },
        new() { Id = Guid.NewGuid(), Name = "Gmail", ProviderType = MailProviderType.Gmail },
        new() { Id = Guid.NewGuid(), Name = "iCloud", ProviderType = MailProviderType.IMAP4, SpecialImapProvider = SpecialImapProvider.iCloud }
    ];

    private static IEnumerable<string> Texts(AppKit.NSView view)
    {
        if (view.Hidden) yield break;
        switch (view)
        {
            case AppKit.NSPopUpButton popUp:
                yield return $"[pop-up] {string.Join(" | ", popUp.ItemTitles())}";
                yield break;
            case AppKit.NSButton button:
                yield return $"[button] {button.Title}";
                yield break;
            case AppKit.NSTextField { StringValue.Length: > 0 } label:
                yield return label.StringValue;
                yield break;
            case Wino.Mail.Controls.AppKit.Extras.WinoPressableView card:
                yield return $"[{card.AccessibilityRole}] {card.AccessibilityLabel} ({card.AccessibilityValue})";
                break;
        }
        foreach (var child in view.Subviews)
            foreach (var text in Texts(child)) yield return text;
    }

    private static string SendPurchaseKey(string key)
    {
        (string Characters, ushort Code)? stroke = key switch
        {
            "left" => ("\uF702", 123),
            "right" => ("\uF703", 124),
            "space" => (" ", 49),
            "tab" => ("\t", 48),
            "return" => ("\r", 36),
            "escape" => ("\u001b", 53),
            _ => null
        };
        if (stroke is not { } press) return "usage: dlg-purchase key left|right|space|tab|return|escape";
        if (Account.PurchaseSheet.DebugCurrent?.DebugWindow is not { } sheet) return "no purchase sheet";
        foreach (var type in new[] { AppKit.NSEventType.KeyDown, AppKit.NSEventType.KeyUp })
        {
            var stroked = AppKit.NSEvent.KeyEvent(type, CoreGraphics.CGPoint.Empty, 0, Foundation.NSProcessInfo.ProcessInfo.SystemUptime,
                sheet.WindowNumber, null, press.Characters, press.Characters, false, press.Code);
            // What NSApplication does for the key window; this way the app stays in the background.
            if (type == AppKit.NSEventType.KeyUp || !sheet.PerformKeyEquivalent(stroked)) sheet.SendEvent(stroked);
            if (!sheet.IsVisible) break;
        }
        return $"sent {key}, default button \"{sheet.DefaultButtonCell?.Title}\", key window {sheet.IsKeyWindow}, app active {AppKit.NSApplication.SharedApplication.Active}";
    }

    private static T? FindViewModel<T>() where T : class
    {
        static T? Search(AppKit.NSViewController? controller)
        {
            if (controller is null) return null;
            if (controller is IViewModelHost { AssociatedViewModel: T found }) return found;
            foreach (var child in controller.ChildViewControllers)
                if (Search(child) is { } nested) return nested;
            return null;
        }
        foreach (var window in AppWindows.All())
            if (window.IsVisible && Search(window.ContentViewController) is { } found) return found;
        return null;
    }

    private static Task<string> Run(string name, Func<Task<string>> show) => Task.FromResult(Start(name, show));

    private static string Start(string name, Func<Task<string>> show)
    {
        _lastResult = name + ": open";
        _ = Task.Run(async () =>
        {
            try { _lastResult = name + ": " + await show(); }
            catch (Exception exception) { _lastResult = name + ": error " + exception.Message; }
        });
        return "ok";
    }

    private static byte[] LoadCertificateBytes(string path)
    {
        var text = File.ReadAllText(path);
        return text.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal)
            ? X509Certificate2.CreateFromPem(text).RawData
            : File.ReadAllBytes(path);
    }

    /// <summary>A failure as the validator reports it for an untrusted (or revoked) certificate of mail.example.test.</summary>
    private static MailServerCertificateFailure SampleFailure(X509Certificate2 certificate, bool dangerous) => new()
    {
        Protocol = MailServerProtocol.Imap,
        Host = "mail.example.test",
        Port = 993,
        PolicyErrors = SslPolicyErrors.RemoteCertificateChainErrors,
        ChainStatusFlags = (int)(dangerous ? X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.Revoked : X509ChainStatusFlags.UntrustedRoot),
        ChainStatusDetails = string.Empty,
        Subject = certificate.Subject,
        SubjectAlternativeNames = "mail.example.test",
        Issuer = certificate.Issuer,
        ValidFromUtc = certificate.NotBefore.ToUniversalTime(),
        ValidToUtc = certificate.NotAfter.ToUniversalTime(),
        CertificateSha256 = certificate.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256),
        CertificateRawData = certificate.RawData,
        Tier = dangerous ? MailServerCertificateTrustTier.Dangerous : MailServerCertificateTrustTier.Normal,
        Problems = dangerous
            ? MailServerCertificateProblem.UntrustedRoot | MailServerCertificateProblem.Revoked
            : MailServerCertificateProblem.UntrustedRoot
    };

    private static string State()
    {
        if (Current?.TryGetTarget(out var vm) != true || vm is null) return "no page";
        return string.Join(" ",
            $"signedIn={vm.IsSignedIn}",
            $"busy={vm.IsBusy}",
            $"profileBusy={vm.IsProfileBusy}",
            $"checkout={vm.IsCheckoutInProgress}",
            $"refreshing={vm.IsIntelligenceRefreshing}",
            $"intelligence={vm.HasIntelligenceAccess}",
            $"aiPack={(vm.AiPackAddOn.IsPurchased ? "purchased" : vm.AiPackAddOn.IsLoading ? "loading" : "not-purchased")}",
            $"unlimited={(vm.UnlimitedAccountsAddOn.IsPurchased ? "purchased" : vm.UnlimitedAccountsAddOn.IsLoading ? "loading" : "not-purchased")}",
            $"usage={vm.IntelligenceUsagePercentage:0}%",
            $"accounts=\"{vm.AccountUsageText}\"",
            $"storeRedeem={vm.ShowStoreRedeemCard}",
            $"benefit={vm.SelectedBenefit?.Type}",
            $"purchaseStatus=\"{vm.PurchaseStatusMessage}\"",
            $"refreshError=\"{vm.IntelligenceRefreshError}\"");
    }
}
#endif
