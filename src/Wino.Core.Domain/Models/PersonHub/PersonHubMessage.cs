using System;

namespace Wino.Core.Domain.Models.PersonHub;

public sealed record PersonHubMessage(Guid MailUniqueId, Guid AccountId, string AccountName, Guid FolderId, Guid FileId,
    string ThreadId, string Subject, string PreviewText, string FromName, string FromAddress,
    DateTime CreationDateUtc, bool IsRead, bool HasAttachments, bool IsFromPerson);
