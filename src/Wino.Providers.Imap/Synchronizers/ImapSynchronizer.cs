using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MimeKit;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Diagnostics;
using Wino.Core.Extensions;
using Wino.Core.Helpers;
using Wino.Core.Integration;
using Wino.Core.Integration.Processors;
using Wino.Core.Requests.Bundles;
using Wino.Core.Requests.Calendar;
using Wino.Core.Requests.Folder;
using Wino.Core.Requests.Mail;
using Wino.Core.Misc;
using Wino.Core.Services;
using Wino.Services;
using Wino.Services.Extensions;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Interfaces;
using Wino.Core.Synchronizers;
using Wino.Providers.Imap.Extensions;
using Wino.Providers.Imap.Integration;
using Wino.Providers.Imap.Integration.Processors;
using Wino.Providers.Imap.Interfaces;
using Wino.Providers.Imap.Models.Connectivity;
using Wino.Providers.Imap.Requests.Bundles;
using Wino.Providers.Imap.Synchronizers.ImapSync;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;
using MailBodyLocator = Wino.Core.Domain.Models.Intelligence.MailBodyLocator;
using Wino.Mail.Contracts.Content;

namespace Wino.Providers.Imap.Synchronizers;

public partial class ImapSynchronizer : WinoSynchronizer<ImapRequest, ImapMessageCreationPackage, object, AccountContact>, IImapSynchronizer, ILiveChangeListener, ISemanticMailBodySynchronizer
{
    private readonly LocalContactSynchronizer _localContactSynchronizer;
    private readonly LocalTaskSynchronizer _localTaskSynchronizer;
    private readonly ICardDavSynchronizationEngine _cardDavSynchronizationEngine;
    private readonly ICalDavTaskSynchronizationEngine _calDavTaskSynchronizationEngine;

    protected override Task ExecuteContactRequestsInternalAsync(IReadOnlyList<IContactActionRequest> requests, CancellationToken cancellationToken = default)
        => Account.ContactIntegrationSource switch
        {
            AccountIntegrationSource.Dav when _cardDavSynchronizationEngine is not null => _cardDavSynchronizationEngine.ExecuteRequestsAsync(Account, requests, cancellationToken),
            AccountIntegrationSource.Local => _localContactSynchronizer.ExecuteRequestsAsync(requests, cancellationToken),
            _ => throw new InvalidOperationException(Translator.Synchronizer_ContactsUnavailable)
        };

    protected override Task<ContactSynchronizationResult> SynchronizeContactsInternalAsync(ContactSynchronizationOptions options, CancellationToken cancellationToken = default)
        => Account.ContactIntegrationSource == AccountIntegrationSource.Dav && _cardDavSynchronizationEngine is not null
            ? _cardDavSynchronizationEngine.SynchronizeAsync(Account, options, cancellationToken)
            : Account.ContactIntegrationSource == AccountIntegrationSource.Local
                ? _localContactSynchronizer.SynchronizeAsync(options, cancellationToken)
                : Task.FromResult(ContactSynchronizationResult.Failed(new InvalidOperationException(Translator.Synchronizer_ContactsUnavailable)));

    protected override Task ExecuteTaskRequestsInternalAsync(IReadOnlyList<ITaskActionRequest> requests, CancellationToken cancellationToken = default)
        => Account.TaskIntegrationSource switch
        {
            AccountIntegrationSource.Dav when _calDavTaskSynchronizationEngine is not null => _calDavTaskSynchronizationEngine.ExecuteRequestsAsync(Account, requests, cancellationToken),
            AccountIntegrationSource.Local => _localTaskSynchronizer.ExecuteRequestsAsync(requests, cancellationToken),
            _ => throw new InvalidOperationException(Translator.Synchronizer_TasksUnavailable)
        };

    protected override Task<TaskSynchronizationResult> SynchronizeTasksInternalAsync(TaskSynchronizationOptions options, CancellationToken cancellationToken = default)
        => Account.TaskIntegrationSource == AccountIntegrationSource.Dav && _calDavTaskSynchronizationEngine is not null
            ? _calDavTaskSynchronizationEngine.SynchronizeAsync(Account, options, cancellationToken)
            : Account.TaskIntegrationSource == AccountIntegrationSource.Local
                ? _localTaskSynchronizer.SynchronizeAsync(options, cancellationToken)
                : Task.FromResult(TaskSynchronizationResult.Failed(new InvalidOperationException(Translator.Synchronizer_TasksUnavailable)));
    /// <summary>
    /// N/A for IMAP as it doesn't support batch modifications natively.
    /// </summary>
    protected override bool SerializeMailOperations => true;
    protected override bool DequeueMailRequestsBeforeExecution => false;

    public override uint BatchModificationSize => 1000;
    public override uint InitialMessageDownloadCountPerFolder => 500;

    #region Idle Implementation

    private static readonly Random IdleReconnectJitter = new();
    private readonly object _idleDebounceLock = new();
    private CancellationTokenSource _idleLoopCancellationTokenSource;
    private Task _idleLoopTask;
    private readonly SemaphoreSlim _idleLifecycle = new(1, 1);
    private readonly object _idleDoneLock = new();
    private CancellationTokenSource _idleDoneCancellationTokenSource;
    private volatile bool _idleStopping;
    private Task _idleNotificationTask;
    private bool _idleChangePending;
    private int _lastIdleInboxCount = -1;
    private DateTime _lastIdleSyncRequestUtc = DateTime.MinValue;
    private readonly TimeSpan _idleSyncDebounceWindow = TimeSpan.FromSeconds(15);
    private ImapIdleStatus _idleStatus = ImapIdleStatus.NeverStarted;
    private string? _idleExitReason;
    private Exception? _idleExitException;

    /// <summary>Why the IDLE loop stopped; carried as the reason of the Stopped transition.</summary>
    private static class IdleExitReasons
    {
        public const string NoIdleCapability = "server has no IDLE capability";
        public const string PoolWithoutIdle = "connection pool cannot run IDLE";
        public const string NoInbox = "server exposes no Inbox";
        public const string IdleRejected = "server rejected IDLE";
        public const string AttentionRequired = "account needs attention";
        public const string AuthRejected = "authentication rejected";
        public const string Cancelled = "cancelled";
        public const string Stopping = "stopped by the app";
    }

    #endregion

    private readonly ILogger _logger = Log.ForContext<ImapSynchronizer>();
    private readonly ImapClientPool _clientPool;
    private readonly IImapChangeProcessor _imapChangeProcessor;
    private readonly IApplicationConfiguration _applicationConfiguration;
    private readonly UnifiedImapSynchronizer _unifiedSynchronizer;
    private readonly IImapSynchronizerErrorHandlerFactory _errorHandlerFactory;
    private readonly ICalDavSynchronizationEngine _calDavSynchronizationEngine;
    private readonly ICalendarService _calendarService;
    private readonly IMailFilterExecutor _mailFilterExecutor;
    private readonly IServerCertificateTrustService _serverCertificateTrustService;
    private readonly ISmtpTransport _smtpTransport;
    private readonly IImapCalendarOperationHandler _localCalendarOperationHandler;
    private readonly IImapCalendarOperationHandler _calDavCalendarOperationHandler;
    private bool _isFolderStructureChanged;

    // NAMESPACE (RFC 2342) is read once per session, and a server may resolve what others share with the user when the
    // session logs in, so a long-lived pooled session can miss a new share. Once the server shows it can share (ACL,
    // RFC 4314, or a non-personal namespace), every folder listing runs on a new session.
    private bool _serverCanShareFolders;

    public ImapSynchronizer(MailAccount account,
                                                        IMessenger messenger,
                            RequestUiChangeCoordinator uiChanges,
IImapChangeProcessor imapChangeProcessor,
                            IApplicationConfiguration applicationConfiguration,
                            UnifiedImapSynchronizer unifiedSynchronizer,
                            IImapSynchronizerErrorHandlerFactory errorHandlerFactory,
                            ICalDavSynchronizationEngine calDavSynchronizationEngine,
                            ICalendarService calendarService,
                            IMailFilterExecutor mailFilterExecutor = null,
                            IServerCertificateTrustService serverCertificateTrustService = null,
                            ICardDavSynchronizationEngine cardDavSynchronizationEngine = null,
                            IContactService contactService = null,
                            ITaskService taskService = null,
                            ISmtpTransport smtpTransport = null,
                            IOAuthTokenService oauthTokenService = null,
                            ICalDavTaskSynchronizationEngine calDavTaskSynchronizationEngine = null) : base(account, messenger, uiChanges)
    {
        _calDavTaskSynchronizationEngine = calDavTaskSynchronizationEngine;
        _imapChangeProcessor = imapChangeProcessor;
        _applicationConfiguration = applicationConfiguration;
        _unifiedSynchronizer = unifiedSynchronizer;
        _errorHandlerFactory = errorHandlerFactory;
        _calendarService = calendarService;
        _calDavSynchronizationEngine = calDavSynchronizationEngine ?? throw new ArgumentNullException(nameof(calDavSynchronizationEngine));
        _mailFilterExecutor = mailFilterExecutor;
        _serverCertificateTrustService = serverCertificateTrustService;
        _smtpTransport = smtpTransport ?? new MailKitSmtpTransport(applicationConfiguration, serverCertificateTrustService, oauthTokenService);
        _cardDavSynchronizationEngine = cardDavSynchronizationEngine;
        _localContactSynchronizer = new LocalContactSynchronizer(contactService);
        _localTaskSynchronizer = new LocalTaskSynchronizer(taskService);

        var poolOptions = ImapClientPoolOptions.CreateDefault(
            Account.ServerInformation,
            Account.IsProtocolLogEnabled
                ? () => WinoProtocolLogger.CreateAccountLogger(
                    _applicationConfiguration.ApplicationDataFolderPath,
                    Account.Id,
                    MailProtocol.Imap)
                : null,
            _serverCertificateTrustService,
            Account,
            oauthTokenService);

        _clientPool = new ImapClientPool(poolOptions);
        _localCalendarOperationHandler = new LocalCalendarOperationAdapter(new LocalCalendarOperationHandler(Account, _imapChangeProcessor, _calendarService, _applicationConfiguration.ApplicationDataFolderPath, "local"));
        _calDavCalendarOperationHandler = new CalDavCalendarOperationHandler(Account, _calDavSynchronizationEngine, _imapChangeProcessor);
    }

    /// <summary>
    /// Returns UniqueId for the given mail copy id.
    /// </summary>
    private UniqueId GetUniqueId(string mailCopyId) => new(MailkitClientExtensions.ResolveUid(mailCopyId));
    private UniqueId GetUniqueId(MailCopy mailCopy) => MailkitClientExtensions.ResolveUidStruct(mailCopy);

    internal static void EnsureMessageUidValidity(IMailFolder remoteFolder, IEnumerable<MailCopy> mails)
    {
        foreach (var mail in mails)
        {
            var expected = mail.ImapUidValidity != 0 ? mail.ImapUidValidity : mail.AssignedFolder?.UidValidity ?? 0;
            if (expected == 0 || expected != remoteFolder.UidValidity)
                throw new InvalidOperationException("The IMAP mailbox identity changed. Synchronize the folder before retrying this operation.");
        }
    }

    private async Task DeleteLocalCopiesMissingFromRemoteAsync(
        IMailFolder remoteFolder,
        IEnumerable<(MailCopy MailCopy, UniqueId UniqueId)> candidates,
        CancellationToken cancellationToken = default)
    {
        var candidateList = candidates?
            .Where(candidate => candidate.MailCopy != null && candidate.UniqueId.IsValid)
            .GroupBy(candidate => candidate.UniqueId.Id)
            .Select(group => group.First())
            .ToList() ?? [];

        if (candidateList.Count == 0)
            return;

        var requestedUids = candidateList.Select(candidate => candidate.UniqueId).ToList();
        var existingUids = await remoteFolder
            .SearchAsync(SearchQuery.Uids(new UniqueIdSet(requestedUids, SortOrder.Ascending)).And(SearchQuery.NotDeleted), cancellationToken)
            .ConfigureAwait(false);

        var existingUidSet = existingUids.Select(uid => uid.Id).ToHashSet();
        var confirmedMissing = candidateList
            .Where(candidate => !existingUidSet.Contains(candidate.UniqueId.Id))
            .ToList();

        foreach (var candidate in confirmedMissing)
        {
            await _imapChangeProcessor.DeleteMailAsync(Account.Id, candidate.MailCopy.Id).ConfigureAwait(false);
        }

        foreach (var candidate in candidateList.Except(confirmedMissing))
        {
            _logger.Warning(
                "IMAP message {MailId} with UID {Uid} still exists in folder {FolderName} after remote operation. Keeping local copy.",
                candidate.MailCopy.Id,
                candidate.UniqueId.Id,
                candidate.MailCopy.AssignedFolder?.FolderName);
        }
    }

    #region Mail Integrations

    // Items are grouped before being passed to this method.
    // Meaning that all items will come from and to the same folder.
    // It's fine to assume that here.

    public override List<IRequestBundle<ImapRequest>> Move(BatchMoveRequest requests)
    {
        if (requests == null || requests.Count == 0)
            return [];

        return CreateSingleTaskBundle(async (client, _, cancellationToken) =>
        {
            var sourceFolder = await client.GetFolderAsync(requests[0].FromFolder.RemoteFolderId, cancellationToken).ConfigureAwait(false);
            var destinationFolder = await client.GetFolderAsync(requests[0].ToFolder.RemoteFolderId, cancellationToken).ConfigureAwait(false);
            var candidates = requests.Select(item => (item.Item, UniqueId: GetUniqueId(item.Item))).ToList();
            // QQ Mail rejects descending UID ranges (#575, #1137); selections arrive newest first.
            var uniqueIds = new UniqueIdSet(candidates.Select(item => item.UniqueId), SortOrder.Ascending);

            await sourceFolder.OpenAsync(FolderAccess.ReadWrite, cancellationToken).ConfigureAwait(false);
            try
            {
                EnsureMessageUidValidity(sourceFolder, requests.Select(request => request.Item));
                if (client.Capabilities.HasFlag(ImapCapabilities.Move) || client.Capabilities.HasFlag(ImapCapabilities.UidPlus))
                {
                    await sourceFolder.MoveToAsync(uniqueIds, destinationFolder, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    // Legacy servers cannot atomically expunge just our UIDs. Keep other clients' deletions safe.
                    await sourceFolder.CopyToAsync(uniqueIds, destinationFolder, cancellationToken).ConfigureAwait(false);
                    await sourceFolder.StoreAsync(uniqueIds,
                        new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, cancellationToken).ConfigureAwait(false);
                }
                await DeleteLocalCopiesMissingFromRemoteAsync(sourceFolder, candidates, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await client.CloseSelectedMailboxAsync(sourceFolder, _logger, cancellationToken).ConfigureAwait(false);
            }
        }, requests[0], requests);
    }

    public override List<IRequestBundle<ImapRequest>> ChangeFlag(BatchChangeFlagRequest requests)
    {
        if (requests == null || requests.Count == 0)
            return [];

        return CreateSingleTaskBundle(async (client, _, cancellationToken) =>
        {
            var folder = requests[0].Item.AssignedFolder;
            var remoteFolder = await client.GetFolderAsync(folder.RemoteFolderId, cancellationToken).ConfigureAwait(false);
            var uniqueIds = new UniqueIdSet(requests.Select(item => GetUniqueId(item.Item)), SortOrder.Ascending);
            var request = new StoreFlagsRequest(requests[0].IsFlagged ? StoreAction.Add : StoreAction.Remove, MessageFlags.Flagged)
            {
                Silent = true
            };

            await remoteFolder.OpenAsync(FolderAccess.ReadWrite, cancellationToken).ConfigureAwait(false);
            try
            {
                EnsureMessageUidValidity(remoteFolder, requests.Select(request => request.Item));
                await remoteFolder.StoreAsync(uniqueIds, request, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await client.CloseSelectedMailboxAsync(remoteFolder, _logger, cancellationToken).ConfigureAwait(false);
            }
        }, requests[0], requests);
    }

    public override List<IRequestBundle<ImapRequest>> Delete(BatchDeleteRequest requests)
    {
        if (requests == null || requests.Count == 0)
            return [];

        return CreateSingleTaskBundle(async (client, _, cancellationToken) =>
        {
            var folder = requests[0].Item.AssignedFolder;
            var remoteFolder = await client.GetFolderAsync(folder.RemoteFolderId, cancellationToken).ConfigureAwait(false);
            var candidates = requests.Select(request => (request.Item, UniqueId: GetUniqueId(request.Item))).ToList();
            var uniqueIds = new UniqueIdSet(candidates.Select(item => item.UniqueId), SortOrder.Ascending);
            var storeRequest = new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true };

            await remoteFolder.OpenAsync(FolderAccess.ReadWrite, cancellationToken).ConfigureAwait(false);
            try
            {
                EnsureMessageUidValidity(remoteFolder, requests.Select(request => request.Item));
                await remoteFolder.StoreAsync(uniqueIds, storeRequest, cancellationToken).ConfigureAwait(false);
                if (client.Capabilities.HasFlag(ImapCapabilities.UidPlus))
                    await remoteFolder.ExpungeAsync(uniqueIds, cancellationToken).ConfigureAwait(false);
                await DeleteLocalCopiesMissingFromRemoteAsync(remoteFolder, candidates, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await client.CloseSelectedMailboxAsync(remoteFolder, _logger, cancellationToken).ConfigureAwait(false);
            }
        }, requests[0], requests);
    }

    public override List<IRequestBundle<ImapRequest>> MarkRead(BatchMarkReadRequest requests)
    {
        if (requests == null || requests.Count == 0)
            return [];

        return CreateSingleTaskBundle(async (client, _, cancellationToken) =>
        {
            var folder = requests[0].Item.AssignedFolder;
            var remoteFolder = await client.GetFolderAsync(folder.RemoteFolderId, cancellationToken).ConfigureAwait(false);
            var uniqueIds = new UniqueIdSet(requests.Select(request => GetUniqueId(request.Item)), SortOrder.Ascending);
            var storeRequest = new StoreFlagsRequest(requests[0].IsRead ? StoreAction.Add : StoreAction.Remove, MessageFlags.Seen)
            {
                Silent = true
            };

            await remoteFolder.OpenAsync(FolderAccess.ReadWrite, cancellationToken).ConfigureAwait(false);
            try
            {
                EnsureMessageUidValidity(remoteFolder, requests.Select(request => request.Item));
                await remoteFolder.StoreAsync(uniqueIds, storeRequest, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await client.CloseSelectedMailboxAsync(remoteFolder, _logger, cancellationToken).ConfigureAwait(false);
            }
        }, requests[0], requests);
    }

    public override List<IRequestBundle<ImapRequest>> CreateDraft(CreateDraftRequest request)
    {
        return CreateSingleTaskBundle(async (client, item) =>
        {
            var remoteDraftFolder = await client.GetFolderAsync(request.DraftPreperationRequest.CreatedLocalDraftCopy.AssignedFolder.RemoteFolderId).ConfigureAwait(false);

            await remoteDraftFolder.OpenAsync(FolderAccess.ReadWrite).ConfigureAwait(false);
            try
            {
                var appendedUid = await remoteDraftFolder
                    .AppendAsync(request.DraftPreperationRequest.CreatedLocalDraftMimeMessage, MessageFlags.Draft)
                    .ConfigureAwait(false);

                if (appendedUid.HasValue)
                {
                    var localDraft = request.DraftPreperationRequest.CreatedLocalDraftCopy;
                    var isMapped = await _imapChangeProcessor.MapLocalDraftAsync(
                        Account.Id,
                        localDraft.UniqueId,
                        MailkitClientExtensions.CreateUid(localDraft.AssignedFolder.Id, appendedUid.Value.Id),
                        localDraft.UniqueId.ToString(),
                        localDraft.ThreadId,
                        appendedUid.Value.Id,
                        remoteDraftFolder.UidValidity).ConfigureAwait(false);

                    if (!isMapped)
                    {
                        // The local draft was discarded while APPEND was in flight. Remove the
                        // appended message before the folder sync can import it as a new draft.
                        await remoteDraftFolder
                            .AddFlagsAsync(appendedUid.Value, MessageFlags.Deleted, true)
                            .ConfigureAwait(false);
                        if (client.Capabilities.HasFlag(ImapCapabilities.UidPlus))
                            await remoteDraftFolder.ExpungeAsync([appendedUid.Value]).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                await remoteDraftFolder.CloseAsync().ConfigureAwait(false);
            }
        }, request, request);
    }

    public override List<IRequestBundle<ImapRequest>> Archive(BatchArchiveRequest request)
    {
        var batchMoveRequest = new BatchMoveRequest(request.Select(item => new MoveRequest(item.Item, item.FromFolder, item.ToFolder)));
        return BindOriginalRequests(Move(batchMoveRequest), request.Cast<IRequestBase>().ToList());
    }

    // The local cache holds only the account's initial synchronization range, so folder-wide actions
    // select their messages with UID SEARCH on the server instead of using the cached rows.
    public override List<IRequestBundle<ImapRequest>> EmptyFolder(EmptyFolderRequest request)
    {
        return CreateSingleTaskBundle(async (client, _, cancellationToken) =>
        {
            var remoteFolder = await client.GetFolderAsync(request.Folder.RemoteFolderId, cancellationToken).ConfigureAwait(false);

            await remoteFolder.OpenAsync(FolderAccess.ReadWrite, cancellationToken).ConfigureAwait(false);
            try
            {
                var uids = await remoteFolder.SearchAsync(SearchQuery.All, cancellationToken).ConfigureAwait(false);
                if (uids.Count > 0)
                {
                    var uniqueIds = new UniqueIdSet(uids, SortOrder.Ascending);
                    await remoteFolder.StoreAsync(uniqueIds,
                        new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted) { Silent = true }, cancellationToken).ConfigureAwait(false);

                    // Without UIDPLUS a plain EXPUNGE could remove messages another client marked after this
                    // SEARCH, so those servers keep the \Deleted messages, as Delete does.
                    if (client.Capabilities.HasFlag(ImapCapabilities.UidPlus))
                        await remoteFolder.ExpungeAsync(uniqueIds, cancellationToken).ConfigureAwait(false);
                }

                await DeleteLocalCopiesMissingFromRemoteAsync(remoteFolder,
                    GetCachedCopiesOfMailbox(request.MailsToDelete, request.Folder, remoteFolder), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await client.CloseSelectedMailboxAsync(remoteFolder, _logger, cancellationToken).ConfigureAwait(false);
            }
        }, request, request);
    }

    public override List<IRequestBundle<ImapRequest>> MarkFolderAsRead(MarkFolderAsReadRequest request)
    {
        return CreateSingleTaskBundle(async (client, _, cancellationToken) =>
        {
            var remoteFolder = await client.GetFolderAsync(request.Folder.RemoteFolderId, cancellationToken).ConfigureAwait(false);

            await remoteFolder.OpenAsync(FolderAccess.ReadWrite, cancellationToken).ConfigureAwait(false);
            try
            {
                var unseen = await remoteFolder.SearchAsync(SearchQuery.NotSeen, cancellationToken).ConfigureAwait(false);
                if (unseen.Count > 0)
                {
                    await remoteFolder.StoreAsync(new UniqueIdSet(unseen, SortOrder.Ascending),
                        new StoreFlagsRequest(StoreAction.Add, MessageFlags.Seen) { Silent = true }, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                await client.CloseSelectedMailboxAsync(remoteFolder, _logger, cancellationToken).ConfigureAwait(false);
            }
        }, request, request);
    }

    /// <summary>
    /// Cached rows whose UID belongs to the selected mailbox instance. Rows from an older UIDVALIDITY
    /// are left to the folder synchronization, which resets them.
    /// </summary>
    private static IEnumerable<(MailCopy MailCopy, UniqueId UniqueId)> GetCachedCopiesOfMailbox(
        IEnumerable<MailCopy> mails, MailItemFolder folder, IMailFolder remoteFolder)
    {
        foreach (var mail in mails ?? [])
        {
            if (mail == null)
                continue;

            var uid = mail.ImapUid;
            if (uid == 0 && !MailkitClientExtensions.TryResolveUid(mail.Id, out uid))
                continue;

            var validity = mail.ImapUidValidity != 0 ? mail.ImapUidValidity : mail.AssignedFolder?.UidValidity ?? folder.UidValidity;
            if (uid == 0 || validity != remoteFolder.UidValidity)
                continue;

            yield return (mail, new UniqueId(uid));
        }
    }

    private static List<IRequestBundle<ImapRequest>> BindOriginalRequests(
        List<IRequestBundle<ImapRequest>> bundles, IReadOnlyList<IRequestBase> originals)
    {
        if (bundles.Count == 0 && originals.Count > 0)
        {
            var request = originals[0];
            bundles.Add(new ImapRequestBundle(new ImapRequest((_, _) => Task.CompletedTask, request,
                requiresConnectedClient: false), request, request));
        }
        foreach (var bundle in bundles)
            bundle.NativeRequest.QueuedRequests = originals;
        return bundles;
    }

    public override List<IRequestBundle<ImapRequest>> SendDraft(SendDraftRequest request)
    {
        return CreateSingleTaskBundle(async (client, item) =>
        {
            // Batch sending is not supported. It will always be a single request therefore no need for a loop here.

            var singleRequest = request.Request;

            var smtpMessage = await _smtpTransport.SendAsync(Account, singleRequest.Mime).ConfigureAwait(false);

            await FinalizeAcceptedDraftAsync(client, singleRequest, smtpMessage).ConfigureAwait(false);
        }, request, request);
    }

    // The receipt is not appended to Sent: it is an automatic notice, not a message the user wrote.
    public override List<IRequestBundle<ImapRequest>> SendReadReceipt(SendReadReceiptRequest request)
        => CreateSingleTaskBundle(async (client, item) =>
        {
            await _smtpTransport.SendAsync(Account, request.Receipt).ConfigureAwait(false);
            await _imapChangeProcessor.SaveReadReceiptSentAsync(request.AccountId, request.OriginalMessageId).ConfigureAwait(false);
        }, request, request);

    public override List<IRequestBundle<ImapRequest>> SendUnsubscribeMail(SendUnsubscribeMailRequest request)
        => CreateSingleTaskBundle(async (client, item) =>
        {
            await _smtpTransport.SendAsync(Account, request.Message).ConfigureAwait(false);
            await _imapChangeProcessor.SaveUnsubscribeMailSentAsync(request.MailingListId).ConfigureAwait(false);
        }, request, request);

    private async Task FinalizeAcceptedDraftAsync(
        IImapClient client,
        SendDraftPreparationRequest request,
        MimeMessage smtpMessage)
    {
        var draft = request.MailItem;
        var draftUid = GetUniqueId(draft);

        try
        {
            var remoteDraftFolder = await client
                .GetFolderAsync(draft.AssignedFolder.RemoteFolderId)
                .ConfigureAwait(false);

            await remoteDraftFolder.OpenAsync(FolderAccess.ReadWrite).ConfigureAwait(false);
            try
            {
                EnsureMessageUidValidity(remoteDraftFolder, new[] { draft });
                await DeleteRemoteDraftIfPresentAsync(remoteDraftFolder, draftUid,
                    canExpunge: client.Capabilities.HasFlag(ImapCapabilities.UidPlus)).ConfigureAwait(false);
            }
            finally
            {
                await client.CloseSelectedMailboxAsync(remoteDraftFolder, _logger).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex,
                "SMTP accepted message {MailId}, but IMAP draft cleanup failed for folder {FolderName}, UID {Uid}.",
                draft.Id,
                draft.AssignedFolder?.FolderName,
                draftUid.Id);
        }

        // Do not wait for a later folder reconciliation to observe the deletion. SMTP acceptance
        // is the commit point for sending, so the local draft must be removed immediately even
        // when the provider already removed the remote UID as a side effect of SMTP submission.
        try
        {
            await _imapChangeProcessor.DeleteMailAsync(Account.Id, draft.Id).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex,
                "SMTP accepted message {MailId}, but deleting its local draft copy failed for account {AccountId}.",
                draft.Id,
                Account.Id);
        }

        if (!request.AccountPreferences.ShouldAppendMessagesToSentFolder || request.SentFolder == null)
            return;

        try
        {
            var sentFolder = await client
                .GetFolderAsync(request.SentFolder.RemoteFolderId)
                .ConfigureAwait(false);

            await sentFolder.OpenAsync(FolderAccess.ReadWrite).ConfigureAwait(false);
            try
            {
                await sentFolder.AppendAsync(smtpMessage, MessageFlags.Seen).ConfigureAwait(false);
            }
            finally
            {
                await client.CloseSelectedMailboxAsync(sentFolder, _logger).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex,
                "SMTP accepted message {MailId}, but appending its Sent copy failed for folder {FolderName}.",
                draft.Id,
                request.SentFolder.FolderName);
        }
    }

    internal static async Task<bool> DeleteRemoteDraftIfPresentAsync(
        IMailFolder remoteDraftFolder,
        UniqueId draftUid,
        CancellationToken cancellationToken = default,
        bool canExpunge = false)
    {
        ArgumentNullException.ThrowIfNull(remoteDraftFolder);

        var matchingUids = await remoteDraftFolder
            .SearchAsync(SearchQuery.Uids(new UniqueIdSet([draftUid], SortOrder.Ascending)), cancellationToken)
            .ConfigureAwait(false);

        if (!matchingUids.Contains(draftUid))
            return false;

        var storeRequest = new StoreFlagsRequest(StoreAction.Add, MessageFlags.Deleted)
        {
            Silent = true
        };

        await remoteDraftFolder
            .StoreAsync([draftUid], storeRequest, cancellationToken)
            .ConfigureAwait(false);
        if (canExpunge)
            await remoteDraftFolder.ExpungeAsync([draftUid], cancellationToken).ConfigureAwait(false);

        return true;
    }

    internal static MimeMessage CreateSmtpMessage(MimeMessage draftMessage)
        => MailKitSmtpTransport.CreateSmtpMessage(draftMessage);

    public async Task<SemanticMailContent> GetSemanticBodyAsync(
        MailBodyLocator locator,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(locator);
        if (locator.ImapUid is not uint uid || locator.ImapUidValidity is not uint expectedUidValidity)
        {
            throw new ArgumentException("IMAP semantic body retrieval requires UID and UIDVALIDITY.", nameof(locator));
        }

        IImapClient client = null;
        var destroyClient = false;
        try
        {
            client = await _clientPool.GetClientAsync(cancellationToken, purpose: "SemanticBody").ConfigureAwait(false);
            var remoteFolder = await client.GetFolderAsync(locator.RemoteFolderId, cancellationToken).ConfigureAwait(false);
            await remoteFolder.OpenAsync(FolderAccess.ReadOnly, cancellationToken).ConfigureAwait(false);
            if (remoteFolder.UidValidity != expectedUidValidity)
            {
                throw new InvalidOperationException("IMAP UIDVALIDITY changed; synchronize the folder before indexing.");
            }

            var uniqueId = new UniqueId(uid);
            var summaries = await remoteFolder.FetchAsync(
                [uniqueId],
                MessageSummaryItems.UniqueId | MessageSummaryItems.BodyStructure | MessageSummaryItems.Envelope,
                cancellationToken).ConfigureAwait(false);
            var summary = summaries.SingleOrDefault()
                ?? throw new SynchronizerEntityNotFoundException("The IMAP message no longer exists in the selected folder.");
            var selectedPart = summary.TextBody ?? summary.HtmlBody
                ?? throw new InvalidOperationException("IMAP message contains no indexable text body part.");
            var entity = await remoteFolder.GetBodyPartAsync(uniqueId, selectedPart, cancellationToken).ConfigureAwait(false);
            if (entity is not TextPart textPart)
            {
                throw new InvalidOperationException("The selected IMAP body part is not textual.");
            }

            return new SemanticMailContent(
                new MailBodyContent(
                    textPart.IsHtml ? MailBodyFormat.Html : MailBodyFormat.PlainText,
                    textPart.Text ?? string.Empty),
                summary.Envelope?.From?.Mailboxes.Select(x => new MailAddress(x.Address, x.Name)).ToArray() ?? [],
                summary.Envelope?.To?.Mailboxes.Select(x => x.Address).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray() ?? [],
                summary.Envelope?.Cc?.Mailboxes.Select(x => x.Address).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray() ?? [],
                summary.Body.GetMailAttachmentShapes()
                    .Select(static part => new SemanticMailAttachment(part.FileName ?? string.Empty, part.MediaType))
                    .ToArray());
        }
        catch
        {
            destroyClient = true;
            throw;
        }
        finally
        {
            if (client is not null)
            {
                _clientPool.Release(client, destroyClient);
            }
        }
    }

    public override Task DownloadMissingMimeMessageAsync(MailCopy mailItem,
                                                     ITransferProgress transferProgress = null,
                                                     CancellationToken cancellationToken = default)
        => DownloadMimeAsync(mailItem, transferProgress, cancellationToken);

    private async Task DownloadMimeAsync(MailCopy mailItem, ITransferProgress transferProgress, CancellationToken cancellationToken)
    {
        var folder = mailItem.AssignedFolder;
        var remoteFolderId = folder.RemoteFolderId;

        var client = await _clientPool.GetClientAsync(cancellationToken, purpose: "MimeDownload").ConfigureAwait(false);

        bool faulted = true;
        try
        {
            var remoteFolder = await client.GetFolderAsync(remoteFolderId, cancellationToken).ConfigureAwait(false);

            var uniqueId = GetUniqueId(mailItem);

            await remoteFolder.OpenAsync(FolderAccess.ReadOnly, cancellationToken).ConfigureAwait(false);

            EnsureMessageUidValidity(remoteFolder, new[] { mailItem });

            var message = (await remoteFolder.GetMessageAsync(uniqueId, cancellationToken, transferProgress).ConfigureAwait(false)).RecoverHeaderCharsets();

            await _imapChangeProcessor.SaveMimeFileAsync(mailItem.FileId, message, Account.Id, mailItem.Id).ConfigureAwait(false);
            await client.CloseSelectedMailboxAsync(remoteFolder, _logger, cancellationToken).ConfigureAwait(false);
            faulted = false;

            try
            {
                await _imapChangeProcessor.RepairDowngradedHeaderTextAsync(mailItem.UniqueId, message).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Downloaded MIME for {MailId}, but repairing its stored subject or sender name failed.", mailItem.Id);
            }
        }
        finally
        {
            _clientPool.Release(client, destroyClient: faulted);
        }
    }

    /// <summary>
    /// Local calendars keep their attachments on disk already, so a download copies the stored file.
    /// CalDAV attachments are downloaded by <see cref="ICalDavSynchronizationEngine"/>.
    /// </summary>
    public override async Task DownloadCalendarAttachmentAsync(
        Wino.Core.Domain.Entities.Calendar.CalendarItem calendarItem,
        Wino.Core.Domain.Entities.Calendar.CalendarAttachment attachment,
        string localFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(calendarItem);
        ArgumentNullException.ThrowIfNull(attachment);

        if (Account.GetEffectiveCalendarIntegrationSource() == AccountIntegrationSource.Local)
        {
            await LocalCalendarOperationHandler.CopyStoredAttachmentAsync(attachment, localFilePath, _calendarService).ConfigureAwait(false);
            return;
        }

        await _calDavSynchronizationEngine
            .DownloadAttachmentAsync(Account, calendarItem, attachment, localFilePath, cancellationToken)
            .ConfigureAwait(false);
    }

    public override List<IRequestBundle<ImapRequest>> RenameFolder(RenameFolderRequest request)
    {
        return CreateSingleTaskBundle(async (client, item) =>
        {
            var folder = await client.GetFolderAsync(request.Folder.RemoteFolderId).ConfigureAwait(false);
            await folder.RenameAsync(folder.ParentFolder, request.NewFolderName).ConfigureAwait(false);
        }, request, request);
    }

    /// <summary>
    /// RENAME (RFC 3501 6.3.5) moves the mailbox and every mailbox below it. The path is the folder's identity here, so
    /// the stored folders take their new paths once the server confirmed, and keep their mail and settings.
    /// </summary>
    public override List<IRequestBundle<ImapRequest>> MoveFolder(MoveFolderRequest request)
    {
        return CreateSingleTaskBundle(async (client, item) =>
        {
            var folder = await client.GetFolderAsync(request.Folder.RemoteFolderId).ConfigureAwait(false);
            var newParent = request.NewParentFolder == null
                ? client.GetFolder(client.PersonalNamespaces[0])
                : await client.GetFolderAsync(request.NewParentFolder.RemoteFolderId).ConfigureAwait(false);

            var oldFullName = folder.FullName;

            await folder.RenameAsync(newParent, folder.Name).ConfigureAwait(false);

            await _imapChangeProcessor.RekeyMovedFolderAsync(
                Account.Id,
                oldFullName,
                folder.FullName,
                folder.DirectorySeparator,
                request.NewParentFolder?.RemoteFolderId ?? string.Empty).ConfigureAwait(false);
        }, request, request);
    }

    public override List<IRequestBundle<ImapRequest>> DeleteFolder(DeleteFolderRequest request)
    {
        return CreateSingleTaskBundle(async (client, item) =>
        {
            var folder = await client.GetFolderAsync(request.Folder.RemoteFolderId).ConfigureAwait(false);
            await folder.DeleteAsync().ConfigureAwait(false);
        }, request, request);
    }

    public override List<IRequestBundle<ImapRequest>> CreateSubFolder(CreateSubFolderRequest request)
    {
        return CreateSingleTaskBundle(async (client, item) =>
        {
            var parentFolder = await client.GetFolderAsync(request.Folder.RemoteFolderId).ConfigureAwait(false);
            await parentFolder.CreateAsync(request.NewFolderName, true).ConfigureAwait(false);
        }, request, request);
    }

    public override List<IRequestBundle<ImapRequest>> CreateRootFolder(CreateRootFolderRequest request)
    {
        return CreateSingleTaskBundle(async (client, item) =>
        {
            var rootFolder = client.GetFolder(client.PersonalNamespaces[0]);
            await rootFolder.CreateAsync(request.NewFolderName, true).ConfigureAwait(false);
        }, request, request);
    }

    public override List<IRequestBundle<ImapRequest>> CreateCalendarEvent(CreateCalendarEventRequest request)
    {
        var handler = ResolveCalendarOperationHandler();
        return CreateCalendarOperationTaskBundle(
            request,
            async value => await handler.CreateCalendarEventAsync(value).ConfigureAwait(false),
            handler.RequiresConnectedClient);
    }

    public override List<IRequestBundle<ImapRequest>> UpdateCalendarEvent(UpdateCalendarEventRequest request)
    {
        var handler = ResolveCalendarOperationHandler();
        return CreateCalendarOperationTaskBundle(
            request,
            async value => await handler.UpdateCalendarEventAsync(value).ConfigureAwait(false),
            handler.RequiresConnectedClient);
    }

    public override List<IRequestBundle<ImapRequest>> ChangeStartAndEndDate(ChangeStartAndEndDateRequest request)
    {
        var handler = ResolveCalendarOperationHandler();
        return CreateCalendarOperationTaskBundle(
            request,
            async value => await handler.UpdateCalendarEventAsync(value).ConfigureAwait(false),
            handler.RequiresConnectedClient);
    }

    public override List<IRequestBundle<ImapRequest>> DeleteCalendarEvent(DeleteCalendarEventRequest request)
    {
        var handler = ResolveCalendarOperationHandler();
        return CreateCalendarOperationTaskBundle(
            request,
            async value => await handler.DeleteCalendarEventAsync(value).ConfigureAwait(false),
            handler.RequiresConnectedClient);
    }

    public override List<IRequestBundle<ImapRequest>> AcceptEvent(AcceptEventRequest request)
    {
        var handler = ResolveCalendarOperationHandler();
        return CreateCalendarOperationTaskBundle(
            request,
            async value => await handler.AcceptEventAsync(value).ConfigureAwait(false),
            handler.RequiresConnectedClient);
    }

    public override List<IRequestBundle<ImapRequest>> DeclineEvent(DeclineEventRequest request)
    {
        var handler = ResolveCalendarOperationHandler();
        return CreateCalendarOperationTaskBundle(
            request,
            async value => await handler.DeclineEventAsync(value).ConfigureAwait(false),
            handler.RequiresConnectedClient);
    }

    public override List<IRequestBundle<ImapRequest>> TentativeEvent(TentativeEventRequest request)
    {
        var handler = ResolveCalendarOperationHandler();
        return CreateCalendarOperationTaskBundle(
            request,
            async value => await handler.TentativeEventAsync(value).ConfigureAwait(false),
            handler.RequiresConnectedClient);
    }

    private static List<IRequestBundle<ImapRequest>> CreateSingleTaskBundle(
        Func<IImapClient, IRequestBase, CancellationToken, Task> action, IRequestBase request, IUIChangeRequest uiChangeRequest)
        => new() { new ImapRequestBundle(new ImapRequest(action, request)
        {
            QueuedRequests = uiChangeRequest is IEnumerable<IRequestBase> batch ? batch.ToList() : new[] { request }
        }, request, uiChangeRequest) };

    private static List<IRequestBundle<ImapRequest>> CreateSingleTaskBundle(Func<IImapClient, IRequestBase, Task> action, IRequestBase request, IUIChangeRequest uIChangeRequest)
    {
        return [new ImapRequestBundle(new ImapRequest(action, request)
        {
            QueuedRequests = uIChangeRequest is IEnumerable<IRequestBase> batch ? batch.ToList() : new[] { request }
        }, request, uIChangeRequest)];
    }

    private static List<IRequestBundle<ImapRequest>> CreateTaskBundle<TSingeRequestType>(Func<IImapClient, TSingeRequestType, Task> value,
        List<TSingeRequestType> requests)
        where TSingeRequestType : IRequestBase, IUIChangeRequest
    {
        List<IRequestBundle<ImapRequest>> ret = [];

        foreach (var request in requests)
        {
            ret.Add(new ImapRequestBundle(new ImapRequest<TSingeRequestType>(value, request), request, request));
        }

        return ret;
    }

    private IImapCalendarOperationHandler ResolveCalendarOperationHandler()
    {
        var source = Account.GetEffectiveCalendarIntegrationSource();
        var mode = Account.ServerInformation?.CalendarSupportMode ?? ImapCalendarSupportMode.Disabled;

        return source switch
        {
            AccountIntegrationSource.Local => _localCalendarOperationHandler,
            AccountIntegrationSource.Dav when Account.ProviderType == MailProviderType.IMAP4 &&
                                              Account.IsCalendarAccessGranted &&
                                              mode == ImapCalendarSupportMode.CalDav => _calDavCalendarOperationHandler,
            _ => throw new InvalidOperationException(Translator.Synchronizer_CalendarUnavailable)
        };
    }

    private List<IRequestBundle<ImapRequest>> CreateCalendarOperationTaskBundle<TRequest>(
        TRequest request,
        Func<TRequest, Task> operation,
        bool requiresConnectedClient)
        where TRequest : IRequestBase, IUIChangeRequest
    {
        return
        [
            new ImapRequestBundle(
                new ImapRequest<TRequest>((client, value) => operation(value), request, requiresConnectedClient),
                request,
                request)
        ];
    }

    #endregion

    public override async Task<List<NewMailItemPackage>> CreateNewMailPackagesAsync(ImapMessageCreationPackage message, MailItemFolder assignedFolder, CancellationToken cancellationToken = default)
    {
        var mailCopy = message.MessageSummary.GetMailDetails(assignedFolder, message.MimeMessage, message.RawHeaders);

        // Draft folder message updates must be updated as IsDraft.
        // I couldn't find it in MimeMesssage...

        mailCopy.IsDraft = assignedFolder.SpecialFolderType == SpecialFolderType.Draft;

        // Check draft mapping.
        // This is the same implementation as in the OutlookSynchronizer.

        var draftHeaderValue = message.MimeMessage?.Headers?.FirstOrDefault(h => Wino.Core.Domain.Constants.IsLocalDraftHeader(h.Field))?.Value
                               ?? message.MessageSummary?.Headers?.FirstOrDefault(h => Wino.Core.Domain.Constants.IsLocalDraftHeader(h.Field))?.Value;

        if (Guid.TryParse(draftHeaderValue, out Guid localDraftCopyUniqueId))
        {
            // This message belongs to existing local draft copy.
            // We don't need to create a new mail copy for this message, just update the existing one.

            bool isMappingSuccessful = await _imapChangeProcessor.MapLocalDraftAsync(Account.Id, localDraftCopyUniqueId, mailCopy.Id, draftHeaderValue, mailCopy.ThreadId);

            if (isMappingSuccessful) return null;

            if (await _imapChangeProcessor.IsMailExistsInFolderAsync(mailCopy.Id, assignedFolder.Id).ConfigureAwait(false) ||
                await _imapChangeProcessor.IsMailExistsAsync(Account.Id, localDraftCopyUniqueId).ConfigureAwait(false))
            {
                _logger.Debug("Skipping duplicate remote draft {RemoteId} for local draft {LocalId}",
                    mailCopy.Id, localDraftCopyUniqueId);
                return null;
            }

            // Local copy doesn't exists. Continue execution to insert mail copy.
        }

        var contacts = message.MimeMessage != null
            ? ExtractContactsFromMimeMessage(message.MimeMessage)
            : ExtractContactsFromMessageSummary(message.MessageSummary, message.RawHeaders);

        var package = new NewMailItemPackage(mailCopy, message.MimeMessage, assignedFolder.RemoteFolderId, contacts);

        return
        [
            package
        ];
    }

    private static IReadOnlyList<AccountContact> ExtractContactsFromMimeMessage(MimeMessage mimeMessage)
    {
        if (mimeMessage == null) return [];

        var contacts = new Dictionary<string, AccountContact>(StringComparer.OrdinalIgnoreCase);

        AddFromInternetAddressList(mimeMessage.From);
        AddFromInternetAddressList(mimeMessage.To);
        AddFromInternetAddressList(mimeMessage.Cc);
        AddFromInternetAddressList(mimeMessage.Bcc);
        AddFromInternetAddressList(mimeMessage.ReplyTo);

        if (mimeMessage.Sender is MailboxAddress senderMailbox)
        {
            AddContact(senderMailbox.Address, senderMailbox.Name);
        }

        return contacts.Values.ToList();

        void AddFromInternetAddressList(InternetAddressList addresses)
        {
            if (addresses == null) return;

            foreach (var mailbox in addresses.Mailboxes)
            {
                AddContact(mailbox.Address, mailbox.Name);
            }
        }

        void AddContact(string address, string name)
        {
            var trimmedAddress = address?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedAddress)) return;

            var displayName = string.IsNullOrWhiteSpace(name) ? trimmedAddress : name.Trim();

            contacts[trimmedAddress] = new AccountContact
            {
                Address = trimmedAddress,
                Name = displayName
            };
        }
    }

    private static IReadOnlyList<AccountContact> ExtractContactsFromMessageSummary(IMessageSummary summary, HeaderList rawHeaders)
    {
        if (summary?.Envelope == null) return [];

        var contacts = new Dictionary<string, AccountContact>(StringComparer.OrdinalIgnoreCase);

        // Names come from the fetched headers like the message's sender name; ENVELOPE names can be downgraded.
        AddFromInternetAddressList(summary.GetDisplayAddresses(HeaderId.From, rawHeaders));
        AddFromInternetAddressList(summary.GetDisplayAddresses(HeaderId.To, rawHeaders));
        AddFromInternetAddressList(summary.GetDisplayAddresses(HeaderId.Cc, rawHeaders));
        AddFromInternetAddressList(summary.GetDisplayAddresses(HeaderId.Bcc, rawHeaders));
        AddFromInternetAddressList(summary.GetDisplayAddresses(HeaderId.ReplyTo, rawHeaders));

        var senderMailbox = summary.GetDisplayAddresses(HeaderId.Sender, rawHeaders).Mailboxes.FirstOrDefault();
        if (senderMailbox != null)
        {
            AddContact(senderMailbox.Address, senderMailbox.Name);
        }

        return contacts.Values.ToList();

        void AddFromInternetAddressList(InternetAddressList addresses)
        {
            if (addresses == null) return;

            foreach (var mailbox in addresses.Mailboxes)
            {
                AddContact(mailbox.Address, mailbox.Name);
            }
        }

        void AddContact(string address, string name)
        {
            var trimmedAddress = address?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedAddress)) return;

            var displayName = string.IsNullOrWhiteSpace(name) ? trimmedAddress : name.Trim();

            contacts[trimmedAddress] = new AccountContact
            {
                Address = trimmedAddress,
                Name = displayName
            };
        }
    }

    protected override async Task<MailSynchronizationResult> SynchronizeMailsInternalAsync(MailSynchronizationOptions options, CancellationToken cancellationToken = default)
    {
        var downloadedMessageIds = new List<string>();
        var filterCandidateIds = new List<string>();
        var folderResults = new List<FolderSyncResult>();

        _logger.Information("Internal synchronization started for {Name}", Account.Name);
        _logger.Information("Options: {Options}", options);

        try
        {
            _isFolderStructureChanged = false;

            // Set indeterminate progress initially
            UpdateSyncProgress(0, 0, "Synchronizing...");

            bool shouldDoFolderSync = options.Type == MailSynchronizationType.FullFolders || options.Type == MailSynchronizationType.FoldersOnly;

            if (shouldDoFolderSync)
            {
                await SynchronizeFoldersAsync(cancellationToken).ConfigureAwait(false);

                if (_isFolderStructureChanged)
                {
                    Messenger.Send(new AccountFolderConfigurationUpdated(Account.Id));
                }
            }

            if (options.Type != MailSynchronizationType.FoldersOnly)
            {
                var synchronizationFolders = await _imapChangeProcessor.GetSynchronizationFoldersAsync(options).ConfigureAwait(false);

                var totalFolders = synchronizationFolders.Count;
                const int maxParallelFolderSyncClients = 3;
                using var linkedCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var linkedToken = linkedCancellationTokenSource.Token;
                var resultLock = new object();
                var pendingFolders = new ConcurrentQueue<MailItemFolder>(synchronizationFolders);
                int completedFolders = 0;

                // A delta sync of an already-synchronized folder costs a few round trips, which is far
                // less than the TLS and AUTH handshake for an extra socket. One warm client walks the
                // queue; extra workers only join when a spare connection already exists in the pool.
                // Only an initial sync with long FETCH streams justifies opening more sockets.
                // Folders synchronized before this stamp existed have no date but do carry a UID checkpoint.
                var backfillRange = options.RangeBackfillTarget;
                var isInitialSync = backfillRange.HasValue || synchronizationFolders.Any(folder =>
                    !folder.LastSynchronizedDate.HasValue && folder.HighestKnownUid == 0);
                var workerCount = Math.Min(maxParallelFolderSyncClients, Math.Max(1, totalFolders));

                async Task RunFolderWorkerAsync(bool allowCreate)
                {
                    var client = await _clientPool.RentForReadAsync(linkedToken, allowCreate, "FolderSync").ConfigureAwait(false);
                    if (client == null) return;

                    try
                    {
                        while (!linkedToken.IsCancellationRequested && pendingFolders.TryDequeue(out var folder))
                        {
                            // A retired connection is replaced even by a secondary worker; the pool did not grow.
                            client ??= await _clientPool.RentForReadAsync(linkedToken, purpose: "FolderSyncReplacement").ConfigureAwait(false);

                            var healthy = await SynchronizeQueuedFolderAsync(client, folder).ConfigureAwait(false);
                            if (!healthy)
                            {
                                _clientPool.Release(client, destroyClient: true);
                                client = null;
                            }
                        }
                    }
                    catch
                    {
                        if (client != null)
                        {
                            _clientPool.Release(client, destroyClient: true);
                            client = null;
                        }
                        throw;
                    }
                    finally
                    {
                        if (client != null) _clientPool.Release(client);
                    }
                }

                async Task<bool> SynchronizeQueuedFolderAsync(IImapClient client, MailItemFolder folder)
                {
                    try
                    {
                        var runsMailFilters = folder.LastSynchronizedDate.HasValue && !backfillRange.HasValue;
                        var folderResult = await _unifiedSynchronizer
                            .SynchronizeFolderAsync(
                                client,
                                folder,
                                this,
                                Account.ServerInformation?.IncomingServer,
                                linkedToken,
                                suppressMatchingLocalFilters: runsMailFilters,
                                rangeOverride: backfillRange)
                            .ConfigureAwait(false);

                        List<string> folderDownloadedIds = null;
                        if (folderResult.Success)
                        {
                            folderDownloadedIds = folderResult.DownloadedMailIds;
                            await _imapChangeProcessor.UpdateFolderLastSyncDateAsync(folder.Id).ConfigureAwait(false);
                        }

                        lock (resultLock)
                        {
                            folderResults.Add(folderResult);
                            if (folderDownloadedIds != null && folderDownloadedIds.Count > 0)
                            {
                                downloadedMessageIds.AddRange(folderDownloadedIds);
                                if (runsMailFilters)
                                    filterCandidateIds.AddRange(folderDownloadedIds);
                            }
                        }

                        return folderResult.Success;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        var errorContext = new SynchronizerErrorContext
                        {
                            Account = Account,
                            ErrorMessage = ex.Message,
                            Exception = ex,
                            FolderId = folder.Id,
                            FolderName = folder.FolderName,
                            OperationType = "ImapFolderSync"
                        };

                        _ = await _errorHandlerFactory.HandleErrorAsync(errorContext).ConfigureAwait(false);
                        var failedResult = FolderSyncResult.Failed(folder.Id, folder.FolderName, errorContext);

                        lock (resultLock)
                        {
                            folderResults.Add(failedResult);
                        }

                        if (!errorContext.CanContinueSync && errorContext.Severity != SynchronizerErrorSeverity.Transient && !ImapClientPool.IsConnectionFailure(ex))
                        {
                            _logger.Error(ex, "Folder {FolderName} sync failed with fatal error", folder.FolderName);
                            linkedCancellationTokenSource.Cancel();
                            throw;
                        }

                        _logger.Warning(ex, "Folder {FolderName} sync failed, continuing with other folders", folder.FolderName);
                        return false;
                    }
                    finally
                    {
                        var completed = Interlocked.Increment(ref completedFolders);
                        UpdateSyncProgress(totalFolders, totalFolders - completed, $"Syncing {folder.FolderName}...");
                    }
                }

                var syncTasks = new List<Task>(workerCount) { RunFolderWorkerAsync(allowCreate: true) };
                for (var i = 1; i < workerCount; i++)
                    syncTasks.Add(RunFolderWorkerAsync(allowCreate: isInitialSync));

                await Task.WhenAll(syncTasks).ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested) return MailSynchronizationResult.Canceled;
            }
        }
        catch (OperationCanceledException)
        {
            _logger.Information("Synchronization was canceled for {Name}", Account.Name);
            return MailSynchronizationResult.Canceled;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Synchronization failed for {Name}", Account.Name);
            return MailSynchronizationResult.Failed(ex);
        }
        finally
        {
            // Reset progress
            ResetSyncProgress();

            // Spare connections for interactive work are opened only after the sync no longer
            // competes for the creation gate.
            _ = _clientPool.PreWarmPoolAsync();
        }

        // Get all unread new downloaded items and return in the result.
        // This is primarily used in notifications.

        var suppressedIds = _mailFilterExecutor == null
            ? new HashSet<string>(StringComparer.Ordinal)
            : await _mailFilterExecutor.ProcessNewMessagesAsync(Account.Id, filterCandidateIds, cancellationToken).ConfigureAwait(false);
        var unreadNewItems = await _imapChangeProcessor.GetDownloadedUnreadMailsAsync(Account.Id, downloadedMessageIds).ConfigureAwait(false);
        unreadNewItems.RemoveAll(item => suppressedIds.Contains(item.Id));

        return MailSynchronizationResult.CompletedWithFolderResults(unreadNewItems, folderResults);
    }

    public override async Task ExecuteNativeRequestsAsync(List<IRequestBundle<ImapRequest>> batchedRequests, CancellationToken cancellationToken = default)
    {
        foreach (var item in batchedRequests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IImapClient executorClient = null;
            var isCrashed = false;
            var started = false;
            try
            {
                if (item.NativeRequest.RequiresConnectedClient)
                    executorClient = await _clientPool.GetClientAsync(cancellationToken, purpose: "RequestExecution").ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();
                // Keep unstarted work in memory if acquiring a connection or an earlier bundle fails.
                // Once execution starts, an ambiguous mutation must be reconciled, never blindly replayed.
                RemoveQueuedRequests(item.NativeRequest.QueuedRequests);
                started = true;
                ApplyOptimisticUiChanges(new List<IRequestBundle<ImapRequest>> { item }, ShouldApplyOptimisticUIChanges);
                isCrashed = true;
                await item.NativeRequest.ExecuteAsync(executorClient, item.Request, cancellationToken).ConfigureAwait(false);
                isCrashed = false;
            }
            catch (Exception ex)
            {
                if (!started)
                    throw;

                if (item.Request is CreateDraftRequest createDraftRequest)
                {
                    await _imapChangeProcessor
                        .MarkDraftSyncFailedAsync(createDraftRequest.Item.UniqueId, ex.Message)
                        .ConfigureAwait(false);
                }

                var errorContext = new SynchronizerErrorContext
                {
                    Account = Account,
                    ErrorCode = ex is FolderNotFoundException ? 404 : null,
                    ErrorMessage = ex.Message,
                    Exception = ex,
                    RequestBundle = item,
                    Request = item.Request,
                    OperationType = "RequestExecution",
                    IsEntityNotFound = ex is SynchronizerEntityNotFoundException
                };

                var handled = await _errorHandlerFactory.HandleErrorAsync(errorContext).ConfigureAwait(false);
                CaptureSynchronizationIssue(errorContext);

                if (ShouldApplyOptimisticUIChanges(item.Request))
                    UiChanges.RevertBundle(item);

                // Handled describes error classification, not successful completion. The issue remains
                // visible and the normal source/destination synchronization resolves an uncertain mutation.
                if (!handled || ex is OperationCanceledException)
                    throw;
            }
            finally
            {
                if (executorClient != null)
                {
                    _clientPool.Release(executorClient, destroyClient: isCrashed);
                }
            }
        }
    }

    private bool ShouldApplyOptimisticUIChanges(IRequestBase request)
    {
        // Mail changes are always applied.
        // Calendar changes are applied only if calendar is not in local mode.
        // Database updates are immidiate and will be reflected in the UI right after the request is processed, so no need for optimistic changes.

        if (request is not ICalendarActionRequest)
        {
            return true;
        }

        var mode = Account.ServerInformation?.CalendarSupportMode ?? ImapCalendarSupportMode.Disabled;
        return mode != ImapCalendarSupportMode.LocalOnly;
    }

    protected override Task MarkDraftSyncFailedAsync(Guid mailUniqueId, string error)
        => _imapChangeProcessor.MarkDraftSyncFailedAsync(mailUniqueId, error);

    /// <summary>
    /// Compares by name because the parent instance is not guaranteed to be the client's Inbox instance.
    /// </summary>
    private static bool IsInboxChild(IMailFolder remoteFolder, IMailFolder inbox)
        => inbox != null &&
           remoteFolder.ParentFolder != null &&
           string.Equals(remoteFolder.ParentFolder.FullName, inbox.FullName, StringComparison.Ordinal);

    private async Task SynchronizeFoldersAsync(CancellationToken cancellationToken = default)
    {
        // https://www.rfc-editor.org/rfc/rfc4549#section-1.1

        var localFolders = await _imapChangeProcessor.GetLocalFoldersAsync(Account.Id).ConfigureAwait(false);

        IImapClient executorClient = null;
        bool faulted = true;

        try
        {
            List<MailItemFolder> insertedFolders = new();
            List<MailItemFolder> updatedFolders = new();
            List<MailItemFolder> deletedFolders = new();

            var remoteFolders = new List<IMailFolder>();
            var nonPersonalNamespacesListed = true;
            executorClient = await _clientPool.RentForReadAsync(async (candidate, token) =>
            {
                remoteFolders.Clear();
                nonPersonalNamespacesListed = true;

                foreach (var personalNamespace in candidate.PersonalNamespaces)
                    remoteFolders.AddRange(await candidate.GetFoldersAsync(personalNamespace,
                        cancellationToken: token).ConfigureAwait(false));

                // RFC 2342: folders other users share and public folders live in their own namespaces.
                foreach (var otherNamespace in candidate.OtherNamespaces.Concat(candidate.SharedNamespaces))
                {
                    try
                    {
                        remoteFolders.AddRange(await candidate.GetFoldersAsync(otherNamespace,
                            cancellationToken: token).ConfigureAwait(false));
                    }
                    catch (ImapCommandException ex)
                    {
                        nonPersonalNamespacesListed = false;
                        _logger.Warning(ex, "Listing the IMAP namespace {Namespace} failed. Its folders are kept as they are.", otherNamespace.Path);
                    }
                }
            }, cancellationToken, purpose: "FolderStructure", freshConnection: _serverCanShareFolders).ConfigureAwait(false);

            _serverCanShareFolders = executorClient.Capabilities.HasFlag(ImapCapabilities.Acl) ||
                                     executorClient.OtherNamespaces.Count > 0 ||
                                     executorClient.SharedNamespaces.Count > 0;

            remoteFolders = remoteFolders
                .GroupBy(folder => folder.FullName, StringComparer.Ordinal)
                .Select(group => group.First())
                .ToList();

            var namespaces = ImapNamespaceClassifier.Create(executorClient);

            // A successful listing can establish folder absence. UIDVALIDITY is checked during
            // message synchronization so the folder identity and user preferences survive a reset.
            if (executorClient.Inbox != null && !remoteFolders.Any(remote => remote.FullName == executorClient.Inbox.FullName))
                remoteFolders.Add(executorClient.Inbox);

            var selectableRemoteFolders = remoteFolders.Where(IsSelectableRemoteFolder).ToList();
            var containerRemoteFolders = GetNonPersonalContainers(selectableRemoteFolders, namespaces);

            foreach (var localFolder in localFolders.ToList())
            {
                if (remoteFolders.Any(remote => remote.FullName == localFolder.RemoteFolderId) ||
                    containerRemoteFolders.Any(container => container.FullName == localFolder.RemoteFolderId))
                {
                    continue;
                }

                // A failed listing of a shared namespace does not prove its folders are gone.
                if (!nonPersonalNamespacesListed && namespaces.Classify(localFolder.RemoteFolderId) != MailFolderScope.Personal)
                    continue;

                await _imapChangeProcessor.DeleteFolderAsync(Account.Id, localFolder.RemoteFolderId).ConfigureAwait(false);
                deletedFolders.Add(localFolder);
                localFolders.Remove(localFolder);
            }

            // 2. Get all remote folders and insert/update each of them.

            IMailFolder inbox = executorClient.Inbox;

            // Sometimes Inbox is the root namespace. We need to check for that.
            if (inbox != null && !remoteFolders.Contains(inbox))
            {
                remoteFolders.Add(inbox);

                if (IsSelectableRemoteFolder(inbox) && !selectableRemoteFolders.Contains(inbox))
                    selectableRemoteFolders.Add(inbox);
            }

            // Special-folder roles belong to the account's own mailboxes only. A server may also mark a shared
            // mailbox \Sent or \Trash (RFC 6154 does not forbid it); such a folder never takes the account's role.
            var personalRemoteFolders = selectableRemoteFolders
                .Where(remoteFolder => namespaces.Classify(remoteFolder) == MailFolderScope.Personal)
                .ToList();
            var personalLocalFolders = localFolders
                .Where(localFolder => namespaces.Classify(localFolder.RemoteFolderId) == MailFolderScope.Personal)
                .ToList();

            var knownFolderMap = _unifiedSynchronizer.ResolveKnownFolders(
                executorClient,
                Account,
                personalRemoteFolders,
                personalLocalFolders);

            var restoredRoleMap = GetRolesToRestoreFromNonPersonalFolders(
                executorClient,
                namespaces,
                personalRemoteFolders,
                personalLocalFolders,
                localFolders);

            var rightsByFolder = await GetNonPersonalRightsAsync(executorClient, selectableRemoteFolders, namespaces, cancellationToken).ConfigureAwait(false);

            foreach (var remoteFolder in selectableRemoteFolders.Concat(containerRemoteFolders))
            {
                var existingLocalFolder = localFolders.FirstOrDefault(a => a.RemoteFolderId == remoteFolder.FullName);
                var scope = namespaces.Classify(remoteFolder);
                var isContainer = containerRemoteFolders.Contains(remoteFolder);
                var myRights = rightsByFolder.GetValueOrDefault(remoteFolder.FullName);

                if (existingLocalFolder == null)
                {
                    // Folder doesn't exist locally. Insert it.

                    var localFolder = remoteFolder.GetLocalFolder();
                    localFolder.Scope = scope;
                    localFolder.IsContainer = isContainer;
                    localFolder.MyRights = myRights;

                    var resolvedRole = scope == MailFolderScope.Personal && !isContainer
                        ? knownFolderMap.GetValueOrDefault(remoteFolder.FullName, restoredRoleMap.GetValueOrDefault(remoteFolder.FullName, SpecialFolderType.Other))
                        : SpecialFolderType.Other;
                    ApplyFolderRole(localFolder, resolvedRole);

                    // Someone shared the folder for it to be read, so it synchronizes from the start. Only new rows
                    // take this; a shared folder that exists already keeps its sync choice.
                    if (scope != MailFolderScope.Personal && !isContainer)
                        localFolder.IsSynchronizationEnabled = true;

                    localFolder.MailAccountId = Account.Id;

                    // Sometimes sub folders are parented under Inbox.
                    // Even though this makes sense in server level, in the client it sucks.
                    // That will make sub folders to be parented under Inbox in the client.
                    // Instead, we will mark them as non-parented folders.
                    // This is better. Model allows personalized folder structure anyways
                    // even though we don't have the page/control to adjust it.

                    if (IsInboxChild(remoteFolder, inbox))
                        localFolder.ParentRemoteFolderId = string.Empty;

                    // A new folder starts without a UID checkpoint. SELECT during sync establishes it.
                    localFolder.UidValidity = 0;

                    insertedFolders.Add(localFolder);
                }
                else
                {
                    // Update existing folder. Right now we only update the name.

                    var parentId = IsInboxChild(remoteFolder, inbox) ? string.Empty : remoteFolder.ParentFolder?.FullName ?? string.Empty;
                    var needsUpdate = existingLocalFolder.ParentRemoteFolderId != parentId;
                    existingLocalFolder.ParentRemoteFolderId = parentId;
                    if (ShouldUpdateFolder(remoteFolder, existingLocalFolder))
                    {
                        existingLocalFolder.FolderName = remoteFolder.GetLocalFolderName();
                        needsUpdate = true;
                    }

                    if (existingLocalFolder.Scope != scope || existingLocalFolder.IsContainer != isContainer ||
                        !string.Equals(existingLocalFolder.MyRights, myRights, StringComparison.Ordinal))
                    {
                        existingLocalFolder.Scope = scope;
                        existingLocalFolder.IsContainer = isContainer;
                        existingLocalFolder.MyRights = myRights;
                        needsUpdate = true;
                    }

                    if (scope != MailFolderScope.Personal || isContainer)
                    {
                        if (existingLocalFolder.SpecialFolderType != SpecialFolderType.Other || (isContainer && existingLocalFolder.IsSynchronizationEnabled))
                        {
                            _logger.Information("IMAP folder {Folder} is outside the personal namespace and loses the role {Role}.",
                                remoteFolder.FullName, existingLocalFolder.SpecialFolderType);
                            ApplyFolderRole(existingLocalFolder, SpecialFolderType.Other);
                            needsUpdate = true;
                        }
                    }
                    else if (Account.ImapKnownFolderBootstrapState == ImapKnownFolderBootstrapState.Pending &&
                        knownFolderMap.TryGetValue(remoteFolder.FullName, out var resolvedRole) &&
                        !HasFolderRoleMetadata(existingLocalFolder, resolvedRole))
                    {
                        ApplyFolderRole(existingLocalFolder, resolvedRole);
                        needsUpdate = true;
                    }
                    else if (restoredRoleMap.TryGetValue(remoteFolder.FullName, out var restoredRole) &&
                             existingLocalFolder.SpecialFolderType == SpecialFolderType.Other)
                    {
                        _logger.Information("IMAP folder {Folder} takes back the role {Role} from a folder outside the personal namespace.",
                            remoteFolder.FullName, restoredRole);
                        ApplyFolderRole(existingLocalFolder, restoredRole);
                        needsUpdate = true;
                    }

                    if (needsUpdate)
                        updatedFolders.Add(existingLocalFolder);
                    else
                        localFolders.Remove(existingLocalFolder);
                }
            }

            // Process changes in order-> Insert, Update. Deleted ones are already processed.

            foreach (var folder in insertedFolders)
            {
                await _imapChangeProcessor.InsertFolderAsync(folder).ConfigureAwait(false);
            }

            foreach (var folder in updatedFolders)
            {
                await _imapChangeProcessor.UpdateFolderAsync(folder).ConfigureAwait(false);
            }

            if (Account.ImapKnownFolderBootstrapState == ImapKnownFolderBootstrapState.Pending)
            {
                await ImapKnownFolderBootstrap.CompleteAsync(
                    Account,
                    account => _imapChangeProcessor.UpdateAccountAsync(account)).ConfigureAwait(false);
            }

            if (insertedFolders.Any() || deletedFolders.Any() || updatedFolders.Any())
            {
                _isFolderStructureChanged = true;
            }
            faulted = false;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Synchronizing IMAP folders failed.");

            throw;
        }
        finally
        {
            if (executorClient != null)
            {
                _clientPool.Release(executorClient, destroyClient: faulted);
            }
        }
    }

    /// <summary>
    /// MYRIGHTS (RFC 4314) of every selectable folder outside the personal namespace, as sorted right letters. Personal
    /// folders stay unknown (null), which allows everything as before. One command per shared folder on the listing
    /// connection; MailKit cannot ask for rights inside LIST (LIST-MYRIGHTS, RFC 8440).
    /// </summary>
    private async Task<Dictionary<string, string>> GetNonPersonalRightsAsync(
        IImapClient client,
        List<IMailFolder> selectableRemoteFolders,
        ImapNamespaceClassifier namespaces,
        CancellationToken cancellationToken)
    {
        var rights = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!client.Capabilities.HasFlag(ImapCapabilities.Acl))
            return rights;

        foreach (var remoteFolder in selectableRemoteFolders.Where(folder => namespaces.Classify(folder) != MailFolderScope.Personal))
        {
            try
            {
                var accessRights = await remoteFolder.GetMyAccessRightsAsync(cancellationToken).ConfigureAwait(false);
                rights[remoteFolder.FullName] = new string(accessRights.Select(right => right.Right).Distinct().OrderBy(right => right).ToArray());
            }
            catch (ImapCommandException ex)
            {
                _logger.Debug(ex, "MYRIGHTS for {Folder} failed. Its rights stay unknown.", remoteFolder.FullName);
            }
        }

        return rights;
    }

    private static bool IsSelectableRemoteFolder(IMailFolder remoteFolder)
        => (!remoteFolder.IsNamespace || remoteFolder.Attributes.HasFlag(FolderAttributes.Inbox)) &&
           remoteFolder.Exists &&
           remoteFolder.CanOpen;

    /// <summary>
    /// The levels above each selectable folder outside the personal namespace that cannot be opened: \Noselect
    /// names, names the server did not list (MailKit adds them as \NonExistent) and the namespace prefix itself.
    /// They become display-only rows, so a shared tree keeps its owner levels instead of falling apart.
    /// </summary>
    private static List<IMailFolder> GetNonPersonalContainers(List<IMailFolder> selectableRemoteFolders, ImapNamespaceClassifier namespaces)
    {
        var containers = new List<IMailFolder>();
        var seen = new HashSet<string>(selectableRemoteFolders.Select(folder => folder.FullName), StringComparer.Ordinal);

        foreach (var remoteFolder in selectableRemoteFolders.ToList())
        {
            var scope = namespaces.Classify(remoteFolder);

            if (scope == MailFolderScope.Personal)
                continue;

            for (var parent = remoteFolder.ParentFolder; parent != null && !string.IsNullOrEmpty(parent.FullName); parent = parent.ParentFolder)
            {
                if (namespaces.Classify(parent) != scope || !seen.Add(parent.FullName))
                    break;

                if (IsSelectableRemoteFolder(parent))
                    selectableRemoteFolders.Add(parent);
                else
                    containers.Add(parent);
            }
        }

        return containers;
    }

    /// <summary>
    /// Sent, Drafts, Trash, Junk and Archive may have been given to a shared folder before shared folders were told
    /// apart. Those roles move back to the personal folder that holds them now, by the server's special-use
    /// attributes or, without them, by the folder name aliases of the first synchronization.
    /// </summary>
    private Dictionary<string, SpecialFolderType> GetRolesToRestoreFromNonPersonalFolders(
        IImapClient client,
        ImapNamespaceClassifier namespaces,
        List<IMailFolder> personalRemoteFolders,
        List<MailItemFolder> personalLocalFolders,
        List<MailItemFolder> localFolders)
    {
        var restored = new Dictionary<string, SpecialFolderType>(StringComparer.Ordinal);

        if (!namespaces.HasNonPersonalNamespaces || Account.ImapKnownFolderBootstrapState == ImapKnownFolderBootstrapState.Pending)
            return restored;

        var lostRoles = localFolders
            .Where(localFolder => namespaces.Classify(localFolder.RemoteFolderId) != MailFolderScope.Personal)
            .Select(localFolder => localFolder.SpecialFolderType)
            .Where(role => role is SpecialFolderType.Sent or SpecialFolderType.Draft or SpecialFolderType.Deleted or SpecialFolderType.Junk or SpecialFolderType.Archive)
            .Where(role => personalLocalFolders.All(personalFolder => personalFolder.SpecialFolderType != role))
            .ToHashSet();

        if (lostRoles.Count == 0)
            return restored;

        var candidates = _unifiedSynchronizer.ResolveKnownFolders(client, Account, personalRemoteFolders, personalLocalFolders, includeAliases: true);

        foreach (var (remoteFolderId, role) in candidates)
        {
            if (lostRoles.Contains(role))
                restored[remoteFolderId] = role;
        }

        return restored;
    }

    internal static void ApplyFolderRole(MailItemFolder folder, SpecialFolderType role)
    {
        var isSystemFolder = role != SpecialFolderType.Other;

        folder.SpecialFolderType = role;
        folder.IsSystemFolder = isSystemFolder;
        folder.IsSynchronizationEnabled = isSystemFolder;
        folder.IsSticky = isSystemFolder;
        folder.ShowUnreadCount = isSystemFolder && role != SpecialFolderType.Deleted;
    }

    private static bool HasFolderRoleMetadata(MailItemFolder folder, SpecialFolderType role)
    {
        var isSystemFolder = role != SpecialFolderType.Other;
        return folder.SpecialFolderType == role &&
               folder.IsSystemFolder == isSystemFolder &&
               folder.IsSynchronizationEnabled == isSystemFolder &&
               folder.IsSticky == isSystemFolder &&
               folder.ShowUnreadCount == (isSystemFolder && role != SpecialFolderType.Deleted);
    }

    public override async Task<List<MailCopy>> OnlineSearchAsync(RemoteMailSearchCriteria criteria, List<IMailItemFolder> folders, CancellationToken cancellationToken = default)
    {
        IImapClient client = null;
        bool faulted = true;

        try
        {
            client = await _clientPool.GetClientAsync(cancellationToken, purpose: "OnlineSearch").ConfigureAwait(false);

            var distinctFolders = folders?
                .Where(folder => folder != null)
                .GroupBy(folder => folder.Id)
                .Select(group => group.First())
                .ToList() ?? [];

            HashSet<string> searchResultFolderMailUids = new(StringComparer.Ordinal);

            foreach (var folder in distinctFolders)
            {
                if (folder is not MailItemFolder localFolder)
                    continue;

                var remoteFolder = await client.GetFolderAsync(folder.RemoteFolderId, cancellationToken).ConfigureAwait(false);
                await remoteFolder.OpenAsync(FolderAccess.ReadOnly, cancellationToken).ConfigureAwait(false);

                // Look for subject and body.
                var query = BuildOnlineSearchQuery(criteria);

                // A broad filter (read mail, or attachments alone, which the server cannot check)
                // can match the whole folder. Only the newest results are downloaded, as with Outlook.
                var searchResultsInFolder = (await remoteFolder.SearchAsync(query, cancellationToken).ConfigureAwait(false))
                    .OrderByDescending(uid => uid.Id)
                    .Take(MaxOnlineSearchResultsPerFolder)
                    .ToList();
                Dictionary<string, UniqueId> searchResultsIdsInFolder = [];

                foreach (var searchResultId in searchResultsInFolder)
                {
                    var folderMailUid = MailkitClientExtensions.CreateUid(folder.Id, searchResultId.Id);
                    searchResultFolderMailUids.Add(folderMailUid);
                    searchResultsIdsInFolder.Add(folderMailUid, searchResultId);
                }

                // Populate no foundIds
                var foundIds = await _imapChangeProcessor.AreMailsExistsAsync(searchResultsIdsInFolder.Select(a => a.Key));
                var notFoundIds = searchResultsIdsInFolder.Keys.Except(foundIds);

                List<UniqueId> nonExistingUniqueIds = [];
                foreach (var nonExistingId in notFoundIds)
                {
                    nonExistingUniqueIds.Add(searchResultsIdsInFolder[nonExistingId]);
                }

                if (nonExistingUniqueIds.Count != 0)
                {
                    await _unifiedSynchronizer
                        .DownloadMessagesByUidsAsync(client, remoteFolder, localFolder, nonExistingUniqueIds, this, cancellationToken)
                        .ConfigureAwait(false);
                }

                await remoteFolder.CloseAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            var result = await _imapChangeProcessor.GetMailCopiesAsync(searchResultFolderMailUids);
            faulted = false;
            return result;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to perform online imap search.");
            throw;
        }
        finally
        {
            _clientPool.Release(client, destroyClient: faulted);
        }
    }

    internal const int MaxOnlineSearchResultsPerFolder = 1000;

    internal static SearchQuery BuildOnlineSearchQuery(RemoteMailSearchCriteria criteria)
    {
        SearchQuery query = string.IsNullOrWhiteSpace(criteria.Query)
            ? SearchQuery.All
            : SearchQuery.BodyContains(criteria.Query).Or(SearchQuery.SubjectContains(criteria.Query));
        if (!string.IsNullOrWhiteSpace(criteria.Sender)) query = query.And(SearchQuery.FromContains(criteria.Sender.Trim()));
        if (!string.IsNullOrWhiteSpace(criteria.Subject)) query = query.And(SearchQuery.SubjectContains(criteria.Subject.Trim()));

        // SINCE and BEFORE compare whole days in the server's time zone. The range is one day wider
        // on each side here, and the exact range is applied to the downloaded results.
        if (criteria.ReceivedAfterUtc is { } after) query = query.And(SearchQuery.DeliveredAfter(after.UtcDateTime.Date.AddDays(-1)));
        if (criteria.ReceivedBeforeUtc is { } before) query = query.And(SearchQuery.DeliveredBefore(before.UtcDateTime.Date.AddDays(2)));
        if (criteria.ReadStatus == MailReadStatusFilter.Unread) query = query.And(SearchQuery.NotSeen);
        if (criteria.ReadStatus == MailReadStatusFilter.Read) query = query.And(SearchQuery.Seen);
        if (criteria.IsFlagged) query = query.And(SearchQuery.Flagged);

        // SEARCH has no attachment key. Attachments are read from BODYSTRUCTURE at download and
        // filtered afterwards.
        return query;
    }

    /// <summary>
    /// Whether the local folder should be updated with the remote folder.
    /// IMAP only compares folder name for now.
    /// </summary>
    /// <param name="remoteFolder">Remote folder</param>
    /// <param name="localFolder">Local folder.</param>
    public bool ShouldUpdateFolder(IMailFolder remoteFolder, MailItemFolder localFolder)
        => !string.Equals(localFolder.FolderName, remoteFolder.GetLocalFolderName(), StringComparison.Ordinal);

    /// <summary>
    /// Local calendars have nothing to download. CalDAV calendars are synchronized by
    /// <see cref="ICalDavSynchronizationEngine"/>, which also rejects accounts without CalDAV access.
    /// </summary>
    protected override Task<CalendarSynchronizationResult> SynchronizeCalendarEventsInternalAsync(CalendarSynchronizationOptions options, CancellationToken cancellationToken = default)
    {
        if (Account.GetEffectiveCalendarIntegrationSource() == AccountIntegrationSource.Local)
            return Task.FromResult(CalendarSynchronizationResult.Empty);

        return _calDavSynchronizationEngine.SynchronizeAsync(
            Account,
            options,
            (total, remaining) => UpdateSyncProgress(total, remaining, Translator.SyncAction_SynchronizingCalendarEvents),
            cancellationToken);
    }

    internal interface IImapCalendarOperationHandler
    {
        bool RequiresConnectedClient { get; }
        Task CreateCalendarEventAsync(CreateCalendarEventRequest request);
        Task UpdateCalendarEventAsync(UpdateCalendarEventRequest request);
        Task DeleteCalendarEventAsync(DeleteCalendarEventRequest request);
        Task AcceptEventAsync(AcceptEventRequest request);
        Task DeclineEventAsync(DeclineEventRequest request);
        Task TentativeEventAsync(TentativeEventRequest request);
    }

    /// <summary>Runs calendar requests of a local calendar through the shared <see cref="LocalCalendarOperationHandler"/>.</summary>
    private sealed class LocalCalendarOperationAdapter(LocalCalendarOperationHandler handler) : IImapCalendarOperationHandler
    {
        public bool RequiresConnectedClient => false;
        public Task CreateCalendarEventAsync(CreateCalendarEventRequest request) => handler.CreateCalendarEventAsync(request);
        public Task UpdateCalendarEventAsync(UpdateCalendarEventRequest request) => handler.UpdateCalendarEventAsync(request);
        public Task DeleteCalendarEventAsync(DeleteCalendarEventRequest request) => handler.DeleteCalendarEventAsync(request);
        public Task AcceptEventAsync(AcceptEventRequest request) => handler.AcceptEventAsync(request);
        public Task DeclineEventAsync(DeclineEventRequest request) => handler.DeclineEventAsync(request);
        public Task TentativeEventAsync(TentativeEventRequest request) => handler.TentativeEventAsync(request);
    }

    /// <summary>Routes calendar requests of a CalDAV account to <see cref="ICalDavSynchronizationEngine"/>.</summary>
    private sealed class CalDavCalendarOperationHandler : IImapCalendarOperationHandler
    {
        private readonly MailAccount _account;
        private readonly ICalDavSynchronizationEngine _engine;
        private readonly IImapChangeProcessor _changeProcessor;

        public bool RequiresConnectedClient => false;

        public CalDavCalendarOperationHandler(MailAccount account, ICalDavSynchronizationEngine engine, IImapChangeProcessor changeProcessor)
        {
            _account = account;
            _engine = engine;
            _changeProcessor = changeProcessor;
        }

        public Task CreateCalendarEventAsync(CreateCalendarEventRequest request)
            => _engine.CreateEventAsync(_account, request.PreparedItem, request.PreparedEvent.Attendees, request.PreparedEvent.Reminders, request.ComposeResult?.Attachments);

        public async Task UpdateCalendarEventAsync(UpdateCalendarEventRequest request)
        {
            await _engine.UpdateEventAsync(_account, request.Item, request.Attendees, request.Reminders, request.Attachments).ConfigureAwait(false);
            await _changeProcessor.PersistUpdatedCalendarEventAsync(request.Item, request.Attendees, request.Reminders).ConfigureAwait(false);
        }

        public Task DeleteCalendarEventAsync(DeleteCalendarEventRequest request)
            => _engine.DeleteEventAsync(_account, request.Item);

        public Task AcceptEventAsync(AcceptEventRequest request)
            => _engine.RespondToEventAsync(_account, request.Item, CalendarItemStatus.Accepted);

        public Task DeclineEventAsync(DeclineEventRequest request)
            => _engine.RespondToEventAsync(_account, request.Item, CalendarItemStatus.Cancelled);

        public Task TentativeEventAsync(TentativeEventRequest request)
            => _engine.RespondToEventAsync(_account, request.Item, CalendarItemStatus.Tentative);
    }

    Task ILiveChangeListener.StartListeningAsync() => StartIdleClientAsync();

    async Task ILiveChangeListener.SuspendListeningAsync()
    {
        _logger.Information("Account {AccountId} needs attention ({AttentionReason}). Suspending its IMAP connections.", Account.Id, Account.AttentionReason);
        await SuspendNetworkAccessAsync().ConfigureAwait(false);
    }

    public async Task StartIdleClientAsync()
    {
        // Local accounts with mail off have no server; an IDLE loop would fail to connect and flag the account.
        if (!Account.IsMailAccessGranted) return;

        await _idleLifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsDisposing || _idleLoopTask is { IsCompleted: false }) return;
            _idleLoopCancellationTokenSource?.Dispose();
            _idleStopping = false;
            _idleLoopCancellationTokenSource = new CancellationTokenSource();
            _idleLoopTask = RunIdleLoopGuardedAsync(_idleLoopCancellationTokenSource.Token);
        }
        finally { _idleLifecycle.Release(); }
    }

    public ImapIdleStatus IdleStatus => Volatile.Read(ref _idleStatus);

    /// <summary>
    /// Publishes an IDLE state transition. Called only from the single IDLE loop task, so transitions are
    /// sequential. Never call it under a lock: it sends a messenger message synchronously.
    /// </summary>
    /// <returns>True when the transition was published.</returns>
    private bool SetIdleStatus(ImapIdleState state,
                               string? reason,
                               Exception? exception = null,
                               bool alwaysPublish = false,
                               bool writeLog = true)
    {
        var previous = Volatile.Read(ref _idleStatus);
        var status = new ImapIdleStatus(state, reason, DateTimeOffset.UtcNow);
        Volatile.Write(ref _idleStatus, status);

        if (!alwaysPublish && previous.State == state && string.Equals(previous.Reason, reason, StringComparison.Ordinal))
            return false;

        if (writeLog)
        {
            if (exception == null)
                _logger.Information("IMAP IDLE for {AccountName} is {IdleState} ({Reason}).", Account.Name, state, reason);
            else
                _logger.Information(exception, "IMAP IDLE for {AccountName} is {IdleState} ({Reason}).", Account.Name, state, reason);
        }

        try
        {
            Messenger.Send(new ImapIdleStateChanged(Account.Id, status));
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Could not publish the IMAP IDLE state of {AccountName}.", Account.Name);
        }

        return true;
    }

    private void SetIdleExit(string reason, Exception? exception = null)
    {
        _idleExitReason = reason;
        _idleExitException = exception;
    }

    private async Task RunIdleLoopGuardedAsync(CancellationToken cancellationToken)
    {
        _idleExitReason = null;
        _idleExitException = null;

        try
        {
            await RunIdleLoopAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                SetIdleStatus(ImapIdleState.Stopped, _idleExitReason ?? "loop ended", _idleExitException);
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Could not record the stopped IMAP IDLE state of {AccountName}.", Account.Name);
            }
        }
    }

    private async Task RunIdleLoopAsync(CancellationToken cancellationToken)
    {
        int reconnectAttempt = 0;

        while (!cancellationToken.IsCancellationRequested && !IsDisposing && !_idleStopping)
        {
            // Resumed by SynchronizerFactory once the attention is cleared.
            if (Account.IsNetworkAccessBlocked())
            {
                SetIdleExit(IdleExitReasons.AttentionRequired);
                return;
            }

            IImapClient idleClient = null;
            IMailFolder inboxFolder = null;
            bool shouldReconnect = false;
            bool idleEndedWithDone = false;
            string reconnectReason = "connection lost";
            Exception? reconnectException = null;

            try
            {
                idleClient = await _clientPool.GetIdleClientAsync(cancellationToken).ConfigureAwait(false);

                if (idleClient == null)
                {
                    if (!_clientPool.SupportsIdle)
                    {
                        SetIdleExit(IdleExitReasons.PoolWithoutIdle);
                        return;
                    }

                    // Capacity may be occupied by foreground work. Try again after backoff.
                    reconnectReason = "no pool capacity";
                    throw new IOException("No pool capacity for IDLE yet.");
                }

                // Automatic updates rely on the global sync interval after these exits.
                if (!idleClient.Capabilities.HasFlag(ImapCapabilities.Idle))
                {
                    SetIdleExit(IdleExitReasons.NoIdleCapability);
                    return;
                }

                if (idleClient.Inbox == null)
                {
                    SetIdleExit(IdleExitReasons.NoInbox);
                    return;
                }

                inboxFolder = idleClient.Inbox;

                await inboxFolder.OpenAsync(FolderAccess.ReadOnly, cancellationToken).ConfigureAwait(false);

                _lastIdleInboxCount = inboxFolder.Count;
                inboxFolder.CountChanged += IdleInboxCountChanged;
                inboxFolder.MessageFlagsChanged += IdleInboxChanged;
                inboxFolder.MessageExpunged += IdleInboxChanged;
                inboxFolder.MessagesVanished += IdleInboxChanged;

                SetIdleStatus(ImapIdleState.Listening,
                              reconnectAttempt == 0 ? "connected" : $"reconnected after {reconnectAttempt} attempts");

                // Reconcile changes that arrived while this listener was disconnected.
                if (reconnectAttempt > 0) RequestIdleChangeSynchronization();

                while (!cancellationToken.IsCancellationRequested && !IsDisposing && !_idleStopping && idleClient.IsConnected)
                {
                    using var idleDoneTokenSource = new CancellationTokenSource(TimeSpan.FromMinutes(9));
                    var started = DateTime.UtcNow;
                    lock (_idleDoneLock)
                    {
                        if (_idleStopping) break;
                        _idleDoneCancellationTokenSource = idleDoneTokenSource;
                    }
                    try
                    {
                        try
                        {
                            await idleClient.IdleAsync(idleDoneTokenSource.Token, cancellationToken).ConfigureAwait(false);
                        }
                        catch (ImapCommandException ex)
                        {
                            // Advertised but rejected: updates use scheduled synchronization.
                            SetIdleExit(IdleExitReasons.IdleRejected, ex);
                            return;
                        }
                        if (DateTime.UtcNow - started >= TimeSpan.FromMinutes(1)) reconnectAttempt = 0;
                    }
                    finally
                    {
                        lock (_idleDoneLock) _idleDoneCancellationTokenSource = null;
                    }
                }

                idleEndedWithDone = true;
            }
            catch (ImapProtocolException protocolException)
            {
                reconnectReason = "protocol error";
                reconnectException = protocolException;
                shouldReconnect = true;
            }
            catch (IOException ioException)
            {
                // reconnectReason stays "no pool capacity" when the pool had no free slot.
                reconnectException = ioException;
                shouldReconnect = true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || IsDisposing)
            {
                SetIdleExit(_idleStopping ? IdleExitReasons.Stopping : IdleExitReasons.Cancelled);
                break;
            }
            catch (OperationCanceledException operationCanceledException)
            {
                reconnectReason = "operation timed out";
                reconnectException = operationCanceledException;
                shouldReconnect = true;
            }
            catch (AccountAttentionRequiredException)
            {
                SetIdleExit(IdleExitReasons.AttentionRequired);
                return;
            }
            catch (Exception ex) when (ex is MailKit.Security.AuthenticationException or MailKit.Security.SaslException)
            {
                // Rejected credentials cannot recover by reconnecting. Record the attention so every
                // other path stops too; the loop restarts after the user fixes the account.
                SetIdleExit(IdleExitReasons.AuthRejected, ex);
                await ReportIdleAuthenticationFailureAsync(ex).ConfigureAwait(false);
                return;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Idle client loop failed for {AccountName}.", Account.Name);
                reconnectReason = "unexpected error";
                shouldReconnect = true;
            }
            finally
            {
                if (inboxFolder != null)
                {
                    inboxFolder.CountChanged -= IdleInboxCountChanged;
                    inboxFolder.MessageFlagsChanged -= IdleInboxChanged;
                    inboxFolder.MessageExpunged -= IdleInboxChanged;
                    inboxFolder.MessagesVanished -= IdleInboxChanged;
                }
                // The socket is retired without UNSELECT or LOGOUT, except at shutdown, when the pool logs it out.
                _clientPool.ReleaseIdleClient(isFaulted: shouldReconnect || !idleEndedWithDone);
            }

            if (cancellationToken.IsCancellationRequested || IsDisposing || _idleStopping)
            {
                SetIdleExit(_idleStopping ? IdleExitReasons.Stopping : IdleExitReasons.Cancelled);
                break;
            }

            reconnectAttempt++;
            var reconnectDelay = GetIdleReconnectDelay(reconnectAttempt);

            // Every attempt publishes; the log keeps attempts 1-3 and then every 5th.
            SetIdleStatus(ImapIdleState.Reconnecting, reconnectReason, alwaysPublish: true, writeLog: false);

            if (reconnectAttempt <= 3 || reconnectAttempt % 5 == 0)
            {
                // The stack trace goes out once, with the first attempt; later lines stay one line each.
                if (reconnectException == null || reconnectAttempt > 1)
                    _logger.Information("IMAP IDLE for {AccountName} is {IdleState} ({Reason}). Attempt {Attempt} in {Delay}.", Account.Name, ImapIdleState.Reconnecting, reconnectReason, reconnectAttempt, reconnectDelay);
                else
                    _logger.Information(reconnectException, "IMAP IDLE for {AccountName} is {IdleState} ({Reason}). Attempt {Attempt} in {Delay}.", Account.Name, ImapIdleState.Reconnecting, reconnectReason, reconnectAttempt, reconnectDelay);
            }

            try
            {
                await Task.Delay(reconnectDelay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                SetIdleExit(_idleStopping ? IdleExitReasons.Stopping : IdleExitReasons.Cancelled);
                break;
            }
        }

        // The loop condition ended it without an explicit exit.
        if (_idleExitReason == null && (cancellationToken.IsCancellationRequested || IsDisposing || _idleStopping))
            SetIdleExit(_idleStopping ? IdleExitReasons.Stopping : IdleExitReasons.Cancelled);
    }

    private async Task ReportIdleAuthenticationFailureAsync(Exception exception)
    {
        try
        {
            await _errorHandlerFactory.HandleErrorAsync(new SynchronizerErrorContext
            {
                Account = Account,
                ErrorMessage = exception.Message,
                Exception = exception,
                OperationType = "ImapIdle"
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to record IDLE sign-in failure for {AccountName}.", Account.Name);
        }
    }

    private static TimeSpan GetIdleReconnectDelay(int attempt)
    {
        var backoffSeconds = Math.Min(300, Math.Pow(2, Math.Min(attempt, 9)));
        int jitterMs;

        lock (IdleReconnectJitter)
        {
            jitterMs = IdleReconnectJitter.Next(250, 1250);
        }

        return TimeSpan.FromSeconds(backoffSeconds) + TimeSpan.FromMilliseconds(jitterMs);
    }

    private void RequestIdleChangeSynchronization()
    {
        lock (_idleDebounceLock)
        {
            if (_idleStopping || IsDisposing || _idleLoopCancellationTokenSource == null) return;
            _idleChangePending = true;
            _idleNotificationTask ??= Task.Run(FlushIdleChangesAsync);
        }
    }

    private async Task FlushIdleChangesAsync()
    {
        try
        {
            while (true)
            {
                TimeSpan delay;
                lock (_idleDebounceLock)
                {
                    if (!_idleChangePending || _idleStopping || IsDisposing) return;
                    delay = _idleSyncDebounceWindow - (DateTime.UtcNow - _lastIdleSyncRequestUtc);
                }
                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, _idleLoopCancellationTokenSource.Token).ConfigureAwait(false);
                lock (_idleDebounceLock)
                {
                    if (_idleStopping || IsDisposing) return;
                    _idleChangePending = false;
                    _lastIdleSyncRequestUtc = DateTime.UtcNow;
                }
                Messenger.Send(new NewMailSynchronizationRequested(new MailSynchronizationOptions
                {
                    AccountId = Account.Id,
                    Type = MailSynchronizationType.IMAPIdle
                }));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _logger.Warning(ex, "Failed to request IDLE synchronization for {AccountName}.", Account.Name); }
        finally
        {
            lock (_idleDebounceLock)
            {
                _idleNotificationTask = null;
                if (_idleChangePending && !_idleStopping && !IsDisposing)
                    _idleNotificationTask = Task.Run(FlushIdleChangesAsync);
            }
        }
    }

    private void IdleInboxCountChanged(object sender, EventArgs e)
    {
        if (sender is not IMailFolder inboxFolder)
            return;

        var currentCount = inboxFolder.Count;
        var previousCount = _lastIdleInboxCount;
        _lastIdleInboxCount = currentCount;

        if (currentCount != previousCount)
        {
            RequestIdleChangeSynchronization();
        }
    }

    protected override void OnIdleSynchronizationDeferred() => RequestIdleChangeSynchronization();

    private void IdleInboxChanged(object sender, EventArgs e) => RequestIdleChangeSynchronization();

    public async Task StopIdleClientAsync()
    {
        await _idleLifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            _idleStopping = true;
            lock (_idleDoneLock)
            {
                // MailKit requires DONE before canceling the command token on TLS streams.
                if (_idleDoneCancellationTokenSource != null)
                {
                    _idleDoneCancellationTokenSource.Cancel();
                    _idleLoopCancellationTokenSource?.CancelAfter(TimeSpan.FromSeconds(5));
                }
                else _idleLoopCancellationTokenSource?.Cancel();
            }
            try
            {
                if (_idleLoopTask != null) await _idleLoopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            finally
            {
                _idleLoopCancellationTokenSource?.Cancel();
                Task notifications;
                lock (_idleDebounceLock) notifications = _idleNotificationTask;
                if (notifications != null) await notifications.ConfigureAwait(false);
                _idleLoopCancellationTokenSource?.Dispose();
                _idleLoopCancellationTokenSource = null;
                _idleLoopTask = null;
                _idleChangePending = false;
            }
        }
        finally { _idleLifecycle.Release(); }
    }

    public override async Task KillSynchronizerAsync()
    {
        await base.KillSynchronizerAsync().ConfigureAwait(false);
        try { await StopIdleClientAsync().ConfigureAwait(false); }
        finally { await _clientPool.DisposeAsync().ConfigureAwait(false); }
    }

    /// <summary>
    /// Ends IDLE with DONE (RFC 2177), then sends LOGOUT (RFC 9051 section 6.1.3) on the IDLE connection and on every
    /// pooled connection, so the server ends those sessions instead of waiting for its autologout timer.
    /// </summary>
    public override async Task ReleaseServerSessionsAsync(CancellationToken cancellationToken)
    {
        await base.KillSynchronizerAsync().ConfigureAwait(false);
        _clientPool.BeginLogout();
        try
        {
            await StopIdleClientAsync().ConfigureAwait(false);
        }
        finally
        {
            try { await _clientPool.LogoutAsync(cancellationToken).ConfigureAwait(false); }
            finally { await _clientPool.DisposeAsync().ConfigureAwait(false); }
        }
    }

    public Task PreWarmClientPoolAsync() => _clientPool.PreWarmPoolAsync();

    public async Task SuspendNetworkAccessAsync()
    {
        await StopIdleClientAsync().ConfigureAwait(false);
        _clientPool.RetireAvailableConnections();
    }
}


