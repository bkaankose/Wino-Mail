#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Requests.Folder;

namespace Wino.Core.Services.MailFileImport;

/// <summary>
/// Creates a folder for imported mail. An import may create hundreds; naming the empty parent as the folder to
/// synchronize keeps each of them from starting a synchronization of the whole account.
/// </summary>
internal sealed record CreateImportFolderRequest(MailItemFolder Folder, string NewFolderName)
    : CreateSubFolderRequest(Folder, NewFolderName), ICustomFolderSynchronizationRequest
{
    public List<Guid> SynchronizationFolderIds => [Folder.Id];

    public bool ExcludeMustHaveFolders => true;
}
