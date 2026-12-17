using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Requests;

namespace Wino.Core.Requests.Folder;

/// <summary>
/// Moves a folder, with its mail and subfolders, under <paramref name="NewParentFolder"/>; null moves it to the top
/// level of its mailbox. The folder list changes once the server confirmed and the folders are synchronized again,
/// so there is nothing to apply or revert in memory.
/// </summary>
public record MoveFolderRequest(MailItemFolder Folder, MailItemFolder NewParentFolder) : FolderRequestBase(Folder, FolderSynchronizerOperation.MoveFolder)
{
    public override void ApplyUIChanges(IUIMessageSender sender) { }
    public override void RevertUIChanges(IUIMessageSender sender) { }
}
