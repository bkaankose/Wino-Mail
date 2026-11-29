using System.Collections.Generic;
using System.Collections.ObjectModel;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Folders;

namespace Wino.Mail.ViewModels.MenuItems.Contracts;

public interface IFolderMenuItem : IBaseFolderMenuItem
{
    MailAccount ParentAccount { get; }
    void UpdateParentAccounnt(MailAccount account);
}

public interface IMergedAccountFolderMenuItem : IBaseFolderMenuItem { }

public interface IMailCategoryMenuItem : IBaseFolderMenuItem
{
    Wino.Core.Domain.Entities.Mail.MailCategory MailCategory { get; }
    string TextColorHex { get; }
    string BackgroundColorHex { get; }
    bool HasTextColor { get; }
}

public interface IMergedMailCategoryMenuItem : IBaseFolderMenuItem
{
    IReadOnlyList<Wino.Core.Domain.Entities.Mail.MailCategory> Categories { get; }
    string TextColorHex { get; }
    string BackgroundColorHex { get; }
    bool HasTextColor { get; }
}

/// <summary>The Snoozed entry of an account or an account group: every snoozed conversation of its accounts.</summary>
public interface ISnoozedMenuItem : IBaseFolderMenuItem
{
    IReadOnlyList<System.Guid> AccountIds { get; }

    /// <summary>Snoozed and back-from-snooze conversations of the entry's accounts.</summary>
    int SnoozedCount { get; set; }
}

public interface IBaseFolderMenuItem : IMenuItem
{
    string FolderName { get; }
    bool IsSynchronizationEnabled { get; }
    int UnreadItemCount { get; set; }
    SpecialFolderType SpecialFolderType { get; }
    IEnumerable<IMailItemFolder> HandlingFolders { get; }
    ObservableCollection<IMenuItem> SubMenuItems { get; }
    bool IsMoveTarget { get; }
    bool IsSelectable { get; }
    bool IsSticky { get; }
    bool IsSystemFolder { get; }
    bool ShowUnreadCount { get; }
    string AssignedAccountName { get; }

    void UpdateFolder(IMailItemFolder folder);
}
