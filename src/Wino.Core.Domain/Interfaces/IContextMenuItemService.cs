using System.Collections.Generic;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Menus;

namespace Wino.Core.Domain.Interfaces;

public interface IContextMenuItemService
{
    /// <param name="canRenameAndDelete">False for a folder another user shares without a known RFC 4314 x right.</param>
    /// <param name="canCreateSubFolder">False for a folder another user shares without a known RFC 4314 k right.</param>
    /// <param name="canEmpty">False for a folder whose known RFC 4314 rights lack t or e, which deleting its mail needs.</param>
    IEnumerable<FolderOperationMenuItem> GetFolderContextMenuActions(bool isSticky, bool isSystemFolder, bool canRenameAndDelete = true, bool canCreateSubFolder = true, bool canEmpty = true);

    /// <summary>
    /// The actions of the node of a shared mailbox added to the account. Rename changes only the local name; there is no
    /// Delete or Empty, because the node is the mailbox, not a folder.
    /// </summary>
    /// <param name="canOpenSettings">Whether the platform has the shared mailboxes settings page.</param>
    IEnumerable<FolderOperationMenuItem> GetSharedMailboxContextMenuActions(bool isSticky, bool canOpenSettings);

    /// <summary>The actions of a virtual folder in the navigation pane.</summary>
    /// <param name="hasAccount">Whether an account is loaded, so the folder can be placed in or hidden from its list.</param>
    /// <param name="isInAccountList">The folder is placed in the loaded account's folder list.</param>
    IEnumerable<FolderOperationMenuItem> GetVirtualFolderContextMenuActions(bool hasAccount, bool isInAccountList, bool canMoveUp, bool canMoveDown);
    IEnumerable<MailOperationMenuItem> GetMailItemContextMenuActions(IEnumerable<MailCopy> selectedMailItems);
    IEnumerable<MailOperationMenuItem> GetMailItemRenderMenuActions(MailCopy mailItem, bool isDarkEditor);
    IReadOnlyList<CalendarContextMenuItem> GetCalendarItemContextMenuItems(CalendarItem calendarItem);
}
