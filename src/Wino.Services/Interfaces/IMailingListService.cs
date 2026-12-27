#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Reader;

namespace Wino.Services.Interfaces;

/// <summary>The senders the user can unsubscribe from, from the last scan, and the lists the user left.</summary>
public interface IMailingListService
{
    Task<IReadOnlyList<MailingListInfo>> GetAllAsync();

    /// <summary>
    /// Makes the result of a scan the lists these accounts still receive. A list the user left stays, whether the scan
    /// found it or not; when found, only its newest mail and links are refreshed.
    /// </summary>
    Task ReplaceReceivingAsync(IReadOnlyCollection<Guid> accountIds, IReadOnlyCollection<MailingListScanItem> found);

    Task<MailingListSubscription?> GetAsync(Guid mailingListId);

    /// <summary>
    /// The mailing list of a mail the user unsubscribes from, added when it is not known yet. Null when the mail has no
    /// sender or no unsubscribe information.
    /// </summary>
    Task<MailingListSubscription?> GetOrAddAsync(MailCopy mail, UnsubscribeInfo? info);

    /// <summary>Stores the result of an unsubscribe. Call it only after the list's or the mail server accepted it.</summary>
    Task SaveUnsubscribedAsync(Guid mailingListId, MailingListStatus status);
}
