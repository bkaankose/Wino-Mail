using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Mail.Search.Indexing;
using Wino.Mail.Search.Querying;
using Wino.Mail.Search.Storage;

namespace Wino.Mail.Search;

/// <summary>
/// Advanced Search: owns the index file, its background worker and the query engine. The worker is one low-priority
/// thread. New MIME is queued per account, as <c>MailIntelligenceCoordinator</c> queues synchronized mail, and the
/// queue is drained after the account's synchronization (or after a quiet moment, for mail opened outside one).
/// Nothing runs while the feature is off. Every failure is caught here: indexing logs and moves on, search returns
/// a status and the caller keeps today's search.
/// </summary>
public sealed class AdvancedSearchService : IAdvancedSearchService, IAdvancedSearchIndexNotifier, IStartupInitializer, IDisposable
{
    public const string EnabledKey = "AdvancedSearch.Enabled";

    private const int WriteBatch = 50;
    private static readonly TimeSpan QuietDrainDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FailureBackoff = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(10);

    private static readonly ILogger Logger = Log.ForContext<AdvancedSearchService>();

    private readonly IApplicationConfiguration _configuration;
    private readonly IConfigurationService _settings;
    private readonly IMessenger? _messenger;
    private readonly MainDatabaseReader _mainDatabase;
    private readonly QueryParser _parser = new(QueryLexicon.Default);

    // Per account: MIME files stored since the last drain. Drained after the account's synchronization.
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, byte>> _storedQueues = new();
    private readonly ConcurrentQueue<Guid> _readyAccounts = new();
    private readonly ConcurrentQueue<(Guid Account, Guid? File)> _deletes = new();
    private readonly ConcurrentQueue<TaskCompletionSource> _deleteDataRequests = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Lock _readLock = new();
    private readonly Lock _logLock = new();

    private Thread? _worker;
    private Timer? _quietTimer;
    private volatile bool _stopping;
    private volatile bool _enabled;
    private volatile bool _sweepPending;
    private volatile bool _indexing;
    private volatile int _indexed;
    private volatile int _backfillRemaining;
    private volatile string? _lastError;
    private DateTime _failedUntilUtc;
    private SqliteDb? _readDb;
    private int _suppressedFailures;
    private DateTime _failureWindowStartUtc;

    public AdvancedSearchService(IApplicationConfiguration configuration, IConfigurationService settings, IMessenger? messenger = null)
    {
        _configuration = configuration;
        _settings = settings;
        _messenger = messenger;
        _mainDatabase = new MainDatabaseReader(configuration);
    }

    public string IndexPath => Path.Combine(_configuration.ApplicationDataFolderPath, IndexSchema.FileName);

    /// <summary>Pause after each batch of the background run, as a share of the time the batch took. 1 halves the speed; 0 for tools that rebuild in the foreground.</summary>
    public double Pacing { get; set; } = 1.0;

    public bool IsEnabled => _enabled;

    public event EventHandler? StatusChanged;

    public Task InitializeAsync()
    {
        try
        {
            _enabled = _settings.Get(EnabledKey, false);
            if (_messenger is not null)
            {
                _messenger.Register<AccountSynchronizationCompleted>(this, static (recipient, message) =>
                    ((AdvancedSearchService)recipient).DrainAccount(message.AccountId));
                _messenger.Register<AccountRemovedMessage>(this, static (recipient, message) =>
                {
                    if (message.Account is { } account)
                    {
                        ((AdvancedSearchService)recipient).AccountMimeDeleted(account.Id);
                    }
                });
            }

            if (_enabled)
            {
                _sweepPending = true;
                EnsureWorker();
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Advanced Search could not start; search continues without it.");
        }

        return Task.CompletedTask;
    }

    public Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        try
        {
            _settings.Set(EnabledKey, enabled);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not store the Advanced Search switch.");
        }

        _enabled = enabled;
        if (enabled)
        {
            // Deletions were not followed while the feature was off: the sweep removes what is gone before indexing resumes.
            _sweepPending = true;
            _lastError = null;
            _failedUntilUtc = DateTime.MinValue;
            EnsureWorker();
            _signal.Set();
        }
        else
        {
            _storedQueues.Clear();
            while (_deletes.TryDequeue(out _))
            {
            }
        }

        Logger.Information("Advanced Search turned {State}.", enabled ? "on" : "off");
        RaiseStatusChanged();
        return Task.CompletedTask;
    }

    public Task<AdvancedSearchStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var pending = _backfillRemaining + _storedQueues.Values.Sum(q => q.Count);
        return Task.FromResult(new AdvancedSearchStatus(_enabled, _indexing, _indexed, pending, SearchIndexStore.DiskBytes(IndexPath), _lastError));
    }

    public async Task DeleteLocalDataAsync(CancellationToken cancellationToken = default)
    {
        CloseReadConnection();
        if (_worker is null || !_worker.IsAlive)
        {
            try
            {
                SearchIndexStore.DeleteFiles(IndexPath);
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Could not delete the Advanced Search index.");
            }

            _indexed = 0;
            RaiseStatusChanged();
            return;
        }

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _deleteDataRequests.Enqueue(done);
        _signal.Set();
        await done.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    // ---- hooks from the MIME store ---------------------------------------------------------

    public void MimeStored(Guid accountId, Guid fileId)
    {
        if (!_enabled)
        {
            return;
        }

        var queue = _storedQueues.GetOrAdd(accountId, static _ => new ConcurrentDictionary<Guid, byte>());
        queue[fileId] = 0;
        ScheduleQuietDrain();
    }

    public void MimeDeleted(Guid accountId, Guid fileId)
    {
        if (!_enabled)
        {
            return;
        }

        if (_storedQueues.TryGetValue(accountId, out var queue))
        {
            queue.TryRemove(fileId, out _);
        }

        _deletes.Enqueue((accountId, fileId));
        _signal.Set();
    }

    public void MimeDeleted(Guid accountId, IReadOnlyCollection<Guid> fileIds)
    {
        foreach (var fileId in fileIds)
        {
            MimeDeleted(accountId, fileId);
        }
    }

    public void AccountMimeDeleted(Guid accountId)
    {
        if (!_enabled)
        {
            return;
        }

        _storedQueues.TryRemove(accountId, out _);
        _deletes.Enqueue((accountId, null));
        _signal.Set();
    }

    private void DrainAccount(Guid accountId)
    {
        if (_enabled && _storedQueues.ContainsKey(accountId))
        {
            _readyAccounts.Enqueue(accountId);
            _signal.Set();
        }
    }

    private void ScheduleQuietDrain()
    {
        try
        {
            _quietTimer ??= new Timer(static state =>
            {
                var service = (AdvancedSearchService)state!;
                foreach (var account in service._storedQueues.Keys)
                {
                    service._readyAccounts.Enqueue(account);
                }

                service._signal.Set();
            }, this, Timeout.Infinite, Timeout.Infinite);
            _quietTimer.Change(QuietDrainDelay, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    // ---- worker ------------------------------------------------------------------------------

    private void EnsureWorker()
    {
        if (_worker is { IsAlive: true })
        {
            return;
        }

        _worker = new Thread(WorkerLoop)
        {
            IsBackground = true,
            Priority = ThreadPriority.Lowest,
            Name = "Wino Advanced Search indexer",
        };
        _worker.Start();
    }

    private void WorkerLoop()
    {
        SearchIndexStore? store = null;
        List<MimeCandidate>? backfill = null;
        var backfillPosition = 0;
        try
        {
            while (!_stopping)
            {
                var hasWork = false;
                try
                {
                    if (HandleDeleteDataRequests(ref store))
                    {
                        backfill = null;
                    }

                    if (!_enabled)
                    {
                        store?.Dispose();
                        store = null;
                        backfill = null;
                        _indexing = false;
                        _signal.WaitOne(TimeSpan.FromSeconds(30));
                        continue;
                    }

                    if (DateTime.UtcNow < _failedUntilUtc)
                    {
                        _signal.WaitOne(TimeSpan.FromSeconds(30));
                        continue;
                    }

                    if (store is null)
                    {
                        store = SearchIndexStore.OpenForWrite(IndexPath);
                        _indexed = store.DocumentCount();
                        RaiseStatusChanged();
                    }

                    if (_sweepPending)
                    {
                        _sweepPending = false;
                        Sweep(store);
                        backfill = null;
                    }

                    hasWork |= ApplyDeletes(store);
                    hasWork |= IndexReadyQueues(store);

                    if (backfill is null)
                    {
                        backfill = PlanBackfill(store);
                        backfillPosition = 0;
                    }

                    if (backfillPosition < backfill.Count)
                    {
                        hasWork = true;
                        _indexing = true;
                        var watch = Stopwatch.StartNew();
                        var take = Math.Min(WriteBatch, backfill.Count - backfillPosition);
                        IndexBatch(store, backfill.GetRange(backfillPosition, take));
                        backfillPosition += take;
                        _backfillRemaining = backfill.Count - backfillPosition;
                        RaiseStatusChanged();
                        if (Pacing > 0)
                        {
                            _signal.WaitOne(TimeSpan.FromMilliseconds(Math.Min(2000, watch.Elapsed.TotalMilliseconds * Pacing)));
                        }

                        if (backfillPosition >= backfill.Count)
                        {
                            store.Optimize();
                            store.Checkpoint();
                            Logger.Information("Advanced Search indexed the MIME on this device: {Count} messages.", _indexed);
                        }
                    }
                    else if (_indexing)
                    {
                        _indexing = false;
                        RaiseStatusChanged();
                    }
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    _indexing = false;
                    Logger.Warning(ex, "Advanced Search indexing stopped; it tries again in {Minutes} minutes.", FailureBackoff.TotalMinutes);
                    var corrupt = ex is SqliteException { IsCorruption: true };
                    try
                    {
                        store?.Dispose();
                    }
                    catch (Exception)
                    {
                    }

                    store = null;
                    backfill = null;
                    if (corrupt)
                    {
                        TryDeleteIndexFiles();
                        _failedUntilUtc = DateTime.MinValue;
                    }
                    else
                    {
                        _failedUntilUtc = DateTime.UtcNow + FailureBackoff;
                    }

                    RaiseStatusChanged();
                }

                if (!hasWork)
                {
                    _signal.WaitOne(TimeSpan.FromSeconds(30));
                }
            }
        }
        finally
        {
            store?.Dispose();
        }
    }

    private bool HandleDeleteDataRequests(ref SearchIndexStore? store)
    {
        if (_deleteDataRequests.IsEmpty)
        {
            return false;
        }

        store?.Dispose();
        store = null;
        CloseReadConnection();
        TryDeleteIndexFiles();
        _indexed = 0;
        _backfillRemaining = 0;
        _lastError = null;
        while (_deleteDataRequests.TryDequeue(out var request))
        {
            request.TrySetResult();
        }

        RaiseStatusChanged();
        return true;
    }

    private void TryDeleteIndexFiles()
    {
        try
        {
            SearchIndexStore.DeleteFiles(IndexPath);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not delete the Advanced Search index.");
        }
    }

    // Removes entries whose account, mail or MIME file is gone: deletions are not followed while the feature is off.
    private void Sweep(SearchIndexStore store)
    {
        if (!_mainDatabase.Exists)
        {
            return;
        }

        var watch = Stopwatch.StartNew();
        var accounts = _mainDatabase.AccountIds();
        var known = new HashSet<(Guid, Guid)>(_mainDatabase.ListMessages().Select(m => (m.AccountId, m.FileId)));
        var removed = 0;
        store.Begin();
        try
        {
            foreach (var (id, account, file) in store.AllDocuments())
            {
                if (!accounts.Contains(account) || !known.Contains((account, file)) || !File.Exists(MimeStoragePaths.GetMessagePath(_configuration, account, file)))
                {
                    store.DeleteById(id);
                    removed++;
                }
            }

            if (removed > 0)
            {
                store.PruneGraph();
            }

            store.Commit();
        }
        catch
        {
            store.Rollback();
            throw;
        }

        _indexed = store.DocumentCount();
        Logger.Information("Advanced Search sweep removed {Removed} entries in {Elapsed} ms.", removed, watch.ElapsedMilliseconds);
    }

    // The MIME already on disk that the index does not have, newest first. Missing MIME is never downloaded.
    private List<MimeCandidate> PlanBackfill(SearchIndexStore store)
    {
        if (!_mainDatabase.Exists)
        {
            return [];
        }

        var indexed = store.IndexedKeys();
        var onDisk = new HashSet<(Guid, Guid)>();
        var root = _configuration.MimeStorageFolderPath;
        if (Directory.Exists(root))
        {
            foreach (var accountDirectory in Directory.EnumerateDirectories(root))
            {
                if (!Guid.TryParse(Path.GetFileName(accountDirectory), out var account))
                {
                    continue;
                }

                foreach (var fileDirectory in Directory.EnumerateDirectories(accountDirectory))
                {
                    if (Guid.TryParse(Path.GetFileName(fileDirectory), out var file) && File.Exists(Path.Combine(fileDirectory, MimeStoragePaths.MessageFileName)))
                    {
                        onDisk.Add((account, file));
                    }
                }
            }
        }

        var plan = _mainDatabase.ListMessages()
            .Where(m => onDisk.Contains((m.AccountId, m.FileId)) && !indexed.Contains((m.AccountId, m.FileId)))
            .ToList();
        _backfillRemaining = plan.Count;
        return plan;
    }

    private bool ApplyDeletes(SearchIndexStore store)
    {
        if (_deletes.IsEmpty)
        {
            return false;
        }

        store.Begin();
        try
        {
            var accountWide = false;
            while (_deletes.TryDequeue(out var delete))
            {
                if (delete.File is { } file)
                {
                    store.Delete(delete.Account, file);
                }
                else
                {
                    store.DeleteAccount(delete.Account);
                    accountWide = true;
                }
            }

            if (accountWide)
            {
                store.PruneGraph();
            }

            store.Commit();
        }
        catch
        {
            store.Rollback();
            throw;
        }

        _indexed = store.DocumentCount();
        RaiseStatusChanged();
        return true;
    }

    private bool IndexReadyQueues(SearchIndexStore store)
    {
        var any = false;
        while (_readyAccounts.TryDequeue(out var account))
        {
            if (!_storedQueues.TryRemove(account, out var queue) || queue.IsEmpty)
            {
                continue;
            }

            var files = queue.Keys.Select(f => new MimeCandidate(account, f, DateTimeOffset.UtcNow)).ToList();
            for (var i = 0; i < files.Count; i += WriteBatch)
            {
                IndexBatch(store, files.GetRange(i, Math.Min(WriteBatch, files.Count - i)));
            }

            any = true;
        }

        return any;
    }

    private void IndexBatch(SearchIndexStore store, IReadOnlyList<MimeCandidate> batch)
    {
        var documents = new List<IndexDocument>(batch.Count);
        foreach (var candidate in batch)
        {
            if (_stopping)
            {
                return;
            }

            if (Extract(candidate) is { } document)
            {
                documents.Add(document);
            }
        }

        Write(store, documents);
    }

    /// <summary>Reads one MIME file into a document; null when it is gone or Tuval could not read it.</summary>
    public IndexDocument? Extract(MimeCandidate candidate)
    {
        var path = MimeStoragePaths.GetMessagePath(_configuration, candidate.AccountId, candidate.FileId);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            return DocumentBuilder.Build(candidate.AccountId, candidate.FileId, path, candidate.Date, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogExtractionFailure(ex, candidate.FileId);
            return null;
        }
    }

    public void Write(SearchIndexStore store, IReadOnlyList<IndexDocument> documents)
    {
        if (documents.Count == 0)
        {
            return;
        }

        store.Begin();
        try
        {
            foreach (var document in documents)
            {
                store.Upsert(document);
            }

            store.Commit();
        }
        catch
        {
            store.Rollback();
            throw;
        }

        _indexed = store.DocumentCount();
    }

    private void LogExtractionFailure(Exception ex, Guid fileId)
    {
        lock (_logLock)
        {
            var now = DateTime.UtcNow;
            if (now - _failureWindowStartUtc > TimeSpan.FromMinutes(5))
            {
                if (_suppressedFailures > 0)
                {
                    Logger.Warning("Advanced Search could not read {Count} more MIME files in the last 5 minutes.", _suppressedFailures);
                }

                _failureWindowStartUtc = now;
                _suppressedFailures = 0;
                Logger.Warning(ex, "Advanced Search could not read the MIME file {FileId}; it is left out of the index.", fileId);
            }
            else
            {
                _suppressedFailures++;
            }
        }
    }

    /// <summary>
    /// Indexes everything on disk now, in the calling thread, extracting on several threads and writing on one. For
    /// tools and measurements; the app uses the paced background run.
    /// </summary>
    public (int Indexed, int Failed, TimeSpan Elapsed) RebuildNow(int parallelism, bool deleteFirst, Action<int, int>? progress = null)
    {
        var watch = Stopwatch.StartNew();
        CloseReadConnection();
        if (deleteFirst)
        {
            SearchIndexStore.DeleteFiles(IndexPath);
        }

        using var store = SearchIndexStore.OpenForWrite(IndexPath);
        var plan = PlanBackfill(store);
        var failed = 0;
        var written = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism) };
        using var queue = new BlockingCollection<IndexDocument>(boundedCapacity: 256);
        var producer = Task.Run(() =>
        {
            try
            {
                Parallel.ForEach(plan, options, candidate =>
                {
                    if (Extract(candidate) is { } document)
                    {
                        queue.Add(document);
                    }
                    else
                    {
                        Interlocked.Increment(ref failed);
                    }
                });
            }
            finally
            {
                queue.CompleteAdding();
            }
        });

        var batch = new List<IndexDocument>(WriteBatch * 4);
        foreach (var document in queue.GetConsumingEnumerable())
        {
            batch.Add(document);
            if (batch.Count >= WriteBatch * 4)
            {
                Write(store, batch);
                written += batch.Count;
                batch.Clear();
                progress?.Invoke(written, plan.Count);
            }
        }

        Write(store, batch);
        written += batch.Count;
        producer.GetAwaiter().GetResult();
        store.Optimize();
        store.Checkpoint();
        _backfillRemaining = 0;
        progress?.Invoke(written, plan.Count);
        return (written, failed, watch.Elapsed);
    }

    // ---- search ------------------------------------------------------------------------------

    public AdvancedSearchQuery Parse(string text)
    {
        try
        {
            lock (_readLock)
            {
                var db = ReadConnection();
                var parsed = _parser.Parse(text ?? "", db is null ? null : new IndexSearcher(db), DateTimeOffset.Now);
                return new AdvancedSearchQuery(parsed.Text, parsed.Chips);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Advanced Search could not read the query.");
            return new AdvancedSearchQuery(text ?? "", []);
        }
    }

    public Task<AdvancedSearchResult> SearchAsync(AdvancedSearchRequest request, CancellationToken cancellationToken = default)
    {
        if (!_enabled)
        {
            return Task.FromResult(AdvancedSearchResult.Of(AdvancedSearchResultStatus.Disabled, AdvancedSearchQuery.Empty));
        }

        return Task.Run(() => Search(request, cancellationToken), cancellationToken);
    }

    /// <summary>The search itself, synchronous; never throws except for cancellation.</summary>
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
                var db = ReadConnection();
                if (db is null)
                {
                    return AdvancedSearchResult.Of(AdvancedSearchResultStatus.Unavailable, display);
                }

                using var interrupt = timeout.Token.Register(static state => ((SqliteDb)state!).Interrupt(), db);
                var searcher = new IndexSearcher(db);
                var parsed = _parser.Parse(request.Query ?? "", searcher, DateTimeOffset.Now);
                display = new AdvancedSearchQuery(parsed.Text, parsed.Chips);
                if (parsed.IsEmpty)
                {
                    return AdvancedSearchResult.Of(AdvancedSearchResultStatus.EmptyQuery, display);
                }

                candidates = searcher.Search(parsed, DateTimeOffset.Now);
            }

            timeout.Token.ThrowIfCancellationRequested();
            var hits = Resolve(candidates, request);
            return new AdvancedSearchResult(AdvancedSearchResultStatus.Ok, display, hits, watch.Elapsed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Advanced Search failed; the regular search is used.");
            if (ex is SqliteException { IsCorruption: true })
            {
                CloseReadConnection();
                _sweepPending = true;
            }

            return new AdvancedSearchResult(AdvancedSearchResultStatus.Failed, display, [], watch.Elapsed);
        }
    }

    // Folder, read state and identity are read live from the main database: only the copies in the requested folders count.
    private List<AdvancedSearchHit> Resolve(List<SearchCandidate> candidates, AdvancedSearchRequest request)
    {
        var hits = new List<AdvancedSearchHit>(Math.Min(request.MaxResults, candidates.Count));
        const int Page = 400;
        for (var offset = 0; offset < candidates.Count && hits.Count < request.MaxResults; offset += Page)
        {
            var page = candidates.GetRange(offset, Math.Min(Page, candidates.Count - offset));
            var copies = _mainDatabase.ResolveCopies(page.Select(c => (c.AccountId, c.FileId)).ToList(), request.FolderIds);
            foreach (var candidate in page)
            {
                if (copies.TryGetValue((candidate.AccountId, candidate.FileId), out var list) && list.Count > 0)
                {
                    hits.Add(new AdvancedSearchHit(candidate.AccountId, candidate.FileId, list.Select(c => c.UniqueId).ToList(), candidate.Score));
                    if (hits.Count >= request.MaxResults)
                    {
                        break;
                    }
                }
            }
        }

        return hits;
    }

    private SqliteDb? ReadConnection()
    {
        if (_readDb is not null)
        {
            return _readDb;
        }

        if (!File.Exists(IndexPath))
        {
            return null;
        }

        _readDb = SearchIndexStore.OpenForRead(IndexPath);
        return _readDb;
    }

    private void CloseReadConnection()
    {
        lock (_readLock)
        {
            _readDb?.Dispose();
            _readDb = null;
        }
    }

    private void RaiseStatusChanged()
    {
        try
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "An Advanced Search status listener failed.");
        }
    }

    public void Dispose()
    {
        _stopping = true;
        _signal.Set();
        _worker?.Join(TimeSpan.FromSeconds(5));
        _quietTimer?.Dispose();
        CloseReadConnection();
        _messenger?.UnregisterAll(this);
    }
}
