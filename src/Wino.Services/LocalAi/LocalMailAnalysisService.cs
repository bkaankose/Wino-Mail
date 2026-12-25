#nullable enable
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
using Wino.AI;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.MimeStorage;
using Wino.Mail.Contracts.Content;
using Wino.Services.ContentProcessing;
using Wino.Services.Interfaces;
using Wino.Services.Logging;

namespace Wino.Services.LocalAi;

/// <summary>
/// Analyses every stored MIME once with the on-device model. Saved mail is queued and drained in batches; a catch-up
/// sweep covers MIME that was on disk before (and after a model or database change); the reader asks for one mail and
/// gets the stored result. A missing row is the "not analysed" marker, so nothing here keeps state of its own on disk.
/// The model does not classify: it stores spans, signals and the one-time code only. Labels come from Wino Intelligence,
/// so mail it is going to classify gets no local row besides its insights.
/// </summary>
public sealed class LocalMailAnalysisService : ILocalMailAnalysisService, IStartupInitializer, IDisposable
{
    private const int BatchSize = 16;
    private const int SweepPageSize = 200;
    private static readonly TimeSpan QuietDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaxQueueDelay = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SweepStartDelay = TimeSpan.FromMinutes(3);

    private readonly ILocalAiService _localAi;
    private readonly ILocalAiAvailability _availability;
    private readonly IMailIntelligenceStore _store;
    private readonly IMimeFileService _mimeFiles;
    private readonly IDatabaseService _database;
    private readonly IAccountService _accounts;
    private readonly IApplicationConfiguration _configuration;
    private readonly IPlatformCapabilities _capabilities;
    private readonly IMailIntelligenceCoordinator _intelligence;
    private readonly IMessenger _messenger;
    private readonly MailContentProcessor _contentProcessor = new();
    private readonly ILogger _logger = Log.ForContext<LocalMailAnalysisService>();
    private readonly ThrottledLog _failureLog = new(TimeSpan.FromMinutes(5));
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _batchGate = new(1, 1);
    private readonly Lock _gate = new();
    private readonly List<(Guid AccountId, Guid FileId)> _queue = [];
    private readonly HashSet<(Guid AccountId, Guid FileId)> _queued = [];
    private readonly ConcurrentDictionary<(Guid AccountId, Guid FileId), Task<TextAnalysis?>> _onDemand = new();
    private readonly HashSet<Guid> _missedAccounts = [];
    private readonly ConcurrentDictionary<Guid, string> _coverageKeys = new();

    private Task? _worker;
    private Task? _sweep;
    private bool _sweepAgain;
    private DateTime _firstQueuedUtc;
    private DateTime _lastQueuedUtc;
    private bool _wasAvailable;

    public LocalMailAnalysisService(
        ILocalAiService localAi,
        ILocalAiAvailability availability,
        IMailIntelligenceStore store,
        IMimeFileService mimeFiles,
        IDatabaseService database,
        IAccountService accounts,
        IApplicationConfiguration configuration,
        IPlatformCapabilities capabilities,
        IMailIntelligenceCoordinator intelligence,
        IMessenger messenger)
    {
        _localAi = localAi;
        _availability = availability;
        _store = store;
        _mimeFiles = mimeFiles;
        _database = database;
        _accounts = accounts;
        _configuration = configuration;
        _capabilities = capabilities;
        _intelligence = intelligence;
        _messenger = messenger;
    }

    /// <summary>
    /// The model pack the results are stored for, and after "+" the version of what is stored per mail; a different
    /// value is analysed again once. Storage 2 keeps the one-time code with the verdict.
    /// </summary>
    public static string PackVersion => WinoAiOptions.BundledNluVersion + "+2";

    // Only where the MIME of all mail is downloaded (Windows, macOS, Linux). The phones analyse a mail when it is opened.
    private bool AnalysesStoredMail => _capabilities.LocalSearch;

    public Task InitializeAsync()
    {
        _wasAvailable = _availability.State == LocalAiState.Available;
        _availability.StateChanged += AvailabilityChanged;
        if (AnalysesStoredMail)
        {
            _messenger.Register<WinoIntelligenceEntitlementChanged>(this, static (recipient, message) =>
            {
                if (!message.Entitlement.CanConsumeQuota)
                    _ = ((LocalMailAnalysisService)recipient).CoverageEndedAsync(null);
            });
            _messenger.Register<IntelligenceVisibilityChanged>(this, static (recipient, message) =>
                _ = ((LocalMailAnalysisService)recipient).CoverageEndedAsync(message.LocalAccountId));
            _ = RememberCoverageAsync();
            _ = StartSweepLaterAsync();
        }

        return Task.CompletedTask;
    }

    public void MimeStored(Guid accountId, Guid fileId)
    {
        if (!AnalysesStoredMail || _lifetime.IsCancellationRequested)
            return;

        if (_availability.State != LocalAiState.Available)
        {
            MarkMissed(accountId);
            return;
        }

        lock (_gate)
        {
            var now = DateTime.UtcNow;
            if (_queue.Count == 0)
                _firstQueuedUtc = now;

            _lastQueuedUtc = now;
            if (_queued.Add((accountId, fileId)))
                _queue.Add((accountId, fileId));

            _worker ??= Task.Run(RunQueueAsync);
        }
    }

    public async ValueTask<TextAnalysis?> GetInsightsAsync(Guid accountId, Guid fileId, CancellationToken cancellationToken = default)
    {
        var task = _onDemand.GetOrAdd((accountId, fileId), key => LoadOrAnalyseAsync(key.AccountId, key.FileId));
        try
        {
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (task.IsCompleted)
                _onDemand.TryRemove(new KeyValuePair<(Guid, Guid), Task<TextAnalysis?>>((accountId, fileId), task));
        }
    }

    private async Task<TextAnalysis?> LoadOrAnalyseAsync(Guid accountId, Guid fileId)
    {
        try
        {
            var account = await _accounts.GetAccountAsync(accountId).ConfigureAwait(false);
            if (account is null)
                return null;

            var copies = await GetCopiesAsync(account.Id, account.ProviderType, new[] { fileId }).ConfigureAwait(false);
            if (copies.Count == 0)
                return null;

            var stored = await _store.GetLocalInsightsAsync(accountId, copies[0].RemoteMessageId).ConfigureAwait(false);
            if (stored is not null && stored.PackVersion == PackVersion)
            {
                if (stored.Json is null)
                    return TextAnalysis.Empty;

                if (TextAnalysisJson.Deserialize(stored.Json) is { } analysis)
                    return analysis;
            }

            if (await _availability.GetStateAsync().ConfigureAwait(false) != LocalAiState.Available)
                return null;

            var labelFree = await GetLabelFreeIdsAsync(accountId, copies, _lifetime.Token).ConfigureAwait(false);
            var results = await AnalyseAndStoreAsync(accountId, copies, labelFree, unloadWhenDone: false, _lifetime.Token).ConfigureAwait(false);
            return results.TryGetValue(fileId, out var result) ? result : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailure("insights", ex);
            return null;
        }
    }

    private async Task RunQueueAsync()
    {
        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                TimeSpan wait;
                lock (_gate)
                {
                    if (_queue.Count == 0)
                    {
                        _worker = null;
                        return;
                    }

                    var now = DateTime.UtcNow;
                    var due = _lastQueuedUtc + QuietDelay < _firstQueuedUtc + MaxQueueDelay ? _lastQueuedUtc + QuietDelay : _firstQueuedUtc + MaxQueueDelay;
                    wait = due - now;
                }

                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, _lifetime.Token).ConfigureAwait(false);
                    continue;
                }

                await DrainQueueAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogFailure("queue", ex);
            lock (_gate)
                _worker = null;
        }
    }

    /// <summary>Analyses everything queued, keeping the model loaded until the queue is empty.</summary>
    private async Task DrainQueueAsync()
    {
        while (!_lifetime.IsCancellationRequested)
        {
            List<(Guid AccountId, Guid FileId)> batch;
            bool last;
            lock (_gate)
            {
                if (_availability.State != LocalAiState.Available)
                {
                    // The sweep finds these mails once the AI Features are available again.
                    foreach (var missed in _queue.Select(static item => item.AccountId).Distinct().ToList())
                        MarkMissed(missed);

                    _queue.Clear();
                    _queued.Clear();
                    return;
                }

                var accountId = _queue.Count > 0 ? _queue[0].AccountId : Guid.Empty;
                batch = _queue.Where(item => item.AccountId == accountId).Take(BatchSize).ToList();
                foreach (var item in batch)
                {
                    _queue.Remove(item);
                    _queued.Remove(item);
                }

                last = _queue.Count == 0;
            }

            if (batch.Count == 0)
                return;

            await AnalyseFilesAsync(batch[0].AccountId, batch.Select(static item => item.FileId).ToArray(), last, _lifetime.Token).ConfigureAwait(false);
            if (last)
                return;
        }
    }

    private async Task AnalyseFilesAsync(Guid accountId, IReadOnlyList<Guid> fileIds, bool unloadWhenDone, CancellationToken cancellationToken)
    {
        try
        {
            var account = await _accounts.GetAccountAsync(accountId).ConfigureAwait(false);
            if (account is null)
                return;

            var copies = await GetCopiesAsync(accountId, account.ProviderType, fileIds).ConfigureAwait(false);
            if (copies.Count == 0)
                return;

            var labelFree = await GetLabelFreeIdsAsync(accountId, copies, cancellationToken).ConfigureAwait(false);
            var analysed = await _store.GetLocallyAnalysedIdsAsync(
                accountId, copies.Select(static copy => copy.RemoteMessageId).ToArray(), PackVersion, labelFree, cancellationToken).ConfigureAwait(false);
            var pending = copies.GroupBy(static copy => copy.FileId)
                .Where(group => !group.Any(copy => analysed.Contains(copy.RemoteMessageId)))
                .SelectMany(static group => group)
                .ToList();

            if (pending.Count > 0)
                await AnalyseAndStoreAsync(accountId, pending, labelFree, unloadWhenDone, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogFailure("batch", ex);
        }
    }

    /// <summary>One model run per file, one stored row per copy of it. Returns each file's insights.</summary>
    private async Task<Dictionary<Guid, TextAnalysis>> AnalyseAndStoreAsync(
        Guid accountId, IReadOnlyList<MailCopyIdentity> copies, IReadOnlySet<string> labelFree, bool unloadWhenDone, CancellationToken cancellationToken)
    {
        await _batchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var files = copies.GroupBy(static copy => copy.FileId).ToList();
            var inputs = new List<MailAnalysisInput>(files.Count);
            var readable = new List<(Guid FileId, string ContentHash)>(files.Count);
            var writes = new List<LocalAnalysisWrite>();
            var insights = new Dictionary<Guid, TextAnalysis>();

            foreach (var file in files)
            {
                var prepared = await PrepareAsync(accountId, file.First(), cancellationToken).ConfigureAwait(false);
                if (prepared is null)
                {
                    // Unreadable MIME is stored as analysed with nothing found, so it is not tried again.
                    foreach (var copy in file)
                        writes.Add(new LocalAnalysisWrite(copy.RemoteMessageId, string.Empty, Array.Empty<string>(), Array.Empty<float>(), PackVersion, null,
                            SaveLabels: !labelFree.Contains(copy.RemoteMessageId)));

                    insights[file.Key] = TextAnalysis.Empty;
                    continue;
                }

                inputs.Add(prepared.Value.Input);
                readable.Add((file.Key, prepared.Value.ContentHash));
            }

            var results = inputs.Count > 0
                ? await _localAi.AnalyzeMailAsync(inputs, unloadWhenDone, cancellationToken).ConfigureAwait(false)
                : Array.Empty<MailAnalysis>();

            // An empty answer means the model is not available or the call was cancelled: those mails stay unanalysed.
            if (inputs.Count > 0 && results.Count == inputs.Count)
            {
                for (var i = 0; i < readable.Count; i++)
                {
                    var (fileId, contentHash) = readable[i];
                    // The on-device model does not classify: labels, junk and the action verdict come from Wino Intelligence only.
                    var analysis = results[i].Insights with { Action = null };
                    var localAction = LocalMailAction.Format(null, isPotentialJunk: false, LocalMailAction.FindOneTimeCode(analysis));
                    var json = analysis.Entities.Count == 0 && analysis.Signals.Count == 0 ? null : TextAnalysisJson.Serialize(analysis);

                    foreach (var copy in files.First(file => file.Key == fileId))
                        writes.Add(new LocalAnalysisWrite(copy.RemoteMessageId, contentHash, [], [], PackVersion, json,
                            SaveLabels: !labelFree.Contains(copy.RemoteMessageId), LocalAction: localAction));

                    insights[fileId] = analysis;
                }
            }
            else if (inputs.Count > 0 && AnalysesStoredMail && _availability.State != LocalAiState.Available)
            {
                // Turned off during the call: the next sweep offers these mails again.
                MarkMissed(accountId);
            }

            if (writes.Count == 0)
                return insights;

            await _store.SaveLocalAnalysisAsync(accountId, writes, CancellationToken.None).ConfigureAwait(false);
            _messenger.Send(new IntelligenceMetadataChanged(
                accountId,
                writes.Select(static write => write.RemoteMessageId).ToHashSet(StringComparer.Ordinal),
                IntelligenceMetadataChangeScope.Messages,
                IsLocalOnly: true));

            return insights;
        }
        finally
        {
            _batchGate.Release();
        }
    }

    private async Task<(MailAnalysisInput Input, string ContentHash)?> PrepareAsync(Guid accountId, MailCopyIdentity copy, CancellationToken cancellationToken)
    {
        try
        {
            if (!await _mimeFiles.IsMimeExistAsync(accountId, copy.FileId).ConfigureAwait(false))
                return null;

            var mime = await _mimeFiles.GetMimeMessageInformationAsync(copy.FileId, accountId, cancellationToken).ConfigureAwait(false);
            var message = mime.MimeMessage;
            var content = IntelligenceMessageContextResolver.GetLocalContent(message);
            IReadOnlyList<MailAddress> from = content.From.Count > 0 ? content.From : new[] { new MailAddress(copy.FromAddress ?? string.Empty, copy.FromName ?? string.Empty) };
            var (prepared, body) = _contentProcessor.PrepareForLocalAnalysis(from, copy.Subject ?? string.Empty, content.Body, MailContentProfile.Default);

            // "Friday" in a message means the Friday after it was sent, as in the reader.
            var sent = message.Date == DateTimeOffset.MinValue ? (DateTime?)null : message.Date.LocalDateTime;
            var input = new MailAnalysisInput(prepared.From, prepared.Subject, body, _localAi.CreateContext(sent))
            {
                HasListUnsubscribe = message.Headers.Contains(MimeKit.HeaderId.ListUnsubscribe)
            };
            return (input, prepared.ContentHash);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogFailure("read", ex);
            return null;
        }
    }

    // ---- catch-up sweep ------------------------------------------------------------

    private async Task StartSweepLaterAsync()
    {
        try
        {
            await Task.Delay(SweepStartDelay, _lifetime.Token).ConfigureAwait(false);
            StartSweep();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void AvailabilityChanged(object? sender, EventArgs e)
    {
        var available = _availability.State == LocalAiState.Available;
        lock (_gate)
        {
            if (available == _wasAvailable)
                return;

            _wasAvailable = available;
        }

        // Chips of rows only the model wrote come and go with the AI Features.
        _messenger.Send(new IntelligenceMetadataChanged(
            null, new HashSet<string>(StringComparer.Ordinal), IntelligenceMetadataChangeScope.DatabaseReset, IsLocalOnly: true));

        if (available && AnalysesStoredMail)
            StartSweep();
    }

    private void StartSweep()
    {
        lock (_gate)
        {
            if (_sweep is { IsCompleted: false })
            {
                _sweepAgain = true;
                return;
            }

            _sweep = Task.Run(RunSweepsAsync);
        }
    }

    private async Task RunSweepsAsync()
    {
        while (true)
        {
            await SweepAsync().ConfigureAwait(false);
            lock (_gate)
            {
                if (!_sweepAgain)
                    return;

                _sweepAgain = false;
            }
        }
    }

    private async Task SweepAsync()
    {
        try
        {
            if (await _availability.GetStateAsync(_lifetime.Token).ConfigureAwait(false) != LocalAiState.Available)
                return;

            foreach (var account in await _accounts.GetAccountsAsync().ConfigureAwait(false))
            {
                if (_lifetime.IsCancellationRequested || _availability.State != LocalAiState.Available)
                    return;

                if (await _store.GetSweptPackVersionAsync(account.Id, _lifetime.Token).ConfigureAwait(false) == PackVersion)
                    continue;

                if (await SweepAccountAsync(account.Id, account.ProviderType).ConfigureAwait(false))
                {
                    await _store.SetSweptPackVersionAsync(account.Id, PackVersion, _lifetime.Token).ConfigureAwait(false);
                    lock (_gate)
                        _missedAccounts.Remove(account.Id);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogFailure("sweep", ex);
        }
    }

    /// <summary>True when every stored mail of the account was offered to the model.</summary>
    private async Task<bool> SweepAccountAsync(Guid accountId, MailProviderType providerType)
    {
        var directory = MimeStoragePaths.GetAccountDirectory(_configuration, accountId);
        var fileIds = Directory.Exists(directory)
            ? Directory.EnumerateDirectories(directory)
                .Select(static path => Guid.TryParse(Path.GetFileName(path), out var id) ? id : Guid.Empty)
                .Where(id => id != Guid.Empty && File.Exists(MimeStoragePaths.GetMessagePath(_configuration, accountId, id)))
                .ToList()
            : [];

        var copies = await GetCopiesAsync(accountId, providerType, fileIds).ConfigureAwait(false);
        var labelFree = await GetLabelFreeIdsAsync(accountId, copies, _lifetime.Token).ConfigureAwait(false);
        var analysed = await _store.GetLocallyAnalysedIdsAsync(
            accountId, copies.Select(static copy => copy.RemoteMessageId).ToArray(), PackVersion, labelFree, _lifetime.Token).ConfigureAwait(false);
        var pending = copies.GroupBy(static copy => copy.FileId)
            .Where(group => !group.Any(copy => analysed.Contains(copy.RemoteMessageId)))
            .OrderByDescending(static group => group.Max(static copy => copy.CreationDate))
            .Select(static group => group.Key)
            .ToList();

        if (pending.Count == 0)
            return true;

        _logger.Information("Local mail analysis: sweep started for account {AccountId}, {Count} mails.", accountId, pending.Count);
        var clock = Stopwatch.StartNew();
        var pages = pending.Chunk(SweepPageSize).ToList();
        for (var page = 0; page < pages.Count; page++)
        {
            var pageClock = Stopwatch.StartNew();
            var batches = pages[page].Chunk(BatchSize).ToList();
            for (var batch = 0; batch < batches.Count; batch++)
            {
                if (_lifetime.IsCancellationRequested || _availability.State != LocalAiState.Available)
                {
                    _logger.Information("Local mail analysis: sweep stopped for account {AccountId}.", accountId);
                    return false;
                }

                var last = page == pages.Count - 1 && batch == batches.Count - 1;
                await AnalyseFilesAsync(accountId, batches[batch], last, _lifetime.Token).ConfigureAwait(false);
            }

            // Half the machine's attention at most: rest as long as the page took.
            if (page < pages.Count - 1)
                await Task.Delay(pageClock.Elapsed, _lifetime.Token).ConfigureAwait(false);
        }

        if (_availability.State != LocalAiState.Available)
            return false;

        _logger.Information("Local mail analysis: sweep finished for account {AccountId}, {Count} mails in {Seconds:0} s.",
            accountId, pending.Count, clock.Elapsed.TotalSeconds);
        return true;
    }

    /// <summary>
    /// Mail saved while the model could not run was never queued. Clearing the account's swept pack version makes the
    /// next sweep (when the AI Features are available again, or at the next start) offer it to the model. Only an
    /// account that was swept before is touched, so nothing creates the intelligence database for it.
    /// </summary>
    private void MarkMissed(Guid accountId)
    {
        lock (_gate)
        {
            if (!_missedAccounts.Add(accountId))
                return;
        }

        _ = ClearSweptPackVersionAsync(accountId);
    }

    private async Task ClearSweptPackVersionAsync(Guid accountId)
    {
        try
        {
            if (!_store.DatabaseExists)
                return;

            if (string.IsNullOrEmpty(await _store.GetSweptPackVersionAsync(accountId, _lifetime.Token).ConfigureAwait(false)))
                return;

            await _store.SetSweptPackVersionAsync(accountId, string.Empty, _lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogFailure("missed", ex);
        }
    }

    // ---- Wino Intelligence coverage --------------------------------------------------

    /// <summary>The copies "New mail: Automatic" sends to Wino Intelligence now; they get no local label row.</summary>
    private async Task<IReadOnlySet<string>> GetLabelFreeIdsAsync(Guid accountId, IReadOnlyList<MailCopyIdentity> copies, CancellationToken cancellationToken)
    {
        var captures = copies
            .SelectMany(static copy => copy.Folders.Select(folder =>
                AutomaticIndexingSelection.TryCapture(copy.RemoteMessageId, folder.RemoteFolderId, folder.SpecialFolderType)))
            .OfType<SynchronizedMailCapture>()
            .ToList();

        return await _intelligence.GetAutomaticallyProcessedAsync(accountId, captures, cancellationToken).ConfigureAwait(false);
    }

    private static string GetCoverageKey(MailAccount account)
    {
        var preferences = account.Preferences;
        if (preferences is null)
            return string.Empty;

        var folders = preferences.IsIntelligenceSetUp
            ? "setup\u001f" + preferences.IntelligenceFolderChoicesStorage
            : preferences.IsIntelligenceFolderSelectionInitialized
                ? string.Join('\u001f', preferences.SelectedIntelligenceFolderIds.Order(StringComparer.Ordinal))
                : "inbox";
        return $"{account.IsMailAccessGranted}|{preferences.IsSemanticIndexingEnabled}|{preferences.AutomaticallyIndexNewMessages}|{folders}";
    }

    private async Task RememberCoverageAsync()
    {
        try
        {
            // Startup initializers run before the database opens.
            while (_database.Connection is null)
                await Task.Delay(TimeSpan.FromMilliseconds(250), _lifetime.Token).ConfigureAwait(false);

            foreach (var account in await _accounts.GetAccountsAsync().ConfigureAwait(false))
                _coverageKeys.TryAdd(account.Id, GetCoverageKey(account));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogFailure("coverage", ex);
        }
    }

    /// <summary>
    /// Mail analysed while Wino Intelligence covered it has no labels. When the subscription or its allowance ends
    /// (<paramref name="accountId"/> null), or the account's indexing settings change, the account's swept pack version
    /// is cleared, so the next sweep gives the mail Intelligence no longer covers its local labels.
    /// </summary>
    private async Task CoverageEndedAsync(Guid? accountId)
    {
        try
        {
            if (!_store.DatabaseExists)
                return;

            IEnumerable<Guid> accountIds;
            if (accountId is { } id)
            {
                var account = await _accounts.GetAccountAsync(id).ConfigureAwait(false);
                if (account is null)
                    return;

                var key = GetCoverageKey(account);
                var previous = _coverageKeys.GetValueOrDefault(id);
                _coverageKeys[id] = key;
                if (previous is null || previous == key)
                    return;

                accountIds = [id];
            }
            else
            {
                accountIds = (await _accounts.GetAccountsAsync().ConfigureAwait(false)).Select(static account => account.Id).ToList();
            }

            foreach (var candidate in accountIds)
            {
                if (await _store.HasLabelFreeAnalysisAsync(candidate, _lifetime.Token).ConfigureAwait(false))
                    await ClearSweptPackVersionAsync(candidate).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogFailure("coverage", ex);
        }
    }

    // ---- mail identity -------------------------------------------------------------

    private async Task<List<MailCopyIdentity>> GetCopiesAsync(Guid accountId, MailProviderType providerType, IReadOnlyList<Guid> fileIds)
    {
        // A message filed in several folders (a Gmail label set) is one copy here; its folders decide its coverage.
        var result = new Dictionary<string, MailCopyIdentity>(StringComparer.Ordinal);
        foreach (var chunk in fileIds.Distinct().Chunk(400))
        {
            var placeholders = string.Join(",", Enumerable.Repeat("?", chunk.Length));
            var arguments = new object[chunk.Length + 1];
            arguments[0] = accountId;
            for (var i = 0; i < chunk.Length; i++)
                arguments[i + 1] = chunk[i];

            var rows = await _database.Connection.QueryAsync<CopyRow>($"""
                SELECT m.Id AS ProviderMessageId, m.FileId, m.Subject, m.FromAddress, m.FromName, m.CreationDate,
                       m.ImapUid, m.ImapUidValidity, f.RemoteFolderId, f.SpecialFolderType, f.UidValidity AS FolderUidValidity
                FROM MailCopy m
                INNER JOIN MailItemFolder f ON f.Id = m.FolderId
                WHERE f.MailAccountId = ? AND m.IsDraft = 0 AND m.FileId IN ({placeholders})
                """, arguments).ConfigureAwait(false);

            foreach (var row in rows)
            {
                var remoteMessageId = RemoteMessageIdentity.TryCreate(
                    providerType,
                    row.ProviderMessageId,
                    row.RemoteFolderId,
                    row.ImapUidValidity == 0 ? row.FolderUidValidity : row.ImapUidValidity,
                    row.ImapUid);
                if (remoteMessageId is null)
                    continue;

                if (!result.TryGetValue(remoteMessageId, out var copy))
                {
                    copy = new MailCopyIdentity(row.FileId, remoteMessageId, row.Subject, row.FromAddress, row.FromName, row.CreationDate, []);
                    result.Add(remoteMessageId, copy);
                }

                copy.Folders.Add((row.RemoteFolderId, row.SpecialFolderType));
            }
        }

        return [.. result.Values];
    }

    private void LogFailure(string stage, Exception ex)
    {
        if (_failureLog.ShouldWrite(stage, out var suppressed))
            _logger.Warning(ex, "Local mail analysis failed ({Stage}; {Suppressed} more in the last 5 minutes).", stage, suppressed);
    }

    public void Dispose()
    {
        _availability.StateChanged -= AvailabilityChanged;
        _messenger.UnregisterAll(this);
        _lifetime.Cancel();
    }

    private sealed record MailCopyIdentity(
        Guid FileId,
        string RemoteMessageId,
        string? Subject,
        string? FromAddress,
        string? FromName,
        DateTime CreationDate,
        List<(string? RemoteFolderId, SpecialFolderType SpecialFolderType)> Folders);

    private sealed class CopyRow
    {
        public string ProviderMessageId { get; set; } = string.Empty;
        public Guid FileId { get; set; }
        public string? Subject { get; set; }
        public string? FromAddress { get; set; }
        public string? FromName { get; set; }
        public DateTime CreationDate { get; set; }
        public uint ImapUid { get; set; }
        public uint ImapUidValidity { get; set; }
        public string? RemoteFolderId { get; set; }
        public SpecialFolderType SpecialFolderType { get; set; }
        public uint FolderUidValidity { get; set; }
    }
}
