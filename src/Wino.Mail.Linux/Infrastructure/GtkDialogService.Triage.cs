using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    /// <summary>Same contract as Windows: a dismissed alert, or one without a window, blocks nothing.</summary>
    public Task<BlockSenderConfirmation> ShowBlockSenderDialogAsync(string address, string deletedFolderName, bool runsOnServer)
        => PresentAsync(owner => BlockSenderDialog.PresentAsync(owner, address, deletedFolderName, runsOnServer), new BlockSenderConfirmation(false, false));
}
