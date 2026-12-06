#if DEBUG
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Views.Settings;
using Wino.Mail.Linux.Views.Settings.Accounts;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-shared-mailbox</c> (<c>as</c>); adding a shared mailbox for real needs an Outlook work account, so the fake verbs
/// stand in for a confirmed add. An account is its index in the account list or its address:
/// <c>['open', account]</c> (Settings on the page); <c>['entry']</c> (runs the entry row of the open account Mail page);
/// <c>['page', path]</c> (the open page and its ViewModel); <c>['add', address, name]</c> (fills the open page's form and runs
/// Add); <c>['rename', address]</c>, <c>['remove', address]</c> (the row buttons' commands, with their dialogs);
/// <c>['fake', account, address, name]</c> (stores a shared mailbox with an Inbox, Sent Items and one folder, and its alias,
/// as a confirmed add does, without asking a server); <c>['clear', account]</c> (forgets the account's shared mailboxes);
/// <c>['outlook']</c> (adds a token-less Outlook demo account, since the entry shows for Outlook only).
/// </summary>
internal static class SharedMailboxDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-shared-mailbox", GLib.VariantType.New("as"));
        action.OnActivate += (_, args) => Observe(RunAsync(services, args.Parameter?.GetStrv(out var _) ?? []));
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] parts)
    {
        var provider = services() ?? throw new InvalidOperationException("The app has not started.");
        switch (parts)
        {
            case ["open", var selector]:
                await provider.GetRequiredService<ISettingsWindowPresenter>().ShowAsync(WinoPage.SharedMailboxesPage, (await AccountAsync(provider, selector)).Id);
                break;
            case ["entry"]:
            {
                var page = IAccountAppPageDebug.Current as AccountMailSettingsPage ?? throw new InvalidOperationException("No account Mail page is open.");
                if (!page.ViewModel.IsSharedMailboxesEntryVisible) throw new InvalidOperationException("The entry is hidden for this account.");
                page.ViewModel.ManageSharedMailboxesCommand.Execute(null);
                break;
            }
            case ["page", var path]:
                DebugActions.WriteText(path, SharedMailboxesPage.DebugCurrent?.DebugDescribe() ?? "no page\n");
                break;
            case ["add", var address, var name]:
                await Page().DebugAddAsync(address, name);
                break;
            case ["rename", var address]:
                await Page().DebugRenameAsync(address);
                break;
            case ["remove", var address]:
                await Page().DebugRemoveAsync(address);
                break;
            case ["fake", var selector, var address, var name]:
                await FakeAsync(provider, await AccountAsync(provider, selector), address, name);
                break;
            case ["clear", var selector]:
            {
                var service = provider.GetRequiredService<ISharedMailboxService>();
                foreach (var mailbox in await service.GetSharedMailboxesAsync((await AccountAsync(provider, selector)).Id))
                    await service.RemoveSharedMailboxAsync(mailbox.Id);
                break;
            }
            case ["outlook"]:
                await AddOutlookDemoAsync(provider);
                break;
            default:
                throw new ArgumentException($"Unknown debug-shared-mailbox operation '{string.Join(' ', parts)}'.");
        }
        Serilog.Log.Information("Debug action: shared mailbox {Operation}.", parts.Length > 0 ? parts[0] : string.Empty);
    }

    private static SharedMailboxesPage Page()
        => SharedMailboxesPage.DebugCurrent ?? throw new InvalidOperationException("The shared mailboxes page is not open.");

    private static async Task FakeAsync(IServiceProvider provider, MailAccount account, string address, string name)
    {
        var folders = provider.GetRequiredService<IFolderService>();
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
        await provider.GetRequiredService<IAccountService>().AddSharedMailboxAliasAsync(account.Id, address, name);
    }

    private static async Task AddOutlookDemoAsync(IServiceProvider provider)
    {
        var accounts = provider.GetRequiredService<IAccountService>();
        const string address = "alex@contoso.example";
        if ((await accounts.GetAccountsAsync()).Any(account => account.Address == address)) return;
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
    }

    private static async Task<MailAccount> AccountAsync(IServiceProvider provider, string selector)
    {
        var accounts = await provider.GetRequiredService<IAccountService>().GetAccountsAsync();
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            return index >= 0 && index < accounts.Count ? accounts[index] : throw new InvalidOperationException($"No account #{index}.");
        return accounts.FirstOrDefault(account => string.Equals(account.Address, selector, StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidOperationException($"No account '{selector}'.");
    }

    private static async void Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-shared-mailbox failed."); }
    }
}
#endif
