#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MimeKit;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reader;

namespace Wino.Services.Interfaces;

/// <summary>The senders the user can unsubscribe from, collected from the mail that is saved on this device.</summary>
public interface IMailingListService
{
    /// <summary>
    /// Adds or refreshes the mailing list of a saved mail. Does nothing for a mail without unsubscribe information, a
    /// mail the database does not know yet, and mail in Junk, Sent, Drafts or a shared mailbox. Never throws.
    /// </summary>
    Task ObserveAsync(Guid accountId, Guid fileId, MimeMessage? message);

    Task<IReadOnlyList<MailingListInfo>> GetAllAsync();

    Task<MailingListSubscription?> GetAsync(Guid mailingListId);

    /// <summary>
    /// The mailing list of a mail the user unsubscribes from, added when it is not known yet. Null when the mail has no
    /// sender or no unsubscribe information.
    /// </summary>
    Task<MailingListSubscription?> GetOrAddAsync(MailCopy mail, UnsubscribeInfo? info);

    /// <summary>Stores the result of an unsubscribe. Call it only after the list's or the mail server accepted it.</summary>
    Task SaveUnsubscribedAsync(Guid mailingListId, MailingListStatus status);
}
