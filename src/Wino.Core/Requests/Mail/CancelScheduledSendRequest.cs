using System;
using System.Collections.Generic;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Requests;

namespace Wino.Core.Requests.Mail;

/// <summary>
/// Stops the server from sending <paramref name="Item"/>, a message it holds until its scheduled time. The server keeps
/// the message as an editable draft again; its folder is synchronized afterwards so the draft shows.
/// </summary>
public record CancelScheduledSendRequest(MailCopy Item) : MailRequestBase(Item), ICustomFolderSynchronizationRequest
{
    public override MailSynchronizerOperation Operation => MailSynchronizerOperation.CancelScheduledSend;

    public override object GroupingKey() => (Operation, Item.UniqueId);

    public List<Guid> SynchronizationFolderIds => [Item.FolderId];

    public bool ExcludeMustHaveFolders => true;

    public override void ApplyUIChanges(IUIMessageSender sender)
        => sender.Send(new MailRemovedMessage(Item, EntityUpdateSource.ClientUpdated));

    public override void RevertUIChanges(IUIMessageSender sender)
        => sender.Send(new MailAddedMessage(Item, EntityUpdateSource.ClientReverted));
}
