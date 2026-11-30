using System;
using System.Collections.Generic;
using System.Threading;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Requests;
using Wino.Core.Domain.Messaging.UI;
using Wino.Services.Models.MailItem;

namespace Wino.Core.Requests.Mail;

public record SendDraftRequest(SendDraftPreparationRequest Request)
    : MailRequestBase(Request.MailItem),
    ICustomFolderSynchronizationRequest
{
    private int isUiChangeApplied;

    public List<Guid> SynchronizationFolderIds
    {
        get
        {
            var folderIds = new List<Guid> { Request.DraftFolder.Id };

            if (Request.SentFolder != null)
            {
                folderIds.Add(Request.SentFolder.Id);
            }

            return folderIds;
        }
    }

    public bool ExcludeMustHaveFolders => false;

    public bool IsUiChangeApplied => Volatile.Read(ref isUiChangeApplied) == 1;

    public override MailSynchronizerOperation Operation => MailSynchronizerOperation.Send;

    public override void ApplyUIChanges(IUIMessageSender sender)
    {
        if (Interlocked.Exchange(ref isUiChangeApplied, 1) == 1)
            return;

        sender.Send(new MailRemovedMessage(Item, EntityUpdateSource.ClientUpdated));
    }

    public override void RevertUIChanges(IUIMessageSender sender)
    {
        if (Interlocked.Exchange(ref isUiChangeApplied, 0) == 0)
            return;

        sender.Send(new MailAddedMessage(Item, EntityUpdateSource.ClientReverted));
    }
}
