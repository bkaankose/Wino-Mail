using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.MimeStorage;
using Wino.Mail.Search.Querying;
using Wino.Mail.Search.Storage;

namespace Wino.Mail.Search.Indexing;

/// <summary>
/// The indexing side of the search index: one low-priority thread that owns the index file while it runs. New MIME is
/// queued per account, as <c>MailIntelligenceCoordinator</c> queues synchronized mail, and the queue is drained after
/// the account's synchronization or after a quiet moment, for MIME saved outside one. It also applies deletes, sweeps
/// and backfills the index, rebuilds a damaged one and deletes the index file. Indexing logs a failure and moves on.
/// </summary>
internal sealed class SearchIndexWorker : IDisposable
{
    private const int WriteBatch = 50;
    private static readonly TimeSpan QuietDrainDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaxDrainDelay = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LaunchSweepDelay = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan IdleWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FailureBackoff = TimeSpan.FromMinutes(5);

    // Logged under the service's name, which existing log filters use.
    private static readonly ILogger Logger = Log.ForContext<AdvancedSearchService>();

    private readonly IApplicationConfiguration _configuration;
    private readonly IMainDatabaseMailReader _mainDatabase;
    private readonly SearchQueryEngine _query;
    private readonly Lazy<IAccountTraitsResolver?> _traitsResolver;
    private readonly ConcurrentDictionary<Guid, MailProviderTraits> _accountTraits = new();

    // Per account: MIME files stored and not yet written, each with the stamp of its latest save. Queues are never
    // removed, so a save cannot land in a queue the worker already dropped, and an entry is removed only after it is
    // written and only when no newer save of the same file came in meanwhile.
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, long>> _storedQueues = new();
    private readonly ConcurrentDictionary<Guid, byte> _readyAccounts = new();
    private readonly ConcurrentQueue<(Guid Account, Guid? File)> _deletes = new();
    private readonly ConcurrentQueue<TaskCompletionSource> _deleteDataRequests = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Lock _logLock = new();
    private readonly Lock _workerLock = new();
    private readonly Timer _quietTimer;
    private readonly DateTime _sweepNotBeforeUtc;

    private Thread? _worker;
    private long _storeStamp;
    private long _firstPendingTicks;
    private volatile bool _stopping;
    private volatile bool _mainDatabaseReady;
    private volatile bool _sweepPending = true;
    private volatile bool _rebuildRequested;
    private volatile bool _rebuilding;
    private volatile bool _indexing;
    private volatile int _indexed;
    private volatile int _backfillRemaining;
    private volatile string? _lastError;
    private DateTime _failedUntilUtc;
    private int _readFailures;
    private bool _planRefreshes;
    private int _readFailuresAtPlan;
    private int _suppressedFailures;
    private DateTime _failureWindowStartUtc;

    public SearchIndexWorker(string indexPath, IApplicationConfiguration configuration, IMainDatabaseMailReader mainDatabase, SearchQueryEngine query, Func<IAccountTraitsResolver?> traitsResolver)
    {
        IndexPath = indexPath;
        _configuration = configuration;
        _mainDatabase = mainDatabase;
        _query = query;
        // Resolved on first use: the resolver reaches the account service, which reaches the MIME store, which needs this service.
        _traitsResolver = new Lazy<IAccountTraitsResolver?>(traitsResolver, LazyThreadSafetyMode.PublicationOnly);
        _quietTimer = new Timer(static state => (state as SearchIndexWorker)?.OnQuietTimer(), this, Timeout.Infinite, Timeout.Infinite);
        _sweepNotBeforeUtc = DateTime.UtcNow + LaunchSweepDelay;
    }

    public string IndexPath { get; }

    /// <summary>Pause after each batch of the background run, as a share of the time the batch took. 1 halves the speed; 0 for tools that rebuild in the foreground.</summary>
    public double Pacing { get; set; } = 1.0;

    public bool IsIndexing => _indexing;

    public int IndexedCount => _indexed;

    public int PendingCount => _backfillRemaining + _storedQueues.Values.Sum(q => q.Count);

    /// <summary>A rebuild (the user's, or of a damaged index) waits, or its index is not built again yet.</summary>
    public bool IsRebuilding => _rebuildRequested || _rebuilding;

    public string? LastError => _lastError;

    /// <summary>Starts the worker and lets it read the main database. Call only once the main database is ready.</summary>
    public void Start()
    {
        _mainDatabaseReady = true;
        EnsureWorker();
        _signal.Set();
    }

    /// <summary>Deletes the index file and builds it again from the MIME on disk: after a search found it damaged, or on the user's request on the Storage page.</summary>
    public void RequestRebuild()
    {
        _rebuildRequested = true;
        EnsureWorker();
        _signal.Set();
    }

    public void ForgetAccount(Guid accountId) => _accountTraits.TryRemove(accountId, out _);

    public async Task DeleteDataAsync(CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // The worker owns the index file while it runs, so it deletes the file between batches. Without a worker the
        // check and the delete share the worker lock, so no worker can start and open the file in between.
        lock (_workerLock)
        {
            _deleteDataRequests.Enqueue(done);
            if (_worker is not null)
            {
                _signal.Set();
            }
            else
            {
                SearchIndexStore? none = null;
                HandleDeleteDataRequests(ref none);
            }
        }

        await done.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public void MimeStored(Guid accountId, Guid fileId)
    {
        var queue = _storedQueues.GetOrAdd(accountId, static _ => new ConcurrentDictionary<Guid, long>());
        queue[fileId] = Interlocked.Increment(ref _storeStamp);
        Interlocked.CompareExchange(ref _firstPendingTicks, DateTime.UtcNow.Ticks, 0);
        ScheduleQuietDrain();
    }

    public void MimeDeleted(Guid accountId, Guid fileId)
    {
        if (_storedQueues.TryGetValue(accountId, out var queue))
        {
            queue.TryRemove(fileId, out _);
        }

        _deletes.Enqueue((accountId, fileId));
        EnsureWorker();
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
        if (_storedQueues.TryGetValue(accountId, out var queue))
        {
            queue.Clear();
        }

        _deletes.Enqueue((accountId, null));
        EnsureWorker();
        _signal.Set();
    }

    public void OnSynchronizationCompleted(Guid accountId)
    {
        _mainDatabaseReady = true;
        if (_storedQueues.TryGetValue(accountId, out var queue) && !queue.IsEmpty)
        {
            _readyAccounts[accountId] = 0;
        }

        EnsureWorker();
        _signal.Set();
    }

    // The drain waits for a quiet moment after the last save, but never longer than MaxDrainDelay after the first
    // pending one, so a steady stream of saves outside a synchronization is still indexed.
    private void ScheduleQuietDrain()
    {
        var first = Interlocked.Read(ref _firstPendingTicks);
        var waited = first == 0 ? TimeSpan.Zero : DateTime.UtcNow - new DateTime(first, DateTimeKind.Utc);
        var due = MaxDrainDelay - waited;
        if (due > QuietDrainDelay)
        {
            due = QuietDrainDelay;
        }

        if (due < TimeSpan.Zero)
        {
            due = TimeSpan.Zero;
        }

        try
        {
            _quietTimer.Change(due, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void OnQuietTimer()
    {
        Interlocked.Exchange(ref _firstPendingTicks, 0);
        foreach (var (account, queue) in _storedQueues)
        {
            if (!queue.IsEmpty)
            {
                _readyAccounts[account] = 0;
            }
        }

        EnsureWorker();
        _signal.Set();
    }

    private void EnsureWorker()
    {
        if (_stopping)
        {
            return;
        }

        lock (_workerLock)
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
    }

    private void WorkerLoop()
    {
        SearchIndexStore? store = null;
        List<StoredMailFile>? backfill = null;
        var backfillPosition = 0;
        try
        {
            while (!_stopping)
            {
                var hasWork = false;
                var wait = IdleWait;
                try
                {
                    if (HandleDeleteDataRequests(ref store))
                    {
                        backfill = null;
                    }

                    if (DateTime.UtcNow < _failedUntilUtc)
                    {
                        _signal.WaitOne(IdleWait);
                        continue;
                    }

                    if (store is null)
                    {
                        store = SearchIndexStore.OpenForWrite(IndexPath);
                        _indexed = store.DocumentCount();
                    }

                    hasWork |= ApplyDeletes(store);
                    hasWork |= IndexNextQueuedBatch(store);
                    if (!hasWork && _mainDatabaseReady)
                    {
                        var sweepIn = _sweepNotBeforeUtc - DateTime.UtcNow;
                        if (sweepIn > TimeSpan.Zero)
                        {
                            wait = sweepIn < IdleWait ? sweepIn : IdleWait;
                        }
                        else
                        {
                            if (_sweepPending || backfill is null)
                            {
                                var sweep = _sweepPending;
                                _sweepPending = false;
                                backfill = SweepAndPlan(store, sweep);
                                backfillPosition = 0;
                            }

                            if (backfillPosition < backfill.Count)
                            {
                                hasWork = true;
                                _indexing = true;
                                var watch = Stopwatch.StartNew();
                                var take = Math.Min(WriteBatch, backfill.Count - backfillPosition);
                                if (IndexBatch(store, backfill.GetRange(backfillPosition, take)))
                                {
                                    backfillPosition += take;
                                }

                                _backfillRemaining = backfill.Count - backfillPosition;
                                Pace(watch);

                                if (backfillPosition >= backfill.Count)
                                {
                                    FinishRefresh(store);
                                    store.Optimize();
                                    store.Checkpoint();
                                    _rebuilding = false;
                                    Logger.Information("Advanced Search indexed the MIME on this device: {Count} messages.", _indexed);
                                }
                            }
                            else
                            {
                                FinishRefresh(store);
                                _rebuilding = false;
                            }
                        }
                    }

                    if (!hasWork)
                    {
                        _indexing = false;
                    }
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    _indexing = false;
                    Logger.Warning(ex, "Advanced Search indexing stopped; it tries again in {Minutes} minutes.", FailureBackoff.TotalMinutes);
                    try
                    {
                        store?.Dispose();
                    }
                    catch (Exception)
                    {
                    }

                    store = null;
                    backfill = null;
                    if (SearchIndexStore.IsUnusable(ex) && DeleteIndexFiles() is null)
                    {
                        Logger.Information("Advanced Search deleted its damaged index and builds it again.");
                        _indexed = 0;
                        _failedUntilUtc = DateTime.MinValue;
                    }
                    else
                    {
                        _failedUntilUtc = DateTime.UtcNow + FailureBackoff;
                    }
                }

                if (!hasWork)
                {
                    _signal.WaitOne(wait);
                }
            }
        }
        finally
        {
            store?.Dispose();
            store = null;
            lock (_workerLock)
            {
                if (_worker == Thread.CurrentThread)
                {
                    _worker = null;
                }

                // Requests queued before the worker let go are answered here; later ones are handled by their caller.
                HandleDeleteDataRequests(ref store);
            }
        }
    }

    private void Pace(Stopwatch watch)
    {
        if (Pacing > 0)
        {
            _signal.WaitOne(TimeSpan.FromMilliseconds(Math.Min(2000, watch.Elapsed.TotalMilliseconds * Pacing)));
        }
    }

    private bool HandleDeleteDataRequests(ref SearchIndexStore? store)
    {
        if (_deleteDataRequests.IsEmpty && !_rebuildRequested)
        {
            return false;
        }

        // Set before the request is cleared, so IsRebuilding never reads false until the new index is built.
        if (_rebuildRequested)
        {
            _rebuilding = true;
            Logger.Information("Advanced Search deletes its index and builds it again from the MIME on this device.");
        }

        _rebuildRequested = false;
        store?.Dispose();
        store = null;
        var deleteFailure = DeleteIndexFiles();
        _indexed = 0;
        _backfillRemaining = 0;
        _lastError = deleteFailure?.Message;
        while (_deleteDataRequests.TryDequeue(out var request))
        {
            if (deleteFailure is null)
            {
                request.TrySetResult();
            }
            else
            {
                request.TrySetException(deleteFailure);
            }
        }

        return true;
    }

    // The search connection is closed and the files deleted under the read lock, so no search can open the file again
    // in between (Windows refuses to delete a file SQLite holds open).
    private Exception? DeleteIndexFiles() => _query.WithReadConnectionClosed(() =>
    {
        try
        {
            SearchIndexStore.DeleteFiles(IndexPath);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warning(ex, "Could not delete the Advanced Search index.");
            return ex;
        }
    });

    /// <summary>
    /// Reads the main database's messages once. With <paramref name="sweep"/>, first removes entries and failure records
    /// whose account or mail is gone. Returns the MIME on disk that the index has neither written nor failed on with the
    /// current extraction version, newest first. When the index was written with an older version, it also returns the
    /// indexed mail whose MIME is on disk, so the pass writes those entries again in place; entries of mail whose MIME
    /// is not on disk are kept. Missing MIME is never downloaded here.
    /// </summary>
    private List<StoredMailFile> SweepAndPlan(SearchIndexStore store, bool sweep)
    {
        if (!_mainDatabase.DatabaseExists)
        {
            return [];
        }

        var watch = Stopwatch.StartNew();
        var messages = _mainDatabase.ListMailFiles();
        var onDisk = MimeFilesOnDisk();

        if (sweep)
        {
            var accounts = _mainDatabase.ListAccountIds();
            var known = new HashSet<(Guid, Guid)>(messages.Select(m => (m.AccountId, m.FileId)));
            var removed = 0;
            store.Begin();
            try
            {
                // An entry whose MIME file is gone stays: the mail is still listed (the user deleted its downloaded
                // content on the Storage page), so it stays findable until the mail or the account is removed.
                foreach (var (id, account, file) in store.AllDocuments())
                {
                    if (!accounts.Contains(account) || !known.Contains((account, file)))
                    {
                        store.DeleteById(id);
                        removed++;
                    }
                }

                store.PruneFailed((account, file) => accounts.Contains(account) && known.Contains((account, file)) && onDisk.Contains((account, file)));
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

        var refresh = !store.IsCurrent;
        var indexed = refresh ? new HashSet<(Guid, Guid)>() : store.IndexedKeys();
        var failed = store.FailedKeys();
        var plan = messages
            .Where(m => onDisk.Contains((m.AccountId, m.FileId)) && !indexed.Contains((m.AccountId, m.FileId)) && !failed.Contains((m.AccountId, m.FileId)))
            .ToList();
        _planRefreshes = refresh;
        _readFailuresAtPlan = Volatile.Read(ref _readFailures);
        if (refresh)
        {
            Logger.Information("Advanced Search refreshes its index for version {Version} in place: {Count} messages on disk.", SearchIndexStore.Version, plan.Count);
        }

        _backfillRemaining = plan.Count;
        return plan;
    }

    /// <summary>
    /// After a pass that refreshed an older index, records the new version, unless a MIME file could not be read
    /// (locked or an I/O error): then the next launch plans the refresh again.
    /// </summary>
    private void FinishRefresh(SearchIndexStore store)
    {
        if (!_planRefreshes)
        {
            return;
        }

        _planRefreshes = false;
        if (Volatile.Read(ref _readFailures) == _readFailuresAtPlan)
        {
            store.MarkCurrent();
        }
    }

    private HashSet<(Guid, Guid)> MimeFilesOnDisk()
    {
        var onDisk = new HashSet<(Guid, Guid)>();
        var root = _configuration.MimeStorageFolderPath;
        if (!Directory.Exists(root))
        {
            return onDisk;
        }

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

        return onDisk;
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
        return true;
    }

    // One batch of one ready account's queue per call, paced like the backfill.
    private bool IndexNextQueuedBatch(SearchIndexStore store)
    {
        foreach (var account in _readyAccounts.Keys)
        {
            if (!_storedQueues.TryGetValue(account, out var queue) || queue.IsEmpty)
            {
                _readyAccounts.TryRemove(account, out _);
                continue;
            }

            var entries = queue.Take(WriteBatch).ToList();
            if (entries.Count == 0)
            {
                _readyAccounts.TryRemove(account, out _);
                continue;
            }

            _indexing = true;
            var watch = Stopwatch.StartNew();
            var candidates = entries.Select(e => new StoredMailFile(account, e.Key, DateTimeOffset.UtcNow)).ToList();
            if (IndexBatch(store, candidates))
            {
                foreach (var entry in entries)
                {
                    queue.TryRemove(entry);
                }
            }

            if (queue.IsEmpty)
            {
                _readyAccounts.TryRemove(account, out _);
            }

            Pace(watch);
            return true;
        }

        return false;
    }

    /// <summary>Extracts and writes one batch; false when the service stopped before the batch was written.</summary>
    private bool IndexBatch(SearchIndexStore store, IReadOnlyList<StoredMailFile> batch)
    {
        var documents = new List<IndexDocument>(batch.Count);
        var failed = new List<StoredMailFile>();
        foreach (var candidate in batch)
        {
            if (_stopping)
            {
                return false;
            }

            var document = TryExtract(candidate, out var extractionFailed);
            if (document is not null)
            {
                documents.Add(document);
            }
            else if (extractionFailed)
            {
                failed.Add(candidate);
            }
        }

        Write(store, documents, failed);
        return true;
    }

    /// <summary>Reads one MIME file into a document; null when it is gone or Tuval could not read it.</summary>
    public IndexDocument? Extract(StoredMailFile candidate) => TryExtract(candidate, out _);

    private IndexDocument? TryExtract(StoredMailFile candidate, out bool failed)
    {
        failed = false;
        var path = MimeStoragePaths.GetMessagePath(_configuration, candidate.AccountId, candidate.FileId);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            return DocumentBuilder.Build(candidate.AccountId, candidate.FileId, path, candidate.Date, TraitsOf(candidate.AccountId), CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failed = ex is not IOException;
            if (!failed)
            {
                Interlocked.Increment(ref _readFailures);
            }

            LogExtractionFailure(ex, candidate.FileId);
            return null;
        }
    }

    // Without the account's traits no Authentication-Results field is trusted. A failed lookup is not remembered, so the
    // next message of the account asks again.
    private MailProviderTraits TraitsOf(Guid accountId)
    {
        if (_accountTraits.TryGetValue(accountId, out var known))
        {
            return known;
        }

        try
        {
            if (_traitsResolver.Value is not { } resolver)
            {
                return MailProviderTraits.None;
            }

            var traits = resolver.GetTraitsAsync(accountId).GetAwaiter().GetResult();
            if (traits is null)
            {
                return MailProviderTraits.None;
            }

            _accountTraits[accountId] = traits;
            return traits;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Advanced Search could not read the provider of account {AccountId}; its sender verification is not stored.", accountId);
            return MailProviderTraits.None;
        }
    }

    public void Write(SearchIndexStore store, IReadOnlyList<IndexDocument> documents) => Write(store, documents, Array.Empty<StoredMailFile>());

    private void Write(SearchIndexStore store, IReadOnlyList<IndexDocument> documents, IReadOnlyList<StoredMailFile> failed)
    {
        if (documents.Count == 0 && failed.Count == 0)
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

            foreach (var candidate in failed)
            {
                store.MarkFailed(candidate.AccountId, candidate.FileId);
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
                Logger.Warning(ex, "Advanced Search could not read the MIME file {FileId}; it is left out of the index until the extraction changes.", fileId);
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
        _query.CloseReadConnection();
        if (deleteFirst)
        {
            SearchIndexStore.DeleteFiles(IndexPath);
        }

        using var store = SearchIndexStore.OpenForWrite(IndexPath);
        var plan = SweepAndPlan(store, sweep: false);
        var failures = new ConcurrentBag<StoredMailFile>();
        var written = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism) };
        using var queue = new BlockingCollection<IndexDocument>(boundedCapacity: 256);
        var producer = Task.Run(() =>
        {
            try
            {
                Parallel.ForEach(plan, options, candidate =>
                {
                    var document = TryExtract(candidate, out var extractionFailed);
                    if (document is not null)
                    {
                        queue.Add(document);
                    }
                    else if (extractionFailed)
                    {
                        failures.Add(candidate);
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

        producer.GetAwaiter().GetResult();
        Write(store, batch, failures.ToList());
        written += batch.Count;
        FinishRefresh(store);
        store.Optimize();
        store.Checkpoint();
        _backfillRemaining = 0;
        progress?.Invoke(written, plan.Count);
        return (written, failures.Count, watch.Elapsed);
    }

    public void Dispose()
    {
        _stopping = true;
        _signal.Set();
        Thread? worker;
        lock (_workerLock)
        {
            worker = _worker;
        }

        worker?.Join(TimeSpan.FromSeconds(5));
        _quietTimer.Dispose();
    }
}
