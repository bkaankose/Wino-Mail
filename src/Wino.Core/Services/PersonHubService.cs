#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.PersonHub;
using Wino.Services.Interfaces;
using Wino.Services.Logging;
using Wino.Services.Models.MailItem;

namespace Wino.Core.Services;

/// <summary>
/// Gathers the person hub's content. One run per person at a time, owned here and not by the surface that asked:
/// closing a flyout never cancels it, only the runtime stopping does. A first open in this process also downloads
/// up to <see cref="DownloadCapPerRun"/> messages that the server says have attachments; later opens only parse
/// what is already stored, and "Look in older mail" downloads the next batch.
/// </summary>
public sealed class PersonHubService : IPersonHubService, IAsyncDisposable
{
    private const int MessageLimit = 20;
    private const int FileLimit = 200;
    private const int CandidatePageSize = 500;
    private const int DownloadCapPerRun = 30;
    private const int MaxConcurrentDownloads = 2;
    private const int SnapshotCacheSize = 20;
    private const int MeetingWindowDays = 180;
    private const int MeetingsPerSide = 3;
    private const int MeetingQueryLimit = 200;
    private const int LocalIndexPublishInterval = 10;

    [Flags]
    private enum RunSteps
    {
        None = 0,
        Overview = 1,
        Files = 2,
        LocalIndex = 4,
        Downloads = 8,
        All = Overview | Files | LocalIndex | Downloads
    }

    private readonly IMessenger _messenger;
    private readonly IPersonHubStore _store;
    private readonly IContactService _contacts;
    private readonly IAccountService _accounts;
    private readonly IMailService _mailService;
    private readonly IMimeFileService _mimeFiles;
    private readonly IMailAttachmentIndexService _attachmentIndex;
    private readonly ISynchronizationManager _synchronizationManager;
    private readonly IApplicationRuntime _runtime;

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<Entry> _recent = new();
    private readonly SemaphoreSlim _downloads = new(MaxConcurrentDownloads, MaxConcurrentDownloads);
    private readonly ThrottledLog _throttledLog = new(TimeSpan.FromMinutes(5));
    private readonly ILogger _logger = Log.ForContext<PersonHubService>();

    private CancellationTokenSource _lifecycle = new();
    private long _revision;
    private bool _disposed;

    public PersonHubService(IMessenger messenger, IPersonHubStore store, IContactService contacts, IAccountService accounts,
        IMailService mailService, IMimeFileService mimeFiles, IMailAttachmentIndexService attachmentIndex,
        ISynchronizationManager synchronizationManager, IApplicationRuntime runtime)
    {
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _contacts = contacts ?? throw new ArgumentNullException(nameof(contacts));
        _accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));
        _mailService = mailService ?? throw new ArgumentNullException(nameof(mailService));
        _mimeFiles = mimeFiles ?? throw new ArgumentNullException(nameof(mimeFiles));
        _attachmentIndex = attachmentIndex ?? throw new ArgumentNullException(nameof(attachmentIndex));
        _synchronizationManager = synchronizationManager ?? throw new ArgumentNullException(nameof(synchronizationManager));
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));

        _runtime.StateChanged += OnRuntimeStateChanged;
    }

    public async Task<PersonHubSnapshot> OpenAsync(PersonHubRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var person = await ResolveAsync(request, cancellationToken).ConfigureAwait(false);

        if (person == null)
        {
            return new PersonHubSnapshot(string.Empty, 0, request.DisplayName?.Trim() ?? string.Empty, string.Empty, null,
                Array.Empty<string>(), Array.Empty<PersonHubMessage>(), Array.Empty<PersonHubFile>(), Array.Empty<PersonHubMeeting>(),
                PersonHubGatherState.Idle);
        }

        lock (_gate)
        {
            var isNew = !_entries.TryGetValue(person.Key, out var entry);

            if (entry == null)
            {
                entry = new Entry(person.Key);
                _entries[person.Key] = entry;
                entry.Node = _recent.AddFirst(entry);
                TrimCacheLocked();
            }
            else if (entry.Node != null)
            {
                _recent.Remove(entry.Node);
                _recent.AddFirst(entry.Node);
            }

            entry.ContactId = person.Contact?.Id;
            entry.Contact = person.Contact;
            entry.DisplayName = person.DisplayName;
            entry.PrimaryAddress = person.PrimaryAddress;
            entry.Addresses = person.Addresses;

            // Opening again while a run is going joins it; queueing more steps would repeat the run when it ends.
            if (!entry.IsRunning)
                StartOrJoinLocked(entry, isNew ? RunSteps.All : RunSteps.Overview | RunSteps.Files | RunSteps.LocalIndex);

            return StoreSnapshotLocked(entry);
        }
    }

    public PersonHubSnapshot? GetSnapshot(string personKey)
    {
        if (string.IsNullOrEmpty(personKey))
            return null;

        lock (_gate)
        {
            return _entries.TryGetValue(personKey, out var entry) ? entry.Snapshot : null;
        }
    }

    public Task ContinueAsync(string personKey)
    {
        StartAndPublish(personKey, RunSteps.LocalIndex | RunSteps.Downloads);
        return Task.CompletedTask;
    }

    public Task RefreshAsync(string personKey)
    {
        StartAndPublish(personKey, RunSteps.Overview | RunSteps.Files);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        Task[] runs;
        CancellationTokenSource lifecycle;

        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            lifecycle = _lifecycle;
            runs = [.. _entries.Values.Where(entry => entry.IsRunning).Select(entry => entry.Run).OfType<Task>()];
        }

        _runtime.StateChanged -= OnRuntimeStateChanged;
        await lifecycle.CancelAsync().ConfigureAwait(false);

        try
        {
            await Task.WhenAll(runs).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        lifecycle.Dispose();
        _downloads.Dispose();
    }

    private void OnRuntimeStateChanged(object? sender, ApplicationRuntimeState state)
    {
        CancellationTokenSource? toCancel = null;

        lock (_gate)
        {
            if (_disposed)
                return;

            if (state is ApplicationRuntimeState.Stopping or ApplicationRuntimeState.Stopped)
            {
                toCancel = _lifecycle;
            }
            else if (state == ApplicationRuntimeState.Running && _lifecycle.IsCancellationRequested)
            {
                // The cancelled source is not disposed: a run that holds its token may still be finishing.
                _lifecycle = new CancellationTokenSource();
            }
        }

        toCancel?.Cancel();
    }

    private void StartAndPublish(string personKey, RunSteps steps)
    {
        if (string.IsNullOrEmpty(personKey))
            return;

        PersonHubSnapshot snapshot;

        lock (_gate)
        {
            if (!_entries.TryGetValue(personKey, out var entry))
                return;

            StartOrJoinLocked(entry, steps);
            snapshot = StoreSnapshotLocked(entry);
        }

        Send(snapshot);
    }

    private void StartOrJoinLocked(Entry entry, RunSteps steps)
    {
        if (_disposed || _lifecycle.IsCancellationRequested)
            return;

        if (entry.ContactOnly)
            steps &= RunSteps.Overview;

        if (entry.IsRunning)
        {
            entry.PendingSteps |= steps;
            return;
        }

        entry.IsRunning = true;

        // The download counts belong to the previous run; a run without downloads would show them as progress.
        entry.State = entry.State with { IsGathering = true, PendingCount = 0, ProcessedCount = 0, FailedCount = 0 };

        var token = _lifecycle.Token;
        entry.Run = Task.Run(() => RunLoopAsync(entry, steps, token), CancellationToken.None);
    }

    private async Task RunLoopAsync(Entry entry, RunSteps steps, CancellationToken cancellationToken)
    {
        var current = steps;

        while (true)
        {
            try
            {
                await RunAsync(entry, current, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                lock (_gate)
                {
                    entry.IsRunning = false;
                    entry.PendingSteps = RunSteps.None;
                    entry.State = entry.State with { IsGathering = false };
                    StoreSnapshotLocked(entry);
                }

                return;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Gathering the person hub failed.");
            }

            PersonHubSnapshot final;

            lock (_gate)
            {
                if (entry.PendingSteps != RunSteps.None && !cancellationToken.IsCancellationRequested)
                {
                    current = entry.PendingSteps;
                    entry.PendingSteps = RunSteps.None;
                    continue;
                }

                entry.IsRunning = false;
                entry.PendingSteps = RunSteps.None;
                entry.State = entry.State with { IsGathering = false };
                final = StoreSnapshotLocked(entry);
            }

            Send(final);
            return;
        }
    }

    private async Task RunAsync(Entry entry, RunSteps steps, CancellationToken cancellationToken)
    {
        string[] addresses;
        Guid? contactId;

        lock (_gate)
        {
            addresses = [.. entry.Addresses];
            contactId = entry.ContactId;
        }

        var accounts = await _accounts.GetAccountsAsync().ConfigureAwait(false) ?? [];
        var accountNames = accounts.ToDictionary(account => account.Id, GetAccountName);

        if (steps.HasFlag(RunSteps.Overview))
            await LoadOverviewAsync(entry, addresses, contactId, accountNames, cancellationToken).ConfigureAwait(false);

        if (addresses.Length == 0)
            return;

        if ((steps & (RunSteps.Files | RunSteps.LocalIndex)) != 0)
            await RefreshFilesAsync(entry, addresses, accountNames, cancellationToken).ConfigureAwait(false);

        if (!steps.HasFlag(RunSteps.LocalIndex))
            return;

        await IndexStoredMimeAsync(entry, addresses, accountNames, cancellationToken).ConfigureAwait(false);

        var reachableAccounts = accounts
            .Where(account => !account.IsNetworkAccessBlocked())
            .Select(account => account.Id)
            .ToHashSet();

        var (downloadable, isPageFull) = await GetDownloadCandidatesAsync(entry, addresses, reachableAccounts, cancellationToken).ConfigureAwait(false);

        if (steps.HasFlag(RunSteps.Downloads))
        {
            await DownloadAsync(entry, addresses, accountNames, downloadable, isPageFull, cancellationToken).ConfigureAwait(false);
            return;
        }

        PersonHubSnapshot snapshot;

        lock (_gate)
        {
            entry.State = entry.State with { HasMoreToSearch = downloadable.Count > 0 || isPageFull };
            snapshot = StoreSnapshotLocked(entry);
        }

        Send(snapshot);
    }

    private async Task LoadOverviewAsync(Entry entry, string[] addresses, Guid? contactId, Dictionary<Guid, string> accountNames, CancellationToken cancellationToken)
    {
        var messages = new List<PersonHubMessage>();
        var meetings = new List<PersonHubMeeting>();

        if (addresses.Length > 0)
        {
            var nowUtc = DateTime.UtcNow;
            var messagesTask = _store.GetMessagesAsync(addresses, MessageLimit, cancellationToken);
            var meetingsTask = _store.GetMeetingsAsync(addresses, nowUtc.AddDays(-MeetingWindowDays), nowUtc.AddDays(MeetingWindowDays), MeetingQueryLimit, cancellationToken);

            await Task.WhenAll(messagesTask, meetingsTask).ConfigureAwait(false);

            messages = [.. messagesTask.Result.Select(message => message with { AccountName = GetName(accountNames, message.AccountId) })];

            var found = meetingsTask.Result;
            meetings =
            [
                .. found.Where(meeting => meeting.IsUpcoming).OrderBy(meeting => meeting.LocalStart).Take(MeetingsPerSide),
                .. found.Where(meeting => !meeting.IsUpcoming).OrderByDescending(meeting => meeting.LocalStart).Take(MeetingsPerSide)
            ];
        }

        AccountContact? contact = null;

        if (contactId is Guid id)
        {
            var reloaded = await _contacts.GetContactAsync(id).ConfigureAwait(false);

            if (reloaded is { IsAutoCollected: false })
                contact = reloaded;
        }

        cancellationToken.ThrowIfCancellationRequested();

        PersonHubSnapshot snapshot;

        lock (_gate)
        {
            entry.Messages = messages;
            entry.Meetings = meetings;

            if (contactId != null)
            {
                entry.Contact = contact;

                if (contact is not null && !string.IsNullOrWhiteSpace(contact.DisplayValue))
                    entry.DisplayName = contact.DisplayValue;
            }

            snapshot = StoreSnapshotLocked(entry);
        }

        Send(snapshot);
    }

    private async Task RefreshFilesAsync(Entry entry, string[] addresses, Dictionary<Guid, string> accountNames, CancellationToken cancellationToken)
    {
        PersonHubSnapshot snapshot;

        // Download workers refresh at the same time; one at a time keeps an older read from landing last.
        await entry.FileRefresh.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var files = await _store.GetIndexedFilesAsync(addresses, FileLimit, cancellationToken).ConfigureAwait(false);
            var named = files.Select(file => file with { AccountName = GetName(accountNames, file.AccountId) }).ToList();

            lock (_gate)
            {
                entry.Files = named;
                snapshot = StoreSnapshotLocked(entry);
            }
        }
        finally
        {
            entry.FileRefresh.Release();
        }

        Send(snapshot);
    }

    // Only messages the server flags with attachments are worth a download; a separate query keeps the many messages
    // without attachments from filling the page and stalling "Look in older mail".
    private async Task<(List<PersonHubIndexCandidate> Downloadable, bool IsPageFull)> GetDownloadCandidatesAsync(
        Entry entry, string[] addresses, HashSet<Guid> reachableAccounts, CancellationToken cancellationToken)
    {
        HashSet<Guid> skipped;

        lock (_gate)
        {
            skipped = [.. entry.SkippedFileIds];
        }

        var limit = DownloadCapPerRun + skipped.Count + 1;
        var candidates = await _store.GetUnindexedMailsAsync(addresses, MailAttachmentParts.ParserVersion, withAttachmentsOnly: true, limit, cancellationToken).ConfigureAwait(false);
        var downloadable = new List<PersonHubIndexCandidate>();

        foreach (var candidate in candidates)
        {
            if (skipped.Contains(candidate.FileId) || !reachableAccounts.Contains(candidate.AccountId))
                continue;

            if (await _mimeFiles.IsMimeExistAsync(candidate.AccountId, candidate.FileId).ConfigureAwait(false))
                continue;

            downloadable.Add(candidate);
        }

        return (downloadable, candidates.Count >= limit);
    }

    private async Task IndexStoredMimeAsync(
        Entry entry, string[] addresses, Dictionary<Guid, string> accountNames, CancellationToken cancellationToken)
    {
        HashSet<Guid> skipped;

        lock (_gate)
        {
            skipped = [.. entry.SkippedFileIds];
        }

        var limit = CandidatePageSize + skipped.Count;
        var candidates = await _store.GetUnindexedMailsAsync(addresses, MailAttachmentParts.ParserVersion, withAttachmentsOnly: false, limit, cancellationToken).ConfigureAwait(false);
        var indexed = 0;

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (skipped.Contains(candidate.FileId))
                continue;

            if (!await _mimeFiles.IsMimeExistAsync(candidate.AccountId, candidate.FileId).ConfigureAwait(false))
                continue;

            try
            {
                var information = await _mimeFiles.GetMimeMessageInformationAsync(candidate.FileId, candidate.AccountId, cancellationToken).ConfigureAwait(false);

                using (var message = information.MimeMessage)
                {
                    await _attachmentIndex.IndexAsync(candidate.AccountId, candidate.FileId, message, allowDecryption: false, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    entry.SkippedFileIds.Add(candidate.FileId);
                }

                if (_throttledLog.ShouldWrite("hub-parse", out var suppressed))
                    _logger.Warning(ex, "Could not index the attachments of a stored message ({Suppressed} more in the last 5 minutes).", suppressed);
            }

            if (++indexed % LocalIndexPublishInterval == 0)
                await RefreshFilesAsync(entry, addresses, accountNames, cancellationToken).ConfigureAwait(false);
        }

        if (indexed % LocalIndexPublishInterval != 0)
            await RefreshFilesAsync(entry, addresses, accountNames, cancellationToken).ConfigureAwait(false);
    }

    private async Task DownloadAsync(Entry entry, string[] addresses, Dictionary<Guid, string> accountNames,
        List<PersonHubIndexCandidate> downloadable, bool isPageFull, CancellationToken cancellationToken)
    {
        var batch = downloadable.Take(DownloadCapPerRun).ToList();
        PersonHubSnapshot snapshot;

        lock (_gate)
        {
            entry.State = new PersonHubGatherState(true, batch.Count, 0, 0, downloadable.Count > batch.Count || isPageFull);
            snapshot = StoreSnapshotLocked(entry);
        }

        Send(snapshot);

        if (batch.Count == 0)
            return;

        await Task.WhenAll(batch.Select(candidate => DownloadOneAsync(entry, addresses, accountNames, candidate, cancellationToken))).ConfigureAwait(false);

        int failed;

        lock (_gate)
        {
            failed = entry.State.FailedCount;
        }

        // The synchronization manager logs each failed download; this is the one summary line.
        if (failed > 0 && _throttledLog.ShouldWrite("hub-download", out var suppressed))
            _logger.Information("Person hub could not download {Failed} of {Count} messages ({Suppressed} more summaries in the last 5 minutes).", failed, batch.Count, suppressed);
    }

    private async Task DownloadOneAsync(Entry entry, string[] addresses, Dictionary<Guid, string> accountNames,
        PersonHubIndexCandidate candidate, CancellationToken cancellationToken)
    {
        var isIndexed = false;

        await _downloads.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var mail = await _mailService.GetSingleMailItemAsync(candidate.MailUniqueId).ConfigureAwait(false);

            if (mail != null)
            {
                // Saving the downloaded MIME indexes it.
                await _synchronizationManager.DownloadMimeMessageAsync(mail, candidate.AccountId, cancellationToken).ConfigureAwait(false);
                isIndexed = await _attachmentIndex.GetStateAsync(candidate.FileId).ConfigureAwait(false) != null;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            isIndexed = false;
        }
        finally
        {
            _downloads.Release();
        }

        lock (_gate)
        {
            if (!isIndexed)
                entry.SkippedFileIds.Add(candidate.FileId);

            entry.State = entry.State with
            {
                ProcessedCount = entry.State.ProcessedCount + 1,
                FailedCount = entry.State.FailedCount + (isIndexed ? 0 : 1)
            };
        }

        await RefreshFilesAsync(entry, addresses, accountNames, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ResolvedPerson?> ResolveAsync(PersonHubRequest request, CancellationToken cancellationToken)
    {
        var address = request.Address?.Trim() ?? string.Empty;
        var hasAddress = address.Length > 0;
        AccountContact? contact = null;

        if (request.ContactId is Guid contactId)
            contact = await _contacts.GetContactAsync(contactId).ConfigureAwait(false);

        if (contact is not { IsAutoCollected: false } && hasAddress)
        {
            var byAddress = await _contacts.GetContactByAddressAsync(request.PreferredAccountId, address).ConfigureAwait(false);

            // The lookup prefers the given account, which may only know the person as auto-collected.
            if (byAddress is { IsAutoCollected: true } && request.PreferredAccountId != null)
                byAddress = await _contacts.GetContactByAddressAsync(null, address).ConfigureAwait(false);

            if (byAddress is { IsAutoCollected: false })
                contact = byAddress;
        }

        cancellationToken.ThrowIfCancellationRequested();

        var requestedName = request.DisplayName?.Trim();

        if (contact is { IsAutoCollected: false } saved)
        {
            var addresses = (saved.EmailAddresses ?? [])
                .Select(email => email.Address?.Trim())
                .OfType<string>()
                .Where(email => email.Length > 0)
                .DistinctBy(ContactEmailAddress.Normalize)
                .ToList();

            var primary = hasAddress ? address : saved.PrimaryEmailAddress ?? string.Empty;
            var displayName = !string.IsNullOrWhiteSpace(saved.DisplayValue) ? saved.DisplayValue
                : !string.IsNullOrWhiteSpace(requestedName) ? requestedName
                : primary;

            var key = addresses.Count > 0
                ? string.Join('|', addresses.Select(ContactEmailAddress.Normalize).Order(StringComparer.Ordinal))
                : $"contact:{saved.Id:N}";

            return new ResolvedPerson(key, saved, displayName, primary, addresses);
        }

        if (!hasAddress)
            return null;

        return new ResolvedPerson(ContactEmailAddress.Normalize(address), null,
            !string.IsNullOrWhiteSpace(requestedName) ? requestedName : address, address, [address]);
    }

    private PersonHubSnapshot StoreSnapshotLocked(Entry entry)
    {
        var snapshot = new PersonHubSnapshot(entry.Key, Interlocked.Increment(ref _revision), entry.DisplayName, entry.PrimaryAddress,
            entry.Contact, entry.Addresses, entry.Messages, entry.Files, entry.Meetings, entry.State);

        entry.Snapshot = snapshot;
        return snapshot;
    }

    private void Send(PersonHubSnapshot snapshot)
        => _messenger.Send(new PersonHubUpdated(snapshot.Key, snapshot));

    private void TrimCacheLocked()
    {
        var node = _recent.Last;

        while (_entries.Count > SnapshotCacheSize && node != null)
        {
            var previous = node.Previous;
            var candidate = node.Value;

            if (!candidate.IsRunning && !ReferenceEquals(node, _recent.First))
            {
                _recent.Remove(node);
                candidate.Node = null;
                _entries.Remove(candidate.Key);
            }

            node = previous;
        }
    }

    private static string GetAccountName(MailAccount account)
        => !string.IsNullOrWhiteSpace(account.Name) ? account.Name : account.Address ?? string.Empty;

    private static string GetName(Dictionary<Guid, string> accountNames, Guid accountId)
        => accountNames.TryGetValue(accountId, out var name) ? name : string.Empty;

    private sealed record ResolvedPerson(string Key, AccountContact? Contact, string DisplayName, string PrimaryAddress, List<string> Addresses);

    private sealed class Entry(string key)
    {
        public string Key { get; } = key;
        public LinkedListNode<Entry>? Node { get; set; }
        public Guid? ContactId { get; set; }
        public AccountContact? Contact { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string PrimaryAddress { get; set; } = string.Empty;
        public List<string> Addresses { get; set; } = [];
        public List<PersonHubMessage> Messages { get; set; } = [];
        public List<PersonHubFile> Files { get; set; } = [];
        public List<PersonHubMeeting> Meetings { get; set; } = [];
        public PersonHubGatherState State { get; set; } = PersonHubGatherState.Idle;
        public PersonHubSnapshot? Snapshot { get; set; }
        public Task? Run { get; set; }
        public bool IsRunning { get; set; }
        public RunSteps PendingSteps { get; set; }
        public HashSet<Guid> SkippedFileIds { get; } = [];
        public SemaphoreSlim FileRefresh { get; } = new(1, 1);

        // A saved contact without an email address has no mail to search.
        public bool ContactOnly => Addresses.Count == 0;
    }
}
