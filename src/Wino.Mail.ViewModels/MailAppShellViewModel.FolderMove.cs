using System.Linq;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

/// <summary>Moving a folder by dragging it onto another folder or onto its account in the Mail pane.</summary>
public partial class MailAppShellViewModel
{
    private readonly IMailProviderRegistry _providers;

    public bool CanDragFolder(IBaseFolderMenuItem folderMenuItem)
        => GetMovableFolder(folderMenuItem) != null;

    public bool CanMoveFolder(IBaseFolderMenuItem folderMenuItem, IBaseFolderMenuItem targetFolderMenuItem)
        => GetMovableFolder(folderMenuItem) is { } folder
           && targetFolderMenuItem is IFolderMenuItem
           && targetFolderMenuItem.HandlingFolders?.FirstOrDefault() is MailItemFolder target
           && FolderMoveRules.CanMoveInto(folder, target, MenuItems.GetListedFolders(folder.MailAccountId));

    public bool CanMoveFolderToTopLevel(IBaseFolderMenuItem folderMenuItem, IAccountMenuItem accountMenuItem)
        => GetMovableFolder(folderMenuItem) is { } folder
           && accountMenuItem is AccountMenuItem { Parameter: { } account }
           && account.Id == folder.MailAccountId
           && FolderMoveRules.CanMoveToTopLevel(folder, MenuItems.GetListedFolders(folder.MailAccountId));

    public async Task MoveFolderAsync(IBaseFolderMenuItem folderMenuItem, IBaseFolderMenuItem targetFolderMenuItem)
    {
        if (GetMovableFolder(folderMenuItem) is not { } folder)
            return;

        var target = targetFolderMenuItem?.HandlingFolders?.FirstOrDefault() as MailItemFolder;

        if (targetFolderMenuItem != null && target == null)
            return;

        await _requestCoordinator.ExecuteFolderOperationAsync(new FolderOperationPreperationRequest(FolderOperation.Move, folder, NewParentFolder: target));
    }

    /// <summary>The folder of a row that one account owns and whose provider moves folders; null for every other row.</summary>
    private MailItemFolder GetMovableFolder(IBaseFolderMenuItem folderMenuItem)
    {
        if (folderMenuItem is not IFolderMenuItem { ParentAccount: { } account } || folderMenuItem is VirtualFolderMenuItem)
            return null;

        if (folderMenuItem.HandlingFolders?.FirstOrDefault() is not MailItemFolder folder || !FolderMoveRules.CanBeMoved(folder))
            return null;

        return _providers.GetTraits(account).SupportsFolderMove ? folder : null;
    }
}
