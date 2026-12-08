using System;
using System.Collections.Generic;
using System.Linq;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels.Data;

/// <summary>
/// Behaviour of every shell pane item type, as the Windows pane templates define it
/// (ShellMenuTemplates.xaml): whether a click selects or only invokes, which rows react and
/// highlight, which are hidden while disabled, and where child items come from. Native shells
/// read these rules instead of re-encoding the templates.
/// </summary>
public static class ShellMenuItemRules
{
    /// <summary>Contacts draw their account filters with the shared account row, like Windows.</summary>
    public static bool IsAccountRow(IAccountNavigationMenuItem account) => account is not ContactFilterViewModel filter || filter.HasAccountIcon;

    /// <summary>Mirrors each template's SelectsOnInvoked.</summary>
    public static bool SelectsOnInvoked(IMenuItem item) => item switch
    {
        NewMailMenuItem or NewContactMenuItem or NewAddressListMenuItem or NewAddressBookMenuItem or NewTaskListMenuItem => false,
        ShellSectionHeaderMenuItem or SeperatorItem or FixAccountIssuesMenuItem => false,
        CalendarDatePickerMenuItem or AccountCalendarGroupMenuItem or UngroupedCalendarMenuItem => false,
        ContactCategoriesExpanderMenuItem or AccountTaskListGroupMenuItem or RateMenuItem or SettingsItem => false,
        MergedAccountMenuItem or AccountGroupMenuItem => false,
        AccountMenuItem { IsTreeNode: true } => false,
        IAccountNavigationMenuItem account => account.SelectsOnInvoked,
        FolderMenuItem folder => folder.IsSelectable,
        _ => true
    };

    /// <summary>Rows that react to a click at all.</summary>
    public static bool IsInteractive(IMenuItem item)
        => item is not (ShellSectionHeaderMenuItem or SeperatorItem or CalendarDatePickerMenuItem or AccountCalendarGroupMenuItem);

    /// <summary>Rows that may show the selection fill.</summary>
    public static bool IsHighlightable(IMenuItem item) => IsInteractive(item) && item is not (UngroupedCalendarMenuItem or AccountGroupMenuItem);

    /// <summary>
    /// Account rows follow IsNavigationEnabled only, like the Windows account templates: the shell turns IsEnabled off
    /// while an account loads its folders, and reading it would dim every account row on each switch.
    /// </summary>
    public static bool IsEnabled(IMenuItem item)
        => item switch
        {
            IAccountNavigationMenuItem account => account.IsNavigationEnabled,
            IAccountMenuItem => true,
            _ => item is not MenuItemBase { IsEnabled: false }
        };

    /// <summary>
    /// Windows collapses these entries while they are disabled instead of greying them out. New Address Book stays and
    /// greys out, so the command is discoverable even when no account can create an address book.
    /// </summary>
    public static bool IsShown(IMenuItem item)
        => item is not (NewContactMenuItem or NewAddressListMenuItem) || item is MenuItemBase { IsEnabled: true };

    /// <summary>Whether the model item carries the accent indicator while it is not the pane selection.</summary>
    public static bool ShowsIndicator(IMenuItem item) => item switch
    {
        // In the folder tree the selected folder carries the selection; its account row marks it only while collapsed.
        AccountMenuItem { IsTreeNode: true, IsSelected: true } treeAccount => !treeAccount.IsExpanded,
        IAccountNavigationMenuItem { IsSelected: true } account => IsAccountRow(account),
        IAccountMenuItem { IsSelected: true } => true,
        _ => false
    };

    /// <summary>
    /// How deep a folder row sits under other folders (More, a parent folder), counted from its account whether or not
    /// the account row is part of the flattened list: the children of More indent one level.
    /// </summary>
    public static int FolderIndent(IMenuItem item)
    {
        int indent = 0;
        var parent = item.ParentMenuItem;
        for (; parent is not null and not IAccountMenuItem; parent = parent.ParentMenuItem)
            indent++;

        // In the folder tree the folders sit below their account row, and a combined group's member accounts below the group.
        for (; parent is AccountMenuItem { IsTreeNode: true } or MergedAccountMenuItem; parent = parent.ParentMenuItem)
            indent++;

        return indent;
    }

    public static IEnumerable<IMenuItem> Children(IMenuItem item) => item switch
    {
        AccountMenuItem { IsTreeNode: true } treeAccount => treeAccount.SubMenuItems.Cast<IMenuItem>().Concat(treeAccount.TreeItems),
        AccountMenuItem account => account.SubMenuItems,
        MergedAccountMenuItem merged => merged.SubMenuItems,
        MergedAccountMoreFolderMenuItem more => more.SubMenuItems,
        IBaseFolderMenuItem folder => folder.SubMenuItems ?? (IEnumerable<IMenuItem>)Array.Empty<IMenuItem>(),
        AccountTaskListAccountMenuItem taskAccount => taskAccount.SubMenuItems,
        AccountTaskListGroupMenuItem group => group.SubMenuItems,
        AccountGroupMenuItem accountGroup => accountGroup.SubMenuItems,
        _ => Array.Empty<IMenuItem>()
    };
}
