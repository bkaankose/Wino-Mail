using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.Authentication;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Requests;
using Wino.Core.Helpers;
using Wino.Core.Requests.Folder;
using Wino.Core.Requests.Mail;
using Wino.Core.Requests.Tasks;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;
using Wino.Services.Synchronization;

namespace Wino.Core.Services;

/// <summary>
/// Singleton manager that handles synchronizer instances and operations for all accounts. It owns the draft update
/// coordinator, which calls back into it, so the container resolves <see cref="IDraftUpdateCoordinator"/> from here.
/// </summary>
public class SynchronizationManager : ISynchronizationManager, IRecipient<AccountSynchronizerStateChanged>, IRecipient<AccountUpdatedMessage>, IRecipient<AccountRemovedMessage>
{
    private IReadOnlyDictionary<Guid, IWinoSynchronizerBase> _synchronizerCache => _concreteSynchronizerFactory.CachedSynchronizers;
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _accountSynchronizationCancellationSources = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _calendarSynchronizationLocks = new();
    private readonly ConcurrentDictionary<Guid, AccountSynchronizationProgress> _mailSynchronizationProgress = new();
    private readonly ConcurrentDictionary<Guid, AccountSynchronizationProgress> _calendarSynchronizationProgress = new();
    private readonly ConcurrentDictionary<Guid, AccountSynchronizationProgress> _contactSynchronizationProgress = new();
    private readonly ConcurrentDictionary<Guid, AccountSynchronizationProgress> _taskSynchronizationProgress = new();
    private const int TaskUndoIntervalInSeconds = 5;
    private readonly ConcurrentDictionary<Guid, PendingUndoActionPack> _pendingUndoActionPacks = new();

    // Accounts whose queued user actions were held back (attention gate, synchronizer teardown).
    // The first synchronization that is allowed to run again publishes their execution.
    private readonly ConcurrentDictionary<Guid, byte> _accountsWithDeferredRequests = new();
    private readonly ConcurrentDictionary<string, string> _reportedDavCertificateFailures = new(StringComparer.Ordinal);
    private readonly object _undoActionPackLock = new();
    private readonly ILogger _logger = Log.ForContext<SynchronizationManager>();

    private readonly SynchronizerFactory _concreteSynchronizerFactory;
    private readonly IMailServerTestService _mailServerTestService;
    private readonly IAccountService _accountService;
    private readonly IAuthenticationProvider _authenticationProvider;
    private readonly INotificationBuilder _notificationBuilder;
    private readonly bool _notificationsEnabled;
    private readonly AnnouncedMessageIds _announcedMessageIds = new();
    private readonly IFolderService _folderService;
    private readonly IPreferencesService _preferencesService;
    private readonly IDraftSyncRetryService _draftSyncRetryService;
    private readonly DraftUpdateCoordinator _draftUpdateCoordinator;
    private readonly IMailService _draftMailService;
    private readonly TaskQuotaGate _taskQuota;

    private readonly IMessenger _messenger;
    private readonly RequestUiChangeCoordinator _uiChanges;
    private readonly IAppLockService _appLockService;
    private readonly MimeDownloadCoordinator _mimeDownloads;
    private readonly IMimeFileService _mimeFiles;
    private readonly IMailProviderRegistry _providers;
    private readonly ICalendarService _calendarService;

    public SynchronizationManager(IMessenger messenger,
                                  RequestUiChangeCoordinator uiChanges,
                                  IAppLockService appLockService,
                                  SynchronizerFactory synchronizerFactory,
                                  IMailServerTestService mailServerTestService,
                                  IAccountService accountService,
                                  INotificationBuilder notificationBuilder,
                                  IAuthenticationProvider authenticationProvider,
                                  IPreferencesService preferencesService,
                                  IDraftSyncRetryService draftSyncRetryService,
                                  IMailService mailService,
                                  TaskQuotaGate taskQuota,
                                  IWinoLogger winoLogger,
                                  DraftUpdateRegistry draftUpdateRegistry,
                                  IFolderService folderService,
                                  MimeDownloadCoordinator mimeDownloads,
                                  IMimeFileService mimeFiles,
                                  IMailProviderRegistry providers,
                                  ICalendarService calendarService,
                                  IPlatformCapabilities platformCapabilities = null)
    {
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _uiChanges = uiChanges ?? throw new ArgumentNullException(nameof(uiChanges));
        _appLockService = appLockService ?? throw new ArgumentNullException(nameof(appLockService));
        _concreteSynchronizerFactory = synchronizerFactory ?? throw new ArgumentNullException(nameof(synchronizerFactory));
        _mailServerTestService = mailServerTestService ?? throw new ArgumentNullException(nameof(mailServerTestService));
        _accountService = accountService ?? throw new ArgumentNullException(nameof(accountService));
        _notificationBuilder = notificationBuilder ?? throw new ArgumentNullException(nameof(notificationBuilder));
        _authenticationProvider = authenticationProvider ?? throw new ArgumentNullException(nameof(authenticationProvider));
        _preferencesService = preferencesService ?? throw new ArgumentNullException(nameof(preferencesService));
        _draftSyncRetryService = draftSyncRetryService ?? throw new ArgumentNullException(nameof(draftSyncRetryService));
        _draftMailService = mailService ?? throw new ArgumentNullException(nameof(mailService));
        _taskQuota = taskQuota ?? throw new ArgumentNullException(nameof(taskQuota));
        _folderService = folderService ?? throw new ArgumentNullException(nameof(folderService));
        _mimeDownloads = mimeDownloads ?? throw new ArgumentNullException(nameof(mimeDownloads));
        _mimeFiles = mimeFiles ?? throw new ArgumentNullException(nameof(mimeFiles));
        _providers = providers ?? throw new ArgumentNullException(nameof(providers));
        _calendarService = calendarService ?? throw new ArgumentNullException(nameof(calendarService));
        _notificationsEnabled = platformCapabilities?.Notifications ?? true;
        _draftUpdateCoordinator = new DraftUpdateCoordinator(this, mailService, winoLogger, draftUpdateRegistry);

        // Synchronizers are created lazily, when an account first needs one.
        _messenger.Register<AccountSynchronizerStateChanged>(this);
        _messenger.Register<AccountUpdatedMessage>(this);
        _messenger.Register<AccountRemovedMessage>(this);
    }

    public IDraftUpdateCoordinator DraftUpdates => _draftUpdateCoordinator;

    internal static async Task PublishMailSynchronizationNotificationsAsync(
        MailSynchronizationResult result, MailAccount account, INotificationBuilder notifications, bool notificationsEnabled,
        AnnouncedMessageIds announcedMessageIds, bool hasSynchronizedBefore)
    {
        // An unavailable native integration must not turn successful provider work into failed sync.
        if (!notificationsEnabled) return;

        var newMessages = GetNotifiableMessages(result.DownloadedMessages, account, hasSynchronizedBefore)
            .Where(message => string.IsNullOrEmpty(message.MessageId) || announcedMessageIds.TryAdd(account.Id, message.MessageId))
            .ToList();
        if (newMessages.Count > 0)
            await notifications.CreateNotificationsAsync(newMessages).ConfigureAwait(false);

        await notifications.UpdateTaskbarIconBadgeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Mail the server received before the account was added is backfill: the initial synchronization, a resumed
    /// one, or a wider synchronization range downloads it, and none of it is new mail. Accounts created before the
    /// creation date was recorded have no date and keep every message.
    /// </summary>
    /// <remarks>
    /// The account's creation time comes from this device's clock, a message's time from the server's. Once the
    /// account has synchronized mail, a message up to <see cref="ClockSkewAllowance"/> older than the creation time
    /// is still new: a device clock that runs ahead (a virtual machine, a dual-boot clock in local time) would
    /// otherwise silence every notification until real time caught up. The first synchronization is all backfill,
    /// so it keeps the exact comparison.
    /// </remarks>
    internal static List<MailCopy> GetNotifiableMessages(IEnumerable<MailCopy> downloadedMessages, MailAccount account, bool hasSynchronizedBefore)
    {
        if (downloadedMessages == null)
            return [];

        if (account.CreatedAt is not { } createdAt)
            return downloadedMessages.ToList();

        var accountCreatedAtUtc = createdAt.AsStoredUtc();
        var newMailSinceUtc = hasSynchronizedBefore ? accountCreatedAtUtc - ClockSkewAllowance : accountCreatedAtUtc;

        return downloadedMessages
            .Where(message => message.CreationDate >= newMailSinceUtc)
            .ToList();
    }

    internal static readonly TimeSpan ClockSkewAllowance = TimeSpan.FromDays(1);

    /// <summary>
    /// Whether any mail folder of the account finished a synchronization before, or the account holds a mailbox
    /// delta (Gmail). A first pass is the initial download.
    /// </summary>
    private async Task<bool> HasSynchronizedMailBeforeAsync(MailAccount account)
    {
        if (!string.IsNullOrEmpty(account.SynchronizationDeltaIdentifier))
            return true;

        var folders = await _folderService.GetFoldersAsync(account.Id).ConfigureAwait(false);
        return folders.Any(folder => folder.LastSynchronizedDate.HasValue);
    }

    /// <summary>
    /// Tests IMAP server connectivity for the given server information.
    /// </summary>
    /// <param name="serverInformation">Server information to test</param>
    /// <returns>Test results indicating success or failure with details</returns>
    public Task<ImapConnectivityTestResults> TestImapConnectivityAsync(CustomServerInformation serverInformation)
        => TestImapConnectivityCoreAsync(serverInformation, () => _mailServerTestService.TestImapAsync(serverInformation));

    public Task<ImapConnectivityTestResults> TestImapConnectivityAsync(CustomServerInformation serverInformation, IOAuthTokenService oauthTokenService, Guid oauthTokenKey)
        => TestImapConnectivityCoreAsync(serverInformation, () => _mailServerTestService.TestImapAsync(serverInformation, oauthTokenService, oauthTokenKey));

    private async Task<ImapConnectivityTestResults> TestImapConnectivityCoreAsync(CustomServerInformation serverInformation, Func<Task> runTestAsync)
    {
        try
        {
            _logger.Information("Testing IMAP connectivity for {Server}:{Port}",
                              serverInformation.IncomingServer,
                              serverInformation.IncomingServerPort);

            await runTestAsync();

            _logger.Information("IMAP connectivity test successful");
            return ImapConnectivityTestResults.Success();
        }
        catch (MailServerCertificateException certificateException)
        {
            _logger.Warning("Mail server connectivity test requires certificate confirmation for {Protocol} {Host}:{Port}",
                certificateException.Failure.Protocol,
                certificateException.Failure.Host,
                certificateException.Failure.Port);
            return ImapConnectivityTestResults.CertificateUIRequired(certificateException.Failure);
        }
        catch (ImapClientPoolException clientPoolException)
        {
            if (TryGetCertificateException(clientPoolException, out var certificateException))
                return ImapConnectivityTestResults.CertificateUIRequired(certificateException.Failure);

            _logger.Error(clientPoolException, "IMAP connectivity test failed");
            return ImapConnectivityTestResults.Failure(clientPoolException.InnerException ?? clientPoolException);
        }
        catch (Exception exception)
        {
            if (TryGetCertificateException(exception, out var certificateException))
                return ImapConnectivityTestResults.CertificateUIRequired(certificateException.Failure);

            _logger.Error(exception, "IMAP connectivity test failed");
            return ImapConnectivityTestResults.Failure(exception);
        }
    }

    public static bool TryGetCertificateException(Exception exception, out MailServerCertificateException certificateException)
    {
        certificateException = exception?
            .GetInnerExceptions()
            .OfType<MailServerCertificateException>()
            .FirstOrDefault();
        return certificateException != null;
    }

    internal static bool IsDavProtocol(MailServerCertificateFailure failure)
        => failure?.Protocol is MailServerProtocol.CalDav or MailServerProtocol.CardDav;

    /// <summary>
    /// A rejected calendar or contacts server certificate never sets account attention, because attention would stop
    /// mail too. It is logged and shown once per certificate, with a way to the server settings where the user can
    /// review it.
    /// </summary>
    private async Task<bool> ReportDavCertificateFailureAsync(Guid accountId, Exception exception)
    {
        if (!TryGetCertificateException(exception, out var certificateException) || !IsDavProtocol(certificateException.Failure))
            return false;

        var failure = certificateException.Failure;
        var endpoint = $"{accountId}|{failure.Protocol}|{failure.Host}|{failure.Port}";
        var signature = $"{failure.CertificateSha256}|{failure.ChainStatusFlags}|{(int)failure.PolicyErrors}";

        if (_reportedDavCertificateFailures.TryGetValue(endpoint, out var previous) && string.Equals(previous, signature, StringComparison.Ordinal))
            return true;

        _reportedDavCertificateFailures[endpoint] = signature;

        _logger.Warning(
            "{Protocol} synchronization of account {AccountId} is paused: the certificate of {Host}:{Port} was not accepted (tier {Tier}, problems {Problems})",
            failure.Protocol,
            accountId,
            failure.Host,
            failure.Port,
            failure.Tier,
            failure.Problems);

        MailAccount account = null;
        try
        {
            account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Could not read account {AccountId} for the certificate notice", accountId);
        }

        var accountName = account?.Name ?? account?.Address ?? string.Empty;
        var message = string.Format(
            failure.Protocol == MailServerProtocol.CalDav
                ? Translator.Info_CalDavCertificateRejectedMessage
                : Translator.Info_CardDavCertificateRejectedMessage,
            accountName);

        _messenger.Send(new InfoBarMessageRequested(
            InfoBarMessageType.Warning,
            Translator.Info_DavCertificateRejectedTitle,
            message,
            Translator.Info_DavCertificateRejectedAction,
            () => _messenger.Send(new AccountServerSettingsNavigationRequested(accountId))));

        return true;
    }

    /// <summary>
    /// Starts a new mail synchronization for the given account.
    /// </summary>
    /// <param name="options">Mail synchronization options</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Synchronization result</returns>
    public async Task<MailSynchronizationResult> SynchronizeMailAsync(MailSynchronizationOptions options,
                                                                      CancellationToken cancellationToken = default)
    {
        if (options.Type == MailSynchronizationType.ExecuteRequests && HasPendingUndoAction(options.AccountId))
        {
            var pendingSynchronizer = await GetOrCreateSynchronizerAsync(options.AccountId).ConfigureAwait(false);

            if (pendingSynchronizer?.HasQueuedRequests() != true)
            {
                _logger.Debug("Deferring ExecuteRequests synchronization for account {AccountId} because an undoable action is still in its grace period.", options.AccountId);

                var result = MailSynchronizationResult.Canceled;
                return result;
            }
        }

        if (await IsSynchronizationBlockedByAttentionAsync(options.AccountId, "mail synchronization").ConfigureAwait(false))
        {
            var result = MailSynchronizationResult.Canceled;
            return result;
        }

        var synchronizer = await GetOrCreateSynchronizerAsync(options.AccountId);
        if (synchronizer == null)
        {
            _logger.Error("Could not find or create synchronizer for account {AccountId}", options.AccountId);

            var exception = new InvalidOperationException("Can't create/get synchronizer.");
            var result = MailSynchronizationResult
                .Failed(exception)
                .MergeIssues([SynchronizationIssue.FromException(exception, "MailSync")]);
            return result;
        }

        ResumeDeferredRequests(
            options.AccountId,
            synchronizer,
            request => options.Type == MailSynchronizationType.ExecuteRequests && IsMailExecutionRequest(request));

        if (options.Type is MailSynchronizationType.ExecuteRequests or MailSynchronizationType.FullFolders)
        {
            try
            {
                var queuedRetries = await _draftSyncRetryService
                    .QueueEligibleRetriesAsync(options.AccountId, synchronizer)
                    .ConfigureAwait(false);

                if (queuedRetries && options.Type == MailSynchronizationType.FullFolders)
                {
                    _messenger.Send(new NewMailSynchronizationRequested(new MailSynchronizationOptions
                    {
                        AccountId = options.AccountId,
                        Type = MailSynchronizationType.ExecuteRequests
                    }));
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Draft retry sweep failed for account {AccountId}", options.AccountId);
            }
        }

        _logger.Information("Starting mail synchronization for account {AccountId} with type {SyncType}",
                          options.AccountId, options.Type);

        var accountCancellationSource = _accountSynchronizationCancellationSources.GetOrAdd(options.AccountId, _ => new CancellationTokenSource());
        using var linkedCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            accountCancellationSource.Token);

        try
        {
            var hasSynchronizedBefore = await HasSynchronizedMailBeforeAsync(synchronizer.Account).ConfigureAwait(false);
            var result = await synchronizer.SynchronizeMailsAsync(options, linkedCancellationTokenSource.Token);

            _logger.Information("Mail synchronization completed for account {AccountId} with state {State}",
                              options.AccountId, result.CompletedState);

            await PersistSignInAttentionIfRequiredAsync(synchronizer.Account, result.Exception, result.AllIssues).ConfigureAwait(false);

            await PublishMailSynchronizationNotificationsAsync(result, synchronizer.Account, _notificationBuilder, _notificationsEnabled, _announcedMessageIds, hasSynchronizedBefore).ConfigureAwait(false);

            return result;
        }
        catch (OperationCanceledException)
        {
            _logger.Information("Mail synchronization canceled for account {AccountId}", options.AccountId);
            var result = MailSynchronizationResult.Canceled;
            return result;
        }
        catch (AccountAttentionRequiredException)
        {
            _logger.Information("Mail synchronization stopped for account {AccountId} because it needs attention.", options.AccountId);
            var result = MailSynchronizationResult.Canceled;
            return result;
        }
        catch (AuthenticationAttentionException authEx)
        {
            _logger.Warning("Account {AccountId} requires attention due to authentication issues", options.AccountId);
            await SetInvalidCredentialAttentionAsync(authEx.Account).ConfigureAwait(false);

            // Create app notification for authentication attention
            if (_notificationsEnabled)
                _notificationBuilder.CreateAttentionRequiredNotification(authEx.Account);

            var result = MailSynchronizationResult
                .Failed(authEx)
                .MergeIssues([SynchronizationIssue.FromException(authEx, "MailSync", SynchronizerErrorSeverity.AuthRequired)]);
            return result;
        }
        catch (Exception ex)
        {
            if (TryGetCertificateException(ex, out var certificateException) && !IsDavProtocol(certificateException.Failure))
            {
                await SetAttentionAsync(synchronizer.Account, AccountAttentionReason.CertificateValidationFailed).ConfigureAwait(false);
                if (_notificationsEnabled)
                    _notificationBuilder.CreateAttentionRequiredNotification(synchronizer.Account);
            }

            _logger.Error(ex, "Mail synchronization failed for account {AccountId}", options.AccountId);
            var result = MailSynchronizationResult
                .Failed(ex)
                .MergeIssues([SynchronizationIssue.FromException(ex, "MailSync")]);
            return result;
        }
        finally
        {
            if (synchronizer.State == AccountSynchronizerState.Idle)
            {
                PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(
                    options.AccountId,
                    SynchronizationProgressCategory.Mail));
            }
        }
    }

    /// <summary>
    /// Checks if there is an ongoing synchronization for the given account.
    /// </summary>
    /// <param name="accountId">Account ID to check</param>
    /// <returns>True if synchronization is ongoing, false otherwise</returns>
    public bool IsAccountSynchronizing(Guid accountId)
    {
        if (_synchronizerCache.TryGetValue(accountId, out var synchronizer))
        {
            return synchronizer.State == AccountSynchronizerState.Synchronizing ||
                   synchronizer.State == AccountSynchronizerState.ExecutingRequests;
        }

        return false;
    }

    public AccountSynchronizationProgress GetSynchronizationProgress(Guid accountId, SynchronizationProgressCategory category)
    {
        return category switch
        {
            SynchronizationProgressCategory.Calendar => _calendarSynchronizationProgress.TryGetValue(accountId, out var calendarProgress)
                ? calendarProgress
                : AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Calendar),
            SynchronizationProgressCategory.Contacts => _contactSynchronizationProgress.TryGetValue(accountId, out var contactProgress)
                ? contactProgress
                : AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Contacts),
            SynchronizationProgressCategory.Tasks => _taskSynchronizationProgress.TryGetValue(accountId, out var taskProgress)
                ? taskProgress
                : AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Tasks),
            _ => _mailSynchronizationProgress.TryGetValue(accountId, out var mailProgress)
                ? mailProgress
                : AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Mail)
        };
    }

    /// <summary>
    /// Queues a request to the corresponding account's synchronizer with optional synchronization triggering.
    /// Automatically determines whether to trigger mail or calendar synchronization based on the request type.
    /// </summary>
    /// <param name="request">Request to queue</param>
    /// <param name="accountId">Account ID to queue the request for</param>
    /// <param name="triggerSynchronization">Whether to automatically trigger synchronization after queuing the request</param>
    /// <param name="allowUndo">Whether undoable requests may wait in the undo grace period before execution</param>
    public async Task QueueRequestAsync(IRequestBase request, Guid accountId, bool triggerSynchronization, bool allowUndo = true)
        => await QueueRequestsAsync([request], accountId, triggerSynchronization, allowUndo).ConfigureAwait(false);

    public async Task QueueRequestsAsync(IEnumerable<IRequestBase> requests, Guid accountId, bool triggerSynchronization, bool allowUndo = true)
        => await QueueRequestPackAsync(
            new Dictionary<Guid, List<IRequestBase>>
            {
                [accountId] = requests?.Where(request => request != null).ToList() ?? []
            },
            triggerSynchronization,
            allowUndo).ConfigureAwait(false);

    public Task QueueRequestPackAsync(IReadOnlyDictionary<Guid, List<IRequestBase>> requestsByAccount, bool triggerSynchronization)
        => QueueRequestPackAsync(requestsByAccount, triggerSynchronization, allowUndo: true);

    public async Task<bool> CanImportMailAsync(Guid accountId)
        => (await GetOrCreateSynchronizerAsync(accountId).ConfigureAwait(false))?.SupportsMailImport == true;

    public async Task<bool> SupportsOnlineSearchAsync(Guid accountId)
        => (await GetOrCreateSynchronizerAsync(accountId).ConfigureAwait(false))?.SupportsOnlineSearch == true;

    public async Task<MailImportResult> ImportMailAsync(Guid accountId, MailImportPackage package, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);

        var synchronizer = await GetMailImportSynchronizerAsync(accountId).ConfigureAwait(false);
        return await synchronizer.ImportMailAsync(package, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IMailImportSession> OpenMailImportSessionAsync(Guid accountId)
        => (await GetMailImportSynchronizerAsync(accountId).ConfigureAwait(false)).OpenMailImportSession();

    private async Task<IWinoSynchronizerBase> GetMailImportSynchronizerAsync(Guid accountId)
    {
        var synchronizer = await GetOrCreateSynchronizerAsync(accountId).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"A synchronizer is not available for account {accountId}.");

        return synchronizer.SupportsMailImport
            ? synchronizer
            : throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, synchronizer.GetType()));
    }

    public void SuppressNewMailNotification(Guid accountId, string messageId)
    {
        var normalized = MailHeaderExtensions.NormalizeMessageId(messageId);
        if (string.IsNullOrEmpty(normalized))
            return;

        // Providers store the Message-ID with or without angle brackets.
        _announcedMessageIds.TryAdd(accountId, normalized);
        _announcedMessageIds.TryAdd(accountId, MailHeaderExtensions.ToHeaderMessageId(normalized));
    }

    private async Task QueueRequestPackAsync(IReadOnlyDictionary<Guid, List<IRequestBase>> requestsByAccount, bool triggerSynchronization, bool allowUndo)
    {
        var normalizedRequestsByAccount = requestsByAccount?
            .Where(pair => pair.Value?.Any(request => request != null) == true)
            .ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Where(request => request != null).ToList()) ?? [];

        if (normalizedRequestsByAccount.Count == 0)
            return;

        // Background synchronization keeps running while locked; only new user actions are refused here,
        // before any optimistic UI change. Packs already waiting in the undo timer still go out.
        if (_appLockService.AreActionsRefused)
            throw new AppLockedException();

        var allRequests = normalizedRequestsByAccount.Values.SelectMany(requests => requests).ToList();
        LogTracedRequests("accepted", allRequests);

        // Optimistic presentation is independent from provider availability. Apply first;
        // resolution or queue failures below revert the exact same request snapshots.
        _uiChanges.ApplyRequests(allRequests);

        var undoActionSettings = allowUndo ? CreateUndoActionSettings(allRequests) : null;

        if (undoActionSettings != null)
        {
            LogTracedRequests("undo-delay-started", allRequests);
            QueueUndoActionPack(normalizedRequestsByAccount, undoActionSettings);
            return;
        }

        foreach (var pair in normalizedRequestsByAccount)
        {
            try
            {
                await QueueRequestsCoreAsync(pair.Value, pair.Key, triggerSynchronization).ConfigureAwait(false);
            }
            catch
            {
                _uiChanges.RevertRequests(pair.Value);
                _uiChanges.CompleteRequests(pair.Value);
                throw;
            }
        }
    }

    private async Task QueueRequestsCoreAsync(IEnumerable<IRequestBase> requests, Guid accountId, bool triggerSynchronization)
    {
        var requestList = requests?.Where(request => request != null).ToList() ?? [];
        if (requestList.Count == 0)
            return;

        var synchronizer = await GetOrCreateSynchronizerAsync(accountId);
        if (synchronizer == null)
        {
            _logger.Error("Could not find or create synchronizer for account {AccountId} to queue {RequestCount} request(s)", accountId, requestList.Count);
            throw new InvalidOperationException($"A synchronizer is not available for account {accountId}.");
        }

        if (requestList.Count == 1)
        {
            _logger.Debug("Queuing request {RequestType} for account {AccountId}",
                         requestList[0].GetType().Name, accountId);
        }
        else
        {
            var requestSummary = string.Join(", ", requestList
                .GroupBy(request => request.GetType().Name)
                .OrderBy(group => group.Key)
                .Select(group => $"{group.Key} x{group.Count()}"));

            _logger.Debug("Queuing {RequestCount} requests for account {AccountId}: {RequestSummary}",
                         requestList.Count, accountId, requestSummary);
        }

        foreach (var request in requestList)
        {
            if (request is MailRequestBase mailRequest && mailRequest.Item.IsDraft &&
                request is SendDraftRequest or DeleteRequest or MoveRequest)
            {
                var current = await _draftUpdateCoordinator.StopAsync(accountId, mailRequest.Item.UniqueId).ConfigureAwait(false);
                if (current != null) DraftUpdateIdentity.From(current).Apply(mailRequest.Item);
            }
            synchronizer.QueueRequest(request);
            LogTracedRequests("synchronizer-queued", (IRequestBase[])[request], accountId);
        }

        RaiseRequestsQueued(accountId);

        if (triggerSynchronization)
        {
            PublishSynchronizationRequests(accountId, requestList);
        }
    }

    public event EventHandler<Guid> RequestsQueued;

    private void RaiseRequestsQueued(Guid accountId)
    {
        try
        {
            RequestsQueued?.Invoke(this, accountId);
        }
        catch (Exception ex)
        {
            // A host's listener must never fail the user's action.
            _logger.Warning(ex, "A queued request listener failed for account {AccountId}", accountId);
        }
    }

    public Task UndoLatestQueuedAction(IWinoSynchronizerBase synchronizer)
        => synchronizer == null
            ? Task.CompletedTask
            : UndoLatestQueuedAction(synchronizer.Account.Id);

    public bool IsDeleteRequestQueued(Guid accountId, Guid uniqueMailId)
    {
        lock (_undoActionPackLock)
        {
            return _pendingUndoActionPacks.Values
                .Where(pack => !pack.IsCompleted)
                .SelectMany(pack => pack.RequestsByAccount.TryGetValue(accountId, out var requests)
                    ? requests
                    : [])
                .OfType<DeleteRequest>()
                .Any(request => request.Item?.UniqueId == uniqueMailId);
        }
    }

    public Task<bool> UndoLatestQueuedAction(Guid accountId)
    {
        PendingUndoActionPack pendingPack = null;

        lock (_undoActionPackLock)
        {
            pendingPack = _pendingUndoActionPacks.Values
                .Where(pack => !pack.IsCompleted && pack.RequestsByAccount.ContainsKey(accountId))
                .OrderByDescending(pack => pack.CreatedAt)
                .FirstOrDefault();

            if (pendingPack == null)
                return Task.FromResult(false);

            pendingPack.IsCompleted = true;
            _pendingUndoActionPacks.TryRemove(pendingPack.Id, out _);
        }

        pendingPack.CancellationTokenSource.Cancel();
        pendingPack.CancellationTokenSource.Dispose();

        _uiChanges.RevertRequests(pendingPack.RequestsByAccount.Values.SelectMany(requests => requests));
        LogTracedRequests("undo-reverted", pendingPack.RequestsByAccount.Values.SelectMany(requests => requests), accountId);
        PublishUndoableMailActionPackChanged(pendingPack, UndoableMailActionPackState.Undone);

        _logger.Information("Undid queued action pack {PackId} for account {AccountId}", pendingPack.Id, accountId);
        return Task.FromResult(true);
    }

    private void QueueUndoActionPack(Dictionary<Guid, List<IRequestBase>> requestsByAccount, UndoActionSettings undoActionSettings)
    {
        var allRequests = requestsByAccount.Values.SelectMany(requests => requests).ToList();
        var pack = new PendingUndoActionPack
        {
            Id = Guid.NewGuid(),
            RequestsByAccount = requestsByAccount,
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(undoActionSettings.IntervalInSeconds),
            IntervalInSeconds = undoActionSettings.IntervalInSeconds,
            RequiresFolderSynchronizationByAccount = requestsByAccount
                .Where(pair => pair.Value.Any(RequiresFolderRefreshAfterExecution))
                .Select(pair => pair.Key)
                .ToHashSet()
        };
        pack.VisibleMailActionPack = CreateVisibleMailActionPack(pack, undoActionSettings);

        _uiChanges.ApplyRequests(allRequests);

        lock (_undoActionPackLock)
        {
            _pendingUndoActionPacks[pack.Id] = pack;
        }

        _ = RunUndoActionPackTimerAsync(pack);
        PublishUndoableMailActionPackChanged(pack, UndoableMailActionPackState.Queued);

        _logger.Debug("Queued undoable action pack {PackId} with {RequestCount} request(s) for {AccountCount} account(s)",
            pack.Id,
            allRequests.Count,
            requestsByAccount.Count);
    }

    private async Task RunUndoActionPackTimerAsync(PendingUndoActionPack pack)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(pack.IntervalInSeconds), pack.CancellationTokenSource.Token).ConfigureAwait(false);
            await PromoteUndoActionPackAsync(pack.Id).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task PromoteUndoActionPackAsync(Guid packId)
    {
        PendingUndoActionPack pack = null;

        lock (_undoActionPackLock)
        {
            if (!_pendingUndoActionPacks.TryRemove(packId, out pack) || pack.IsCompleted)
                return;

            pack.IsCompleted = true;
        }

        pack.CancellationTokenSource.Dispose();
        PublishUndoableMailActionPackChanged(pack, UndoableMailActionPackState.Expired);

        foreach (var pair in pack.RequestsByAccount)
        {
            LogTracedRequests("undo-delay-expired", pair.Value, pair.Key);
            await QueueRequestsCoreAsync(pair.Value, pair.Key, triggerSynchronization: true).ConfigureAwait(false);

            if (pack.RequiresFolderSynchronizationByAccount.Contains(pair.Key))
            {
                _messenger.Send(new NewMailSynchronizationRequested(new MailSynchronizationOptions
                {
                    AccountId = pair.Key,
                    Type = MailSynchronizationType.FoldersOnly
                }));
            }
        }

        _logger.Debug("Promoted undoable action pack {PackId} for execution", pack.Id);
    }

    private void LogTracedRequests(string stage, IEnumerable<IRequestBase> requests, Guid? accountId = null)
    {
        foreach (var request in requests.Where(request => request?.Trace != null))
        {
            _logger.Information(
                "Request trace {RequestSource}/{RequestMessageId}: {RequestStage} {RequestType} for account {AccountId}",
                request.Trace.Source,
                request.Trace.MessageId,
                stage,
                request.GetType().Name,
                accountId);
        }
    }

    public bool HasPendingUndoAction(Guid accountId)
    {
        lock (_undoActionPackLock)
        {
            return _pendingUndoActionPacks.Values.Any(pack => !pack.IsCompleted && pack.RequestsByAccount.ContainsKey(accountId));
        }
    }

    private static bool RequiresFolderRefreshAfterExecution(IRequestBase request)
        => request is DeleteFolderRequest or CreateSubFolderRequest or CreateRootFolderRequest;

    private void PublishSynchronizationRequests(Guid accountId, IReadOnlyCollection<IRequestBase> requests)
    {
        var hasCalendarRequests = requests.Any(request => request is ICalendarActionRequest);
        var hasContactRequests = requests.Any(request => request is IContactActionRequest);
        var hasTaskRequests = requests.Any(request => request is ITaskActionRequest);
        var hasMailRequests = requests.Any(request => request is IMailActionRequest or IFolderActionRequest or ICategoryActionRequest);

        if (hasCalendarRequests)
        {
            _logger.Debug("Publishing calendar synchronization request for account {AccountId}", accountId);
            _messenger.Send(new NewCalendarSynchronizationRequested(new CalendarSynchronizationOptions
            {
                AccountId = accountId,
                Type = CalendarSynchronizationType.ExecuteRequests
            }));
        }

        if (hasContactRequests)
        {
            foreach (var addressBookId in requests.OfType<IContactActionRequest>().Select(request => request.AddressBookId).Distinct())
            {
                _logger.Debug("Publishing contact synchronization request for account {AccountId} and address book {AddressBookId}", accountId, addressBookId);
                _messenger.Send(new NewContactSynchronizationRequested(new ContactSynchronizationOptions
                {
                    AccountId = accountId,
                    AddressBookId = addressBookId,
                    Type = ContactSynchronizationType.ExecuteRequests
                }));
            }
        }

        if (hasTaskRequests)
        {
            _logger.Debug("Publishing task synchronization request for account {AccountId}", accountId);
            _messenger.Send(new NewTaskSynchronizationRequested(new TaskSynchronizationOptions
            {
                AccountId = accountId,
                Type = TaskSynchronizationType.ExecuteRequests
            }));
        }

        if (hasMailRequests || (!hasCalendarRequests && !hasContactRequests && !hasTaskRequests))
        {
            _logger.Debug("Publishing mail synchronization request for account {AccountId}", accountId);
            _messenger.Send(new NewMailSynchronizationRequested(new MailSynchronizationOptions
            {
                AccountId = accountId,
                Type = MailSynchronizationType.ExecuteRequests
            }));
        }
    }

    private UndoActionSettings CreateUndoActionSettings(IReadOnlyCollection<IRequestBase> allRequests)
    {
        if (allRequests.Count == 0)
            return null;

        if (allRequests.All(request => request is SendDraftRequest))
        {
            // Wino sends a scheduled draft by itself; nobody is there to undo it.
            if (allRequests.Any(request => request is SendDraftRequest { Request.ScheduledSendId: not null }))
                return null;

            if (_preferencesService?.IsUndoSendingDraftsEnabled != true)
                return null;

            return new UndoActionSettings(
                Translator.UndoActions_SendDraftInfoBarTitle,
                Translator.UndoActions_SendDraftInfoBarMessage,
                InfoBarMessageType.Information,
                Math.Clamp(_preferencesService?.UndoSendingDraftsIntervalInSeconds ?? 5, 1, 10));
        }

        if (allRequests.All(request => request is TaskActionRequest { AllowUndo: true }))
        {
            var taskRequests = allRequests.Cast<TaskActionRequest>().ToList();
            var moved = taskRequests.Count(request => request.Operation == TaskSynchronizerOperation.UpdateTask &&
                                                      request.OriginalTask is { } original && request.Task is { } task && original.TaskListId != task.TaskListId);

            // A completion pack can also hold the next occurrence of a recurring task; only the completions count.
            string title;
            if (taskRequests.All(request => request.Operation == TaskSynchronizerOperation.DeleteTask))
                title = taskRequests.Count == 1 ? Translator.UndoActions_TaskDeleted : string.Format(Translator.UndoActions_TasksDeleted, taskRequests.Count);
            else if (moved > 0)
                title = moved == 1 ? Translator.UndoActions_TaskMoved : string.Format(Translator.UndoActions_TasksMoved, moved);
            else
            {
                var completed = taskRequests.Count(request => request.Operation == TaskSynchronizerOperation.UpdateTask);
                title = completed <= 1 ? Translator.UndoActions_TaskCompleted : string.Format(Translator.UndoActions_TasksCompleted, completed);
            }

            return new UndoActionSettings(title, string.Empty, InfoBarMessageType.Information, TaskUndoIntervalInSeconds, UndoableActionKind.Task);
        }

        if (allRequests.All(IsDeleteMailRequest))
        {
            if (_preferencesService?.IsUndoDeletingMailsEnabled != true)
                return null;

            return new UndoActionSettings(
                Translator.UndoActions_DeleteMailInfoBarTitle,
                Translator.UndoActions_DeleteMailInfoBarMessage,
                InfoBarMessageType.Information,
                Math.Clamp(_preferencesService?.UndoDeletingMailsIntervalInSeconds ?? 5, 1, 10));
        }

        return null;
    }

    private static UndoableMailActionPack CreateVisibleMailActionPack(PendingUndoActionPack pack, UndoActionSettings undoActionSettings)
    {
        return new UndoableMailActionPack(
            pack.Id,
            pack.RequestsByAccount.Keys.ToList(),
            undoActionSettings.Title,
            undoActionSettings.Severity,
            pack.ExpiresAt,
            pack.IntervalInSeconds)
        {
            Kind = undoActionSettings.Kind
        };
    }

    private static bool IsDeleteMailRequest(IRequestBase request)
        => request is DeleteRequest
           || request is MoveRequest { ToFolder.SpecialFolderType: SpecialFolderType.Deleted };

    private void PublishUndoableMailActionPackChanged(PendingUndoActionPack pack, UndoableMailActionPackState state)
    {
        if (pack.VisibleMailActionPack == null)
            return;

        _messenger.Send(new UndoableMailActionPackChanged(pack.VisibleMailActionPack, state));
    }

    /// <summary>
    /// Handles folder synchronization for the given account.
    /// </summary>
    /// <param name="accountId">Account ID to synchronize folders for</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Synchronization result</returns>
    public async Task<MailSynchronizationResult> SynchronizeFoldersAsync(Guid accountId,
                                                                         CancellationToken cancellationToken = default)
    {
        var options = new MailSynchronizationOptions
        {
            AccountId = accountId,
            Type = MailSynchronizationType.FoldersOnly
        };

        return await SynchronizeMailAsync(options, cancellationToken);
    }

    /// <summary>
    /// Handles alias synchronization for the given account.
    /// </summary>
    /// <param name="accountId">Account ID to synchronize aliases for</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Synchronization result</returns>
    public async Task<MailSynchronizationResult> SynchronizeAliasesAsync(Guid accountId,
                                                                         CancellationToken cancellationToken = default)
    {
        var options = new MailSynchronizationOptions
        {
            AccountId = accountId,
            Type = MailSynchronizationType.Alias
        };

        return await SynchronizeMailAsync(options, cancellationToken);
    }

    /// <summary>
    /// Handles category synchronization for the given account.
    /// </summary>
    /// <param name="accountId">Account ID to synchronize categories for</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Synchronization result</returns>
    public async Task<MailSynchronizationResult> SynchronizeCategoriesAsync(Guid accountId,
                                                                            CancellationToken cancellationToken = default)
    {
        var options = new MailSynchronizationOptions
        {
            AccountId = accountId,
            Type = MailSynchronizationType.Categories
        };

        return await SynchronizeMailAsync(options, cancellationToken);
    }

    /// <summary>
    /// Handles profile synchronization for the given account.
    /// </summary>
    /// <param name="accountId">Account ID to synchronize profile for</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Synchronization result</returns>
    public async Task<MailSynchronizationResult> SynchronizeProfileAsync(Guid accountId,
                                                                         CancellationToken cancellationToken = default)
    {
        var options = new MailSynchronizationOptions
        {
            AccountId = accountId,
            Type = MailSynchronizationType.UpdateProfile
        };

        return await SynchronizeMailAsync(options, cancellationToken);
    }

    /// <summary>
    /// Handles calendar synchronization for the given account.
    /// </summary>
    /// <param name="options">Calendar synchronization options</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Synchronization result</returns>
    public async Task<CalendarSynchronizationResult> SynchronizeCalendarAsync(CalendarSynchronizationOptions options,
                                                                               CancellationToken cancellationToken = default)
        => options.Type == CalendarSynchronizationType.Strict
            ? await SynchronizeCalendarStrictAsync(options, cancellationToken).ConfigureAwait(false)
            : await RunCalendarSynchronizationWithLockAsync(
                options.AccountId,
                cancellationToken,
                () => SynchronizeCalendarCoreAsync(options, cancellationToken, reportState: true)).ConfigureAwait(false);

    public async Task<ContactSynchronizationResult> SynchronizeContactsAsync(
        ContactSynchronizationOptions options,
        CancellationToken cancellationToken = default)
    {
        // Same gate as mail and calendar: a sign-in the user has not redone yet can only fail.
        if (await IsSynchronizationBlockedByAttentionAsync(options.AccountId, "contact synchronization").ConfigureAwait(false))
        {
            return ContactSynchronizationResult.Canceled;
        }

        var synchronizer = await GetOrCreateSynchronizerAsync(options.AccountId).ConfigureAwait(false);
        if (synchronizer is null)
            return ContactSynchronizationResult.Failed(new InvalidOperationException("Can't create/get synchronizer."));

        ResumeDeferredRequests(
            options.AccountId,
            synchronizer,
            request => options.Type == ContactSynchronizationType.ExecuteRequests && request is IContactActionRequest);

        var accountCancellationSource = _accountSynchronizationCancellationSources.GetOrAdd(options.AccountId, _ => new CancellationTokenSource());
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, accountCancellationSource.Token);

        try
        {
            PublishSynchronizationProgress(new AccountSynchronizationProgress(
                options.AccountId,
                SynchronizationProgressCategory.Contacts,
                true,
                true,
                0,
                0,
                0,
                "Synchronizing contacts...",
                AccountSynchronizerState.Synchronizing));

            var result = await synchronizer.SynchronizeContactsAsync(options, linkedSource.Token).ConfigureAwait(false);
            if (result.Exception is AuthenticationAttentionException authenticationException)
            {
                var account = authenticationException.Account ?? await _accountService.GetAccountAsync(options.AccountId).ConfigureAwait(false);
                // A local-backed mode has no provider consent to renew, so it never asks for a sign-in.
                if (account is not null && account.ContactIntegrationSource != AccountIntegrationSource.Local)
                {
                    account.IsContactReauthorizationRequired = true;
                    await _accountService.UpdateAccountAsync(account).ConfigureAwait(false);
                }
            }

            await ReportDavCertificateFailureAsync(options.AccountId, result.Exception).ConfigureAwait(false);
            return result;
        }
        catch (AuthenticationAttentionException ex)
        {
            var account = ex.Account ?? await _accountService.GetAccountAsync(options.AccountId).ConfigureAwait(false);
            // A local-backed mode has no provider consent to renew, so it never asks for a sign-in.
            if (account is not null && account.ContactIntegrationSource != AccountIntegrationSource.Local)
            {
                account.IsContactReauthorizationRequired = true;
                await _accountService.UpdateAccountAsync(account).ConfigureAwait(false);
            }

            return ContactSynchronizationResult.Failed(ex);
        }
        catch (OperationCanceledException)
        {
            return ContactSynchronizationResult.Canceled;
        }
        catch (Exception ex)
        {
            if (!await ReportDavCertificateFailureAsync(options.AccountId, ex).ConfigureAwait(false))
                _logger.Error(ex, "Contact synchronization failed for account {AccountId}.", options.AccountId);

            return ContactSynchronizationResult.Failed(ex);
        }
        finally
        {
            PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(options.AccountId, SynchronizationProgressCategory.Contacts));
        }
    }

    public async Task<TaskSynchronizationResult> SynchronizeTasksAsync(
        TaskSynchronizationOptions options,
        CancellationToken cancellationToken = default)
    {
        if (options is null)
            return TaskSynchronizationResult.Failed(new ArgumentNullException(nameof(options)));

        if (await IsSynchronizationBlockedByAttentionAsync(options.AccountId, "task synchronization").ConfigureAwait(false))
        {
            return TaskSynchronizationResult.Canceled;
        }

        var synchronizer = await GetOrCreateSynchronizerAsync(options.AccountId).ConfigureAwait(false);
        if (synchronizer is null)
            return TaskSynchronizationResult.Failed(new InvalidOperationException("Can't create/get synchronizer."));

        // Every automatic Google Tasks pull passes the coordinator's quota gate; a user-initiated pull always runs. A gated
        // pull still sends the account's queued task requests, and the ExecuteRequests run publishes the usual progress
        // and completion for the caller.
        if (options.Type != TaskSynchronizationType.ExecuteRequests && !options.IsUserInitiated)
        {
            if (!await _taskQuota.TryBeginTaskPullAsync(synchronizer.Account).ConfigureAwait(false))
            {
                options = new TaskSynchronizationOptions
                {
                    AccountId = options.AccountId,
                    Type = TaskSynchronizationType.ExecuteRequests
                };
            }
        }

        ResumeDeferredRequests(
            options.AccountId,
            synchronizer,
            request => options.Type == TaskSynchronizationType.ExecuteRequests && request is ITaskActionRequest);

        var accountCancellationSource = _accountSynchronizationCancellationSources.GetOrAdd(options.AccountId, _ => new CancellationTokenSource());
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, accountCancellationSource.Token);
        try
        {
            PublishSynchronizationProgress(new AccountSynchronizationProgress(
                options.AccountId,
                SynchronizationProgressCategory.Tasks,
                true,
                true,
                0,
                0,
                0,
                "Synchronizing tasks...",
                AccountSynchronizerState.Synchronizing));

            var result = await synchronizer.SynchronizeTasksAsync(options, linkedSource.Token).ConfigureAwait(false);
            if (result.Exception is AuthenticationAttentionException authenticationException)
            {
                var account = authenticationException.Account ?? await _accountService.GetAccountAsync(options.AccountId).ConfigureAwait(false);
                // A local-backed mode has no provider consent to renew, so it never asks for a sign-in.
                if (account is not null && account.TaskIntegrationSource != AccountIntegrationSource.Local)
                {
                    account.IsTaskReauthorizationRequired = true;
                    await _accountService.UpdateAccountAsync(account).ConfigureAwait(false);
                }
            }
            else if (result.CompletedState == SynchronizationCompletedState.Success &&
                     options.Type != TaskSynchronizationType.ExecuteRequests &&
                     synchronizer.Account.TaskIntegrationSource != AccountIntegrationSource.Local)
            {
                synchronizer.Account.IsTaskReauthorizationRequired = false;
                var persistedAccount = await _accountService.GetAccountAsync(options.AccountId).ConfigureAwait(false);
                if (persistedAccount?.IsTaskReauthorizationRequired == true)
                {
                    persistedAccount.IsTaskReauthorizationRequired = false;
                    await _accountService.UpdateAccountAsync(persistedAccount).ConfigureAwait(false);
                }
            }
            return result;
        }
        catch (AuthenticationAttentionException ex)
        {
            var account = ex.Account ?? await _accountService.GetAccountAsync(options.AccountId).ConfigureAwait(false);
            // A local-backed mode has no provider consent to renew, so it never asks for a sign-in.
            if (account is not null && account.TaskIntegrationSource != AccountIntegrationSource.Local)
            {
                account.IsTaskReauthorizationRequired = true;
                await _accountService.UpdateAccountAsync(account).ConfigureAwait(false);
            }
            return TaskSynchronizationResult.Failed(ex);
        }
        catch (OperationCanceledException)
        {
            return TaskSynchronizationResult.Canceled;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Task synchronization failed for account {AccountId}.", options.AccountId);
            return TaskSynchronizationResult.Failed(ex);
        }
        finally
        {
            PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(options.AccountId, SynchronizationProgressCategory.Tasks));
        }
    }

    private async Task<CalendarSynchronizationResult> SynchronizeCalendarStrictAsync(
        CalendarSynchronizationOptions options,
        CancellationToken cancellationToken)
    {
        var metadataOptions = new CalendarSynchronizationOptions
        {
            AccountId = options.AccountId,
            Type = CalendarSynchronizationType.CalendarMetadata,
            SynchronizationCalendarIds = options.SynchronizationCalendarIds
        };

        var eventOptions = new CalendarSynchronizationOptions
        {
            AccountId = options.AccountId,
            Type = CalendarSynchronizationType.CalendarEvents,
            SynchronizationCalendarIds = options.SynchronizationCalendarIds
        };

        return await RunCalendarSynchronizationWithLockAsync(options.AccountId, cancellationToken, async () =>
        {
            try
            {
                PublishCalendarSynchronizationState(
                    options.AccountId,
                    CalendarSynchronizationType.Strict,
                    isSynchronizationInProgress: true,
                    Translator.SyncAction_SynchronizingCalendarMetadata);

                var metadataResult = await SynchronizeCalendarCoreAsync(metadataOptions, cancellationToken, reportState: false).ConfigureAwait(false);
                if (metadataResult.CompletedState is SynchronizationCompletedState.Failed or SynchronizationCompletedState.Canceled)
                {
                    return metadataResult;
                }

                PublishCalendarSynchronizationState(
                    options.AccountId,
                    CalendarSynchronizationType.Strict,
                    isSynchronizationInProgress: true,
                    Translator.SyncAction_SynchronizingCalendarEvents);

                return await SynchronizeCalendarCoreAsync(eventOptions, cancellationToken, reportState: false).ConfigureAwait(false);
            }
            finally
            {
                PublishCalendarSynchronizationState(options.AccountId, CalendarSynchronizationType.Strict, isSynchronizationInProgress: false);
            }
        }).ConfigureAwait(false);
    }

    private async Task<CalendarSynchronizationResult> SynchronizeCalendarCoreAsync(
        CalendarSynchronizationOptions options,
        CancellationToken cancellationToken,
        bool reportState)
    {
        if (await IsSynchronizationBlockedByAttentionAsync(options.AccountId, "calendar synchronization").ConfigureAwait(false))
        {
            var result = CalendarSynchronizationResult.Canceled;
            return result;
        }

        var synchronizer = await GetOrCreateSynchronizerAsync(options.AccountId);
        if (synchronizer == null)
        {
            _logger.Error("Could not find or create synchronizer for account {AccountId}", options.AccountId);
            var exception = new InvalidOperationException("Can't create/get synchronizer.");
            var result = CalendarSynchronizationResult
                .Failed(exception)
                .MergeIssues([SynchronizationIssue.FromException(exception, "CalendarSync")]);
            return result;
        }

        ResumeDeferredRequests(
            options.AccountId,
            synchronizer,
            request => options.Type == CalendarSynchronizationType.ExecuteRequests && request is ICalendarActionRequest);

        _logger.Information("Starting calendar synchronization for account {AccountId} with type {SyncType}",
                          options.AccountId, options.Type);

        if (reportState)
        {
            PublishCalendarSynchronizationState(
                options.AccountId,
                options.Type,
                isSynchronizationInProgress: true,
                GetCalendarSynchronizationStatus(options.Type));
        }

        var accountCancellationSource = _accountSynchronizationCancellationSources.GetOrAdd(options.AccountId, _ => new CancellationTokenSource());
        using var linkedCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            accountCancellationSource.Token);

        try
        {
            var result = await synchronizer.SynchronizeCalendarEventsAsync(options, linkedCancellationTokenSource.Token);
            var downloadedEventCount = result.DownloadedEvents?.Count() ?? 0;

            _logger.Information("Calendar synchronization completed for account {AccountId} with state {State}",
                              options.AccountId, result.CompletedState);

            await PersistSignInAttentionIfRequiredAsync(synchronizer.Account, result.Exception, result.AllIssues).ConfigureAwait(false);
            await ReportDavCertificateFailureAsync(options.AccountId, result.Exception).ConfigureAwait(false);

            if (_notificationsEnabled && downloadedEventCount > 0)
            {
                await _notificationBuilder.AddCalendarTaskbarBadgeCountAsync(downloadedEventCount).ConfigureAwait(false);
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            _logger.Information("Calendar synchronization canceled for account {AccountId}", options.AccountId);
            var result = CalendarSynchronizationResult.Canceled;
            return result;
        }
        catch (AccountAttentionRequiredException)
        {
            _logger.Information("Calendar synchronization stopped for account {AccountId} because it needs attention.", options.AccountId);
            var result = CalendarSynchronizationResult.Canceled;
            return result;
        }
        catch (AuthenticationAttentionException authEx)
        {
            _logger.Warning("Account {AccountId} requires attention due to authentication issues", options.AccountId);
            await SetInvalidCredentialAttentionAsync(authEx.Account).ConfigureAwait(false);

            // Create app notification for authentication attention
            if (_notificationsEnabled)
                _notificationBuilder.CreateAttentionRequiredNotification(authEx.Account);

            var result = CalendarSynchronizationResult
                .Failed(authEx)
                .MergeIssues([SynchronizationIssue.FromException(authEx, "CalendarSync", SynchronizerErrorSeverity.AuthRequired)]);
            return result;
        }
        catch (Exception ex)
        {
            if (!await ReportDavCertificateFailureAsync(options.AccountId, ex).ConfigureAwait(false))
                _logger.Error(ex, "Calendar synchronization failed for account {AccountId}", options.AccountId);

            var result = CalendarSynchronizationResult
                .Failed(ex)
                .MergeIssues([SynchronizationIssue.FromException(ex, "CalendarSync")]);
            return result;
        }
        finally
        {
            if (reportState)
            {
                PublishCalendarSynchronizationState(options.AccountId, options.Type, isSynchronizationInProgress: false);
            }
        }
    }

    public async Task<DraftUpdateIdentity> UpdateDraftAsync(DraftUpdateSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        var draft = await _draftMailService.GetSingleMailItemAsync(snapshot.UniqueId).ConfigureAwait(false);
        if (draft?.AssignedAccount?.Id != snapshot.AccountId || !draft.IsDraft || draft.IsLocalDraft)
            return null;

        cancellationToken.ThrowIfCancellationRequested();
        if (await IsSynchronizationBlockedByAttentionAsync(snapshot.AccountId, "draft update").ConfigureAwait(false))
            return null;

        var synchronizer = _synchronizerCache.TryGetValue(snapshot.AccountId, out var existing)
            ? existing : await GetOrCreateSynchronizerAsync(snapshot.AccountId).ConfigureAwait(false);
        if (synchronizer == null) throw new InvalidOperationException("Draft account is unavailable.");
        return await synchronizer.UpdateDraftAsync(snapshot, draft, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads a MIME message for the given mail item.
    /// </summary>
    /// <param name="mailItem">Mail item to download</param>
    /// <param name="accountId">Account ID that owns the mail item</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Downloaded MIME content path</returns>
    public async Task<string> DownloadMimeMessageAsync(MailCopy mailItem, Guid accountId,
                                                       CancellationToken cancellationToken = default)
    {
        if (await IsSynchronizationBlockedByAttentionAsync(accountId, "MIME download").ConfigureAwait(false))
        {
            return null;
        }

        MimeDownloadOutcome outcome;

        try
        {
            outcome = await _mimeDownloads.RunAsync(accountId, mailItem.FileId, MimeDownloadPriority.OnDemand,
                token => DownloadMimeCoreAsync(mailItem, accountId, logProgress: true, token), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            _logger.Error(ex, "Failed to download MIME message for mail item {MailItemId}", mailItem.Id);
            return null;
        }

        switch (outcome.Result)
        {
            case MimeDownloadResult.Downloaded:
            case MimeDownloadResult.AlreadyPresent:
                return mailItem.Id.ToString();
            case MimeDownloadResult.NotFound:
                _logger.Warning("MIME message for mail item {MailItemId} no longer exists on server. Removed locally.", mailItem.Id);
                return null;
            default:
                if (outcome.Error != null)
                    _logger.Error(outcome.Error, "Failed to download MIME message for mail item {MailItemId}", mailItem.Id);
                return null;
        }
    }

    public async Task<MimeDownloadResult> TryDownloadMimeAsync(MailCopy mailItem, Guid accountId, MimeDownloadPriority priority,
                                                               CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mailItem);

        if (await _mimeFiles.IsMimeExistAsync(accountId, mailItem.FileId).ConfigureAwait(false))
            return MimeDownloadResult.AlreadyPresent;

        if (await IsSynchronizationBlockedByAttentionAsync(accountId, "MIME download").ConfigureAwait(false))
            return MimeDownloadResult.AuthenticationFailed;

        var outcome = await _mimeDownloads.RunAsync(accountId, mailItem.FileId, priority,
            token => DownloadMimeCoreAsync(mailItem, accountId, logProgress: priority == MimeDownloadPriority.OnDemand, token),
            cancellationToken).ConfigureAwait(false);

        // A provider can answer without content (Gmail without raw data, a refused local write); nothing was stored then.
        if (outcome.Result == MimeDownloadResult.Downloaded
            && !await _mimeFiles.IsMimeExistAsync(accountId, mailItem.FileId).ConfigureAwait(false))
            return MimeDownloadResult.Failed;

        return outcome.Result;
    }

    /// <summary>
    /// Runs the provider download and classifies its end. Only cancellation of <paramref name="cancellationToken"/>
    /// throws, so a caller that shares the download can tell it from a failure.
    /// </summary>
    private async Task<MimeDownloadOutcome> DownloadMimeCoreAsync(MailCopy mailItem, Guid accountId, bool logProgress,
                                                                  CancellationToken cancellationToken)
    {
        var synchronizer = await GetOrCreateSynchronizerAsync(accountId).ConfigureAwait(false);
        if (synchronizer == null)
        {
            if (logProgress)
                _logger.Error("Could not find or create synchronizer for account {AccountId} to download MIME", accountId);

            return new MimeDownloadOutcome(MimeDownloadResult.Failed);
        }

        if (logProgress)
            _logger.Debug("Downloading MIME message for mail item {MailItemId}", mailItem.Id);

        try
        {
            await synchronizer.DownloadMissingMimeMessageAsync(mailItem, null, cancellationToken).ConfigureAwait(false);

            return new MimeDownloadOutcome(MimeDownloadResult.Downloaded);
        }
        catch (SynchronizerEntityNotFoundException ex)
        {
            return new MimeDownloadOutcome(MimeDownloadResult.NotFound, ex);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (await IsThrottlingFailureAsync(accountId, ex).ConfigureAwait(false))
                return new MimeDownloadOutcome(MimeDownloadResult.Throttled, ex);

            if (await IsAuthenticationFailureAsync(accountId, ex).ConfigureAwait(false))
                return new MimeDownloadOutcome(MimeDownloadResult.AuthenticationFailed, ex);

            return new MimeDownloadOutcome(MimeDownloadFailure.IsConnectionFailure(ex, cancellationToken)
                ? MimeDownloadResult.Offline
                : MimeDownloadResult.Failed, ex);
        }
    }

    private async Task<bool> IsAuthenticationFailureAsync(Guid accountId, Exception exception)
    {
        try
        {
            var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false);
            return account != null && MimeDownloadFailure.IsAuthenticationFailure(_providers, account, exception);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task<bool> IsThrottlingFailureAsync(Guid accountId, Exception exception)
    {
        try
        {
            var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false);
            return account != null && _providers.Find(account.ProviderType)?.IsThrottlingFailure(exception) == true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Downloads a calendar attachment using the appropriate synchronizer.
    /// </summary>
    public async Task DownloadCalendarAttachmentAsync(
        Wino.Core.Domain.Entities.Calendar.CalendarItem calendarItem,
        Wino.Core.Domain.Entities.Calendar.CalendarAttachment attachment,
        string localFilePath,
        CancellationToken cancellationToken = default)
    {
        if (calendarItem == null)
            throw new ArgumentNullException(nameof(calendarItem));

        if (attachment == null)
            throw new ArgumentNullException(nameof(attachment));

        var accountId = calendarItem.AssignedCalendar?.AccountId ?? Guid.Empty;
        if (accountId == Guid.Empty)
            throw new InvalidOperationException("Calendar item does not have an assigned account.");

        if (calendarItem.AssignedCalendar.IsAdded)
        {
            await LocalCalendarOperationHandler.CopyStoredAttachmentAsync(attachment, localFilePath, _calendarService).ConfigureAwait(false);
            return;
        }

        if (await _accountService.GetAccountAsync(accountId).ConfigureAwait(false) is { } account && account.IsNetworkAccessBlocked())
            throw new AccountAttentionRequiredException(account);

        var synchronizer = await GetOrCreateSynchronizerAsync(accountId);

        if (synchronizer == null)
        {
            _logger.Error("Could not find or create synchronizer for account {AccountId} to download calendar attachment", accountId);
            throw new InvalidOperationException("No synchronizer available for downloading calendar attachment.");
        }

        _logger.Debug("Downloading calendar attachment {AttachmentId} for calendar item {CalendarItemId}",
                     attachment.Id, calendarItem.Id);

        try
        {
            await synchronizer.DownloadCalendarAttachmentAsync(
                calendarItem,
                attachment,
                localFilePath,
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to download calendar attachment {AttachmentId}", attachment.Id);
            throw;
        }
    }

    /// <summary>
    /// Creates a new synchronizer for a newly added account.
    /// </summary>
    /// <param name="account">Account to create synchronizer for</param>
    /// <returns>Created synchronizer</returns>
    public IWinoSynchronizerBase CreateSynchronizerForAccount(MailAccount account)
    {
        try
        {
            var synchronizer = _concreteSynchronizerFactory.CreateNewSynchronizer(account);

            _logger.Information("Created new synchronizer for account {AccountName} ({AccountId})",
                              account.Name, account.Id);

            return synchronizer;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to create synchronizer for account {AccountName} ({AccountId})",
                        account.Name, account.Id);
            return null;
        }
    }

    /// <summary>
    /// Cancels all in-flight synchronizations for the given account.
    /// </summary>
    /// <param name="accountId">Account ID to cancel synchronizations for</param>
    public Task CancelSynchronizationsAsync(Guid accountId)
    {
        if (_accountSynchronizationCancellationSources.TryRemove(accountId, out var cancellationSource))
        {
            try
            {
                if (!cancellationSource.IsCancellationRequested)
                {
                    cancellationSource.Cancel();
                }
            }
            catch (ObjectDisposedException)
            {
                // no-op
            }
            finally
            {
                cancellationSource.Dispose();
            }

            _logger.Information("Canceled ongoing synchronizations for account {AccountId}", accountId);
        }

        PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Mail));
        PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Calendar));
        PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Contacts));
        PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Tasks));

        return Task.CompletedTask;
    }

    /// <summary>
    /// Destroys the synchronizer for the given account.
    /// </summary>
    /// <param name="accountId">Account ID to destroy synchronizer for</param>
    public async Task DestroySynchronizerAsync(Guid accountId)
    {
        _mimeDownloads.CancelAccount(accountId);
        await _draftUpdateCoordinator.StopAccountAsync(accountId).ConfigureAwait(false);
        await CancelSynchronizationsAsync(accountId);

        if (_synchronizerCache.ContainsKey(accountId))
        {
            try
            {
                await _concreteSynchronizerFactory.DeleteSynchronizerAsync(accountId).ConfigureAwait(false);
                _logger.Information("Destroyed synchronizer for account {AccountId}", accountId);
            }
            catch (OperationCanceledException)
            {
                _logger.Information("Synchronizer destruction canceled for account {AccountId}", accountId);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to destroy synchronizer for account {AccountId}", accountId);
            }
        }

        PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Mail));
        PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Calendar));
        PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Contacts));
        PublishSynchronizationProgress(AccountSynchronizationProgress.Idle(accountId, SynchronizationProgressCategory.Tasks));
    }

    /// <summary>
    /// Gets all cached synchronizers.
    /// </summary>
    /// <returns>Collection of all cached synchronizers</returns>
    public IEnumerable<IWinoSynchronizerBase> GetAllSynchronizers()
    {
        return _synchronizerCache.Values.ToList();
    }

    /// <summary>
    /// Gets a synchronizer for the given account ID.
    /// </summary>
    /// <param name="accountId">Account ID</param>
    /// <returns>Synchronizer if found, null otherwise</returns>
    public async Task<IWinoSynchronizerBase> GetSynchronizerAsync(Guid accountId)
    {
        return await GetOrCreateSynchronizerAsync(accountId);
    }

    private Task<IWinoSynchronizerBase> GetOrCreateSynchronizerAsync(Guid accountId)
        => _concreteSynchronizerFactory.GetAccountSynchronizerAsync(accountId);

    public static bool CanSynchronizeCalendar(MailAccount account)
        => account?.IsCalendarAccessGranted == true;

    public static bool RequiresSynchronizerRefresh(MailAccount cachedAccount, MailAccount currentAccount)
        => cachedAccount == null ||
           currentAccount == null ||
           cachedAccount.IsProtocolLogEnabled != currentAccount.IsProtocolLogEnabled ||
           cachedAccount.IsMailAccessGranted != currentAccount.IsMailAccessGranted ||
           cachedAccount.IsCalendarAccessGranted != currentAccount.IsCalendarAccessGranted ||
           cachedAccount.IsContactAccessGranted != currentAccount.IsContactAccessGranted ||
           cachedAccount.IsTaskAccessGranted != currentAccount.IsTaskAccessGranted ||
           !ConnectionSettingsMatch(cachedAccount.ServerInformation, currentAccount.ServerInformation);

    private static bool ConnectionSettingsMatch(CustomServerInformation left, CustomServerInformation right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;

        return left.GetConnectionProperties().OrderBy(item => item.Key)
            .SequenceEqual(right.GetConnectionProperties().OrderBy(item => item.Key)) &&
               left.ConnectionPolicyVersion == right.ConnectionPolicyVersion &&
               left.IncomingServerUsername == right.IncomingServerUsername &&
               left.IncomingServerPassword == right.IncomingServerPassword &&
               left.OutgoingServerUsername == right.OutgoingServerUsername &&
               left.OutgoingServerPassword == right.OutgoingServerPassword;
    }

    /// <summary>
    /// Handles OAuth authentication for the specified provider.
    /// </summary>
    /// <param name="providerType">The mail provider type to authenticate</param>
    /// <param name="account">Optional account to authenticate (null for initial authentication)</param>
    /// <returns>Token information containing access token and username</returns>
    public async Task<TokenInformationEx> HandleAuthorizationAsync(MailProviderType providerType,
                                                                  MailAccount account = null,
                                                                  bool forceInteractive = false,
                                                                  IReadOnlyCollection<ProviderFeature> requestedFeatures = null)
    {
        try
        {
            var authenticator = _authenticationProvider.GetAuthenticator(providerType);

            TokenInformationEx tokenInfo;

            if (account != null)
            {
                // Get token for existing account. Capability upgrades must force a fresh
                // consent prompt so the locally cached Google token cannot keep old scopes.
                if (forceInteractive)
                {
                    tokenInfo = await authenticator
                        .GenerateTokenInformationAsync(account, requestedFeatures)
                        .ConfigureAwait(false);
                }
                else
                {
                    tokenInfo = await authenticator
                        .GetTokenInformationAsync(account, requestedFeatures)
                        .ConfigureAwait(false);
                }
                _logger.Information("Retrieved token for existing account {AccountAddress}", account.Address);
            }
            else
            {
                // Initial authentication request - there is no account to get token for
                // This will always trigger interactive authentication
                tokenInfo = await authenticator
                    .GenerateTokenInformationAsync(null, requestedFeatures)
                    .ConfigureAwait(false);
                _logger.Information("Generated new token for {ProviderType} authentication", providerType);
            }

            return tokenInfo;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to handle authorization for {ProviderType}", providerType);
            throw;
        }
    }

    public void Receive(AccountSynchronizerStateChanged message)
    {
        var totalUnits = Math.Max(0, message.TotalItemsToSync);
        var remainingUnits = totalUnits > 0
            ? Math.Clamp(message.RemainingItemsToSync, 0, totalUnits)
            : 0;

        var isInProgress = message.NewState != AccountSynchronizerState.Idle;
        var isIndeterminate = isInProgress && totalUnits <= 0;
        var progressPercentage = totalUnits > 0
            ? ((double)(totalUnits - remainingUnits) / totalUnits) * 100
            : 0;

        var progress = new AccountSynchronizationProgress(
            message.AccountId,
            message.ProgressCategory,
            isInProgress,
            isIndeterminate,
            progressPercentage,
            totalUnits,
            remainingUnits,
            BuildSynchronizationStatus(message.ProgressCategory, message.NewState, totalUnits, progressPercentage, message.SynchronizationStatus),
            message.NewState);

        PublishSynchronizationProgress(progress);
    }

    private async Task SetInvalidCredentialAttentionAsync(MailAccount account)
        => await SetAttentionAsync(account, AccountAttentionReason.InvalidCredentials).ConfigureAwait(false);

    private async Task SetAttentionAsync(MailAccount account, AccountAttentionReason reason)
    {
        if (account == null || _accountService == null)
            return;

        var persistedAccount = await _accountService.GetAccountAsync(account.Id).ConfigureAwait(false);

        if (persistedAccount == null)
            return;

        if (persistedAccount.AttentionReason == reason)
            return;

        persistedAccount.AttentionReason = reason;
        await _accountService.UpdateAccountAsync(persistedAccount).ConfigureAwait(false);
    }

    /// <summary>
    /// The single synchronization gate. Every mail, calendar, contact, To Do, draft and MIME entry
    /// point asks it before it reaches a synchronizer. It reads the persisted account on every call,
    /// so fixing the account (which clears <see cref="MailAccount.AttentionReason"/>) re-opens it
    /// without any cached state to reset. A blocked call leaves queued user actions in the
    /// synchronizer's queue and remembers the account, so the first synchronization allowed after
    /// the fix publishes their execution (see <see cref="ResumeDeferredRequests"/>).
    /// </summary>
    private async Task<bool> IsSynchronizationBlockedByAttentionAsync(Guid accountId, string operation)
    {
        if (_accountService == null)
            return false;

        var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false);
        if (account == null)
        {
            // A request, timer or live listener that was already on its way when the account was removed.
            _logger.Debug("Skipping {Operation} for account {AccountId} because the account was removed.", operation, accountId);
            return true;
        }

        if (!account.IsNetworkAccessBlocked())
            return false;

        _logger.Information("Skipping {Operation} for account {AccountId} because it needs attention.", operation, accountId);

        _accountsWithDeferredRequests[accountId] = 0;
        return true;
    }

    /// <summary>
    /// Publishes execution for user actions that stayed queued while the account was blocked or
    /// whose synchronizer was replaced. Requests the current run drains itself are left out, so a
    /// mail ExecuteRequests run does not schedule a second one for the same requests.
    /// </summary>
    private void ResumeDeferredRequests(Guid accountId, IWinoSynchronizerBase synchronizer, Func<IRequestBase, bool> isDrainedByCurrentRun)
    {
        var wasDeferred = _accountsWithDeferredRequests.TryRemove(accountId, out _);
        var wasRequeued = _concreteSynchronizerFactory.TryConsumeRequeuedRequests(accountId);

        if (!wasDeferred && !wasRequeued)
            return;

        if (HasPendingUndoAction(accountId))
            return;

        List<IRequestBase> pendingRequests = [.. synchronizer.GetQueuedRequestSnapshot().Where(request => !isDrainedByCurrentRun(request))];
        if (pendingRequests.Count == 0)
            return;

        _logger.Information("Resuming {RequestCount} queued request(s) for account {AccountId} that waited for the account to be usable again.",
            pendingRequests.Count, accountId);

        PublishSynchronizationRequests(accountId, pendingRequests);
    }

    private static bool IsMailExecutionRequest(IRequestBase request)
        => request is IMailActionRequest or IFolderActionRequest or ICategoryActionRequest;

    /// <summary>
    /// Synchronizers can report an expired sign-in in their result instead of throwing it (for
    /// example a folder loop that turns every exception into a failed result). Without persisting
    /// attention here the gate never closes and every timer tick fails again against the server.
    /// </summary>
    private async Task PersistSignInAttentionIfRequiredAsync(MailAccount account, Exception exception, IEnumerable<SynchronizationIssue> issues)
    {
        if (account == null || !RequiresSignIn(exception, issues))
            return;

        _logger.Warning("Account {AccountId} requires attention: synchronization reported an authentication failure.", account.Id);

        var persistedAccount = _accountService == null
            ? null
            : await _accountService.GetAccountAsync(account.Id).ConfigureAwait(false);

        if (persistedAccount?.AttentionReason == AccountAttentionReason.InvalidCredentials)
            return;

        await SetInvalidCredentialAttentionAsync(account).ConfigureAwait(false);

        if (_notificationsEnabled)
            _notificationBuilder.CreateAttentionRequiredNotification(account);
    }

    private static bool RequiresSignIn(Exception exception, IEnumerable<SynchronizationIssue> issues)
    {
        if (ContainsAuthenticationAttention(exception))
            return true;

        return issues?.Any(issue => issue?.ExceptionType == nameof(AuthenticationAttentionException)) == true;
    }

    private static bool ContainsAuthenticationAttention(Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is AuthenticationAttentionException)
                return true;

            if (current is AggregateException aggregate && aggregate.InnerExceptions.Any(ContainsAuthenticationAttention))
                return true;
        }

        return false;
    }

    public void Receive(AccountUpdatedMessage message)
    {
        if (message.Account == null)
            return;

        // Runs off the sender: the update may come from a synchronizer that the suspension waits for.
        var account = message.Account;
        _ = Task.Run(async () =>
        {
            try
            {
                await _concreteSynchronizerFactory.ApplyAccountAttentionAsync(account).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to apply attention state for account {AccountId}", account.Id);
            }
        });
    }

    /// <summary>
    /// The caller stops the synchronizer before it deletes the account, but a synchronization request that arrives
    /// while the deletion runs creates a new one. Stopping it again once the account is gone leaves nothing running.
    /// </summary>
    public void Receive(AccountRemovedMessage message)
    {
        if (message.Account == null)
            return;

        var accountId = message.Account.Id;
        _ = Task.Run(async () =>
        {
            try
            {
                await DestroySynchronizerAsync(accountId).ConfigureAwait(false);
                _accountsWithDeferredRequests.TryRemove(accountId, out _);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to stop the synchronizer of removed account {AccountId}", accountId);
            }
        });
    }

        private void PublishSynchronizationProgress(AccountSynchronizationProgress progress)
    {
        var normalized = progress.IsInProgress
            ? progress
            : AccountSynchronizationProgress.Idle(progress.AccountId, progress.Category);

        var cache = normalized.Category switch
        {
            SynchronizationProgressCategory.Calendar => _calendarSynchronizationProgress,
            SynchronizationProgressCategory.Contacts => _contactSynchronizationProgress,
            SynchronizationProgressCategory.Tasks => _taskSynchronizationProgress,
            _ => _mailSynchronizationProgress
        };

        cache.AddOrUpdate(normalized.AccountId, normalized, (_, _) => normalized);

        _messenger.Send(new AccountSynchronizationProgressUpdatedMessage(normalized));
    }

    private static string BuildSynchronizationStatus(
        SynchronizationProgressCategory category,
        AccountSynchronizerState state,
        int totalUnits,
        double progressPercentage,
        string rawStatus)
    {
        if (state == AccountSynchronizerState.Idle)
            return string.Empty;

        if (state == AccountSynchronizerState.ExecutingRequests)
            return Translator.SynchronizationProgress_ApplyingChanges;

        if (totalUnits > 0)
        {
            var roundedProgress = (int)Math.Round(progressPercentage, MidpointRounding.AwayFromZero);

            return category == SynchronizationProgressCategory.Calendar
                ? string.Format(Translator.SynchronizationProgress_CalendarPercent, roundedProgress)
                : string.Format(Translator.SynchronizationProgress_MailPercent, roundedProgress);
        }

        if (category == SynchronizationProgressCategory.Calendar && !string.IsNullOrWhiteSpace(rawStatus))
            return rawStatus;

        return category == SynchronizationProgressCategory.Calendar
            ? Translator.SynchronizationProgress_CalendarInProgress
            : Translator.SynchronizationProgress_MailInProgress;
    }

    private void PublishCalendarSynchronizationState(
        Guid accountId,
        CalendarSynchronizationType synchronizationType,
        bool isSynchronizationInProgress,
        string synchronizationStatus = "")
    {
        PublishSynchronizationProgress(new AccountSynchronizationProgress(
            accountId,
            SynchronizationProgressCategory.Calendar,
            isSynchronizationInProgress,
            isSynchronizationInProgress,
            0,
            0,
            0,
            synchronizationStatus,
            isSynchronizationInProgress ? AccountSynchronizerState.Synchronizing : AccountSynchronizerState.Idle));
    }

    private static string GetCalendarSynchronizationStatus(CalendarSynchronizationType synchronizationType)
        => synchronizationType switch
        {
            CalendarSynchronizationType.CalendarMetadata => Translator.SyncAction_SynchronizingCalendarMetadata,
            CalendarSynchronizationType.Strict => Translator.SyncAction_SynchronizingCalendarData,
            _ => Translator.SyncAction_SynchronizingCalendarEvents
        };

    private async Task<CalendarSynchronizationResult> RunCalendarSynchronizationWithLockAsync(
        Guid accountId,
        CancellationToken cancellationToken,
        Func<Task<CalendarSynchronizationResult>> synchronizationFactory)
    {
        var calendarSemaphore = _calendarSynchronizationLocks.GetOrAdd(accountId, _ => new SemaphoreSlim(1, 1));
        await calendarSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await synchronizationFactory().ConfigureAwait(false);
        }
        finally
        {
            calendarSemaphore.Release();
        }
    }

    private sealed class PendingUndoActionPack
    {
        public Guid Id { get; init; }
        public Dictionary<Guid, List<IRequestBase>> RequestsByAccount { get; init; } = [];
        public HashSet<Guid> RequiresFolderSynchronizationByAccount { get; init; } = [];
        public CancellationTokenSource CancellationTokenSource { get; } = new();
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset ExpiresAt { get; init; }
        public int IntervalInSeconds { get; init; }
        public UndoableMailActionPack VisibleMailActionPack { get; set; }
        public bool IsCompleted { get; set; }
    }

    private sealed record UndoActionSettings(
        string Title,
        string Message,
        InfoBarMessageType Severity,
        int IntervalInSeconds,
        UndoableActionKind Kind = UndoableActionKind.Mail);
}
