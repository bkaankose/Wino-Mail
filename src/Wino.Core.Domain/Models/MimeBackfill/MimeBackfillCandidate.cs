using System;

namespace Wino.Core.Domain.Models.MimeBackfill;

/// <summary>
/// One stored message the background download fetches, from the copy in its best folder. Lower
/// <see cref="FolderPriority"/> goes first.
/// </summary>
public sealed record MimeBackfillCandidate(Guid MailUniqueId, Guid FileId, DateTime CreationDate, int FolderPriority);
