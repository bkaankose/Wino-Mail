using System;

namespace Wino.Core.Domain.Models.MimeBackfill;

/// <summary>
/// One stored message the background download fetches, from the copy in its best folder. Messages known to be larger
/// than <see cref="LargeMessageBytes"/> (<see cref="SizeTier"/> 1) wait until every smaller message and every message
/// of unknown size is done; within a tier, lower <see cref="FolderPriority"/> goes first.
/// </summary>
public sealed record MimeBackfillCandidate(Guid MailUniqueId, Guid FileId, DateTime CreationDate, int FolderPriority, int SizeTier)
{
    public const long LargeMessageBytes = 10L * 1024 * 1024;
}
