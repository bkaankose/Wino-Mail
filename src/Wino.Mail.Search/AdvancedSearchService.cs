using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Mail.Search.Indexing;
using Wino.Mail.Search.Querying;
using Wino.Mail.Search.Storage;

namespace Wino.Mail.Search;

/// <summary>
/// Full-content search: the switch, the contracts the app uses and the wiring between the indexing worker
/// (<see cref="SearchIndexWorker"/>) and the query side (<see cref="SearchQueryEngine"/>), which share the index file.
/// The switch (<see cref="IPreferencesService.IsFullContentSearchEnabled"/>) decides whether the search box uses the
/// index and whether anything is indexed; deletions are applied either way, and turning it off deletes nothing.
/// Every failure is caught below: indexing logs and moves on, search returns a status and the caller keeps today's search.
/// </summary>
public sealed class AdvancedSearchService : IAdvancedSearchService, IAdvancedSearchIndexNotifier, IMailFactsReader, IStartupInitializer, IDisposable
{
    private static readonly ILogger Logger = Log.ForContext<AdvancedSearchService>();

    private readonly IPreferencesService _preferences;
    private readonly IMainDatabaseMailReader _mainDatabase;
    private readonly IMessenger? _messenger;
    private readonly SearchQueryEngine _query;
    private readonly SearchIndexWorker _worker;

    private volatile bool _searchEnabled;

    public AdvancedSearchService(IApplicationConfiguration configuration, IPreferencesService preferences, IMainDatabaseMailReader mainDatabase, IMessenger? messenger = null, Func<IAccountTraitsResolver?>? traitsResolver = null)
    {
        _preferences = preferences;
        _mainDatabase = mainDatabase;
        _messenger = messenger;
        IndexPath = Path.Combine(configuration.ApplicationDataFolderPath, IndexSchema.FileName);
        _query = new SearchQueryEngine(IndexPath, mainDatabase, () => _worker.RequestRebuild());
        _worker = new SearchIndexWorker(IndexPath, configuration, mainDatabase, _query, traitsResolver ?? (static () => null), RaiseStatusChanged);
    }

    public string IndexPath { get; }

    /// <summary>Pause after each batch of the background run, as a share of the time the batch took. 1 halves the speed; 0 for tools that rebuild in the foreground.</summary>
    public double Pacing
    {
        get => _worker.Pacing;
        set => _worker.Pacing = value;
    }

    public bool IsEnabled => _searchEnabled;

    public event EventHandler? StatusChanged;

    // Runs before the database startup step: it only reads the switch and subscribes. The worker starts later, and
    // it reads the main database only after something that happens once the database is ready (a finished
    // synchronization, a search, the settings page) or an explicit StartIndexing.
    public Task InitializeAsync()
    {
        try
        {
            _searchEnabled = _preferences.IsFullContentSearchEnabled;
            _worker.SetIndexingEnabled(_searchEnabled);
            if (_messenger is not null)
            {
                _messenger.Register<AccountSynchronizationCompleted>(this, static (recipient, message) =>
                    ((AdvancedSearchService)recipient)._worker.OnSynchronizationCompleted(message.AccountId));
                _messenger.Register<AccountRemovedMessage>(this, static (recipient, message) =>
                {
                    if (message.Account is { } account)
                    {
                        ((AdvancedSearchService)recipient).OnAccountRemoved(account.Id);
                    }
                });
                _messenger.Register<PreferenceChangedMessage>(this, static (recipient, message) =>
                {
                    if (message.PropertyName == nameof(IPreferencesService.IsFullContentSearchEnabled))
                    {
                        var service = (AdvancedSearchService)recipient;
                        service.Apply(service._preferences.IsFullContentSearchEnabled);
                    }
                });
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "The search index could not start; search continues without it.");
        }

        return Task.CompletedTask;
    }

    // The account's entries go with it. The search database itself is deleted only when no account is left; the
    // message comes after the account is gone from the main database.
    private void OnAccountRemoved(Guid accountId)
    {
        _worker.ForgetAccount(accountId);
        _worker.AccountMimeDeleted(accountId);
        _ = Task.Run(async () =>
        {
            try
            {
                if (!_mainDatabase.DatabaseExists || _mainDatabase.ListAccountIds().Count > 0)
                {
                    return;
                }

                await _worker.DeleteDataAsync(CancellationToken.None).ConfigureAwait(false);
                Logger.Information("The last account was removed; the search index was deleted.");
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Could not delete the search index after the last account was removed.");
            }
        });
    }

    private void Apply(bool enabled)
    {
        var changed = _searchEnabled != enabled;
        _searchEnabled = enabled;
        _worker.SetIndexingEnabled(enabled);
        if (changed)
        {
            Logger.Information("Full-content search turned {State}.", enabled ? "on" : "off");
            RaiseStatusChanged();
        }
    }

    /// <summary>Starts the indexing worker and lets it read the main database. Call only once the main database is ready.</summary>
    public void StartIndexing() => _worker.Start();

    public Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_preferences.IsFullContentSearchEnabled != enabled)
            {
                _preferences.IsFullContentSearchEnabled = enabled;
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not store the search switch.");
        }

        Apply(enabled);
        StartIndexing();
        return Task.CompletedTask;
    }

    public Task<AdvancedSearchStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        StartIndexing();
        return Task.FromResult(new AdvancedSearchStatus(_searchEnabled, _searchEnabled && _worker.IsCatchingUp));
    }

    /// <summary>Deletes the index file. For tools; the app deletes it only when the last account is removed.</summary>
    public Task DeleteLocalDataAsync(CancellationToken cancellationToken = default) => _worker.DeleteDataAsync(cancellationToken);

    public void MimeStored(Guid accountId, Guid fileId) => _worker.MimeStored(accountId, fileId);

    public void MimeDeleted(Guid accountId, Guid fileId) => _worker.MimeDeleted(accountId, fileId);

    public void MimeDeleted(Guid accountId, IReadOnlyCollection<Guid> fileIds) => _worker.MimeDeleted(accountId, fileIds);

    public void AccountMimeDeleted(Guid accountId) => _worker.AccountMimeDeleted(accountId);

    /// <summary>Reads one MIME file into a document; null when it is gone or Tuval could not read it.</summary>
    public IndexDocument? Extract(StoredMailFile candidate) => _worker.Extract(candidate);

    public void Write(SearchIndexStore store, IReadOnlyList<IndexDocument> documents) => _worker.Write(store, documents);

    /// <summary>
    /// Indexes everything on disk now, in the calling thread, extracting on several threads and writing on one. For
    /// tools and measurements; the app uses the paced background run.
    /// </summary>
    public (int Indexed, int Failed, TimeSpan Elapsed) RebuildNow(int parallelism, bool deleteFirst, Action<int, int>? progress = null)
        => _worker.RebuildNow(parallelism, deleteFirst, progress);

    public AdvancedSearchQuery Parse(string text) => _query.Parse(text);

    public Task<AdvancedSearchResult> SearchAsync(AdvancedSearchRequest request, CancellationToken cancellationToken = default)
    {
        if (!_searchEnabled)
        {
            return Task.FromResult(AdvancedSearchResult.Of(AdvancedSearchResultStatus.Disabled, AdvancedSearchQuery.Empty));
        }

        StartIndexing();
        return Task.Run(() => Search(request, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// The search itself, synchronous; never throws except for the caller's cancellation. A search that runs past its
    /// timeout is interrupted and returns <see cref="AdvancedSearchResultStatus.Cancelled"/>.
    /// </summary>
    public AdvancedSearchResult Search(AdvancedSearchRequest request, CancellationToken cancellationToken = default) => _query.Search(request, cancellationToken);

    public Task<IReadOnlyList<MailFacts>> GetAsync(Guid accountId, IReadOnlyList<Guid> fileIds, CancellationToken cancellationToken = default)
        => _query.ReadFactsAsync(accountId, fileIds, cancellationToken);

    private void RaiseStatusChanged()
    {
        try
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "A search index status listener failed.");
        }
    }

    public void Dispose()
    {
        _worker.Dispose();
        _query.Dispose();
        _messenger?.UnregisterAll(this);
    }
}
