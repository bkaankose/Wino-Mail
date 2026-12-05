#if DEBUG
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using UIKit;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Accounts;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.UIKit.Views.Dialogs;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Debug bridge commands for shared mailboxes in the Simulator, where no Outlook account can add a real one. They act on
/// the demo account (the seeded alex@example.com, else the first account): <c>shmbx-seed [ADDRESS] [NAME]</c> stores a
/// shared mailbox with Inbox, Sent Items, Drafts and Projects through the real folder and account services (no server is
/// asked); <c>shmbx-provider outlook|imap</c> sets its provider so its Mail page offers the entry; <c>shmbx-page</c> opens
/// the page for it; <c>shmbx-info</c> describes the page; <c>shmbx-add</c>, <c>shmbx-fill ADDRESS [NAME]</c> and
/// <c>shmbx-confirm</c> drive the add sheet.
/// </summary>
internal static class SharedMailboxDebug
{
    internal static SharedMailboxesPageViewController? Page { get; set; }
    internal static FormSheet? Sheet { get; set; }
    internal static (UITextField Address, UITextField Name)? SheetFields { get; set; }

    public static void Register(IServiceProvider services)
    {
        UIKitDebugBridge.Register("shmbx-seed", args => SeedAsync(services, args.Length > 0 ? args[0] : "support@contoso.com",
            args.Length > 1 ? string.Join(' ', args[1..]) : "Support"));
        UIKitDebugBridge.Register("shmbx-provider", async args =>
        {
            var accountService = services.GetRequiredService<IAccountService>();
            if (DemoAccount(await accountService.GetAccountsAsync()) is not { } account) return "no account";
            account.ProviderType = args.Length > 0 && args[0].StartsWith("imap", StringComparison.OrdinalIgnoreCase) ? MailProviderType.IMAP4 : MailProviderType.Outlook;
            await accountService.UpdateAccountAsync(account);
            return "ok " + account.ProviderType;
        });
        UIKitDebugBridge.Register("shmbx-page", async _ =>
        {
            if (DemoAccount(await services.GetRequiredService<IAccountService>().GetAccountsAsync()) is not { } account) return "no account";
            string result = "no route";
            await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() =>
                result = services.GetRequiredService<UIKitNavigationService>().Navigate(WinoPage.SharedMailboxesPage, account.Id) ? "ok" : "no route");
            return result;
        });
        UIKitDebugBridge.Register("shmbx-info", _ => OnMain(services, () => Page?.DebugDescribe() ?? "no page"));
        UIKitDebugBridge.Register("shmbx-add", _ => OnMain(services, () =>
        {
            if (Page is not { } page) return "no page";
            page.DebugShowAddSheet();
            return "ok";
        }));
        UIKitDebugBridge.Register("shmbx-fill", args => OnMain(services, () =>
        {
            if (SheetFields is not { } fields || Sheet is not { } sheet) return "no sheet";
            fields.Address.Text = args.Length > 0 ? args[0] : string.Empty;
            fields.Name.Text = args.Length > 1 ? string.Join(' ', args[1..]) : string.Empty;
            sheet.Refresh();
            return "ok";
        }));
        UIKitDebugBridge.Register("shmbx-confirm", _ => OnMain(services, () =>
        {
            if (SheetFields is not { } fields) return "no sheet";
            fields.Name.ShouldReturn?.Invoke(fields.Name);
            return "ok";
        }));
    }

    private static MailAccount? DemoAccount(List<MailAccount> accounts)
        => accounts.FirstOrDefault(account => string.Equals(account.Address, "alex@example.com", StringComparison.OrdinalIgnoreCase)) ?? accounts.FirstOrDefault();

    private static async Task<string> OnMain(IServiceProvider services, Func<string> run)
    {
        string result = string.Empty;
        await services.GetRequiredService<IDispatcher>().ExecuteOnUIThread(() => result = run());
        return result;
    }

    private static async Task<string> SeedAsync(IServiceProvider services, string address, string name)
    {
        var accountService = services.GetRequiredService<IAccountService>();
        var folderService = services.GetRequiredService<IFolderService>();
        if (DemoAccount(await accountService.GetAccountsAsync()) is not { } account) return "no account";
        if ((await folderService.GetSharedMailboxesAsync(account.Id)).Any(mailbox => string.Equals(mailbox.Address, address, StringComparison.OrdinalIgnoreCase)))
            return "already seeded";

        var root = "debug-shared-" + Guid.NewGuid().ToString("N");
        await folderService.InsertSharedMailboxAsync(new SharedMailbox
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Address = address,
            DisplayName = name,
            RootFolderId = root,
            CreatedAtUtc = DateTime.UtcNow
        });
        await accountService.AddSharedMailboxAliasAsync(account.Id, address, name);

        (string Name, SpecialFolderType Role)[] folders =
        [
            ("Inbox", SpecialFolderType.Inbox),
            ("Sent Items", SpecialFolderType.Sent),
            ("Drafts", SpecialFolderType.Draft),
            ("Projects", SpecialFolderType.Other),
        ];
        foreach (var (folderName, role) in folders)
        {
            await folderService.InsertFolderAsync(new MailItemFolder
            {
                Id = Guid.NewGuid(),
                MailAccountId = account.Id,
                RemoteFolderId = $"{root}-{folderName}",
                ParentRemoteFolderId = root,
                FolderName = folderName,
                MailboxAddress = address,
                MailboxRole = role,
                Scope = MailFolderScope.Shared,
                SpecialFolderType = SpecialFolderType.Other,
                IsSynchronizationEnabled = false,
                ShowUnreadCount = true,
            });
        }

        services.GetRequiredService<IMessenger>().Send(new AccountsMenuRefreshRequested(false));
        return "ok " + account.Name;
    }
}
#endif
