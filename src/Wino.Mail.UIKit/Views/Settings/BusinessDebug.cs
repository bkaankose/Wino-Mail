#if DEBUG
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using UIKit;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.UIKit.Infrastructure;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Debug bridge commands for Wino Team and Wino Business (the Mac BusinessDebug):
/// <c>org-state</c> prints the cached organization state, <c>org-refresh</c> reads it from the API now,
/// <c>org-notices</c> takes the due shell notices, <c>wino-login FILE</c> signs in with the address and password on the
/// two lines of FILE in the bridge folder (the file is deleted first, and the password is never printed),
/// <c>wino-signout</c> signs the Wino Account out, <c>report-sheet</c> and <c>link-warning</c> show the Business sheets with
/// sample details, and <c>pagetext</c> prints the visible texts of the top page.
/// </summary>
internal static class BusinessDebug
{
    public static void Register(IServiceProvider services)
    {
        UIKitDebugBridge.Register("org-state", _ => Task.FromResult(Describe(services.GetRequiredService<IWinoOrganizationService>())));

        UIKitDebugBridge.Register("org-refresh", async _ =>
        {
            var organization = services.GetRequiredService<IWinoOrganizationService>();
            await organization.RefreshAsync(force: true);
            return (organization.LastRefreshFailed ? "refresh failed\n" : "refreshed\n") + Describe(organization);
        });

        UIKitDebugBridge.Register("org-notices", async _ =>
        {
            var shell = services.GetRequiredService<IOrganizationShellCoordinator>();
            var lines = new StringBuilder();
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                foreach (var notice in shell.TakeDueNotices())
                    lines.Append(notice.Type).Append(" | ").Append(notice.Title).Append(" | ").Append(notice.Message).Append(" | ").Append(notice.ActionText).Append('\n');
            });
            return lines.Length == 0 ? "no notices due" : lines.ToString();
        });

        UIKitDebugBridge.Register("wino-login", async args =>
        {
            if (args.Length == 0) return "usage: wino-login FILE";
            var path = Path.Combine(UIKitDebugBridge.CommandFolder, Path.GetFileName(args[0]));
            if (!File.Exists(path)) return "no such file";
            var lines = await File.ReadAllLinesAsync(path);
            File.Delete(path);
            if (lines.Length < 2) return "the file needs the address and the password on two lines";
            var result = await services.GetRequiredService<IWinoAccountProfileService>().LoginAsync(lines[0].Trim(), lines[1]);
            return result.IsSuccess ? $"signed in as {lines[0].Trim()}" : $"sign-in failed: {result.ErrorCode}";
        });

        UIKitDebugBridge.Register("wino-signout", async _ =>
        {
            await services.GetRequiredService<IWinoAccountProfileService>().SignOutAsync();
            return "signed out";
        });

        // report-sheet, link-warning: the Business "Report to IT" sheet and the link check alert with sample details.
        UIKitDebugBridge.Register("report-sheet", async _ =>
        {
            var model = new Wino.Core.Domain.Models.Organizations.ReportToOrganizationDialogModel("Contoso", "Sofia Martins <sofia@fabrikam.example>",
                "Build is green again", "Nov 29, 2026 2:38 AM", "SPF pass, DKIM none, DMARC fail", ["fabrikam-login.example"], [],
                "security@contoso.example", ["sender flagged by your organization"], HasPracticeLink: false);
            var choice = await services.GetRequiredService<IMailDialogService>().ShowReportToOrganizationDialogAsync(model);
            return choice is null ? "cancelled" : $"reason={choice.Reason} alsoEmail={choice.AlsoEmailFullMessage} junk={choice.MoveToJunk}";
        });
        UIKitDebugBridge.Register("link-warning", async _ =>
        {
            var uri = new Uri("https://fabrikam-login.example/signin");
            var open = await services.GetRequiredService<IMailDialogService>().ShowOpenLinkConfirmationAsync("contoso.com", uri, uri, 0, null,
                string.Format(Wino.Core.Domain.Translator.Business_LinkWarning_Mismatch, "contoso.com", "fabrikam-login.example"));
            return open ? "open" : "cancel";
        });

        // relay-directory: what the Notification Service Extension reads for each account (no tokens are in it).
        UIKitDebugBridge.Register("relay-directory", async _ =>
        {
            var store = services.GetRequiredService<ISecureItemStore>();
            var lines = new StringBuilder();
            foreach (var account in await services.GetRequiredService<IAccountService>().GetAccountsAsync())
            {
                var bytes = store.Read("relay-extension", account.Id.ToString("D"));
                lines.Append(account.Address).Append(": ").Append(bytes is null ? "(none)" : Encoding.UTF8.GetString(bytes)).Append('\n');
            }
            return lines.Length == 0 ? "no accounts" : lines.ToString();
        });

        UIKitDebugBridge.Register("pagetext", async _ =>
        {
            var lines = new StringBuilder();
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            {
                var top = services.GetRequiredService<IUIKitShellHost>().TopViewController;
                var page = top is UINavigationController navigation ? navigation.TopViewController : top;
                if (page is null) return;
                lines.Append("# ").Append(page.Title).Append(" (").Append(page.GetType().Name).Append(")\n");
                if (page.NavigationItem.RightBarButtonItems is { } items)
                    foreach (var item in items) lines.Append("[bar] ").Append(item.AccessibilityLabel ?? item.Title).Append('\n');
                Collect(page.View, lines);
            });
            return lines.ToString();
        });
    }

    private static void Collect(UIView? view, StringBuilder lines)
    {
        if (view is null || view.Hidden) return;
        switch (view)
        {
            case UILabel { Text.Length: > 0 } label:
                lines.Append(label.Text.Replace('\n', ' ')).Append('\n');
                return;
            case UIButton button when button.CurrentTitle is { Length: > 0 } title || button.Configuration?.Title is { Length: > 0 }:
                lines.Append("[button] ").Append(button.Configuration?.Title ?? button.CurrentTitle).Append('\n');
                return;
        }
        foreach (var child in view.Subviews) Collect(child, lines);
    }

    private static string Describe(IWinoOrganizationService organization)
    {
        var state = organization.Current;
        var text = new StringBuilder();
        text.Append("account=").Append(state.WinoAccountId?.ToString() ?? "none")
            .Append(" organization=").Append(state.OrganizationName ?? "none")
            .Append(" plan=").Append(state.PlanDisplayName)
            .Append(" title=").Append(state.SettingsTitle)
            .Append(" active=").Append(state.IsActive)
            .Append(" businessIdentity=").Append(state.IsBusinessIdentity)
            .Append(" lastRefreshed=").Append(organization.LastRefreshedUtc?.ToString("O") ?? "never")
            .Append('\n');
        text.Append("managed on: ").Append(string.Join(", ", state.ManagedSettings().Where(setting => setting.IsOn).Select(setting => setting.Key)));
        return text.ToString();
    }
}
#endif
