#if DEBUG
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Debug bridge commands for shared mailboxes, which need an Outlook work account to add for real:
/// <c>sharedmbx-page [n]</c> opens the n-th account's Shared mailboxes page; <c>sharedmbx-fake [n] [address] [name]</c>
/// stores a shared mailbox for that account the way a confirmed add does (mailbox, container, alias) plus an Inbox,
/// Sent items and one user folder, without asking a server; <c>sharedmbx-outlook</c> adds a token-less Outlook demo account (the settings card shows for Outlook only);
/// <c>sharedmbx-clear [n]</c> removes the account's shared
/// mailboxes from this device; <c>sharedmbx-add ADDRESS [NAME]</c> fills the open page's form and runs Add, then prints
/// the add error.
/// </summary>
internal static class SharedMailboxesDebug
{
    private static WeakReference<SharedMailboxesPageViewModel>? _page;

    public static void Track(SharedMailboxesPageViewModel viewModel) => _page = new(viewModel);

    public static void Register()
    {
        MacDebugBridge.Register("sharedmbx-page", async args =>
        {
            var account = await AccountAsync(args);
            if (account is null) return "no such account";
            var navigated = false;
            await MacDebugBridge.Get<IDispatcher>().ExecuteOnUIThread(() =>
                navigated = MacDebugBridge.Get<AppKitNavigationService>().Navigate(WinoPage.SharedMailboxesPage, account.Id));
            return (navigated ? "ok" : "refused") + $" ({account.Name}, {account.ProviderType})";
        });
        MacDebugBridge.Register("sharedmbx-fake", async args =>
        {
            var account = await AccountAsync(args);
            if (account is null) return "no such account";
            var address = args.Length > 1 ? args[1] : "support@example.com";
            var name = args.Length > 2 ? string.Join(' ', args.Skip(2)) : "Support";
            var folders = MacDebugBridge.Get<IFolderService>();
            var root = $"debug-shared-root-{address}";
            // The folders go in first: storing the mailbox refreshes the folder list, which leaves out an empty container.
            foreach (var (folderName, role) in new[] { ("Inbox", SpecialFolderType.Inbox), ("Sent Items", SpecialFolderType.Sent), ("Projects", SpecialFolderType.Other) })
            {
                await folders.InsertFolderAsync(new MailItemFolder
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
                    IsSystemFolder = role != SpecialFolderType.Other,
                    IsSynchronizationEnabled = true,
                    ShowUnreadCount = role is SpecialFolderType.Inbox or SpecialFolderType.Other
                });
            }
            await folders.InsertSharedMailboxAsync(new SharedMailbox
            {
                Id = Guid.NewGuid(),
                AccountId = account.Id,
                Address = address,
                DisplayName = name,
                RootFolderId = root,
                CreatedAtUtc = DateTime.UtcNow
            });
            await MacDebugBridge.Get<IAccountService>().AddSharedMailboxAliasAsync(account.Id, address, name);
            return $"ok ({account.Name}: {name} <{address}>)";
        });
        MacDebugBridge.Register("sharedmbx-outlook", async _ =>
        {
            var accounts = MacDebugBridge.Get<IAccountService>();
            const string address = "alex@contoso.example";
            if ((await accounts.GetAccountsAsync() ?? []).Any(account => account.Address == address)) return "already added";
            var outlook = new MailAccount
            {
                Id = Guid.NewGuid(),
                Name = "Work (demo)",
                SenderName = "Alex Morgan",
                Address = address,
                ProviderType = MailProviderType.Outlook,
                AttentionReason = AccountAttentionReason.None,
                IsMailAccessGranted = true,
                InitialSynchronizationRange = InitialSynchronizationRange.SixMonths
            };
            await accounts.CreateAccountAsync(outlook, null);
            await accounts.CreateRootAliasAsync(outlook.Id, address);
            return "ok " + outlook.Id;
        });
        MacDebugBridge.Register("sharedmbx-clear", async args =>
        {
            var account = await AccountAsync(args);
            if (account is null) return "no such account";
            var service = MacDebugBridge.Get<ISharedMailboxService>();
            var mailboxes = await service.GetSharedMailboxesAsync(account.Id);
            foreach (var mailbox in mailboxes) await service.RemoveSharedMailboxAsync(mailbox.Id);
            return $"removed {mailboxes.Count}";
        });
        MacDebugBridge.Register("sharedmbx-add", async args =>
        {
            if (_page is null || !_page.TryGetTarget(out var vm)) return "page not open";
            Task? adding = null;
            await MacDebugBridge.Get<IDispatcher>().ExecuteOnUIThread(() =>
            {
                vm.Address = args.Length > 0 ? args[0] : string.Empty;
                vm.DisplayName = args.Length > 1 ? string.Join(' ', args.Skip(1)) : string.Empty;
                if (vm.AddCommand.CanExecute(null)) adding = vm.AddCommand.ExecuteAsync(null);
            });
            if (adding is null) return "add disabled";
            await adding;
            return $"error='{vm.AddError}' count={vm.MailboxCount}";
        });
    }

    private static async Task<MailAccount?> AccountAsync(string[] args)
    {
        var accounts = await MacDebugBridge.Get<IAccountService>().GetAccountsAsync() ?? [];
        var index = args.Length > 0 && int.TryParse(args[0], out var parsed) ? parsed : 0;
        return index >= 0 && index < accounts.Count ? accounts[index] : null;
    }
}
#endif
