using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Wino.Core.Domain.Collections;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels.MenuItems;

public class MenuItemCollection : ObservableRangeCollection<IMenuItem>
{
    // Which types to remove from the list when folders are changing due to selection of new account.
    // We don't clear the whole list since we want to keep the New Mail button and account menu items.
    private readonly Type[] _preservingTypesForFolderArea = [typeof(AccountMenuItem), typeof(NewMailMenuItem), typeof(MergedAccountMenuItem), typeof(AccountGroupMenuItem)];
    /// <summary>The root items with the entries of every account group in their place.</summary>
    public List<IMenuItem> GetAccountAreaItems()
        => this.SelectMany(static item => item is AccountGroupMenuItem group ? group.SubMenuItems.ToArray() : new[] { item }).ToList();

    public IEnumerable<AccountGroupMenuItem> GetAccountGroupMenuItems() => this.OfType<AccountGroupMenuItem>().ToList();

    public IEnumerable<IAccountMenuItem> GetAllAccountMenuItems()
    {
        var rootItems = GetAccountAreaItems();

        foreach (var item in rootItems)
        {
            if (item is MergedAccountMenuItem mergedAccountMenuItem)
            {
                foreach (var singleItem in mergedAccountMenuItem.SubMenuItems.OfType<IAccountMenuItem>().ToList())
                {
                    yield return singleItem;
                }

                yield return mergedAccountMenuItem;
            }
            else if (item is IAccountMenuItem accountMenuItem)
                yield return accountMenuItem;
        }
    }

    public IEnumerable<IBaseFolderMenuItem> GetAllFolderMenuItems(Guid folderId)
        => EnumerateFolderMenuItems(this.ToList())
            .Where(a => a.HandlingFolders.Any(b => b.Id == folderId))
            .ToList();

    /// <summary>The folders of one account that the pane lists, each once.</summary>
    public List<IMailItemFolder> GetListedFolders(Guid accountId)
        => EnumerateFolderMenuItems(this.ToList())
            .SelectMany(item => item.HandlingFolders)
            .Where(folder => folder != null && folder.MailAccountId == accountId)
            .DistinctBy(folder => folder.Id)
            .ToList();

    /// <summary>
    /// Folder entries at any depth: the virtual More folder puts a nested folder two or more levels below the root, and
    /// in the folder tree every account, combined group and account group holds its folders.
    /// </summary>
    private static IEnumerable<IBaseFolderMenuItem> EnumerateFolderMenuItems(IEnumerable<IMenuItem> items)
    {
        foreach (var menuItem in items)
        {
            var children = menuItem switch
            {
                AccountMenuItem { IsTreeNode: true } treeAccount => treeAccount.TreeItems.ToList(),
                MergedAccountMenuItem mergedAccount => mergedAccount.SubMenuItems.ToList(),
                AccountGroupMenuItem accountGroup => accountGroup.SubMenuItems.ToList(),
                _ => null
            };

            if (children != null)
            {
                foreach (var child in EnumerateFolderMenuItems(children))
                {
                    yield return child;
                }

                continue;
            }

            if (menuItem is not IBaseFolderMenuItem item)
                continue;

            if (item is IMailCategoryMenuItem || item is IMergedMailCategoryMenuItem || item is ISnoozedMenuItem || item is VirtualFolderMenuItem)
                continue;

            yield return item;

            foreach (var subItem in EnumerateFolderMenuItems(item.SubMenuItems.ToList()))
            {
                yield return subItem;
            }
        }
    }

    /// <summary>The top-level account entry (account or combined group) with <paramref name="entityId"/>, wherever its group puts it.</summary>
    public IAccountMenuItem FindAccountAreaItem(Guid entityId)
        => GetAccountAreaItems().OfType<IAccountMenuItem>().FirstOrDefault(item => item.EntityId == entityId);

    public bool TryGetAccountMenuItem(Guid accountId, out IAccountMenuItem value)
    {
        var rootItems = GetAccountAreaItems();

        value = rootItems.OfType<AccountMenuItem>().FirstOrDefault(a => a.AccountId == accountId);
        value ??= rootItems.OfType<MergedAccountMenuItem>().FirstOrDefault(a => a.SubMenuItems.OfType<AccountMenuItem>().Any(b => b.AccountId == accountId));

        return value != null;
    }

    // Pattern: Look for special folder menu item inside the loaded folders for Windows Mail style menu items.
    public bool TryGetWindowsStyleRootSpecialFolderMenuItem(Guid accountId, SpecialFolderType specialFolderType, out FolderMenuItem value)
    {
        var rootItems = GetSpecificAccountMenuItem(accountId) is { IsTreeNode: true } treeAccount
            ? treeAccount.TreeItems.ToList()
            : this.ToList();

        value = rootItems.OfType<FolderMenuItem>()
                .FirstOrDefault(a => a.HandlingFolders.Any(b => b.MailAccountId == accountId && b.SpecialFolderType == specialFolderType));

        return value != null;
    }

    // Pattern: Find the merged account menu item and return the special folder menu item that belongs to the merged account menu item.
    // This will not look for the folders inside individual account menu items inside merged account menu item.
    public bool TryGetMergedAccountSpecialFolderMenuItem(Guid mergedInboxId, SpecialFolderType specialFolderType, out IBaseFolderMenuItem value)
    {
        // In the folder tree the combined folders sit inside the group row.
        var rootItems = FindAccountAreaItem(mergedInboxId) is MergedAccountMenuItem mergedAccount && mergedAccount.SubMenuItems.OfType<MergedAccountFolderMenuItem>().Any()
            ? mergedAccount.SubMenuItems.ToList()
            : this.ToList();

        value = rootItems.OfType<MergedAccountFolderMenuItem>()
                .Where(a => a.MergedInbox.Id == mergedInboxId)
                .FirstOrDefault(a => a.SpecialFolderType == specialFolderType);

        return value != null;
    }

    public bool TryGetFolderMenuItem(Guid folderId, out IBaseFolderMenuItem value)
    {
        value = EnumerateFolderMenuItems(this.ToList())
            .FirstOrDefault(a => a.HandlingFolders.Any(b => b.Id == folderId));

        return value != null;
    }

    public bool TryGetCategoryMenuItem(Guid categoryId, out IBaseFolderMenuItem value)
    {
        var rootItems = this.ToList();

        value = rootItems.OfType<IMailCategoryMenuItem>()
            .FirstOrDefault(a => a.MailCategory.Id == categoryId);

        value ??= rootItems.OfType<IMergedMailCategoryMenuItem>()
            .FirstOrDefault(a => a.Categories.Any(b => b.Id == categoryId)) as IBaseFolderMenuItem;

        return value != null;
    }

    public void UpdateUnreadItemCountsToZero()
    {
        // Virtual folders keep their count until their own count query replaces it, so the badge does not blink.
        foreach (var item in this.OfType<IBaseFolderMenuItem>().Where(static item => item is not VirtualFolderMenuItem).ToList())
        {
            RecursivelyResetUnreadItemCount(item);
        }

        foreach (var item in GetTreeFolderLists().SelectMany(static list => list.OfType<IBaseFolderMenuItem>()).Where(static item => item is not VirtualFolderMenuItem).ToList())
        {
            RecursivelyResetUnreadItemCount(item);
        }
    }

    /// <summary>Every virtual folder entry of the pane: the root list and, in the tree, each account's folder list.</summary>
    public List<VirtualFolderMenuItem> GetVirtualFolderMenuItems()
        => this.OfType<VirtualFolderMenuItem>()
               .Concat(GetTreeFolderLists().SelectMany(static list => list.OfType<VirtualFolderMenuItem>()))
               .ToList();

    /// <summary>The folder lists of the tree's accounts and combined groups; empty when the pane shows one account at a time.</summary>
    public List<ObservableCollection<IMenuItem>> GetTreeFolderLists()
    {
        var lists = new List<ObservableCollection<IMenuItem>>();

        foreach (var item in GetAccountAreaItems())
        {
            if (item is AccountMenuItem { IsTreeNode: true } treeAccount)
            {
                lists.Add(treeAccount.TreeItems);
            }
            else if (item is MergedAccountMenuItem mergedAccount)
            {
                if (mergedAccount.SubMenuItems.OfType<MergedAccountFolderMenuItem>().Any())
                    lists.Add(mergedAccount.SubMenuItems);

                lists.AddRange(mergedAccount.SubMenuItems.OfType<AccountMenuItem>().Where(static account => account.IsTreeNode).Select(static account => account.TreeItems));
            }
        }

        return lists;
    }

    private void RecursivelyResetUnreadItemCount(IBaseFolderMenuItem baseFolderMenuItem)
    {
        baseFolderMenuItem.UnreadItemCount = 0;

        if (baseFolderMenuItem.SubMenuItems == null) return;

        foreach (var subMenuItem in baseFolderMenuItem.SubMenuItems.OfType<IBaseFolderMenuItem>().ToList())
        {
            RecursivelyResetUnreadItemCount(subMenuItem);
        }
    }

    public bool TryGetSpecialFolderMenuItem(Guid accountId, SpecialFolderType specialFolderType, out FolderMenuItem value)
    {
        var rootItems = GetSpecificAccountMenuItem(accountId) is { IsTreeNode: true } treeAccount
            ? treeAccount.TreeItems.ToList()
            : this.ToList();

        value = rootItems.OfType<FolderMenuItem>()
                .FirstOrDefault(a => a.HandlingFolders.Any(b => b.MailAccountId == accountId && b.SpecialFolderType == specialFolderType));

        return value != null;
    }

    /// <summary>
    /// Skips the merged account menu item, but directly returns the Account menu item inside the merged account menu item.
    /// </summary>
    /// <param name="accountId">Account id to look for.</param>
    /// <returns>Direct AccountMenuItem inside the Merged Account menu item if exists.</returns>
    public AccountMenuItem GetSpecificAccountMenuItem(Guid accountId)
    {
        AccountMenuItem accountMenuItem = null;
        var rootItems = GetAccountAreaItems();

        accountMenuItem = rootItems.OfType<AccountMenuItem>().FirstOrDefault(a => a.HoldingAccounts.Any(b => b.Id == accountId));

        // Look for the items inside the merged accounts if regular menu item is not found.
        accountMenuItem ??= rootItems.OfType<MergedAccountMenuItem>()
            .FirstOrDefault(a => a.HoldingAccounts.Any(b => b.Id == accountId))?.SubMenuItems
            .OfType<AccountMenuItem>()
            .FirstOrDefault(a => a.AccountId == accountId);

        return accountMenuItem;
    }

    /// <summary>Must run on the UI thread.</summary>
    /// <param name="keepExpansion">
    /// The folders are a rebuilt list of the folders already shown, for example after a folder was created or renamed.
    /// Folders that were expanded, including the virtual More and Categories folders, stay expanded.
    /// </param>
    public void ReplaceFolders(IEnumerable<IMenuItem> folders, bool keepExpansion = false)
    {
        var newFolders = folders.ToList();

        if (keepExpansion)
        {
            var expandedFolderKeys = new HashSet<FolderExpansionKey>();
            CollectExpandedFolderKeys(this, expandedFolderKeys);
            RestoreFolderExpansion(newFolders, expandedFolderKeys);
        }

        ClearFolderAreaMenuItems();
        Add(new SeperatorItem());
        AddRange(newFolders);
    }

    /// <summary>Expands the folders of <paramref name="newFolders"/> that were expanded in <paramref name="oldFolders"/>, a rebuild of the same folders.</summary>
    public static void CopyFolderExpansion(IEnumerable<IMenuItem> oldFolders, IEnumerable<IMenuItem> newFolders)
    {
        var expandedFolderKeys = new HashSet<FolderExpansionKey>();
        CollectExpandedFolderKeys(oldFolders.ToList(), expandedFolderKeys);
        RestoreFolderExpansion(newFolders, expandedFolderKeys);
    }

    /// <summary>The folder entry handling <paramref name="folderId"/> at any depth of <paramref name="items"/>.</summary>
    public static IBaseFolderMenuItem FindFolderMenuItem(IEnumerable<IMenuItem> items, Guid folderId)
        => EnumerateFolderMenuItems(items.ToList()).FirstOrDefault(item => item.HandlingFolders.Any(folder => folder.Id == folderId));

    /// <summary>
    /// The virtual More and Categories folders are recreated with an empty id on every rebuild, so they are matched by
    /// their folder type; real folders keep their id across a rename.
    /// </summary>
    private readonly record struct FolderExpansionKey(Guid FolderId, SpecialFolderType SpecialFolderType);

    private static FolderExpansionKey? GetFolderExpansionKey(IMenuItem item)
    {
        if (item is not FolderMenuItem folderMenuItem || folderMenuItem.Parameter == null)
            return null;

        var folder = folderMenuItem.Parameter;

        return folder.Id == Guid.Empty
            ? new FolderExpansionKey(Guid.Empty, folder.SpecialFolderType)
            : new FolderExpansionKey(folder.Id, SpecialFolderType.Other);
    }

    private static void CollectExpandedFolderKeys(IEnumerable<IMenuItem> items, HashSet<FolderExpansionKey> expandedFolderKeys)
    {
        foreach (var item in items.OfType<FolderMenuItem>())
        {
            if (item.IsExpanded && GetFolderExpansionKey(item) is { } key)
                expandedFolderKeys.Add(key);

            CollectExpandedFolderKeys(item.SubMenuItems, expandedFolderKeys);
        }
    }

    private static void RestoreFolderExpansion(IEnumerable<IMenuItem> items, HashSet<FolderExpansionKey> expandedFolderKeys)
    {
        if (expandedFolderKeys.Count == 0)
            return;

        foreach (var item in items.OfType<FolderMenuItem>())
        {
            if (GetFolderExpansionKey(item) is { } key && expandedFolderKeys.Contains(key))
                item.IsExpanded = true;

            RestoreFolderExpansion(item.SubMenuItems, expandedFolderKeys);
        }
    }

    /// <summary>
    /// Enables/disables account menu items in the list.
    /// </summary>
    /// <param name="isEnabled">Whether menu items should be enabled or disabled.</param>
    /// <remarks>Must run on the UI thread.</remarks>
    public void SetAccountMenuItemEnabledStatus(bool isEnabled)
    {
        // Accounts linked into a merged inbox sit under it, and the clicked one was disabled while it loaded too.
        var accountItems = GetAccountAreaItems()
            .OfType<IAccountMenuItem>()
            .SelectMany(static item => item is MergedAccountMenuItem merged
                ? merged.SubMenuItems.OfType<IAccountMenuItem>().Prepend(item)
                : new IAccountMenuItem[] { item })
            .ToList();

        foreach (var item in accountItems)
        {
            item.IsEnabled = isEnabled;
        }
    }

    public void AddAccountMenuItem(IMenuItem accountMenuItem)
    {
        var lastAccount = Items.LastOrDefault(static item => item is IAccountMenuItem or AccountGroupMenuItem);

        // Indexes 0 and 1 are reserved for New Mail and Daily Briefing.
        var insertIndex = lastAccount == null ? 2 : Items.IndexOf(lastAccount) + 1;

        Insert(insertIndex, accountMenuItem);
    }

    public bool RemoveFolderMenuItem(Guid folderId)
    {
        // The tree's folder lists are rebuilt as a whole: a navigation view can fail on removals in the middle of a nested source.
        if (GetTreeFolderLists().Count > 0)
            return false;

        // Check root-level items.
        var rootItem = this.OfType<IBaseFolderMenuItem>()
            .Where(a => a is not IMailCategoryMenuItem && a is not IMergedMailCategoryMenuItem && a is not ISnoozedMenuItem && a is not VirtualFolderMenuItem)
            .FirstOrDefault(a => a.HandlingFolders.Any(b => b.Id == folderId));

        if (rootItem != null)
        {
            Remove(rootItem);
            return true;
        }

        // Check sub-items of root folders.
        foreach (var rootFolder in this.OfType<IBaseFolderMenuItem>().ToList())
        {
            var subItem = rootFolder.SubMenuItems
                .OfType<IBaseFolderMenuItem>()
                .FirstOrDefault(a => a.HandlingFolders.Any(b => b.Id == folderId));

            if (subItem != null)
            {
                rootFolder.SubMenuItems.Remove(subItem);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Shows, updates or removes the Snoozed entry after the root folders. Returns the entry that was removed, if any.
    /// Must run on the UI thread.
    /// </summary>
    /// <param name="targetItems">A folder list of the tree (an account's or a combined group's); the root list when null.</param>
    public ISnoozedMenuItem UpdateSnoozedMenuItem(ISnoozedMenuItem replacement, int snoozedCount, ObservableCollection<IMenuItem> targetItems = null)
    {
        if (targetItems != null)
            return UpdateNestedSnoozedMenuItem(targetItems, replacement, snoozedCount);

        var existing = this.OfType<ISnoozedMenuItem>().FirstOrDefault();

        if (snoozedCount <= 0)
        {
            if (existing != null)
                Remove(existing);

            return existing;
        }

        if (existing != null)
        {
            existing.SnoozedCount = snoozedCount;
            return null;
        }

        if (replacement == null)
            return null;

        // Directly after the root folders, before the favourite categories and the Categories and More groups.
        var lastRootFolder = this.LastOrDefault(item => item is FolderMenuItem { Parameter.Id: var id } && id != Guid.Empty || item is MergedAccountFolderMenuItem);
        var insertIndex = lastRootFolder == null ? Count : IndexOf(lastRootFolder) + 1;
        Insert(insertIndex, replacement);
        return null;
    }

    /// <summary>Replaces the tail of a nested list, because a navigation view can fail on inserts in the middle of a nested source.</summary>
    private static ISnoozedMenuItem UpdateNestedSnoozedMenuItem(ObservableCollection<IMenuItem> items, ISnoozedMenuItem replacement, int snoozedCount)
    {
        var existing = items.OfType<ISnoozedMenuItem>().FirstOrDefault();

        if (snoozedCount > 0 && existing != null)
        {
            existing.SnoozedCount = snoozedCount;
            return null;
        }

        var desired = items.Where(item => !ReferenceEquals(item, existing)).ToList();

        if (snoozedCount > 0)
        {
            if (replacement == null)
                return null;

            var lastRootFolder = desired.LastOrDefault(item => item is FolderMenuItem { Parameter.Id: var id } && id != Guid.Empty || item is MergedAccountFolderMenuItem);
            desired.Insert(lastRootFolder == null ? 0 : desired.IndexOf(lastRootFolder) + 1, replacement);
        }
        else if (existing == null)
        {
            return null;
        }

        AccountGroupPaneItems.ApplyChildren(items, desired);
        return existing;
    }

    private void ClearFolderAreaMenuItems()
    {
        var itemsToRemove = this.Where(a => !_preservingTypesForFolderArea.Contains(a.GetType())).ToList();

        itemsToRemove.ForEach(item =>
        {
            item.IsExpanded = false;
            item.IsSelected = false;

            try
            {
                Remove(item);
            }
            catch (Exception) { }
        });
    }
}
