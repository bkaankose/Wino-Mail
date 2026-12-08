using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels.Data;

/// <summary>Builds the Mail pane's folder entries for an account or an account group from the folder layout the folder service returns.</summary>
public static class MailFolderMenuBuilder
{
    /// <param name="parentMergedFolders">
    /// The folders of a combined group are children of the group row, as in the folder tree. Shown below the accounts
    /// they have no parent.
    /// </param>
    /// <param name="virtualFolders">The virtual folders in their shared order. Those placed in an account's list go among its pinned folders.</param>
    /// <param name="includeVirtualFolderBlock">
    /// Whether the virtual folders that draw from the account and are not placed in its list form a block before More.
    /// The folder tree shows them once at its top instead.
    /// </param>
    public static async Task<List<IMenuItem>> BuildAsync(IFolderService folderService,
                                                         IAccountMenuItem accountMenuItem,
                                                         bool parentMergedFolders = false,
                                                         IReadOnlyList<ResolvedVirtualFolder> virtualFolders = null,
                                                         bool includeVirtualFolderBlock = true,
                                                         bool separateVirtualFolderBlock = false)
    {
        virtualFolders ??= [];

        if (accountMenuItem is IMergedAccountMenuItem mergedAccountMenuItem)
        {
            var mergedLayout = await folderService
                .GetMergedAccountFolderLayoutAsync(mergedAccountMenuItem.HoldingAccounts)
                .ConfigureAwait(false);

            var parentMenuItem = parentMergedFolders ? mergedAccountMenuItem : null;
            var mergedItems = CreateMergedAccountFolders(mergedLayout, mergedAccountMenuItem.Parameter, parentMenuItem);

            if (includeVirtualFolderBlock)
            {
                // Assumption from the plan: a combined group lists every virtual folder of any member; per-account placement is not applied.
                var memberIds = mergedAccountMenuItem.HoldingAccounts?.Select(account => account.Id).ToHashSet() ?? [];

                var blockItems = virtualFolders
                    .Where(entry => entry.Resolution.AccountIds.Any(memberIds.Contains))
                    .Select(entry => new VirtualFolderMenuItem(entry.Definition, entry.Resolution, parentMenuItem))
                    .ToList();

                if (separateVirtualFolderBlock && blockItems.Count > 0 && mergedItems.Count > 0 && !parentMergedFolders)
                    mergedItems.Add(new SeperatorItem());

                mergedItems.AddRange(blockItems);
            }

            return mergedItems;
        }

        var account = accountMenuItem.HoldingAccounts?.FirstOrDefault();

        if (account == null)
            return [];

        var layout = await folderService.GetAccountFolderLayoutAsync(account).ConfigureAwait(false);

        return CreateAccountFolders(layout, accountMenuItem, virtualFolders, includeVirtualFolderBlock, separateVirtualFolderBlock);
    }

    public static List<IMenuItem> CreateAccountFolders(AccountFolderLayout layout,
                                                       IMenuItem accountMenuItem,
                                                       IReadOnlyList<ResolvedVirtualFolder> virtualFolders = null,
                                                       bool includeVirtualFolderBlock = true,
                                                       bool separateVirtualFolderBlock = false)
    {
        var account = layout.Account;
        var items = new List<IMenuItem>();
        virtualFolders ??= [];

        foreach (var node in layout.RootFolders)
        {
            items.Add(CreateFolderMenuItem(node, account, accountMenuItem));
        }

        var accountVirtualFolders = virtualFolders.Where(entry => entry.Resolution.AccountIds.Contains(account.Id)).ToList();
        var placedFolders = accountVirtualFolders
            .Select(entry => (Entry: entry, State: entry.Definition.GetAccountState(account.Id)))
            .Where(placed => placed.State is { IsInFolderList: true, IsHidden: false })
            .OrderBy(placed => placed.State.PinnedIndex)
            .ToList();

        foreach (var (entry, state) in placedFolders)
        {
            var index = Math.Clamp(state.PinnedIndex, 0, items.Count);
            items.Insert(index, new VirtualFolderMenuItem(entry.Definition, entry.Resolution, accountMenuItem));
        }

        foreach (var category in layout.FavoriteCategories)
        {
            items.Add(new MailCategoryMenuItem(category, account, layout.CategoryFolders, accountMenuItem));
        }

        if (layout.CategoriesFolder != null)
            items.Add(CreateFolderMenuItem(layout.CategoriesFolder, account, accountMenuItem));

        if (includeVirtualFolderBlock)
        {
            var separated = !separateVirtualFolderBlock || items.Count == 0;

            foreach (var entry in accountVirtualFolders)
            {
                var state = entry.Definition.GetAccountState(account.Id);

                if (state is { IsHidden: true } or { IsInFolderList: true })
                    continue;

                if (!separated)
                {
                    items.Add(new SeperatorItem());
                    separated = true;
                }

                items.Add(new VirtualFolderMenuItem(entry.Definition, entry.Resolution, accountMenuItem));
            }
        }

        if (layout.MoreFolder != null)
            items.Add(CreateFolderMenuItem(layout.MoreFolder, account, accountMenuItem));

        return items;
    }

    public static List<IMenuItem> CreateMergedAccountFolders(MergedAccountFolderLayout layout, MergedInbox mergedInbox, IMenuItem parentMenuItem = null)
    {
        var items = new List<IMenuItem>();

        foreach (var folders in layout.CommonFolders)
        {
            if (folders.Count == 0)
                continue;

            items.Add(new MergedAccountFolderMenuItem(folders.ToList(), parentMenuItem, mergedInbox));
        }

        foreach (var categories in layout.FavoriteCategoryGroups)
        {
            items.Add(new MergedMailCategoryMenuItem(categories.ToList(), layout.CategoryFolders, mergedInbox, parentMenuItem));
        }

        return items;
    }

    private static FolderMenuItem CreateFolderMenuItem(FolderLayoutNode node, MailAccount account, IMenuItem parentMenuItem)
    {
        var folderMenuItem = new FolderMenuItem(node.Folder, account, parentMenuItem);

        foreach (var child in node.Children)
        {
            folderMenuItem.SubMenuItems.Add(CreateFolderMenuItem(child, account, folderMenuItem));
        }

        return folderMenuItem;
    }
}
