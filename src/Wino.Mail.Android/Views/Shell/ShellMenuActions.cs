using Android.Content;
using Android.Views;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;
using PopupMenu = AndroidX.AppCompat.Widget.PopupMenu;
using IMenuItem = Wino.Mail.ViewModels.MenuItems.Contracts.IMenuItem;

namespace Wino.Mail.Android.Views.Shell;

/// <summary>
/// Long-press menus on drawer rows (Windows ShellMenuTemplates context flyouts, iPhone Mailboxes menus): the shared
/// folder actions of the mail provider for folders and for the node of a shared mailbox (Pin or Unpin, Rename, Create
/// folder, Mark all as read, Shared mailbox settings), Mark all as read for linked accounts, and for accounts Manage
/// account settings, Fix account, Create folder and Mark all as read (no Synchronize: pull to refresh only); for
/// address books, lists and categories New category, Rename or Edit, and Delete; for virtual folders their shared actions.
/// </summary>
internal static class ShellMenuActions
{
    public static void Show(Context context, View anchor, IMenuItem item, IServiceProvider services)
    {
        var actions = Build(item, services);
        if (actions.Count == 0) return;
        var popup = new PopupMenu(context, anchor);
        int group = 0;
        for (int index = 0; index < actions.Count; index++)
        {
            var action = actions[index];
            if (action is null) { group++; continue; }
            var menuItem = popup.Menu.Add(group, index, index, action.Value.Title);
            menuItem?.SetEnabled(action.Value.Enabled);
        }
        popup.MenuItemClick += (_, args) =>
        {
            if (args.Item?.ItemId is int id && id >= 0 && id < actions.Count && actions[id] is { } chosen) _ = RunAsync(chosen.Run, services);
        };
        popup.Show();
    }

    private static List<(string Title, Func<Task> Run, bool Enabled)?> Build(IMenuItem item, IServiceProvider services)
    {
        var mail = services.GetService<IMailShellClient>();
        var actions = new List<(string Title, Func<Task> Run, bool Enabled)?>();
        switch (item)
        {
            // The view model offers actions for selectable folders and for the node of a shared mailbox, nothing else.
            // A virtual folder: Edit, Change color, Move up and down, its place in the account's folder list, Delete.
            case VirtualFolderMenuItem virtualFolder when mail is not null:
                foreach (var action in mail.GetFolderContextMenuActions(virtualFolder) ?? [])
                {
                    if (action.Operation == FolderOperation.Seperator) { actions.Add(null); continue; }
                    var operation = action.Operation;
                    var title = FolderOperationDisplay.GetTitle(operation);
                    if (string.IsNullOrEmpty(title)) continue;
                    actions.Add((title, () => mail.PerformFolderOperationAsync(operation, virtualFolder), action.IsEnabled));
                }
                break;
            case IBaseFolderMenuItem folder when item is FolderMenuItem or MergedAccountFolderMenuItem && mail is not null:
                var sharedMailbox = folder.HandlingFolders?.FirstOrDefault() is { IsSharedMailboxContainer: true } container ? container : null;
                foreach (var action in mail.GetFolderContextMenuActions(folder) ?? [])
                {
                    if (action.Operation == FolderOperation.Seperator) { actions.Add(null); continue; }
                    var operation = action.Operation;
                    // On the node of a shared mailbox, creating a folder makes a top-level folder of that mailbox (Windows FolderOperationFlyout).
                    var title = sharedMailbox is not null && operation == FolderOperation.CreateSubFolder
                        ? Translator.AccountContextMenu_CreateFolder
                        : FolderOperationDisplay.GetTitle(operation);
                    if (string.IsNullOrEmpty(title)) continue;
                    var run = sharedMailbox is not null && operation == FolderOperation.ManageSharedMailbox
                        ? () => OpenSharedMailboxSettings(services, sharedMailbox.MailAccountId)
                        : (Func<Task>)(() => mail.PerformFolderOperationAsync(operation, folder));
                    actions.Add((FolderOperationDisplay.AsksForInput(operation) ? $"{title}…" : title, run, action.IsEnabled));
                }
                break;
            case MergedAccountMenuItem merged when mail is not null:
                actions.Add((Translator.FolderOperation_MarkAllAsRead, () => mail.MarkAccountInboxesAsReadAsync(merged), true));
                break;
            case IAccountNavigationMenuItem account when ShellMenuItemRules.IsAccountRow(account):
                if (account.Account is { } details)
                    actions.Add((Translator.AccountContextMenu_ManageAccountSettings, () =>
                    {
                        services.GetRequiredService<INavigationService>().Navigate(WinoPage.AccountDetailsPage, new AccountDetailsNavigationContext(details.Id, account.AccountDetailsTab));
                        return Task.CompletedTask;
                    }, true));
                // No Sync action (canvas Material pass): synchronization is pull to refresh only.
                if (account.IsAttentionRequired && account.Account is { } attention && mail is not null)
                    actions.Add((Translator.Buttons_FixAccount, () => mail.HandleAccountAttentionAsync(attention), true));
                if (account is AccountMenuItem mailAccount && account.SupportsMailAccountActions && mail is not null)
                {
                    actions.Add((Translator.AccountContextMenu_CreateFolder + "…", () => mail.CreateRootFolderAsync(mailAccount), true));
                    actions.Add((Translator.FolderOperation_MarkAllAsRead, () => mail.MarkAccountInboxesAsReadAsync(mailAccount), true));
                }
                break;
            case ContactFilterViewModel filter when filter.CanRenameOrDelete:
                if (filter.IsCategory)
                    actions.Add((Translator.ContactsPage_NewCategory, () => filter.NewCategoryCommand.ExecuteAsync(null), true));
                actions.Add((filter.IsCategory ? Translator.Buttons_Edit : Translator.ContactList_Rename, () => Execute(filter.RenameListCommand), true));
                actions.Add((Translator.ContactsPage_Delete, () => Execute(filter.DeleteListCommand), filter.CanDelete));
                break;
        }
        // Separators only between groups.
        while (actions.Count > 0 && actions[^1] is null) actions.RemoveAt(actions.Count - 1);
        return actions;
    }

    /// <summary>
    /// Shared mailbox settings opens the account's Shared mailboxes page over the Settings list. The shared view model
    /// passes Windows' breadcrumb route, which the Android Settings stack does not take, so the page opens here with the
    /// account id, as the account's Mail settings open it.
    /// </summary>
    private static Task OpenSharedMailboxSettings(IServiceProvider services, Guid accountId)
    {
        services.GetRequiredService<INavigationService>().Navigate(WinoPage.SharedMailboxesPage, accountId);
        return Task.CompletedTask;
    }

    private static Task Execute(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
        return Task.CompletedTask;
    }

    private static async Task RunAsync(Func<Task> run, IServiceProvider services)
    {
        try { await run(); }
        catch (Exception exception) { services.GetService<IWinoLogger>()?.CaptureException(exception, nameof(ShellMenuActions)); }
    }
}
