#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.AdvancedSearch;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Full-content search: a local full-text index and mail graph built from downloaded MIME, kept in its own database
/// file. Nothing here throws to the caller: a failure comes back as a result status, and search then behaves as
/// it does without the feature.
/// </summary>
public interface IAdvancedSearchService
{
    /// <summary>Parses a query into its parts (people, operators such as <c>from:</c> and <c>has:attachment</c>, words) without running it.</summary>
    AdvancedSearchQuery Parse(string text);

    /// <summary>Runs a query against the index and returns ranked mail of the given folders, best first.</summary>
    Task<AdvancedSearchResult> SearchAsync(AdvancedSearchRequest request, CancellationToken cancellationToken = default);

    /// <summary>Finds mail with any of the words, best match first, without the query parser and the recency ranking.</summary>
    Task<AdvancedSearchResult> SearchWordsAsync(AdvancedSearchWordsRequest request, CancellationToken cancellationToken = default);

    /// <summary>The senders a name can mean, the one with the most mail first; empty when the index cannot be read.</summary>
    Task<IReadOnlyList<AdvancedSearchSender>> FindSendersAsync(AdvancedSearchSendersRequest request, CancellationToken cancellationToken = default);

    /// <summary>Which of the account's files have an entry in the index; empty when the index cannot be read.</summary>
    Task<IReadOnlyCollection<Guid>> GetIndexedFileIdsAsync(Guid accountId, IReadOnlyList<Guid> fileIds, CancellationToken cancellationToken = default);

    /// <summary>What the index does now. The state lives in the service, so a page opened later reads the same state.</summary>
    SearchIndexState IndexState { get; }

    /// <summary>
    /// Deletes the search index database and builds it again from the MIME already on the device (owner, 20 Dec 2026).
    /// Never deletes or downloads MIME. Mail whose downloaded content the user deleted is found again once it is downloaded.
    /// </summary>
    void RequestIndexRebuild();
}

/// <summary>
/// What the MIME store tells the search index. Calls return at once and never throw. Downloaded content the user
/// deletes on the Storage page is not reported: its entry stays searchable.
/// </summary>
public interface IAdvancedSearchIndexNotifier
{
    void MimeStored(Guid accountId, Guid fileId);

    void MimeDeleted(Guid accountId, Guid fileId);

    void MimeDeleted(Guid accountId, IReadOnlyCollection<Guid> fileIds);

    /// <summary>Every MIME file of the account is gone and so is its mail (mail data reset or account removed).</summary>
    void AccountMimeDeleted(Guid accountId);
}
