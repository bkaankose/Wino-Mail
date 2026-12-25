#if DEBUG
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Platform.Apple.Services;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Debug bridge commands for Settings (Debug builds only): <c>settingspage WinoPage</c> opens Settings and pushes a page,
/// <c>dialog NAME</c> opens a dialog without waiting for it (alias, category, signature, newlist, reorder, login,
/// register, secret, certificate, shortcut, text), and <c>dismiss</c> closes whatever is presented on top.
/// <c>purchase limit|plans|plus|pro|upgrade</c> opens the purchase sheet with sample accounts and the real channel rules; it buys
/// nothing. <c>purchase done-plus|done-pro [pending]</c> is the sheet after a purchase; <c>purchase channel INDEX</c>, <c>select plus|pro</c>,
/// <c>compare</c>, <c>state</c>, <c>texts</c> and <c>result</c> drive and read it. <c>appstore-sim USA|DEU|unknown|off</c> sets the storefront.
/// </summary>
internal static class SettingsDebug
{
    private static string _purchaseResult = "none";

    public static void Register(IServiceProvider services)
    {
        SharedMailboxDebug.Register(services);
        UIKitDebugBridge.Register("settingspage", args =>
        {
            if (args.Length == 0 || !Enum.TryParse<WinoPage>(args[0], true, out var page)) return Task.FromResult("usage: settingspage WinoPage");
            var navigation = services.GetRequiredService<UIKitNavigationService>();
            navigation.ChangeApplicationMode(WinoApplicationMode.Settings);
            // An optional second argument is a Guid parameter (an account id for the account pages).
            object? parameter = args.Length > 1 && Guid.TryParse(args[1], out var id) ? id : null;
            return Task.FromResult(navigation.Navigate(page, parameter) ? "ok" : "no route");
        });

        // settingsaccount [General|Mail|Calendar|People|ToDo]: account details of the first account on a tab.
        UIKitDebugBridge.Register("settingsaccount", async args =>
        {
            var tab = args.Length > 0 && Enum.TryParse<AccountDetailsTab>(args[0], true, out var parsed) ? parsed : AccountDetailsTab.General;
            var accounts = await services.GetRequiredService<IAccountService>().GetAccountsAsync();
            if (accounts.FirstOrDefault() is not { } account) return "no account";
            string result = "no route";
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                var navigation = services.GetRequiredService<UIKitNavigationService>();
                navigation.ChangeApplicationMode(WinoApplicationMode.Settings);
                result = navigation.Navigate(WinoPage.AccountDetailsPage, new AccountDetailsNavigationContext(account.Id, tab)) ? "ok" : "no route";
            });
            return result;
        });

        // settingsscroll Y: scrolls the visible Settings page to Y points (bottom: the end).
        UIKitDebugBridge.Register("settingsscroll", async args =>
        {
            string result = "no scroll view";
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                if (VisibleSettingsPage(services) is not { } page || FindFirst<UIScrollView>(page.View) is not { } scroll) return;
                var bottom = Math.Max(0, scroll.ContentSize.Height - scroll.Bounds.Height + scroll.AdjustedContentInset.Bottom);
                var y = args.Length > 0 && double.TryParse(args[0], out var value) ? Math.Min(value, bottom) : bottom;
                scroll.SetContentOffset(new CoreGraphics.CGPoint(0, y - scroll.AdjustedContentInset.Top), false);
                result = $"ok {y:0}/{bottom:0}";
            });
            return result;
        });

        // settingsdump [DEPTH]: frames of the visible Settings page's views, for layout checks.
        UIKitDebugBridge.Register("settingsdump", async args =>
        {
            var depth = args.Length > 0 && int.TryParse(args[0], out var parsed) ? parsed : 8;
            var lines = new System.Text.StringBuilder();
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                void Dump(global::UIKit.UIView view, int level)
                {
                    if (level > depth) return;
                    lines.Append(' ', level * 2).Append(view.Hidden ? "[hidden] " : string.Empty).Append(view.GetType().Name).Append(' ').Append(view.Frame.ToString());
                    foreach (var constraint in view.Constraints)
                        if (constraint.FirstAttribute == global::UIKit.NSLayoutAttribute.Width && constraint.SecondItem is null && constraint.Priority >= 990)
                            lines.Append($" w{constraint.Relation}{constraint.Constant:0}@{constraint.Priority:0}");
                    lines.Append('\n');
                    foreach (var child in view.Subviews) Dump(child, level + 1);
                }
                if (VisibleSettingsPage(services)?.View is { } root)
                {
                    Dump(root, 0);
                    if (FindFirst<global::UIKit.UIScrollView>(root)?.Subviews.FirstOrDefault(view => view is global::UIKit.UIStackView) is { } page)
                        foreach (var constraint in page.GetConstraintsAffectingLayout(global::UIKit.UILayoutConstraintAxis.Horizontal))
                            lines.Append("H: ").Append(constraint.DebugDescription).Append('\n');
                }
            });
            return lines.ToString();
        });

        // draglist: every gesture recognizer on the drag lists of the visible Settings page (class, enabled, cancels,
        // press duration), for touch-delivery checks.
        UIKitDebugBridge.Register("draglist", async _ =>
        {
            var lines = new System.Text.StringBuilder();
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                void Dump(global::UIKit.UIView view, int level)
                {
                    if (level > 6) return;
                    lines.Append(' ', level * 2).Append(view.GetType().Name).Append('/').Append(view.Class.Name).Append(view.UserInteractionEnabled ? string.Empty : " [no-interaction]");
                    foreach (var recognizer in view.GestureRecognizers ?? [])
                    {
                        lines.Append(" {").Append(recognizer.Class.Name).Append(recognizer.Enabled ? string.Empty : " off").Append(recognizer.CancelsTouchesInView ? " cancels" : string.Empty);
                        if (recognizer is global::UIKit.UILongPressGestureRecognizer press) lines.Append(" press=").Append(press.MinimumPressDuration);
                        lines.Append('}');
                    }
                    lines.Append('\n');
                    foreach (var child in view.Subviews) Dump(child, level + 1);
                }
                if (VisibleSettingsPage(services)?.View is not { } root) return;
                var tables = new List<global::UIKit.UITableView>();
                Collect(root, tables);
                foreach (var table in tables) Dump(table, 0);
            });
            return lines.Length == 0 ? "no table" : lines.ToString();
        });

        // dragtap ROW COL: fires the COLth (0-based) button of the ROWth drag-list row's content programmatically.
        UIKitDebugBridge.Register("dragtap", async args =>
        {
            var row = args.Length > 0 && int.TryParse(args[0], out var r) ? r : 0;
            var column = args.Length > 1 && int.TryParse(args[1], out var c) ? c : 0;
            string result = "no button";
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                if (VisibleSettingsPage(services)?.View is not { } root) return;
                var cells = new List<global::UIKit.UITableViewCell>();
                Collect(root, cells);
                if (row >= cells.Count) { result = $"only {cells.Count} rows"; return; }
                var buttons = new List<global::UIKit.UIButton>();
                Collect(cells[row].ContentView, buttons);
                if (column >= buttons.Count) { result = $"only {buttons.Count} buttons"; return; }
                buttons[column].SendActionForControlEvents(global::UIKit.UIControlEvent.PrimaryActionTriggered);
                result = $"ok {buttons[column].AccessibilityLabel}";
            });
            return result;
        });

        // settingsexpand N: toggles the Nth (0-based) visible expander of the visible Settings page.
        UIKitDebugBridge.Register("settingsexpand", async args =>
        {
            var index = args.Length > 0 && int.TryParse(args[0], out var parsed) ? parsed : 0;
            string result = "no expander";
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                if (VisibleSettingsPage(services)?.View is not { } root) return;
                var expanders = new List<Wino.Mail.Controls.UIKit.Settings.WinoSettingsExpander>();
                Collect(root, expanders);
                if (index < 0 || index >= expanders.Count) { result = $"only {expanders.Count} expanders"; return; }
                expanders[index].IsExpanded = !expanders[index].IsExpanded;
                result = $"ok {expanders.Count} expanders";
            });
            return result;
        });

        // settingsopen TITLE: activates the visible settings row whose title starts with TITLE (opens its page or runs it).
        UIKitDebugBridge.Register("settingsopen", async args =>
        {
            var title = string.Join(' ', args);
            string result = "no row";
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                if (VisibleSettingsPage(services)?.View is not { } root) return;
                var cards = new List<Wino.Mail.Controls.UIKit.Settings.WinoSettingsCard>();
                Collect(root, cards);
                if (cards.FirstOrDefault(card => card.Header.StartsWith(title, StringComparison.CurrentCultureIgnoreCase)) is { } match)
                {
                    result = match.AccessibilityActivate() ? "ok" : "not activatable";
                    return;
                }
                var rows = new List<Wino.Mail.Controls.UIKit.Settings.WinoSettingsRow>();
                Collect(root, rows);
                if (rows.FirstOrDefault(row => row.Title.StartsWith(title, StringComparison.CurrentCultureIgnoreCase)) is { } row)
                    result = row.AccessibilityActivate() ? "ok" : "not activatable";
            });
            return result;
        });

        // settingssegment N: selects segment N (0-based) of the first visible segmented control on the visible Settings page, as a tap does.
        UIKitDebugBridge.Register("settingssegment", async args =>
        {
            var index = args.Length > 0 && int.TryParse(args[0], out var parsed) ? parsed : 0;
            string result = "no segmented control";
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                if (VisibleSettingsPage(services)?.View is not { } root) return;
                var controls = new List<global::UIKit.UISegmentedControl>();
                Collect(root, controls);
                if (controls.FirstOrDefault() is not { } control || index >= control.NumberOfSegments) return;
                control.SelectedSegment = index;
                control.SendActionForControlEvents(global::UIKit.UIControlEvent.ValueChanged);
                result = "ok " + index;
            });
            return result;
        });

        UIKitDebugBridge.Register("pref", args =>
        {
            if (args.Length == 0) return Task.FromResult("usage: pref NAME [true|false]");
            var prefs = services.GetRequiredService<IPreferencesService>();
            var property = typeof(IPreferencesService).GetProperty(args[0]);
            if (property is null) return Task.FromResult("no preference " + args[0]);
            if (args.Length > 1) property.SetValue(prefs, bool.Parse(args[1]));
            return Task.FromResult($"{args[0]}={property.GetValue(prefs)}");
        });
        UIKitDebugBridge.Register("cert-trust", args =>
        {
            var answer = args.Length == 0 ? null : args[0].ToLowerInvariant() switch
            {
                "yes" => (bool?)true,
                "no" => false,
                _ => null
            };
            UIKitDialogService.DebugCertificateTrustAnswer = answer;
            return Task.FromResult("certificate answer " + (answer?.ToString() ?? "asks"));
        });

        UIKitDebugBridge.Register("purchase", args => Task.FromResult(Purchase(services, args)));
        UIKitDebugBridge.Register("appstore-sim", args =>
        {
            SimulatedAppStoreClient.Storefront = args.Length == 0 || args[0] == "off" ? null : args[0];
            return Task.FromResult("storefront " + (SimulatedAppStoreClient.Storefront ?? "real"));
        });

        UIKitDebugBridge.Register("dialog", args =>
        {
            var dialogs = services.GetRequiredService<IMailDialogService>();
            var name = args.Length > 0 ? args[0].ToLowerInvariant() : string.Empty;
            Task? shown = name switch
            {
                "alias" => dialogs.ShowCreateAccountAliasDialogAsync(),
                "category" => dialogs.ShowEditMailCategoryDialogAsync(),
                "signature" => dialogs.ShowSignatureEditorDialog(),
                "newlist" => dialogs.ShowNewContactListDialogAsync(new List<Wino.Core.Domain.Entities.Shared.MailAccount>(), null),
                "reorder" => dialogs.ShowAccountReorderDialogAsync(new ObservableCollection<IAccountProviderDetailViewModel>()),
                "login" => dialogs.ShowWinoAccountLoginDialogAsync(),
                "register" => dialogs.ShowWinoAccountRegistrationDialogAsync(),
                "secret" => dialogs.ShowWinoAccountSyncSecretDialogAsync(new SyncSnapshotSecretRequest(true, false, true)),
                "certificate" => dialogs.ShowServerCertificateTrustDialogAsync(SampleCertificatePrompt(dangerous: false)),
                "certificate-dangerous" => dialogs.ShowServerCertificateTrustDialogAsync(SampleCertificatePrompt(dangerous: true)),
                "shortcut" => dialogs.ShowKeyboardShortcutDialogAsync(),
                "text" => dialogs.ShowTextInputDialogAsync(string.Empty, "Rename", "Debug text input", "Save"),
                _ => null
            };
            if (shown is null) return Task.FromResult("unknown dialog " + name);
            _ = shown.ContinueWith(task => Serilog.Log.Information("Debug dialog {Name} finished: {Status}", name, task.Status), TaskScheduler.Default);
            return Task.FromResult("ok");
        });

        // hittest X Y: the view the window hit-tests at X,Y (points) and its ancestors with their gesture recognizers,
        // for checking that a settings control receives its touches.
        UIKitDebugBridge.Register("hittest", async args =>
        {
            var lines = new System.Text.StringBuilder();
            if (args.Length < 2 || !double.TryParse(args[0], out var x) || !double.TryParse(args[1], out var y)) return "usage: hittest X Y";
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                var window = services.GetRequiredService<IUIKitShellHost>().TopViewController?.View?.Window;
                var hit = window?.HitTest(new CoreGraphics.CGPoint(x, y), null);
                for (var view = hit; view is not null; view = view.Superview)
                {
                    lines.Append(view.GetType().Name).Append(' ').Append(view.Frame.ToString()).Append(view.UserInteractionEnabled ? string.Empty : " [no-interaction]");
                    foreach (var recognizer in view.GestureRecognizers ?? [])
                        lines.Append(" {").Append(recognizer.GetType().Name).Append(recognizer.Enabled ? string.Empty : " off").Append(recognizer.CancelsTouchesInView ? " cancels" : string.Empty).Append('}');
                    lines.Append('\n');
                }
            });
            return lines.Length == 0 ? "nothing hit" : lines.ToString();
        });

        UIKitDebugBridge.Register("iconsize", _ =>
        {
            var tinted = Wino.Presentation.UIKit.WinoIcons.Image(WinoIconGlyph.Settings, 20, global::UIKit.UIColor.SystemBlue);
            var template = Wino.Presentation.UIKit.WinoIcons.Image(WinoIconGlyph.Settings, 20);
            return Task.FromResult($"tinted {tinted.Size} @{tinted.CurrentScale} template {template.Size} @{template.CurrentScale}");
        });

        UIKitDebugBridge.Register("dismiss", async _ =>
        {
            var host = services.GetRequiredService<IUIKitShellHost>();
            string result = "nothing presented";
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                if (host.TopViewController is { PresentingViewController: { } presenting })
                {
                    presenting.DismissViewController(true, null);
                    result = "ok";
                }
            });
            return result;
        });
    }

    private static global::UIKit.UIViewController? VisibleSettingsPage(IServiceProvider services)
    {
        var top = services.GetRequiredService<IUIKitShellHost>().TopViewController;
        return top is global::UIKit.UINavigationController navigation ? navigation.TopViewController : top;
    }

    private static string Purchase(IServiceProvider services, string[] args)
    {
        var verb = args.Length > 0 ? args[0].ToLowerInvariant() : "limit";
        var argument = args.Length > 1 ? args[1].ToLowerInvariant() : string.Empty;
        if (verb == "result") return _purchaseResult;
        if (verb == "texts") return services.GetRequiredService<IUIKitShellHost>().TopViewController?.View is { } view
            ? string.Join(Environment.NewLine, Texts(view)) : "no view";
        if (verb is "channel" or "select" or "compare" or "state")
        {
            if (Account.PurchaseSheet.DebugCurrent?.DebugViewModel is not { } viewModel) return "no purchase sheet";
            if (verb == "channel") viewModel.SelectedChannelIndex = int.Parse(argument, System.Globalization.CultureInfo.InvariantCulture);
            if (verb == "select" && argument == "plus") viewModel.SelectPlus();
            if (verb == "select" && argument == "pro") viewModel.SelectPro();
            if (verb == "compare") viewModel.ComparePlansCommand.Execute(null);
            return $"view={viewModel.View} selected={viewModel.SelectedItem.Product} channels={string.Join(',', viewModel.Channels)} channel={viewModel.SelectedChannel} button=\"{viewModel.PrimaryButtonText}\"";
        }

        var dialogs = services.GetRequiredService<IMailDialogService>();
        Wino.Core.Domain.Entities.Shared.MailAccount[] accounts =
        [
            new() { Id = Guid.NewGuid(), Name = "Outlook", ProviderType = MailProviderType.Outlook },
            new() { Id = Guid.NewGuid(), Name = "Gmail", ProviderType = MailProviderType.Gmail },
            new() { Id = Guid.NewGuid(), Name = "iCloud", ProviderType = MailProviderType.IMAP4, SpecialImapProvider = SpecialImapProvider.iCloud }
        ];
        if (verb is "done-plus" or "done-pro")
        {
            var completion = new WinoPurchaseCompletion(verb == "done-plus" ? WinoAddOnProductType.PLUS : WinoAddOnProductType.PRO, accounts, argument == "pending");
            return Report(dialogs.ShowPurchaseCompletedAsync(completion), added => added.ToString());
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
        if (offer is not { } shown) return "usage: purchase limit|plans|plus|pro|upgrade|done-plus|done-pro|channel|select|compare|state|texts|result";
        var context = new WinoPlanPurchaseContext(
            CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger.Default,
            services.GetRequiredService<IPlatformCapabilities>(),
            dialogs,
            services.GetRequiredService<IWinoBillingService>(),
            services.GetRequiredService<IWinoAccountProfileService>(),
            services.GetService<IMicrosoftStoreService>(),
            services.GetService<IWinoAppStorePurchaseService>(),
            services.GetService<IWinoLogger>());
        return Report(dialogs.ShowPurchaseWindowAsync(WinoPlanPurchase.CreateOffer(shown.View, shown.Product, accounts, context)), choice => choice?.ToString() ?? "null");
    }

    private static string Report<T>(Task<T> shown, Func<T, string> describe)
    {
        _purchaseResult = "open";
        _ = shown.ContinueWith(task => _purchaseResult = task.IsCompletedSuccessfully ? describe(task.Result) : "failed", TaskScheduler.Default);
        return "ok";
    }

    private static IEnumerable<string> Texts(global::UIKit.UIView view)
    {
        if (view.Hidden) yield break;
        switch (view)
        {
            case UIButton button:
                var items = button.Menu is { } menu ? $" [{string.Join(" | ", menu.Children.Select(item => item.Title))}]" : string.Empty;
                yield return $"[button] {button.Configuration?.Title}{items}";
                yield break;
            case UILabel { Text.Length: > 0 } label:
                yield return label.Text;
                yield break;
            case Wino.Mail.Controls.UIKit.Extras.WinoPressableView card:
                yield return $"[card] {card.AccessibilityLabel} ({card.AccessibilityTraits})";
                break;
        }
        foreach (var child in view.Subviews)
            foreach (var text in Texts(child)) yield return text;
    }

    private static T? FindFirst<T>(global::UIKit.UIView? view) where T : global::UIKit.UIView
    {
        if (view is null) return null;
        if (view is T match) return match;
        foreach (var child in view.Subviews)
            if (FindFirst<T>(child) is { } found) return found;
        return null;
    }

    private static void Collect<T>(global::UIKit.UIView view, List<T> found) where T : global::UIKit.UIView
    {
        if (view.Hidden) return;
        if (view is T match) found.Add(match);
        foreach (var child in view.Subviews) Collect(child, found);
    }

    private static Wino.Core.Domain.Models.Connectivity.ServerCertificateTrustPrompt SampleCertificatePrompt(bool dangerous)
        => Wino.Core.Domain.Models.Connectivity.ServerCertificateTrustPrompt.From(new Wino.Core.Domain.Models.Connectivity.MailServerCertificateFailure
        {
            Protocol = MailServerProtocol.Imap,
            Host = "imap.example.test",
            Port = 993,
            PolicyErrors = System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors,
            Subject = "CN=imap.example.test",
            SubjectAlternativeNames = "DNS Name=imap.example.test",
            Issuer = "CN=Example Test CA",
            ValidFromUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            ValidToUtc = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CertificateSha256 = new string('A', 64),
            Tier = dangerous ? MailServerCertificateTrustTier.Dangerous : MailServerCertificateTrustTier.Normal,
            Problems = dangerous
                ? MailServerCertificateProblem.UntrustedRoot | MailServerCertificateProblem.Revoked
                : MailServerCertificateProblem.UntrustedRoot
        });
}
#endif
