#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.MimeBackfill;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// The mail the background download still has to fetch: stored, not a draft, outside Junk, Deleted and Drafts, in a
/// synchronized folder, and with no attachment index row (which every stored MIME gets). One row per file id.
/// </summary>
public interface IMimeBackfillStore
{
    /// <summary>
    /// The next page in download order (Inbox, Sent, Archive, other folders, shared mailboxes; newest first), after
    /// <paramref name="after"/> when given. Mail older than <paramref name="notBeforeUtc"/> is left out.
    /// </summary>
    Task<List<MimeBackfillCandidate>> GetCandidatesAsync(Guid accountId, DateTime? notBeforeUtc, MimeBackfillCandidate? after, int limit, CancellationToken cancellationToken = default);

    Task<int> CountCandidatesAsync(Guid accountId, DateTime? notBeforeUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// File ids of the account's downloaded mail (it has an attachment index row) whose every copy is older than
    /// <paramref name="olderThanUtc"/>, and of which no copy is flagged, pinned, a draft or in Drafts; in file id order
    /// after <paramref name="afterFileId"/>.
    /// </summary>
    Task<List<Guid>> GetEvictionCandidatesAsync(Guid accountId, DateTime olderThanUtc, Guid? afterFileId, int limit, CancellationToken cancellationToken = default);
}
