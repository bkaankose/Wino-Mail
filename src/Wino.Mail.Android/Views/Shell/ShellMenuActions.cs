using Android.Content;
using Android.Text;
using Android.Text.Style;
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
using Wino.Presentation.Android;
using PopupMenu = AndroidX.AppCompat.Widget.PopupMenu;
using IMenuItem = Wino.Mail.ViewModels.MenuItems.Contracts.IMenuItem;

namespace Wino.Mail.Android.Views.Shell;

/// <summary>
/// Long-press menus on drawer rows (Windows ShellMenuTemplates context flyouts, iPhone Mailboxes menus): the shared
/// folder actions of the mail provider for folders and for the node of a shared mailbox (Pin or Unpin, Rename, Create
/// folder, Mark all as read, Shared mailbox settings), Mark all as read for linked accounts, and for accounts Manage
/// account settings, Fix account, Create folder and Mark all as read (no Synchronize: pull to refresh only); for
/// address books, lists and categories New category, Rename or Edit, and Delete; for virtual folders their shared actions.
/// Folder actions carry their shared glyphs, and the ones that remove mail are red.
/// </summary>
internal static class ShellMenuActions
{
    public static void Show(Context context, View anchor, IMenuItem item, IServiceProvider services)
    {
        var actions = Build(item, services);
        if (actions.Count == 0) return;
        var popup = new PopupMenu(context, anchor);
        int group = 0;
        bool icons = false;
        double glyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph);
        for (int index = 0; index < actions.Count; index++)
        {
            var action = actions[index];
            if (action is null) { group++; continue; }
            var (title, _, enabled, glyph, destructive) = action.Value;
            var color = !enabled ? WinoColors.TertiaryText(context) : destructive ? WinoColors.Critical(context) : WinoColors.PrimaryText(context);
            Java.Lang.ICharSequence text = new Java.Lang.String(title);
            if (destructive && enabled)
            {
                var span = new SpannableString(title);
                span.SetSpan(new ForegroundColorSpan(color), 0, title.Length, SpanTypes.ExclusiveExclusive);
                text = span;
            }
            var menuItem = popup.Menu.Add(group, index, index, text);
            menuItem?.SetEnabled(enabled);
            if (glyph != WinoIconGlyph.None)
            {
                menuItem?.SetIcon(WinoIcons.Drawable(context, glyph, glyphSize, color));
                icons = true;
            }
        }
        if (group > 0) AndroidX.Core.View.MenuCompat.SetGroupDividerEnabled(popup.Menu, true);
        popup.SetForceShowIcon(icons);
        popup.MenuItemClick += (_, args) =>
        {
            if (args.Item?.ItemId is int id && id >= 0 && id < actions.Count && actions[id] is { } chosen) _ = RunAsync(chosen.Run, services);
        };
        popup.Show();
    }

    private readonly record struct MenuAction(string Title, Func<Task> Run, bool Enabled, WinoIconGlyph Glyph = WinoIconGlyph.None, bool Destructive = false)
    {
        public static implicit operator MenuAction((string Title, Func<Task> Run, bool Enabled) value) => new(value.Title, value.Run, value.Enabled);
    }

    private static List<MenuAction?> Build(IMenuItem item, IServiceProvider services)
    {
        var mail = services.GetService<IMailShellClient>();
        var actions = new List<MenuAction?>();
        switch (item)
        {
            // The view model offers actions for selectable folders and for the node of a shared mailbox, nothing else.
            // A virtual folder: Edit, Change color, Delete; Mark all as read, Archive all, Delete all; Move up and down.
            case VirtualFolderMenuItem virtualFolder when mail is not null:
                foreach (var action in mail.GetFolderContextMenuActions(virtualFolder) ?? [])
                {
                    if (action.Operation == FolderOperation.Seperator) { actions.Add(null); continue; }
                    var operation = action.Operation;
                    var title = FolderOperationDisplay.GetTitle(operation);
                    if (string.IsNullOrEmpty(title)) continue;
                    actions.Add(new MenuAction(FolderOperationDisplay.AsksForInput(operation) ? $"{title}…" : title, () => mail.PerformFolderOperationAsync(operation, virtualFolder), action.IsEnabled,
                        FolderOperationDisplay.GetGlyph(operation), FolderOperationDisplay.IsDestructive(operation)));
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
                    actions.Add(new MenuAction(FolderOperationDisplay.AsksForInput(operation) ? $"{title}…" : title, run, action.IsEnabled,
                        FolderOperationDisplay.GetGlyph(operation), FolderOperationDisplay.IsDestructive(operation)));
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
