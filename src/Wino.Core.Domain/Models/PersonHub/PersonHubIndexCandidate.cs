using System;

namespace Wino.Core.Domain.Models.PersonHub;

public sealed record PersonHubIndexCandidate(Guid MailUniqueId, Guid AccountId, Guid FileId, bool HasAttachments, DateTime CreationDateUtc);
