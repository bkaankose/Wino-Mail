#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.MimeBackfill;
using Wino.Services;
using Wino.Services.Interfaces;
using Wino.Services.Logging;
using Wino.Services.Models.MimeBackfill;

namespace Wino.Core.Services;

/// <summary>
/// Downloads the MIME of synchronized mail in the background so local intelligence and search have the full content.
/// One message at a time over all accounts, at each provider's <see cref="Wino.Core.Domain.Models.Accounts.MailProviderTraits.MimeBackfillPerMinute"/>,
/// only after an account's initial synchronization and never while it synchronizes or a person waits for a download.
/// </summary>
/// <remarks>
/// A message counts as downloaded once it has an attachment index row, which every stored MIME gets. Mail stored by an
/// earlier version without that row is indexed from disk, with no network. A throttled account rests 30 minutes,
/// doubling up to 6 hours; the user never sees it.
/// </remarks>
public sealed class MimeBackfillService : IMimeBackfillService,
    IRecipient<AccountSynchronizerStateChanged>, IRecipient<MailSynchronizationRangeChangeStateChanged>,
    IRecipient<AccountRemovedMessage>, IRecipient<AccountUpdatedMessage>
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MaximumStartJitter = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan AfterSynchronizationQuiet = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan IdleWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan InitialSynchronizationRecheck = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan AccountRefreshInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LowDiskRecheck = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan OfflineRecheck = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ConnectionFailurePause = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AfterLoopError = TimeSpan.FromSeconds(30);
    private const int FirstBackoffMinutes = 30;
    private const int MaximumBackoffMinutes = 6 * 60;
    private const int PageSize = 50;
    private const int DownloadsPerStateSave = 20;
    private const long MinimumFreeBytes = 2L * 1024 * 1024 * 1024;

    private readonly ILogger _logger = Log.ForContext<MimeBackfillService>();
    private readonly ThrottledLog _throttledLog = new(TimeSpan.FromMinutes(30));
    private readonly object _gate = new();
    private readonly Dictionary<Guid, AccountRun> _runs = [];
    private readonly Dictionary<Guid, AccountDownloadStatus> _publishedStatuses = [];
    private readonly Dictionary<Guid, bool> _hasWorkBeforeRun = [];
    private readonly SemaphoreSlim _wake = new(0, 1);

    private readonly IMessenger _messenger;
    private readonly ISynchronizationManager _synchronizationManager;
    private readonly MimeDownloadCoordinator _downloads;
    private readonly IAccountService _accountService;
    private readonly IMailService _mailService;
    private readonly IMailProviderRegistry _providers;
    private readonly IMailSynchronizationRangeService _rangeService;
    private readonly IPlatformCapabilities _capabilities;
    private readonly IMimeBackfillStore _store;
    private readonly MimeBackfillStateStore _stateStore;
    private readonly IMimeFileService _mimeFiles;
    private readonly IMailAttachmentIndexService _attachmentIndex;
    private readonly IApplicationConfiguration _configuration;
    private readonly TimeProvider _timeProvider;

    private List<MailAccount> _accounts = [];
    private DateTimeOffset _accountsLoadedAt = DateTimeOffset.MinValue;
    private int _isLoopRunning;
    private string? _blockReason;

    public MimeBackfillService(
        IMessenger messenger,
        ISynchronizationManager synchronizationManager,
        MimeDownloadCoordinator downloads,
        IAccountService accountService,
        IMailService mailService,
        IMailProviderRegistry providers,
        IMailSynchronizationRangeService rangeService,
        IPlatformCapabilities capabilities,
        IMimeBackfillStore store,
        MimeBackfillStateStore stateStore,
        IMimeFileService mimeFiles,
        IMailAttachmentIndexService attachmentIndex,
        IApplicationConfiguration configuration)
    {
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _synchronizationManager = synchronizationManager ?? throw new ArgumentNullException(nameof(synchronizationManager));
        _downloads = downloads ?? throw new ArgumentNullException(nameof(downloads));
        _accountService = accountService ?? throw new ArgumentNullException(nameof(accountService));
        _mailService = mailService ?? throw new ArgumentNullException(nameof(mailService));
        _providers = providers ?? throw new ArgumentNullException(nameof(providers));
        _rangeService = rangeService ?? throw new ArgumentNullException(nameof(rangeService));
        _capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _mimeFiles = mimeFiles ?? throw new ArgumentNullException(nameof(mimeFiles));
        _attachmentIndex = attachmentIndex ?? throw new ArgumentNullException(nameof(attachmentIndex));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _timeProvider = TimeProvider.System;

        _downloads.AccountDownloadsCancelled += AccountDownloadsCancelled;
        _messenger.Register<AccountSynchronizerStateChanged>(this);
        _messenger.Register<MailSynchronizationRangeChangeStateChanged>(this);
        _messenger.Register<AccountRemovedMessage>(this);
        _messenger.Register<AccountUpdatedMessage>(this);
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!_capabilities.LocalSearch)
            return;

        if (Interlocked.Exchange(ref _isLoopRunning, 1) == 1)
            return;

        NetworkChange.NetworkAvailabilityChanged += NetworkAvailabilityChanged;

        try
        {
            await Task.Delay(StartDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
            await RunLoopAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            NetworkChange.NetworkAvailabilityChanged -= NetworkAvailabilityChanged;
            await SaveAllAsync().ConfigureAwait(false);
            Volatile.Write(ref _isLoopRunning, 0);
        }
    }

    public async Task<int> RunAccountAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false);
        if (account == null || !IsIncluded(account))
            return 0;

        var run = GetOrCreateRun(accountId, _timeProvider.GetUtcNow());
        await EnsureStateLoadedAsync(run, cancellationToken).ConfigureAwait(false);

        if (!await IsInitialSynchronizationCompletedAsync(run, cancellationToken).ConfigureAwait(false))
            return 0;

        var interval = GetDownloadInterval(account);
        var downloaded = 0;

        await run.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            Rearm(run);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (IsBackingOff(run, _timeProvider.GetUtcNow()) || IsPaused(run, _timeProvider.GetUtcNow()) || !HasFreeSpace() || !IsNetworkAvailable())
                    break;

                var outcome = await ProcessNextAsync(account, run, cancellationToken).ConfigureAwait(false);

                if (outcome is StepOutcome.NoCandidates or StepOutcome.Throttled or StepOutcome.Offline or StepOutcome.Blocked)
                    break;

                if (outcome == StepOutcome.Downloaded)
                    downloaded++;


                if (outcome == StepOutcome.Network)
                    await Task.Delay(interval, _timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            run.Lock.Release();
        }

        await SaveStateAsync(run).ConfigureAwait(false);
        return downloaded;
    }

    public async Task NoteUserDeletionAsync(Guid accountId, DateTime olderThanUtc)
    {
        var watermark = olderThanUtc.Kind == DateTimeKind.Utc ? olderThanUtc : olderThanUtc.ToUniversalTime();
        AccountRun? run;

        lock (_gate)
            _runs.TryGetValue(accountId, out run);

        if (run == null)
        {
            await _stateStore.UpdateAsync(accountId, state => state.UserDeletionWatermarkUtc = Later(state.UserDeletionWatermarkUtc, watermark)).ConfigureAwait(false);
            return;
        }

        await run.Lock.WaitAsync().ConfigureAwait(false);

        try
        {
            await EnsureStateLoadedAsync(run, CancellationToken.None).ConfigureAwait(false);
            run.State.UserDeletionWatermarkUtc = Later(run.State.UserDeletionWatermarkUtc, watermark);
            Rearm(run);
            await SaveStateAsync(run).ConfigureAwait(false);
        }
        finally
        {
            run.Lock.Release();
        }

        Wake();
    }

    public async Task<IReadOnlyList<AccountDownloadStatus>> GetAccountStatusesAsync(CancellationToken cancellationToken = default)
    {
        var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
        var now = _timeProvider.GetUtcNow();
        var hasFreeSpace = HasFreeSpace();
        var isOnline = IsNetworkAvailable();
        var statuses = new List<AccountDownloadStatus>(accounts.Count);

        foreach (var account in accounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            statuses.Add(await GetStatusAsync(account, now, hasFreeSpace, isOnline, cancellationToken).ConfigureAwait(false));
        }

        return statuses;
    }

    private async Task<AccountDownloadStatus> GetStatusAsync(MailAccount account, DateTimeOffset now, bool hasFreeSpace, bool isOnline, CancellationToken cancellationToken)
    {
        AccountRun? run;

        lock (_gate)
            _runs.TryGetValue(account.Id, out run);

        var status = GetStatus(account, run, now, hasFreeSpace, isOnline);

        // The loop has not met the account yet (it starts 2 minutes after launch) or checks the first synchronization once a minute.
        if (status.State != AccountDownloadState.WaitingForSynchronization
            || !await _rangeService.IsInitialSynchronizationCompletedAsync(account.Id).ConfigureAwait(false))
            return status;

        if (run?.IsInitialSynchronizationCompleted != true && !await HasWorkBeforeRunAsync(account, cancellationToken).ConfigureAwait(false))
            return new AccountDownloadStatus(account.Id, AccountDownloadState.Completed);

        return GetStatus(account, run, now, hasFreeSpace, isOnline, initialSynchronizationCompleted: true);
    }

    private AccountDownloadStatus GetStatus(MailAccount account, AccountRun? run, DateTimeOffset now, bool hasFreeSpace, bool isOnline, bool initialSynchronizationCompleted = false)
    {
        if (!_capabilities.LocalSearch || !account.IsMailAccessGranted)
            return new AccountDownloadStatus(account.Id, AccountDownloadState.NotApplicable);

        if (account.AttentionReason != AccountAttentionReason.None || run?.IsAttentionBlocked == true)
            return new AccountDownloadStatus(account.Id, AccountDownloadState.NeedsAttention);

        // POP3 stores every message at synchronization; nothing waits for the background download.
        if (!IsIncluded(account))
            return new AccountDownloadStatus(account.Id, AccountDownloadState.Completed);

        if (!initialSynchronizationCompleted && run?.IsInitialSynchronizationCompleted != true)
            return new AccountDownloadStatus(account.Id, AccountDownloadState.WaitingForSynchronization);

        // Remaining is counted once the first synchronization is known to be done; until the loop's next pass over a
        // rearmed or new run, nothing waits when it is 0, so the account is complete even if the sweep has not confirmed it.
        if (run?.IsCompleted == true || (run?.IsInitialSynchronizationCompleted == true && run.Remaining == 0))
            return new AccountDownloadStatus(account.Id, AccountDownloadState.Completed);

        if (!hasFreeSpace)
            return new AccountDownloadStatus(account.Id, AccountDownloadState.Paused, AccountDownloadPauseReason.LowDiskSpace);

        if (!isOnline)
            return new AccountDownloadStatus(account.Id, AccountDownloadState.Paused, AccountDownloadPauseReason.Offline);

        if (run != null && IsBackingOff(run, now))
            return new AccountDownloadStatus(account.Id, AccountDownloadState.Paused, AccountDownloadPauseReason.ServerBackoff);

        if (run != null && IsPaused(run, now))
            return new AccountDownloadStatus(account.Id, AccountDownloadState.Paused, AccountDownloadPauseReason.ServerUnreachable);

        return new AccountDownloadStatus(account.Id, AccountDownloadState.Downloading);
    }

    /// <summary>Whether an account the loop has not met yet has mail to download; counted once per launch.</summary>
    private async Task<bool> HasWorkBeforeRunAsync(MailAccount account, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_hasWorkBeforeRun.TryGetValue(account.Id, out var known))
                return known;
        }

        var state = await _stateStore.GetAsync(account.Id, cancellationToken).ConfigureAwait(false);
        var count = await _store.CountCandidatesAsync(account.Id, GetNotBeforeUtc(account, state), cancellationToken).ConfigureAwait(false);
        var hasWork = count - state.Skipped.Values.Count(skip => skip.IsPermanent) > 0;

        lock (_gate)
            _hasWorkBeforeRun[account.Id] = hasWork;

        return hasWork;
    }

    /// <summary>Sends <see cref="MimeBackfillStatusChanged"/> for each account the loop works on whose state changed since the last call.</summary>
    private void PublishStatusChanges()
    {
        try
        {
            var now = _timeProvider.GetUtcNow();
            var hasFreeSpace = HasFreeSpace();
            var isOnline = IsNetworkAvailable();
            List<Guid> changed = [];

            lock (_gate)
            {
                foreach (var account in _accounts)
                {
                    if (!_runs.TryGetValue(account.Id, out var run))
                        continue;

                    var status = GetStatus(account, run, now, hasFreeSpace, isOnline);

                    if (_publishedStatuses.TryGetValue(account.Id, out var previous) && previous == status)
                        continue;

                    _publishedStatuses[account.Id] = status;
                    changed.Add(account.Id);
                }
            }

            foreach (var accountId in changed)
                _messenger.Send(new MimeBackfillStatusChanged(accountId));
        }
        catch (Exception ex)
        {
            if (_throttledLog.ShouldWrite("publish-status", out var suppressed))
                _logger.Warning(ex, "Background download could not publish its state ({Suppressed} more in the last 30 minutes).", suppressed);
        }
    }

    public void Receive(AccountSynchronizerStateChanged message)
    {
        if (message.NewState != AccountSynchronizerState.Idle)
            return;

        lock (_gate)
        {
            if (!_runs.TryGetValue(message.AccountId, out var run))
                return;

            run.LastSynchronizationEnd = _timeProvider.GetUtcNow();

            // Each mail synchronization can store new mail, so a finished account looks again once.
            if (message.ProgressCategory == SynchronizationProgressCategory.Mail)
                run.IsRearmRequested = true;
        }

        Wake();
    }

    public void Receive(MailSynchronizationRangeChangeStateChanged message)
    {
        if (message.IsRunning)
            return;

        lock (_gate)
        {
            if (_runs.TryGetValue(message.AccountId, out var run))
                run.IsRearmRequested = true;
        }

        Wake();
    }

    public void Receive(AccountUpdatedMessage message)
    {
        if (message.Account == null)
            return;

        lock (_gate)
        {
            _accountsLoadedAt = DateTimeOffset.MinValue;

            if (!message.Account.IsNetworkAccessBlocked() && _runs.TryGetValue(message.Account.Id, out var run) && run.IsAttentionBlocked)
            {
                run.IsAttentionBlocked = false;
                run.PausedUntil = DateTimeOffset.MinValue;
                _logger.Information("Background download resumed for account {AccountId}: it no longer needs attention.", message.Account.Id);
            }
        }

        Wake();
    }

    public void Receive(AccountRemovedMessage message)
    {
        if (message.Account == null)
            return;

        lock (_gate)
        {
            if (_runs.Remove(message.Account.Id, out var run))
                run.Cancellation.Cancel();

            _publishedStatuses.Remove(message.Account.Id);
            _hasWorkBeforeRun.Remove(message.Account.Id);
            _accounts = _accounts.Where(account => account.Id != message.Account.Id).ToList();
        }

        Wake();
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await RunPassAsync(cancellationToken).ConfigureAwait(false);
                PublishStatusChanges();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (_throttledLog.ShouldWrite("pass-error", out var suppressed))
                    _logger.Warning(ex, "Background download pass failed; it continues shortly ({Suppressed} more in the last 30 minutes).", suppressed);

                await WaitAsync(AfterLoopError, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>One choice of account and at most one message; returns after waiting when nothing is ready.</summary>
    private async Task RunPassAsync(CancellationToken cancellationToken)
    {
        if (!HasFreeSpace())
        {
            NoteBlock("less than 2 GB free for downloaded mail");
            await WaitAsync(LowDiskRecheck, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!IsNetworkAvailable())
        {
            NoteBlock("no network");
            await WaitAsync(OfflineRecheck, cancellationToken).ConfigureAwait(false);
            return;
        }

        NoteBlock(null);

        var now = _timeProvider.GetUtcNow();
        var accounts = await GetAccountsAsync(now).ConfigureAwait(false);
        var nextDue = now + IdleWait;
        AccountRun? chosen = null;
        MailAccount? chosenAccount = null;

        foreach (var account in accounts)
        {
            var run = GetOrCreateRun(account.Id, now);

            // A script's pass over the account holds the lock; the loop leaves the account to it.
            if (!await run.Lock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
                continue;

            DateTimeOffset? readyAt;

            try
            {
                await EnsureStateLoadedAsync(run, cancellationToken).ConfigureAwait(false);
                readyAt = await GetReadyTimeAsync(account, run, now, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                run.Lock.Release();
            }

            if (readyAt is not DateTimeOffset due)
                continue;

            if (due <= now && (chosen == null || run.NotBefore < chosen.NotBefore))
            {
                chosen = run;
                chosenAccount = account;
            }
            else if (due > now && due < nextDue)
            {
                nextDue = due;
            }
        }

        if (chosen == null || chosenAccount == null)
        {
            await WaitAsync(nextDue - now, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _downloads.WaitForOnDemandIdleAsync(cancellationToken).ConfigureAwait(false);
        await chosen.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var outcome = await ProcessNextAsync(chosenAccount, chosen, cancellationToken).ConfigureAwait(false);

            if (outcome == StepOutcome.Network || outcome == StepOutcome.Downloaded)
                chosen.NotBefore = _timeProvider.GetUtcNow() + GetDownloadInterval(chosenAccount);
        }
        finally
        {
            chosen.Lock.Release();
        }
    }

    /// <summary>When the account can take its next message, or null when it has nothing to do now.</summary>
    private async Task<DateTimeOffset?> GetReadyTimeAsync(MailAccount account, AccountRun run, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (run.IsAttentionBlocked)
            return null;

        if (account.IsNetworkAccessBlocked())
            return now + IdleWait;

        if (run.IsRearmRequested)
            Rearm(run);

        if (run.IsCompleted)
        {
            if (GetNextRetryUtc(run.State) is not DateTime nextRetry)
                return null;

            var retryAt = new DateTimeOffset(nextRetry, TimeSpan.Zero);

            if (retryAt > now)
                return retryAt;

            Rearm(run);
        }

        // Checked before any wait so the status never reports a synchronized account as waiting for its first synchronization.
        if (!await IsInitialSynchronizationCompletedAsync(run, cancellationToken).ConfigureAwait(false))
        {
            run.NotBefore = now + InitialSynchronizationRecheck;
            return run.NotBefore;
        }

        if (_synchronizationManager.IsAccountSynchronizing(account.Id))
            return now + AfterSynchronizationQuiet;

        var due = run.NotBefore;

        if (run.LastSynchronizationEnd + AfterSynchronizationQuiet > due)
            due = run.LastSynchronizationEnd + AfterSynchronizationQuiet;

        if (run.State.BackoffUntilUtc is DateTime backoffUntil && new DateTimeOffset(backoffUntil, TimeSpan.Zero) > due)
            due = new DateTimeOffset(backoffUntil, TimeSpan.Zero);

        if (run.PausedUntil > due)
            due = run.PausedUntil;

        return due;
    }

    private async Task<StepOutcome> ProcessNextAsync(MailAccount account, AccountRun run, CancellationToken cancellationToken)
    {
        var candidate = await PeekCandidateAsync(account, run, cancellationToken).ConfigureAwait(false);

        if (candidate == null)
        {
            await CompleteAsync(account, run).ConfigureAwait(false);
            return StepOutcome.NoCandidates;
        }

        CancellationToken accountToken;

        lock (_gate)
            accountToken = run.Cancellation.Token;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, accountToken);

        try
        {
            var current = await _accountService.GetAccountAsync(account.Id).ConfigureAwait(false);

            if (current == null || current.IsNetworkAccessBlocked())
            {
                BlockForAttention(account.Id, run, "needs attention");
                return StepOutcome.Blocked;
            }

            var mail = await _mailService.GetSingleMailItemAsync(candidate.MailUniqueId).ConfigureAwait(false);

            if (mail == null || mail.AssignedAccount?.Id != account.Id || mail.AssignedFolder == null)
            {
                Advance(run);
                return StepOutcome.Local;
            }

            if (await _mimeFiles.IsMimeExistAsync(account.Id, mail.FileId).ConfigureAwait(false))
            {
                await IndexStoredMimeAsync(run, account.Id, mail.FileId, linked.Token).ConfigureAwait(false);
                Advance(run);
                return StepOutcome.Local;
            }

            var result = await _synchronizationManager
                .TryDownloadMimeAsync(mail, account.Id, MimeDownloadPriority.Backfill, linked.Token)
                .ConfigureAwait(false);

            return await ApplyResultAsync(account, run, candidate, result).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The account's downloads were stopped (synchronizer destroyed or account removed); the message stays first.
            lock (_gate)
            {
                if (run.Cancellation.IsCancellationRequested)
                    run.Cancellation = new CancellationTokenSource();
            }

            return StepOutcome.Local;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_throttledLog.ShouldWrite($"message-error:{account.Id}", out var suppressed))
                _logger.Warning(ex, "Background download deferred a message of account {AccountId} ({Suppressed} more in the last 30 minutes).", account.Id, suppressed);

            RecordFailure(run, candidate.FileId, _timeProvider.GetUtcNow().UtcDateTime, "failed");
            Advance(run);
            await SaveStateAsync(run).ConfigureAwait(false);
            return StepOutcome.Network;
        }
    }

    private async Task<StepOutcome> ApplyResultAsync(MailAccount account, AccountRun run, MimeBackfillCandidate candidate, MimeDownloadResult result)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        switch (result)
        {
            case MimeDownloadResult.Downloaded:
                run.State.Downloaded++;
                run.State.BackoffMinutes = 0;
                run.State.BackoffUntilUtc = null;
                run.State.Skipped.Remove(candidate.FileId);
                run.Remaining = Math.Max(0, run.Remaining - 1);
                run.IsCompletionLogged = false;
                Advance(run);

                if (++run.DownloadsSinceSave >= DownloadsPerStateSave)
                    await SaveStateAsync(run).ConfigureAwait(false);

                return StepOutcome.Downloaded;

            case MimeDownloadResult.AlreadyPresent:
            case MimeDownloadResult.NotFound:
                run.Remaining = Math.Max(0, run.Remaining - 1);
                Advance(run);
                return result == MimeDownloadResult.NotFound ? StepOutcome.Network : StepOutcome.Local;

            case MimeDownloadResult.Throttled:
                var backoffMinutes = run.State.BackoffMinutes <= 0
                    ? FirstBackoffMinutes
                    : Math.Min(run.State.BackoffMinutes * 2, MaximumBackoffMinutes);

                run.State.BackoffMinutes = backoffMinutes;
                run.State.BackoffUntilUtc = nowUtc.AddMinutes(backoffMinutes);
                await SaveStateAsync(run).ConfigureAwait(false);

                if (_throttledLog.ShouldWrite($"throttled:{account.Id}", out var suppressed))
                    _logger.Information("Background download throttled for account {AccountId}; resting {Minutes} minutes ({Suppressed} more in the last 30 minutes).", account.Id, backoffMinutes, suppressed);

                return StepOutcome.Throttled;

            case MimeDownloadResult.AuthenticationFailed:
                BlockForAttention(account.Id, run, "sign-in failed");
                return StepOutcome.Blocked;

            case MimeDownloadResult.Offline:
                run.PausedUntil = _timeProvider.GetUtcNow() + ConnectionFailurePause;

                if (_throttledLog.ShouldWrite($"offline:{account.Id}", out var offlineSuppressed))
                    _logger.Information("Background download could not reach the server of account {AccountId}; resting {Minutes} minutes ({Suppressed} more in the last 30 minutes).", account.Id, ConnectionFailurePause.TotalMinutes, offlineSuppressed);

                return StepOutcome.Offline;

            default:
                RecordFailure(run, candidate.FileId, nowUtc, "failed");
                Advance(run);
                await SaveStateAsync(run).ConfigureAwait(false);
                return StepOutcome.Network;
        }
    }

    private async Task IndexStoredMimeAsync(AccountRun run, Guid accountId, Guid fileId, CancellationToken cancellationToken)
    {
        try
        {
            var information = await _mimeFiles.GetMimeMessageInformationAsync(fileId, accountId, cancellationToken).ConfigureAwait(false);

            using (var message = information.MimeMessage)
            {
                await _attachmentIndex.IndexAsync(accountId, fileId, message, allowDecryption: false, cancellationToken).ConfigureAwait(false);
            }

            run.Remaining = Math.Max(0, run.Remaining - 1);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            run.State.Skipped[fileId] = new MimeBackfillSkippedMessage
            {
                Attempts = 1,
                LastAttemptUtc = _timeProvider.GetUtcNow().UtcDateTime,
                Reason = MimeBackfillAccountState.UnreadableReason,
                IsPermanent = true
            };
            run.Remaining = Math.Max(0, run.Remaining - 1);
            await SaveStateAsync(run).ConfigureAwait(false);

            if (_throttledLog.ShouldWrite("stored-index", out var suppressed))
                _logger.Warning(ex, "Background download could not index a stored message ({Suppressed} more in the last 30 minutes).", suppressed);
        }
    }

    /// <summary>
    /// The next message of the account in keyset order. Deferred and dropped messages stay in the query, so the cursor
    /// moves past them instead of reading the same page again. Once a sweep finds nothing else to try, a deferred
    /// message whose retry time has come is tried; a sweep with neither completes the account.
    /// </summary>
    private async Task<MimeBackfillCandidate?> PeekCandidateAsync(MailAccount account, AccountRun run, CancellationToken cancellationToken)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        while (true)
        {
            while (run.PageIndex < run.Page.Count)
            {
                var candidate = run.Page[run.PageIndex];

                if (!run.State.Skipped.TryGetValue(candidate.FileId, out var skip)
                    || (run.IsServingDeferred && !skip.IsPermanent))
                {
                    run.SweepHasWork = true;
                    return candidate;
                }

                if (!skip.IsPermanent)
                {
                    run.SweepDeferred.Add(candidate.FileId);

                    if (run.DueDeferred == null && IsRetryDue(skip, nowUtc))
                        run.DueDeferred = candidate;
                }

                run.PageIndex++;
            }

            if (run.IsServingDeferred)
            {
                run.IsServingDeferred = false;
                run.Page = [];
                run.PageIndex = 0;
            }

            var notBefore = GetNotBeforeUtc(account, run.State);

            if (run.Cursor == null)
            {
                run.SweepDeferred.Clear();
                await CountRemainingAsync(account, run, notBefore, cancellationToken).ConfigureAwait(false);
            }

            var page = await _store.GetCandidatesAsync(account.Id, notBefore, run.Cursor, PageSize, cancellationToken).ConfigureAwait(false);

            if (page.Count == 0)
            {
                var hadWork = run.SweepHasWork;
                var wasFirstPage = run.Cursor == null;
                var dueDeferred = run.DueDeferred;

                run.Cursor = null;
                run.SweepHasWork = false;
                run.DueDeferred = null;
                run.Page = [];
                run.PageIndex = 0;
                ForgetDeferredNotSeen(run);

                if (hadWork && !wasFirstPage)
                    continue;

                if (dueDeferred == null)
                    return null;

                run.Page = [dueDeferred];
                run.IsServingDeferred = true;
                return dueDeferred;
            }

            if (run.Cursor == null && !run.IsStartLogged && run.Remaining > 0)
            {
                run.IsStartLogged = true;
                _logger.Information("Background download started for account {AccountId} with {Pending} messages waiting.", account.Id, run.Remaining);
            }

            run.Page = page;
            run.PageIndex = 0;
            run.Cursor = page[^1];
        }
    }

    private async Task CountRemainingAsync(MailAccount account, AccountRun run, DateTime? notBeforeUtc, CancellationToken cancellationToken)
    {
        var count = await _store.CountCandidatesAsync(account.Id, notBeforeUtc, cancellationToken).ConfigureAwait(false);
        var permanent = run.State.Skipped.Values.Count(skip => skip.IsPermanent);

        run.Remaining = Math.Max(0, count - permanent);
    }

    private async Task CompleteAsync(MailAccount account, AccountRun run)
    {
        run.IsCompleted = true;
        run.Remaining = 0;
        run.IsStartLogged = false;

        if (!run.IsCompletionLogged)
        {
            run.IsCompletionLogged = true;
            _logger.Information("Background download finished for account {AccountId}: {Downloaded} downloaded, {Deferred} waiting for a retry.",
                account.Id, run.State.Downloaded, run.State.Skipped.Values.Count(skip => !skip.IsPermanent));
        }

        await SaveStateAsync(run).ConfigureAwait(false);
    }

    private async Task<bool> IsInitialSynchronizationCompletedAsync(AccountRun run, CancellationToken cancellationToken)
    {
        if (run.IsInitialSynchronizationCompleted)
            return true;

        cancellationToken.ThrowIfCancellationRequested();

        if (!await _rangeService.IsInitialSynchronizationCompletedAsync(run.AccountId).ConfigureAwait(false))
            return false;

        run.IsInitialSynchronizationCompleted = true;

        var account = await _accountService.GetAccountAsync(run.AccountId).ConfigureAwait(false);

        if (account != null)
            await CountRemainingAsync(account, run, GetNotBeforeUtc(account, run.State), cancellationToken).ConfigureAwait(false);

        return true;
    }

    private DateTime? GetNotBeforeUtc(MailAccount account, MimeBackfillAccountState state)
    {
        var cutoff = _providers.GetTraits(account).AppliesMailSynchronizationRange
            ? account.GetMailSynchronizationCutoffUtc(account.InitialSynchronizationRange)
            : null;

        return Later(cutoff, state.UserDeletionWatermarkUtc);
    }

    private static DateTime? Later(DateTime? first, DateTime? second)
    {
        if (first is not DateTime a)
            return second;

        if (second is not DateTime b)
            return a;

        return a > b ? a : b;
    }

    /// <summary>
    /// After a whole sweep, forgets deferred messages the sweep no longer met: downloaded on demand, deleted, or now
    /// outside the synchronization range. Otherwise their retry time would wake a finished account again and again.
    /// </summary>
    private static void ForgetDeferredNotSeen(AccountRun run)
    {
        foreach (var fileId in run.State.Skipped.Where(entry => !entry.Value.IsPermanent && !run.SweepDeferred.Contains(entry.Key)).Select(entry => entry.Key).ToList())
            run.State.Skipped.Remove(fileId);

        run.SweepDeferred.Clear();
    }

    private static bool IsRetryDue(MimeBackfillSkippedMessage skip, DateTime nowUtc)
        => (skip.RetryAfterUtc ?? skip.LastAttemptUtc) <= nowUtc;

    /// <summary>The earliest time a deferred message of the account may be tried again, or null when none waits.</summary>
    private static DateTime? GetNextRetryUtc(MimeBackfillAccountState state)
    {
        DateTime? next = null;

        foreach (var skip in state.Skipped.Values)
        {
            if (skip.IsPermanent)
                continue;

            var retry = skip.RetryAfterUtc ?? skip.LastAttemptUtc;

            if (next == null || retry < next)
                next = retry;
        }

        return next;
    }

    /// <summary>1 hour after the first failure, 6 hours after the second, then once a day.</summary>
    private static TimeSpan GetRetryDelay(int attempts) => attempts switch
    {
        <= 1 => TimeSpan.FromHours(1),
        2 => TimeSpan.FromHours(6),
        _ => TimeSpan.FromHours(24)
    };

    /// <summary>Moves the message behind every other message of the account; it is never given up on.</summary>
    private static void RecordFailure(AccountRun run, Guid fileId, DateTime nowUtc, string reason)
    {
        if (!run.State.Skipped.TryGetValue(fileId, out var skip))
        {
            skip = new MimeBackfillSkippedMessage();
            run.State.Skipped[fileId] = skip;
        }

        skip.Attempts++;
        skip.LastAttemptUtc = nowUtc;
        skip.RetryAfterUtc = nowUtc + GetRetryDelay(skip.Attempts);
        skip.Reason = reason;
        skip.IsPermanent = false;
    }

    private static void Advance(AccountRun run) => run.PageIndex++;

    private void Rearm(AccountRun run)
    {
        lock (_gate)
            run.IsRearmRequested = false;

        run.IsCompleted = false;
        run.Cursor = null;
        run.Page = [];
        run.PageIndex = 0;
        run.SweepHasWork = false;
        run.DueDeferred = null;
        run.IsServingDeferred = false;
    }

    private static bool IsPaused(AccountRun run, DateTimeOffset now) => run.PausedUntil > now;

    private void BlockForAttention(Guid accountId, AccountRun run, string reason)
    {
        lock (_gate)
        {
            if (run.IsAttentionBlocked)
                return;

            run.IsAttentionBlocked = true;
            _accountsLoadedAt = DateTimeOffset.MinValue;
        }

        _logger.Information("Background download stopped for account {AccountId} until it no longer needs attention ({Reason}).", accountId, reason);
    }

    private static bool IsNetworkAvailable()
    {
        try
        {
            return NetworkInterface.GetIsNetworkAvailable();
        }
        catch (Exception)
        {
            return true;
        }
    }

    private void NetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (!e.IsAvailable)
            return;

        lock (_gate)
        {
            foreach (var run in _runs.Values)
                run.PausedUntil = DateTimeOffset.MinValue;
        }

        Wake();
    }

    private static bool IsBackingOff(AccountRun run, DateTimeOffset now)
        => run.State.BackoffUntilUtc is DateTime until && new DateTimeOffset(until, TimeSpan.Zero) > now;

    private bool IsIncluded(MailAccount account)
        => account.IsMailAccessGranted && _providers.GetTraits(account).MimeBackfillPerMinute > 0;

    private TimeSpan GetDownloadInterval(MailAccount account)
    {
        var perMinute = _providers.GetTraits(account).MimeBackfillPerMinute;
        return perMinute <= 0 ? IdleWait : TimeSpan.FromMinutes(1) / perMinute;
    }

    private async Task<List<MailAccount>> GetAccountsAsync(DateTimeOffset now)
    {
        if (now - _accountsLoadedAt < AccountRefreshInterval)
        {
            lock (_gate)
                return _accounts;
        }

        var accounts = (await _accountService.GetAccountsAsync().ConfigureAwait(false))
            .Where(IsIncluded)
            .ToList();

        lock (_gate)
        {
            var ids = accounts.Select(account => account.Id).ToHashSet();

            foreach (var removed in _runs.Keys.Where(id => !ids.Contains(id)).ToList())
            {
                if (_runs.Remove(removed, out var run))
                    run.Cancellation.Cancel();
            }

            _accounts = accounts;
            _accountsLoadedAt = now;
            return _accounts;
        }
    }

    private AccountRun GetOrCreateRun(Guid accountId, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_runs.TryGetValue(accountId, out var run))
            {
                // The jitter only spreads the first requests of several accounts; a single account starts at once.
                var jitter = _accounts.Count > 1 ? MaximumStartJitter * Random.Shared.NextDouble() : TimeSpan.Zero;
                run = new AccountRun(accountId)
                {
                    NotBefore = now + jitter
                };
                _runs[accountId] = run;
            }

            return run;
        }
    }

    private async Task EnsureStateLoadedAsync(AccountRun run, CancellationToken cancellationToken)
    {
        if (run.IsStateLoaded)
            return;

        run.State = await _stateStore.GetAsync(run.AccountId, cancellationToken).ConfigureAwait(false);
        run.IsStateLoaded = true;
    }

    private async Task SaveStateAsync(AccountRun run)
    {
        if (!run.IsStateLoaded)
            return;

        run.DownloadsSinceSave = 0;

        try
        {
            await _stateStore.SaveAsync(run.AccountId, run.State).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (_throttledLog.ShouldWrite("save-state", out var suppressed))
                _logger.Warning(ex, "Background download could not save its state ({Suppressed} more in the last 30 minutes).", suppressed);
        }
    }

    private async Task SaveAllAsync()
    {
        List<AccountRun> runs;

        lock (_gate)
            runs = _runs.Values.Where(run => run.DownloadsSinceSave > 0).ToList();

        foreach (var run in runs)
            await SaveStateAsync(run).ConfigureAwait(false);
    }

    private void AccountDownloadsCancelled(object? sender, Guid accountId)
    {
        lock (_gate)
        {
            if (_runs.TryGetValue(accountId, out var run))
                run.Cancellation.Cancel();
        }
    }

    private bool HasFreeSpace()
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(_configuration.MimeStorageFolderPath));

            return string.IsNullOrEmpty(root) || new DriveInfo(root).AvailableFreeSpace >= MinimumFreeBytes;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private void NoteBlock(string? reason)
    {
        string? previous;

        lock (_gate)
        {
            previous = _blockReason;

            if (previous == reason)
                return;

            _blockReason = reason;
        }

        if (reason != null)
        {
            if (_throttledLog.ShouldWrite($"pause:{reason}", out var suppressed))
                _logger.Information("Background download paused: {Reason} ({Suppressed} more in the last 30 minutes).", reason, suppressed);
        }
        else if (previous != null && _throttledLog.ShouldWrite($"resume:{previous}", out var suppressed))
        {
            _logger.Information("Background download resumed after {Reason} ({Suppressed} more in the last 30 minutes).", previous, suppressed);
        }
    }

    private async Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        PublishStatusChanges();

        if (delay <= TimeSpan.Zero)
            return;

        await _wake.WaitAsync(delay, cancellationToken).ConfigureAwait(false);
    }

    private void Wake()
    {
        try
        {
            if (_wake.CurrentCount == 0)
                _wake.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    private enum StepOutcome
    {
        /// <summary>The message was stored from the server.</summary>
        Downloaded,

        /// <summary>The server was asked, without storing a message (gone, too large, failed).</summary>
        Network,

        /// <summary>Nothing was asked of the server.</summary>
        Local,

        Throttled,

        /// <summary>The server could not be reached; the account rests and the message stays first.</summary>
        Offline,

        /// <summary>The account needs attention or its sign-in failed; nothing more is fetched for it until that is fixed.</summary>
        Blocked,

        NoCandidates
    }

    private sealed class AccountRun(Guid accountId)
    {
        public Guid AccountId { get; } = accountId;

        /// <summary>One pass at a time per account: the loop, a script's pass and a deletion note.</summary>
        public SemaphoreSlim Lock { get; } = new(1, 1);

        public CancellationTokenSource Cancellation { get; set; } = new();
        public DateTimeOffset NotBefore { get; set; }
        public DateTimeOffset PausedUntil { get; set; } = DateTimeOffset.MinValue;
        public bool IsAttentionBlocked { get; set; }
        public DateTimeOffset LastSynchronizationEnd { get; set; } = DateTimeOffset.MinValue;
        public bool IsStateLoaded { get; set; }
        public MimeBackfillAccountState State { get; set; } = new();
        public List<MimeBackfillCandidate> Page { get; set; } = [];
        public int PageIndex { get; set; }
        public MimeBackfillCandidate? Cursor { get; set; }
        public MimeBackfillCandidate? DueDeferred { get; set; }
        public bool IsServingDeferred { get; set; }
        public HashSet<Guid> SweepDeferred { get; } = [];
        public bool SweepHasWork { get; set; }
        public bool IsCompleted { get; set; }
        public bool IsRearmRequested { get; set; }
        public bool IsInitialSynchronizationCompleted { get; set; }
        public bool IsStartLogged { get; set; }
        public bool IsCompletionLogged { get; set; }
        public int Remaining { get; set; }
        public int DownloadsSinceSave { get; set; }
    }
}
