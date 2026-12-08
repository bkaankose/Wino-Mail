using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels.MenuItems;

/// <summary>
/// The Snoozed entry: the snoozed conversations of its accounts' folders. It is shown only while something is snoozed.
/// </summary>
public abstract partial class SnoozedMenuItemBase : MenuItemBase, ISnoozedMenuItem
{
    private readonly IReadOnlyList<IMailItemFolder> _handlingFolders;

    [ObservableProperty]
    public partial int UnreadItemCount { get; set; }

    [ObservableProperty]
    public partial int SnoozedCount { get; set; }

    protected SnoozedMenuItemBase(IEnumerable<IMailItemFolder> handlingFolders, int snoozedCount, IMenuItem parentMenuItem)
        : base(null, parentMenuItem)
    {
        _handlingFolders = handlingFolders?.ToList() ?? [];
        SnoozedCount = snoozedCount;
    }

    public IReadOnlyList<Guid> AccountIds => _handlingFolders.Select(folder => folder.MailAccountId).Distinct().ToList();
    public string FolderName => Translator.NotificationSettings_State_Snoozed;
    public bool IsSynchronizationEnabled => false;
    public SpecialFolderType SpecialFolderType => SpecialFolderType.Other;
    public IEnumerable<IMailItemFolder> HandlingFolders => _handlingFolders;
    public ObservableCollection<IMenuItem> SubMenuItems { get; } = [];
    public bool IsMoveTarget => false;
    public bool IsSelectable => true;
    public bool IsSticky => false;
    public bool IsSystemFolder => true;
    public bool ShowUnreadCount => false;
    public abstract string AssignedAccountName { get; }

    public void UpdateFolder(IMailItemFolder folder)
    {
    }
}

/// <summary>The Snoozed entry of one account.</summary>
public sealed partial class SnoozedMenuItem : SnoozedMenuItemBase, IFolderMenuItem
{
    public SnoozedMenuItem(MailAccount parentAccount, IEnumerable<IMailItemFolder> handlingFolders, int snoozedCount, IMenuItem parentMenuItem)
        : base(handlingFolders, snoozedCount, parentMenuItem)
    {
        ParentAccount = parentAccount;
    }

    public MailAccount ParentAccount { get; private set; }
    public override string AssignedAccountName => ParentAccount?.Name;

    public void UpdateParentAccounnt(MailAccount account) => ParentAccount = account;
}

/// <summary>The Snoozed entry of a merged inbox or an account group with combined folders, across its accounts.</summary>
public sealed partial class MergedSnoozedMenuItem : SnoozedMenuItemBase, IMergedAccountFolderMenuItem
{
    public MergedSnoozedMenuItem(MergedInbox mergedInbox, IEnumerable<IMailItemFolder> handlingFolders, int snoozedCount, IMenuItem parentMenuItem = null)
        : base(handlingFolders, snoozedCount, parentMenuItem)
    {
        MergedInbox = mergedInbox;
    }

    public MergedInbox MergedInbox { get; }
    public override string AssignedAccountName => MergedInbox?.Name;
}
