using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Mail.Search.Storage;

namespace Wino.Mail.Search.Querying;

/// <summary>
/// The query side of Advanced Search: one <c>query_only</c> connection to the index, used under a lock, for parsing,
/// searching with a timeout and reading stored facts. Folder, read state and identity come live from the main database.
/// It never writes and never throws to the caller except for the caller's own cancellation.
/// </summary>
internal sealed class SearchQueryEngine : IDisposable
{
    private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(2);

    // Logged under the service's name, which existing log filters use.
    private static readonly ILogger Logger = Log.ForContext<AdvancedSearchService>();

    private readonly string _indexPath;
    private readonly IMainDatabaseMailReader _mainDatabase;
    private readonly Action _indexUnusable;
    private readonly QueryParser _parser = new();
    private readonly Lock _readLock = new();

    private SqliteDb? _readDb;
    private bool _readDbHasMainDatabase;
    private bool _attachFailureLogged;

    /// <param name="indexUnusable">Called after a search found the index file damaged; the worker deletes and rebuilds it.</param>
    public SearchQueryEngine(string indexPath, IMainDatabaseMailReader mainDatabase, Action indexUnusable)
    {
        _indexPath = indexPath;
        _mainDatabase = mainDatabase;
        _indexUnusable = indexUnusable;
    }

    public AdvancedSearchQuery Parse(string text)
    {
        try
        {
            lock (_readLock)
            {
                var db = ReadConnection();
                var parsed = _parser.Parse(text ?? "", db is null ? null : new IndexSearcher(db));
                return new AdvancedSearchQuery(parsed.Text, parsed.Chips);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Advanced Search could not read the query.");
            return new AdvancedSearchQuery(text ?? "", []);
        }
    }

    /// <summary>
    /// The search itself, synchronous; never throws except for the caller's cancellation. A search that runs past
    /// <see cref="SearchTimeout"/> is interrupted and returns <see cref="AdvancedSearchResultStatus.Cancelled"/>.
    /// </summary>
    public AdvancedSearchResult Search(AdvancedSearchRequest request, CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        var display = new AdvancedSearchQuery(request.Query ?? "", []);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SearchTimeout);
        try
        {
            List<SearchCandidate> candidates;
            lock (_readLock)
            {
                timeout.Token.ThrowIfCancellationRequested();
                var db = ReadConnection();
                if (db is null)
                {
                    var unresolved = _parser.Parse(request.Query ?? "", null);
                    return AdvancedSearchResult.Of(AdvancedSearchResultStatus.Unavailable, new AdvancedSearchQuery(unresolved.Text, unresolved.Chips));
                }

                using var interrupt = timeout.Token.Register(static state => (state as SqliteDb)?.Interrupt(), db);
                var searcher = new IndexSearcher(db, timeout.Token);
                var parsed = _parser.Parse(request.Query ?? "", searcher);
                display = new AdvancedSearchQuery(parsed.Text, parsed.Chips);
                if (parsed.IsEmpty)
                {
                    return AdvancedSearchResult.Of(AdvancedSearchResultStatus.EmptyQuery, display);
                }

                var scope = request.FolderIds.Count > 0 && AttachMainDatabase(db) ? request.FolderIds : null;
                candidates = searcher.Search(parsed, DateTimeOffset.Now, scope);
            }

            timeout.Token.ThrowIfCancellationRequested();
            var hits = Resolve(candidates, request, timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            return new AdvancedSearchResult(AdvancedSearchResultStatus.Ok, display, hits, watch.Elapsed);
        }
        catch (Exception ex) when (ex is OperationCanceledException or SqliteException { IsInterrupt: true })
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            Logger.Information("Advanced Search stopped after {Elapsed} ms; the regular search is used.", (int)watch.Elapsed.TotalMilliseconds);
            return new AdvancedSearchResult(AdvancedSearchResultStatus.Cancelled, display, Array.Empty<AdvancedSearchHit>(), watch.Elapsed);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Advanced Search failed; the regular search is used.");
            if (SearchIndexStore.IsUnusable(ex))
            {
                CloseReadConnection();
                _indexUnusable();
            }

            return new AdvancedSearchResult(AdvancedSearchResultStatus.Failed, display, [], watch.Elapsed);
        }
    }

    /// <summary>Mail with any of the words, best first; the same timeout, statuses and exceptions as <see cref="Search"/>.</summary>
    public AdvancedSearchResult SearchWords(AdvancedSearchWordsRequest request, CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SearchTimeout);
        try
        {
            List<SearchCandidate> candidates;
            lock (_readLock)
            {
                timeout.Token.ThrowIfCancellationRequested();
                var db = ReadConnection();
                if (db is null)
                {
                    return AdvancedSearchResult.Of(AdvancedSearchResultStatus.Unavailable, AdvancedSearchQuery.Empty);
                }

                using var interrupt = timeout.Token.Register(static state => (state as SqliteDb)?.Interrupt(), db);
                var scope = request.FolderIds.Count > 0 && AttachMainDatabase(db) ? request.FolderIds : null;
                candidates = new IndexSearcher(db, timeout.Token).SearchAnyWord(request.Words, StartOfDay(request.After), StartOfDay(request.Before?.AddDays(1)), scope, request.Senders);
            }

            var hits = Resolve(candidates, new AdvancedSearchRequest(string.Empty, request.FolderIds, request.MaxResults), timeout.Token);
            return new AdvancedSearchResult(AdvancedSearchResultStatus.Ok, AdvancedSearchQuery.Empty, hits, watch.Elapsed);
        }
        catch (Exception ex) when (ex is OperationCanceledException or SqliteException { IsInterrupt: true })
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            Logger.Information("The word search stopped after {Elapsed} ms.", (int)watch.Elapsed.TotalMilliseconds);
            return AdvancedSearchResult.Of(AdvancedSearchResultStatus.Cancelled, AdvancedSearchQuery.Empty);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "The word search failed.");
            if (SearchIndexStore.IsUnusable(ex))
            {
                CloseReadConnection();
                _indexUnusable();
            }

            return AdvancedSearchResult.Of(AdvancedSearchResultStatus.Failed, AdvancedSearchQuery.Empty);
        }
    }

    public Task<IReadOnlyList<AdvancedSearchSender>> FindSendersAsync(AdvancedSearchSendersRequest request, CancellationToken cancellationToken)
        => Task.Run<IReadOnlyList<AdvancedSearchSender>>(() =>
        {
            try
            {
                lock (_readLock)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var db = ReadConnection();
                    if (db is null)
                    {
                        return Array.Empty<AdvancedSearchSender>();
                    }

                    var scope = request.FolderIds.Count > 0 && AttachMainDatabase(db) ? request.FolderIds : null;
                    return new IndexSearcher(db, cancellationToken).FindSenders(request.Name, StartOfDay(request.After), StartOfDay(request.Before?.AddDays(1)), scope);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Logger.Warning(ex, "The senders of a name could not be read.");
                return Array.Empty<AdvancedSearchSender>();
            }
        }, cancellationToken);

    private static long? StartOfDay(DateOnly? day)
        => day is { } value ? new DateTimeOffset(value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local)).ToUnixTimeSeconds() : null;

    // Folder, read state and identity are read live from the main database: only the copies in the requested folders count.
    private List<AdvancedSearchHit> Resolve(List<SearchCandidate> candidates, AdvancedSearchRequest request, CancellationToken cancellationToken)
    {
        var hits = new List<AdvancedSearchHit>(Math.Min(request.MaxResults, candidates.Count));
        const int Page = 400;
        for (var offset = 0; offset < candidates.Count && hits.Count < request.MaxResults; offset += Page)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = candidates.GetRange(offset, Math.Min(Page, candidates.Count - offset));
            var copies = _mainDatabase.ResolveCopies(page.Select(c => (c.AccountId, c.FileId)).ToList(), request.FolderIds);
            foreach (var candidate in page)
            {
                if (copies.TryGetValue((candidate.AccountId, candidate.FileId), out var list) && list.Count > 0)
                {
                    hits.Add(new AdvancedSearchHit(candidate.AccountId, candidate.FileId, list, candidate.Score));
                    if (hits.Count >= request.MaxResults)
                    {
                        break;
                    }
                }
            }
        }

        return hits;
    }

    public Task<IReadOnlyList<MailFacts>> ReadFactsAsync(Guid accountId, IReadOnlyList<Guid> fileIds, CancellationToken cancellationToken)
    {
        if (fileIds.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<MailFacts>>(Array.Empty<MailFacts>());
        }

        return Task.Run<IReadOnlyList<MailFacts>>(() =>
        {
            try
            {
                lock (_readLock)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var db = ReadConnection();
                    return db is null ? Array.Empty<MailFacts>() : SearchIndexStore.ReadFacts(db, accountId, fileIds);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Logger.Warning(ex, "Advanced Search could not read stored mail facts.");
                return Array.Empty<MailFacts>();
            }
        }, cancellationToken);
    }

    public Task<IReadOnlyDictionary<Guid, string>> ReadToDisplayAsync(Guid accountId, IReadOnlyList<Guid> fileIds, CancellationToken cancellationToken)
    {
        if (fileIds.Count == 0)
        {
            return Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>());
        }

        return Task.Run<IReadOnlyDictionary<Guid, string>>(() =>
        {
            try
            {
                lock (_readLock)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var db = ReadConnection();
                    return db is null ? new Dictionary<Guid, string>() : SearchIndexStore.ReadToDisplay(db, accountId, fileIds);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Logger.Warning(ex, "Advanced Search could not read the recipients of stored messages.");
                return new Dictionary<Guid, string>();
            }
        }, cancellationToken);
    }

    public Task<IReadOnlyCollection<Guid>> ReadIndexedAsync(Guid accountId, IReadOnlyList<Guid> fileIds, CancellationToken cancellationToken)
    {
        if (fileIds.Count == 0)
        {
            return Task.FromResult<IReadOnlyCollection<Guid>>(Array.Empty<Guid>());
        }

        return Task.Run<IReadOnlyCollection<Guid>>(() =>
        {
            try
            {
                lock (_readLock)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var db = ReadConnection();
                    return db is null ? Array.Empty<Guid>() : SearchIndexStore.ReadIndexed(db, accountId, fileIds);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Logger.Warning(ex, "Advanced Search could not read which messages are indexed.");
                return Array.Empty<Guid>();
            }
        }, cancellationToken);
    }

    private SqliteDb? ReadConnection()
    {
        if (_readDb is not null)
        {
            return _readDb;
        }

        if (!File.Exists(_indexPath))
        {
            return null;
        }

        _readDb = SearchIndexStore.OpenForRead(_indexPath);
        _readDbHasMainDatabase = false;
        return _readDb;
    }

    // The main database is attached to the search connection so a folder scope is applied in the same statement as the
    // match, before the candidate cap. The connection is query_only, so the attached database is never written either.
    private bool AttachMainDatabase(SqliteDb db)
    {
        if (_readDbHasMainDatabase)
        {
            return true;
        }

        if (!_mainDatabase.DatabaseExists)
        {
            return false;
        }

        try
        {
            db.Execute("ATTACH DATABASE ? AS " + IndexSearcher.MainDatabaseSchema, _mainDatabase.DatabasePath);
            _readDbHasMainDatabase = true;
        }
        catch (SqliteException ex) when (!_attachFailureLogged)
        {
            _attachFailureLogged = true;
            Logger.Warning(ex, "Advanced Search could not attach the mail database; a folder search is limited to the folder after the candidate cap.");
        }
        catch (SqliteException)
        {
        }

        return _readDbHasMainDatabase;
    }

    public void CloseReadConnection()
    {
        lock (_readLock)
        {
            CloseReadConnectionLocked();
        }
    }

    /// <summary>Runs <paramref name="action"/> with the search connection closed and no search able to open it again until it returns.</summary>
    public T WithReadConnectionClosed<T>(Func<T> action)
    {
        lock (_readLock)
        {
            CloseReadConnectionLocked();
            return action();
        }
    }

    private void CloseReadConnectionLocked()
    {
        _readDb?.Dispose();
        _readDb = null;
        _readDbHasMainDatabase = false;
    }

    public void Dispose() => CloseReadConnection();
}
