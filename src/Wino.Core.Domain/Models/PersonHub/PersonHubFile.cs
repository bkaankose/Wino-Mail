using System;

namespace Wino.Core.Domain.Models.PersonHub;

public sealed record PersonHubFile(Guid AttachmentId, Guid AccountId, string AccountName, Guid FileId, int PartIndex,
    string FileName, string ContentType, long Size, Guid MailUniqueId, string MailSubject, DateTime MailDateUtc);
