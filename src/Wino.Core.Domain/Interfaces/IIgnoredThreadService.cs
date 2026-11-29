#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Conversations the user ignores, per account. The rows are local state: the synchronizers' rule hook archives and
/// marks as read the new mail of an ignored conversation. Changes are reported as IgnoredThreadChanged.
/// </summary>
public interface IIgnoredThreadService
{
    /// <summary>Loads the ignored conversations once. Safe to call again.</summary>
    Task InitializeAsync();

    /// <summary>From memory; false before <see cref="InitializeAsync"/>.</summary>
    bool IsIgnored(Guid accountId, string? threadId);

    /// <summary>From memory; false for a mail without a conversation.</summary>
    bool IsIgnored(MailCopy mail);

    Task IgnoreAsync(Guid accountId, string threadId);

    Task StopIgnoringAsync(Guid accountId, string threadId);

    /// <summary>
    /// The unique ids of the conversation's mails that ignoring moves to Archive: the copies in the Inbox and in the
    /// user's own folders. Labels such as Starred or Important on Gmail are other copies of the same mail.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetMailIdsToArchiveAsync(Guid accountId, string threadId);
}
