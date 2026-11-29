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
/// Sends a read receipt (an RFC 8098 disposition notification) for <paramref name="Item"/>. The answer is stored by the
/// synchronizer's change processor only after the server accepted the receipt; nothing is retried.
/// </summary>
/// <param name="OriginalMessageId">The normalized Message-ID of the original, the key of the stored answer.</param>
public record SendReadReceiptRequest(MailCopy Item, Guid AccountId, string OriginalMessageId, MimeMessage Receipt)
    : MailRequestBase(Item), ICustomFolderSynchronizationRequest
{
    private int isUiChangeApplied;

    public override MailSynchronizerOperation Operation => MailSynchronizerOperation.SendReadReceipt;

    // Each receipt is its own send; none is grouped with another.
    public override object GroupingKey() => (Operation, Item.UniqueId);

    // A receipt is stored in no folder; only the original's folder is refreshed, instead of a full synchronization.
    public List<Guid> SynchronizationFolderIds => [Item.FolderId];

    public bool ExcludeMustHaveFolders => true;

    public override void ApplyUIChanges(IUIMessageSender sender)
    {
        if (Interlocked.Exchange(ref isUiChangeApplied, 1) == 1)
            return;

        sender.Send(new ReadReceiptAnswerChanged(AccountId, OriginalMessageId, true, EntityUpdateSource.ClientUpdated));
    }

    public override void RevertUIChanges(IUIMessageSender sender)
    {
        if (Interlocked.Exchange(ref isUiChangeApplied, 0) == 0)
            return;

        sender.Send(new ReadReceiptAnswerChanged(AccountId, OriginalMessageId, false, EntityUpdateSource.ClientReverted));
    }
}