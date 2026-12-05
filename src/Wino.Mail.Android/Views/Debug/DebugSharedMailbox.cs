#if DEBUG
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Accounts;

namespace Wino.Mail.Android.Views.Debug;

/// <summary>
/// Debug-only <c>sharedmailbox</c>: a demo Outlook account without tokens (its synchronization stops at sign-in, nothing
/// is sent) with a shared mailbox stored through the real folder and account services, as an add confirmed by the server
/// stores it: the mailbox row, its container, an Inbox, Drafts and Sent Items folder, and its alias. The node, its menu,
/// the account's Shared mailboxes page and the composer's From list then show without an Outlook work account.
/// </summary>
internal static class DebugSharedMailbox
{
    private const string AccountAddress = "alex@contoso.example";
    private const string MailboxAddress = "support@contoso.example";
    private const string RootFolderId = "demo-shared-support-root";

    public static async Task<string> SeedAsync(IServiceProvider services)
    {
        var accounts = services.GetRequiredService<IAccountService>();
        var folders = services.GetRequiredService<IFolderService>();

        var account = (await accounts.GetAccountsAsync()).FirstOrDefault(static item => item.Address == AccountAddress);
        if (account is null)
        {
            account = new MailAccount
            {
                Id = Guid.NewGuid(),
                Name = "Contoso (demo)",
                SenderName = "Alex Morgan",
                Address = AccountAddress,
                ProviderType = MailProviderType.Outlook,
                AccountColorHex = "#0078D4",
                AttentionReason = AccountAttentionReason.None,
                IsMailAccessGranted = true,
                InitialSynchronizationRange = InitialSynchronizationRange.SixMonths
            };
            await accounts.CreateAccountAsync(account, null);
            await accounts.CreateRootAliasAsync(account.Id, AccountAddress);

            int order = 1;
            foreach (var (remote, name, type) in new[]
            {
                ("inbox", "Inbox", SpecialFolderType.Inbox), ("drafts", "Drafts", SpecialFolderType.Draft),
                ("sent", "Sent Items", SpecialFolderType.Sent), ("archive", "Archive", SpecialFolderType.Archive),
                ("deleted", "Deleted Items", SpecialFolderType.Deleted)
            })
            {
                await folders.InsertFolderAsync(new MailItemFolder
                {
                    Id = Guid.NewGuid(),
                    MailAccountId = account.Id,
                    RemoteFolderId = remote,
                    ParentRemoteFolderId = string.Empty,
                    FolderName = name,
                    SpecialFolderType = type,
                    IsSystemFolder = true,
                    IsSticky = true,
                    IsSynchronizationEnabled = true,
                    ShowUnreadCount = true,
                    IsCountedInAccountTotal = type == SpecialFolderType.Inbox,
                    Order = order++
                });
            }
        }

        var mailboxes = await folders.GetSharedMailboxesAsync(account.Id);
        if (mailboxes.Any(static mailbox => string.Equals(mailbox.Address, MailboxAddress, StringComparison.OrdinalIgnoreCase)))
            return "already seeded";

        await folders.InsertSharedMailboxAsync(new SharedMailbox
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Address = MailboxAddress,
            DisplayName = "Support",
            RootFolderId = RootFolderId
        });

        foreach (var (remote, name, role) in new[]
        {
            ("demo-shared-inbox", "Inbox", SpecialFolderType.Inbox), ("demo-shared-drafts", "Drafts", SpecialFolderType.Draft),
            ("demo-shared-sent", "Sent Items", SpecialFolderType.Sent)
        })
        {
            await folders.InsertFolderAsync(new MailItemFolder
            {
                Id = Guid.NewGuid(),
                MailAccountId = account.Id,
                RemoteFolderId = remote,
                ParentRemoteFolderId = RootFolderId,
                FolderName = name,
                MailboxAddress = MailboxAddress,
                MailboxRole = role,
                Scope = MailFolderScope.Shared,
                SpecialFolderType = SpecialFolderType.Other,
                IsSystemFolder = true,
                IsSticky = false,
                IsSynchronizationEnabled = true,
                ShowUnreadCount = role == SpecialFolderType.Inbox
            });
        }

        await accounts.AddSharedMailboxAliasAsync(account.Id, MailboxAddress, "Support");
        services.GetRequiredService<IMessenger>().Send(new AccountsMenuRefreshRequested(false));
        return $"seeded {MailboxAddress} in {AccountAddress}";
    }
}
#endif
