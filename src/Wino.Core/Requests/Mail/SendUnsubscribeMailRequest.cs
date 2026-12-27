using System;
using System.Collections.Generic;
using System.Threading;
using MimeKit;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Requests;

namespace Wino.Core.Requests.Mail;

/// <summary>
/// Sends the mail that asks a mailing list to stop. The result is stored only after the mail server accepted the mail;
/// nothing is retried.
/// </summary>
/// <param name="Item">A mail of the list. Its folder is refreshed after the send.</param>
public record SendUnsubscribeMailRequest(MailCopy Item, Guid AccountId, Guid MailingListId, MimeMessage Message)
    : MailRequestBase(Item), ICustomFolderSynchronizationRequest
{
    private int isUiChangeApplied;

    public override MailSynchronizerOperation Operation => MailSynchronizerOperation.SendUnsubscribeMail;

    public override object GroupingKey() => (Operation, MailingListId);

    public List<Guid> SynchronizationFolderIds => [Item.FolderId];

    public bool ExcludeMustHaveFolders => true;

    public override void ApplyUIChanges(IUIMessageSender sender)
    {
        if (Interlocked.Exchange(ref isUiChangeApplied, 1) == 1)
            return;

        sender.Send(new MailingListChanged(AccountId, MailingListId, MailingListStatus.AskedByEmail, EntityUpdateSource.ClientUpdated));
    }

    public override void RevertUIChanges(IUIMessageSender sender)
    {
        if (Interlocked.Exchange(ref isUiChangeApplied, 0) == 0)
            return;

        sender.Send(new MailingListChanged(AccountId, MailingListId, MailingListStatus.Receiving, EntityUpdateSource.ClientReverted));
    }
}
