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
    /// <summary>
    /// The switch (<see cref="IPreferencesService.IsFullContentSearchEnabled"/>). Off, search behaves exactly as without
    /// the feature, and neither indexing nor the background MIME download runs; nothing is deleted.
    /// </summary>
    bool IsEnabled { get; }

    /// <summary>Raised when <see cref="IsEnabled"/> or the indexing progress changes; may be raised off the UI thread.</summary>
    event EventHandler? StatusChanged;

    /// <summary>Turns full-content search on or off: the index's results in the search box, indexing and the background MIME download.</summary>
    Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default);

    Task<AdvancedSearchStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Parses a query into its parts (people, operators such as <c>from:</c> and <c>has:attachment</c>, words) without running it.</summary>
    AdvancedSearchQuery Parse(string text);

    /// <summary>Runs a query against the index and returns ranked mail of the given folders, best first.</summary>
    Task<AdvancedSearchResult> SearchAsync(AdvancedSearchRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// What the MIME store tells the search index. Calls return at once and never throw. Deletions are applied whether or
/// not the search switch is on; saves made while it is off are picked up from disk when it is turned on again.
/// </summary>
public interface IAdvancedSearchIndexNotifier
{
    void MimeStored(Guid accountId, Guid fileId);

    void MimeDeleted(Guid accountId, Guid fileId);

    void MimeDeleted(Guid accountId, IReadOnlyCollection<Guid> fileIds);

    /// <summary>Every MIME file of the account is gone (cache cleared or account removed).</summary>
    void AccountMimeDeleted(Guid accountId);
}
