#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.UIKit.Views.Onboarding;

/// <summary>
/// Debug bridge commands that open the server pages for snapshots without typing anything (Mac OnboardingDebug):
/// <c>onboarding-imap</c> opens the custom server page as the wizard does, <c>onboarding-imap-edit</c> opens it for the
/// first IMAP account, and <c>onboarding-exchange</c> opens Exchange setup. The pages add <c>imap-*</c> and
/// <c>exchange-*</c> commands while they are open.
/// </summary>
internal static class OnboardingDiagnostics
{
    public static void Register(IServiceProvider services)
    {
        UIKitDebugBridge.Register("onboarding-imap", args =>
        {
            var provider = services.GetRequiredService<IKnownImapProviderCatalog>().GetAvailableProviders()
                .FirstOrDefault(item => item.Type == MailProviderType.IMAP4 && item.SpecialImapProvider == SpecialImapProvider.None);
            if (provider is null) return Task.FromResult("no custom provider");
            var context = services.GetRequiredService<WelcomeWizardContext>();
            context.SelectedProvider = provider;
            context.AccountName = args.Length > 0 ? string.Join(' ', args) : context.AccountName ?? "IMAP";
            context.IsMailAccessEnabled = true;
            return Navigate(services, WinoPage.ImapCalDavSettingsPage, ImapCalDavSettingsNavigationContext.CreateForWizardMode(context.BuildAccountCreationDialogResult()));
        });
        UIKitDebugBridge.Register("onboarding-imap-edit", async _ =>
        {
            var accounts = await services.GetRequiredService<IAccountService>().GetAccountsAsync();
            var account = accounts.FirstOrDefault(item => item.ProviderType is MailProviderType.IMAP4 or MailProviderType.POP3);
            if (account is null) return "no IMAP account";
            return await Navigate(services, WinoPage.ImapCalDavSettingsPage, ImapCalDavSettingsNavigationContext.CreateForEditMode(account.Id));
        });
        UIKitDebugBridge.Register("onboarding-exchange", _ =>
        {
            var context = services.GetRequiredService<WelcomeWizardContext>();
            context.AccountName ??= "Exchange";
            context.IsMailAccessEnabled = true;
            return Navigate(services, WinoPage.ExchangeSettingsPage, null);
        });
    }

    private static async Task<string> Navigate(IServiceProvider services, WinoPage page, object? parameter)
    {
        var result = "no route";
        await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
            result = services.GetRequiredService<UIKitNavigationService>().Navigate(page, parameter) ? "ok" : "no route");
        return result;
    }
}
#endif
