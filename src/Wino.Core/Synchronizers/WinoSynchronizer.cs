using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using MailKit;
using MoreLinq;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Helpers;
using Wino.Core.Requests.Bundles;
using Wino.Core.Requests.Calendar;
using Wino.Core.Requests.Category;
using Wino.Core.Requests.Folder;
using Wino.Core.Requests.Mail;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Core.Synchronizers;

public abstract class WinoSynchronizer<TBaseRequest, TMessageType, TCalendarEventType, TContactType> : BaseSynchronizer<TBaseRequest>, IWinoSynchronizerBase, IProviderTraitsReceiver
{
    protected virtual bool SerializeMailOperations => false;
    protected virtual bool DequeueMailRequestsBeforeExecution => true;

    /// <summary>
    /// Waits for the longest <see cref="IRequestBase.ResynchronizationDelay"/> of the executed requests before the
    /// follow-up synchronization, for servers that apply a change shortly after they confirm it.
    /// </summary>
    protected virtual bool DelaysResynchronizationAfterRequests => false;

    protected bool IsDisposing { get; private set; }

    protected ConcurrentDictionary<MailSynchronizationOptions, CancellationTokenSource> PendingSynchronizationRequest = new();

    protected ILogger Logger = Log.ForContext<WinoSynchronizer<TBaseRequest, TMessageType, TCalendarEventType, TContactType>>();

    protected WinoSynchronizer(MailAccount account, IMessenger messenger, RequestUiChangeCoordinator uiChanges) : base(account, messenger, uiChanges) { }

    private MailProviderTraits _providerTraits = MailProviderTraits.None;

    MailProviderTraits IProviderTraitsReceiver.ProviderTraits { set => _providerTraits = value ?? MailProviderTraits.None; }

    /// <summary>
    /// How many items per single HTTP call can be modified.
    /// </summary>
    public abstract uint BatchModificationSize { get; }

    /// <summary>
    /// How many items must be downloaded per folder when the folder is first synchronized.
    /// Only metadata is downloaded during sync - MIME content is fetched on-demand when user reads mail.
    /// </summary>
    public abstract uint InitialMessageDownloadCountPerFolder { get; }

    /// <summary>
    /// Creates a new Wino Mail Item package out of native message type with metadata only.
    /// NO MIME content is downloaded during synchronization - only headers and essential metadata.
    /// MIME will be downloaded on-demand when user explicitly reads the message.
    /// </summary>
    /// <param name="message">Native message type for the synchronizer.</param>
    /// <param name="assignedFolder">Folder to assign the mail to.</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Package with MailCopy metadata. MimeMessage will be null during sync.</returns>
    public abstract Task<List<NewMailItemPackage>> CreateNewMailPackagesAsync(TMessageType message, MailItemFolder assignedFolder, CancellationToken cancellationToken = default);

    /// <summary>
    /// Refreshes the aliases of the account.
    /// Only available for Gmail right now.
    /// </summary>
    protected virtual Task SynchronizeAliasesAsync() => Task.CompletedTask;
    protected virtual Task SynchronizeCategoriesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>
    /// Queues all mail ids for initial synchronization for a specific folder.
    /// Only overridden by synchronizers that support the new queue-based sync.
    /// </summary>
    /// <param name="folder">Folder to queue mail ids for</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Task</returns>
    protected virtual Task QueueMailIdsForInitialSyncAsync(MailItemFolder folder, CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>
    /// Downloads mail items from the queue in batches.
    /// Only overridden by synchronizers that support the new queue-based sync.
    /// </summary>
    /// <param name="folder">Folder to download mails for</param>
    /// <param name="batchSize">Number of items to download in each batch</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>List of downloaded mail ids</returns>
    protected virtual Task<List<string>> DownloadMailsFromQueueAsync(MailItemFolder folder, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(new List<string>());

    /// <summary>
    /// Creates a MailCopy object with minimal properties from the native message type.
    /// This is used during synchronization to create mail entries WITHOUT downloading MIME content.
    /// Only metadata (headers, labels, flags) is extracted from the native message format.
    /// MIME content will be downloaded later on-demand when user reads the message.
    /// Only overridden by synchronizers that support metadata-only synchronization.
    /// </summary>
    /// <param name="message">Native message type</param>
    /// <param name="assignedFolder">Folder this message belongs to</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>MailCopy with minimal properties populated from metadata</returns>
    protected virtual Task<MailCopy> CreateMinimalMailCopyAsync(TMessageType message, MailItemFolder assignedFolder, CancellationToken cancellationToken = default) => Task.FromResult<MailCopy>(null);

    /// <summary>
    /// Internally synchronizes the account's mails with the given options.
    /// Not exposed and overriden for each synchronizer.
    /// </summary>
    /// <param name="options">Synchronization options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Synchronization result that contains summary of the sync.</returns>
    protected abstract Task<MailSynchronizationResult> SynchronizeMailsInternalAsync(MailSynchronizationOptions options, CancellationToken cancellationToken = default);

    /// <summary>
    /// Internally synchronizes the events of the account with given options.
    /// Not exposed and overriden for each synchronizer.
    /// </summary>
    /// <param name="options">Synchronization options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Synchronization result that contains summary of the sync.</returns>
    protected abstract Task<CalendarSynchronizationResult> SynchronizeCalendarEventsInternalAsync(CalendarSynchronizationOptions options, CancellationToken cancellationToken = default);

    protected virtual Task ExecuteContactRequestsInternalAsync(
        IReadOnlyList<IContactActionRequest> requests,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    protected virtual Task<ContactSynchronizationResult> SynchronizeContactsInternalAsync(
        ContactSynchronizationOptions options,
        CancellationToken cancellationToken = default) => Task.FromResult(ContactSynchronizationResult.Empty);

    protected virtual Task ExecuteTaskRequestsInternalAsync(
        IReadOnlyList<ITaskActionRequest> requests,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    protected virtual bool ShouldReconcileTaskRequests(IReadOnlyList<ITaskActionRequest> requests) => true;

    /// <summary>Whether a task request run that failed unexpectedly is followed by a strict pull from the provider.</summary>
    protected virtual bool ShouldReconcileTasksAfterRequestFailure => true;

    protected virtual Task<TaskSynchronizationResult> SynchronizeTasksInternalAsync(
        TaskSynchronizationOptions options,
        CancellationToken cancellationToken = default) => Task.FromResult(TaskSynchronizationResult.Empty);

    /// <summary>
    /// Removes one task mutation after its provider operation has been accepted.
    /// Provider synchronizers call this per operation so a later failure in the same
    /// batch cannot replay an already-created list or task.
    /// </summary>
    protected void MarkTaskRequestProcessed(ITaskActionRequest request)
    {
        if (request is null)
            return;

        RemoveQueuedRequests(new[] { request });
        UntrackProcessedRequest(request);
    }

    public async Task<ContactSynchronizationResult> SynchronizeContactsAsync(
        ContactSynchronizationOptions options,
        CancellationToken cancellationToken = default)
    {
        ResetCapturedSynchronizationIssues();
        var semaphoreEntered = false;

        try
        {
            // Contacts have their own gate so they never queue behind a long mail download.
            // Progress for this mode is published per category by the synchronization manager;
            // the shared State and progress fields belong to mail and are left untouched here.
            await contactSynchronizationSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            semaphoreEntered = true;

            if (options.Type == ContactSynchronizationType.ExecuteRequests)
            {
                // Capture after entering the semaphore. A request can be queued while another
                // synchronization is running; capturing before the wait can execute it twice or
                // let an earlier run remove a request that it never processed.
                var requests = GetQueuedRequests().OfType<IContactActionRequest>().ToList();
                if (requests.Count == 0)
                    return ContactSynchronizationResult.Empty;

                Exception firstFailure = null;

                foreach (var request in requests)
                {
                    try
                    {
                        await ExecuteContactRequestsInternalAsync([request], cancellationToken).ConfigureAwait(false);
                        UiChanges.CompleteRequests([request]);
                    }
                    catch (Exception ex)
                    {
                        firstFailure ??= ex;
                        CaptureSynchronizationIssue(SynchronizationIssue.FromException(ex, $"Contact:{request.Operation}"));
                        UiChanges.RevertRequests([request]);
                        UiChanges.CompleteRequests([request]);
                    }
                    finally
                    {
                        RemoveQueuedRequests(new[] { request });
                        UntrackProcessedRequest(request);
                    }
                }

                Messenger.Send(new SynchronizationActionsCompleted(Account.Id));

                if (firstFailure is not null)
                {
                    try
                    {
                        await SynchronizeContactsInternalAsync(new ContactSynchronizationOptions
                        {
                            AccountId = Account.Id,
                            Type = ContactSynchronizationType.Full
                        }, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception reconciliationException)
                    {
                        CaptureSynchronizationIssue(SynchronizationIssue.FromException(reconciliationException, "ContactReconciliation"));
                    }
                }

                var requestResult = firstFailure is null
                    ? ContactSynchronizationResult.Empty.MergeIssues(GetCapturedSynchronizationIssues())
                    : ContactSynchronizationResult.Failed(firstFailure).MergeIssues(GetCapturedSynchronizationIssues());
                Messenger.Send(new ContactSynchronizationCompleted(Account.Id, requestResult.CompletedState));
                return requestResult;
            }

            var result = await SynchronizeContactsInternalAsync(options, cancellationToken).ConfigureAwait(false)
                ?? ContactSynchronizationResult.Empty;

            result.MergeIssues(GetCapturedSynchronizationIssues());
            Messenger.Send(new ContactSynchronizationCompleted(Account.Id, result.CompletedState));
            return result;
        }
        catch (OperationCanceledException)
        {
            Messenger.Send(new ContactSynchronizationCompleted(Account.Id, SynchronizationCompletedState.Canceled));
            return ContactSynchronizationResult.Canceled;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Contact synchronization failed for {AccountId}.", Account.Id);

            if (options?.Type == ContactSynchronizationType.ExecuteRequests)
            {
                // A provider may have accepted the HTTP mutation before a local commit failed.
                // Reconciliation is a separate pull and never retries the failed request.
                try
                {
                    await SynchronizeContactsInternalAsync(new ContactSynchronizationOptions
                    {
                        AccountId = Account.Id,
                        Type = ContactSynchronizationType.Full
                    }, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception reconciliationException)
                {
                    Logger.Error(reconciliationException, "Contact reconciliation failed for {AccountId}.", Account.Id);
                }
            }

            var result = ContactSynchronizationResult.Failed(ex).MergeIssues(GetCapturedSynchronizationIssues());
            Messenger.Send(new ContactSynchronizationCompleted(Account.Id, result.CompletedState));
            return result;
        }
        finally
        {
            if (semaphoreEntered)
                contactSynchronizationSemaphore.Release();
        }
    }

    public async Task<TaskSynchronizationResult> SynchronizeTasksAsync(
        TaskSynchronizationOptions options,
        CancellationToken cancellationToken = default)
    {
        ResetCapturedSynchronizationIssues();
        var semaphoreEntered = false;

        try
        {
            // Tasks have their own gate so they never queue behind a long mail download.
            // Progress for this mode is published per category by the synchronization manager;
            // the shared State and progress fields belong to mail and are left untouched here.
            await taskSynchronizationSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            semaphoreEntered = true;

            if (options?.Type == TaskSynchronizationType.ExecuteRequests)
            {
                var requests = GetQueuedRequests().OfType<ITaskActionRequest>().ToList();
                if (requests.Count == 0)
                {
                    Messenger.Send(new TaskSynchronizationCompleted(Account.Id, SynchronizationCompletedState.Success));
                    return TaskSynchronizationResult.Empty;
                }

                Exception firstFailure = null;

                foreach (var request in requests)
                {
                    try
                    {
                        LogTracedRequests("provider-request-started", (IRequestBase[])[request]);
                        await ExecuteTaskRequestsInternalAsync([request], cancellationToken).ConfigureAwait(false);
                        LogTracedRequests("provider-request-completed", (IRequestBase[])[request]);
                        UiChanges.CompleteRequests([request]);
                    }
                    catch (Exception ex)
                    {
                        LogTracedRequests("provider-request-failed", (IRequestBase[])[request], ex);
                        firstFailure ??= ex;
                        Logger.Error(ex, "Task request {Operation} failed for account {AccountId}", request.Operation, Account.Id);
                        CaptureSynchronizationIssue(SynchronizationIssue.FromException(ex, $"Task:{request.Operation}"));
                        UiChanges.RevertRequests([request]);
                        UiChanges.CompleteRequests([request]);
                    }
                    finally
                    {
                        RemoveQueuedRequests(new[] { request });
                        UntrackProcessedRequest(request);
                    }
                }

                Messenger.Send(new SynchronizationActionsCompleted(Account.Id));

                var requestResult = firstFailure is null
                    ? TaskSynchronizationResult.Empty.MergeIssues(GetCapturedSynchronizationIssues())
                    : TaskSynchronizationResult.Failed(firstFailure).MergeIssues(GetCapturedSynchronizationIssues());

                if (!ShouldReconcileTaskRequests(requests))
                {
                    Messenger.Send(new TaskSynchronizationCompleted(Account.Id, requestResult.CompletedState));
                    return requestResult;
                }

                // Provider mutations are followed by a reconciliation pass. This commits
                // remote identities/ETags and makes provider-authoritative conflict handling
                // deterministic before the visible task list is refreshed.
                var reconciliationResult = await SynchronizeTasksInternalAsync(new TaskSynchronizationOptions
                {
                    AccountId = Account.Id,
                    Type = TaskSynchronizationType.Delta
                }, cancellationToken).ConfigureAwait(false) ?? TaskSynchronizationResult.Empty;

                var combinedResult = new TaskSynchronizationResult
                {
                    CompletedState = reconciliationResult.CompletedState,
                    DownloadedCount = requestResult.DownloadedCount + reconciliationResult.DownloadedCount,
                    ChangedCount = requestResult.ChangedCount + reconciliationResult.ChangedCount,
                    DeletedCount = requestResult.DeletedCount + reconciliationResult.DeletedCount
                }.MergeIssues(requestResult.Issues).MergeIssues(reconciliationResult.Issues);
                Messenger.Send(new TaskSynchronizationCompleted(Account.Id, combinedResult.CompletedState));
                return combinedResult;
            }

            var result = await SynchronizeTasksInternalAsync(options, cancellationToken).ConfigureAwait(false)
                ?? TaskSynchronizationResult.Empty;
            result = result.MergeIssues(GetCapturedSynchronizationIssues());
            Messenger.Send(new TaskSynchronizationCompleted(Account.Id, result.CompletedState));
            return result;
        }
        catch (OperationCanceledException)
        {
            Messenger.Send(new TaskSynchronizationCompleted(Account.Id, SynchronizationCompletedState.Canceled));
            return TaskSynchronizationResult.Canceled;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Task synchronization failed for {AccountId}.", Account.Id);

            if (options?.Type == TaskSynchronizationType.ExecuteRequests && ShouldReconcileTasksAfterRequestFailure)
            {
                try
                {
                    await SynchronizeTasksInternalAsync(new TaskSynchronizationOptions
                    {
                        AccountId = Account.Id,
                        Type = TaskSynchronizationType.Strict
                    }, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception reconciliationException)
                {
                    Logger.Error(reconciliationException, "Task reconciliation failed for {AccountId}.", Account.Id);
                }
            }

            var result = TaskSynchronizationResult.Failed(ex).MergeIssues(GetCapturedSynchronizationIssues());
            Messenger.Send(new TaskSynchronizationCompleted(Account.Id, result.CompletedState));
            return result;
        }
        finally
        {
            if (semaphoreEntered)
                taskSynchronizationSemaphore.Release();
        }
    }

    /// <summary>
    /// Batches network requests, executes them, and does the needed synchronization after the batch request execution.
    /// </summary>
    /// <param name="options">Synchronization options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Synchronization result that contains summary of the sync.</returns>
    public async Task<MailSynchronizationResult> SynchronizeMailsAsync(MailSynchronizationOptions options, CancellationToken cancellationToken = default)
    {
        List<IRequestBase> requestCopies = null;
        bool semaphoreEntered = false;
        CancellationTokenSource requestCancellation = null;
        var registeredOptions = options;

        try
        {
            if (IsDisposing || !ShouldQueueMailSynchronization(options))
            {
                Log.Debug($"{options.Type} synchronization is ignored.");
                return FinalizeMailResult(MailSynchronizationResult.Canceled);
            }

            if (options.RangeBackfillTarget.HasValue && !_providerTraits.SupportsMailSynchronizationRangeChange)
                return FinalizeMailResult(MailSynchronizationResult.Failed(new NotSupportedException("The mail synchronization range of this account cannot be changed.")));

            requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (!PendingSynchronizationRequest.TryAdd(options, requestCancellation))
                return FinalizeMailResult(MailSynchronizationResult.Canceled);
            var requestToken = requestCancellation.Token;
            if (IsDisposing) requestCancellation.Cancel();

            if (SerializeMailOperations)
            {
                await synchronizationSemaphore.WaitAsync(requestToken).ConfigureAwait(false);
                semaphoreEntered = true;
            }

            ResetCapturedSynchronizationIssues();

            // Only explicit ExecuteRequests runs are allowed to drain the queued request list.
            // Other sync types (for example the follow-up FoldersOnly refresh after folder actions)
            // may be queued alongside ExecuteRequests and must not replay the same operations.
            bool shouldExecuteRequests = options.Type == MailSynchronizationType.ExecuteRequests;

            bool shouldDelayExecution = false;
            int maxExecutionDelay = 0;

            if (shouldExecuteRequests && GetQueuedRequests().Any(request => request is IMailActionRequest or IFolderActionRequest or ICategoryActionRequest))
            {
                CurrentSynchronizationProgressCategory = SynchronizationProgressCategory.Mail;
                State = AccountSynchronizerState.ExecutingRequests;

                List<IRequestBundle<TBaseRequest>> nativeRequests = new();

                requestCopies = new(GetQueuedRequests().Where(request => request is IMailActionRequest or IFolderActionRequest or ICategoryActionRequest));
                LogTracedRequests("provider-batch-prepared", requestCopies);

                // Preserve IMAP mutation order, including read/unread/read toggles and move dependencies.
                var keys = SerializeMailOperations
                    ? requestCopies.GroupAdjacent(a => a.GroupingKey())
                    : requestCopies.GroupBy(a => a.GroupingKey());

                foreach (var group in keys)
                {
                    var firstRequest = group.FirstOrDefault();

                    if (firstRequest is IMailActionRequest mailActionRequest)
                    {
                        switch (mailActionRequest.Operation)
                        {
                            case MailSynchronizerOperation.MarkRead:
                                nativeRequests.AddRange(MarkRead(new BatchMarkReadRequest(group.Cast<MarkReadRequest>())));
                                break;
                            case MailSynchronizerOperation.Move:
                                nativeRequests.AddRange(Move(new BatchMoveRequest(group.Cast<MoveRequest>())));
                                break;
                            case MailSynchronizerOperation.Delete:
                                nativeRequests.AddRange(Delete(new BatchDeleteRequest(group.Cast<DeleteRequest>())));
                                break;
                            case MailSynchronizerOperation.CreateDraft:
                                foreach (var request in group.Cast<CreateDraftRequest>())
                                    nativeRequests.AddRange(CreateDraft(request));
                                break;
                            case MailSynchronizerOperation.Send:
                                foreach (var request in group.Cast<SendDraftRequest>())
                                    nativeRequests.AddRange(SendDraft(request));
                                break;
                            case MailSynchronizerOperation.ChangeFlag:
                                nativeRequests.AddRange(ChangeFlag(new BatchChangeFlagRequest(group.Cast<ChangeFlagRequest>())));
                                break;
                            case MailSynchronizerOperation.ChangeJunkState:
                                nativeRequests.AddRange(ChangeJunkState(new BatchChangeJunkStateRequest(group.Cast<ChangeJunkStateRequest>())));
                                break;
                            case MailSynchronizerOperation.AlwaysMoveTo:
                                nativeRequests.AddRange(AlwaysMoveTo(new BatchAlwaysMoveToRequest(group.Cast<AlwaysMoveToRequest>())));
                                break;
                            case MailSynchronizerOperation.MoveToFocused:
                                nativeRequests.AddRange(MoveToFocused(new BatchMoveToFocusedRequest(group.Cast<MoveToFocusedRequest>())));
                                break;
                            case MailSynchronizerOperation.Archive:
                                nativeRequests.AddRange(Archive(new BatchArchiveRequest(group.Cast<ArchiveRequest>())));
                                break;
                            case MailSynchronizerOperation.UpdateCategories:
                                nativeRequests.AddRange(UpdateCategories(new BatchMailCategoryAssignmentRequest(group.Cast<MailCategoryAssignmentRequest>())));
                                break;
                            case MailSynchronizerOperation.SendReadReceipt:
                                foreach (var request in group.Cast<SendReadReceiptRequest>())
                                    nativeRequests.AddRange(SendReadReceipt(request));
                                break;
                            case MailSynchronizerOperation.SendUnsubscribeMail:
                                foreach (var request in group.Cast<SendUnsubscribeMailRequest>())
                                    nativeRequests.AddRange(SendUnsubscribeMail(request));
                                break;
                            case MailSynchronizerOperation.CancelScheduledSend:
                                foreach (var request in group.Cast<CancelScheduledSendRequest>())
                                    nativeRequests.AddRange(CancelScheduledSend(request));
                                break;
                            default:
                                break;
                        }
                    }
                    else if (firstRequest is IFolderActionRequest folderActionRequest)
                    {
                        switch (folderActionRequest.Operation)
                        {
                            case FolderSynchronizerOperation.RenameFolder:
                                nativeRequests.AddRange(RenameFolder(group.ElementAt(0) as RenameFolderRequest));
                                break;
                            case FolderSynchronizerOperation.EmptyFolder:
                                nativeRequests.AddRange(EmptyFolder(group.ElementAt(0) as EmptyFolderRequest));
                                break;
                            case FolderSynchronizerOperation.MarkFolderRead:
                                nativeRequests.AddRange(MarkFolderAsRead(group.ElementAt(0) as MarkFolderAsReadRequest));
                                break;
                            case FolderSynchronizerOperation.DeleteFolder:
                                nativeRequests.AddRange(DeleteFolder(group.ElementAt(0) as DeleteFolderRequest));
                                break;
                            case FolderSynchronizerOperation.CreateSubFolder:
                                nativeRequests.AddRange(CreateSubFolder(group.ElementAt(0) as CreateSubFolderRequest));
                                break;
                            case FolderSynchronizerOperation.CreateRootFolder:
                                nativeRequests.AddRange(CreateRootFolder(group.ElementAt(0) as CreateRootFolderRequest));
                                break;
                            case FolderSynchronizerOperation.MoveFolder:
                                foreach (var moveFolderRequest in group.Cast<MoveFolderRequest>())
                                    nativeRequests.AddRange(MoveFolder(moveFolderRequest));
                                break;
                            default:
                                break;
                        }
                    }
                    else if (firstRequest is ICategoryActionRequest categoryActionRequest)
                    {
                        switch (categoryActionRequest.Operation)
                        {
                            case CategorySynchronizerOperation.CreateCategory:
                                nativeRequests.AddRange(CreateCategory(group.ElementAt(0) as MailCategoryCreateRequest));
                                break;
                            case CategorySynchronizerOperation.UpdateCategory:
                                nativeRequests.AddRange(UpdateCategory(group.ElementAt(0) as MailCategoryUpdateRequest));
                                break;
                            case CategorySynchronizerOperation.DeleteCategory:
                                nativeRequests.AddRange(DeleteCategory(group.ElementAt(0) as MailCategoryDeleteRequest));
                                break;
                            default:
                                break;
                        }
                    }
                }

                if (DequeueMailRequestsBeforeExecution)
                    RemoveQueuedRequests(requestCopies);

                Logger.Debug("Prepared {NativeRequestCount} native mail requests for account {AccountId}", nativeRequests.Count, Account.Id);

                try
                {
                    if (nativeRequests.Count > 0)
                        await ExecuteNativeRequestsAsync(nativeRequests, requestToken).ConfigureAwait(false);

                    LogTracedRequests("provider-batch-completed", requestCopies);
                    ReportScheduledSendAttempts(requestCopies, null);
                    ReportSendAttempts(requestCopies, null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogTracedRequests("provider-batch-failed", requestCopies, ex);
                    ReportScheduledSendAttempts(requestCopies, ex);
                    ReportSendAttempts(requestCopies, ex);
                    foreach (var createDraftRequest in requestCopies
                                 .OfType<CreateDraftRequest>()
                                 .Where(request => request.Item?.IsLocalDraft == true))
                    {
                        await MarkDraftSyncFailedAsync(createDraftRequest.Item.UniqueId, ex.Message).ConfigureAwait(false);
                    }

                    throw;
                }
                finally
                {
                    UntrackProcessedRequests(requestCopies);
                    Messenger.Send(new SynchronizationActionsCompleted(Account.Id));
                }

                PublishUnreadItemChanges();

                // Categories of this account live on the device only: nothing was sent, and
                // there is nothing to pull afterwards.
                if (!_providerTraits.SupportsCategorySync && requestCopies.All(a => a is ICategoryActionRequest))
                    return MailSynchronizationResult.Empty;

                // Execute request sync options should be re-calculated after execution.
                // This is the part we decide which individual folders must be synchronized
                // after the batch request execution.
                if (options.Type == MailSynchronizationType.ExecuteRequests)
                    options = GetSynchronizationOptionsAfterRequestExecution(requestCopies, options.Id);

                shouldDelayExecution =
                    DelaysResynchronizationAfterRequests
                    && requestCopies.Any(a => a.ResynchronizationDelay > 0);

                if (shouldDelayExecution)
                {
                    maxExecutionDelay = requestCopies.Aggregate(0, (max, next) => Math.Max(max, next.ResynchronizationDelay));
                }

                // In terms of flag/read changes, there is no point of synchronizing must have folders.
                options.ExcludeMustHaveFolders = requestCopies.All(a => a is ICustomFolderSynchronizationRequest request && request.ExcludeMustHaveFolders);
            }

            if (!semaphoreEntered)
            {
                await synchronizationSemaphore.WaitAsync(requestToken).ConfigureAwait(false);
                semaphoreEntered = true;
            }

            // Set indeterminate progress for initial state
            CurrentSynchronizationProgressCategory = SynchronizationProgressCategory.Mail;
            UpdateSyncProgress(0, 0, "Synchronizing...");

            State = AccountSynchronizerState.Synchronizing;

            // Handle special synchronization types.

            // Profile information sync.
            if (options.Type == MailSynchronizationType.UpdateProfile)
            {
                if (!_providerTraits.SupportsProfileInfoSync) return MailSynchronizationResult.Empty;

                ProfileInformation newProfileInformation = null;

                try
                {
                    newProfileInformation = await SynchronizeProfileInformationInternalAsync();
                }
                catch (AuthenticationAttentionException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to update profile information for {Name}", Account.Name);

                    CaptureSynchronizationIssue(SynchronizationIssue.FromException(ex, "ProfileSync"));
                    return FinalizeMailResult(MailSynchronizationResult.Failed(ex));
                }

                return FinalizeMailResult(MailSynchronizationResult.Completed(newProfileInformation));
            }

            // Alias sync.
            if (options.Type == MailSynchronizationType.Alias)
            {
                if (!_providerTraits.SupportsAliasSync) return MailSynchronizationResult.Empty;

                try
                {
                    await SynchronizeAliasesAsync();

                    return FinalizeMailResult(MailSynchronizationResult.Empty);
                }
                catch (AuthenticationAttentionException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to update aliases for {Name}", Account.Name);

                    CaptureSynchronizationIssue(SynchronizationIssue.FromException(ex, "AliasSync"));
                    return FinalizeMailResult(MailSynchronizationResult.Failed(ex));
                }
            }

            // Category definition sync.
            if (options.Type == MailSynchronizationType.Categories)
            {
                if (!_providerTraits.SupportsCategorySync) return MailSynchronizationResult.Empty;

                try
                {
                    await SynchronizeCategoriesAsync(requestToken);

                    return FinalizeMailResult(MailSynchronizationResult.Empty);
                }
                catch (AuthenticationAttentionException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Failed to update categories for {Name}", Account.Name);

                    CaptureSynchronizationIssue(SynchronizationIssue.FromException(ex, "CategorySync"));
                    return FinalizeMailResult(MailSynchronizationResult.Failed(ex));
                }
            }

            if (shouldDelayExecution)
            {
                await Task.Delay(maxExecutionDelay);
            }

            // Start the internal synchronization.
            var synchronizationResult = await SynchronizeMailsInternalAsync(options, requestToken).ConfigureAwait(false);

            PublishUnreadItemChanges();
            OnMailSynchronizationCompleted(synchronizationResult);

            var finalResult = FinalizeMailResult(synchronizationResult);

            if (options.RangeBackfillTarget is { } backfillTarget)
            {
                // Set while the semaphore is held, so the next pass (Gmail's archive mapping) already uses the wider range.
                if (finalResult.CompletedState == SynchronizationCompletedState.Success)
                    Account.InitialSynchronizationRange = backfillTarget;

                finalResult.DownloadedMessages = Array.Empty<MailCopy>();
            }

            return finalResult;
        }
        catch (OperationCanceledException)
        {
            Logger.Warning("Synchronization canceled.");

            return FinalizeMailResult(MailSynchronizationResult.Canceled);
        }
        catch (AuthenticationAttentionException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Synchronization failed for {Name}", Account.Name);
            CaptureSynchronizationIssue(SynchronizationIssue.FromException(ex, "MailSync"));
            return FinalizeMailResult(MailSynchronizationResult.Failed(ex));
        }
        finally
        {
            if (requestCancellation != null &&
                PendingSynchronizationRequest.TryGetValue(registeredOptions, out var registered) &&
                ReferenceEquals(registered, requestCancellation))
                PendingSynchronizationRequest.TryRemove(registeredOptions, out _);
            requestCancellation?.Dispose();

            if (semaphoreEntered || requestCopies != null)
            {
                ResetSyncProgress();
                State = AccountSynchronizerState.Idle;
            }
            if (semaphoreEntered) synchronizationSemaphore.Release();
        }
    }

    /// <summary>
    /// Batches network requests, executes them, and does the needed synchronization after the batch request execution.
    /// </summary>
    /// <param name="options">Synchronization options.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Synchronization result that contains summary of the sync.</returns>
    public async Task<CalendarSynchronizationResult> SynchronizeCalendarEventsAsync(CalendarSynchronizationOptions options, CancellationToken cancellationToken = default)
    {
        ResetCapturedSynchronizationIssues();
        List<IRequestBase> requestCopies = null;
        var calendarRequestsWereExecuting = false;

        try
        {
            bool shouldExecuteRequests = GetQueuedRequests().Any(r => r is ICalendarActionRequest);
            bool shouldDelayExecution = false;
            int maxExecutionDelay = 0;

            if (shouldExecuteRequests)
            {
                calendarRequestsWereExecuting = true;
                CurrentSynchronizationProgressCategory = SynchronizationProgressCategory.Calendar;
                State = AccountSynchronizerState.ExecutingRequests;

                List<IRequestBundle<TBaseRequest>> nativeRequests = new();
                requestCopies = new(GetQueuedRequests().Where(r => r is ICalendarActionRequest));
                LogTracedRequests("provider-batch-prepared", requestCopies);

                var keys = requestCopies.GroupBy(a => a.GroupingKey());

                foreach (var group in keys)
                {
                    var key = group.Key;

                    if (key is CalendarSynchronizerOperation calendarSynchronizerOperation)
                    {
                        switch (calendarSynchronizerOperation)
                        {
                            case CalendarSynchronizerOperation.CreateEvent:
                                nativeRequests.AddRange(group
                                    .OfType<CreateCalendarEventRequest>()
                                    .SelectMany(CreateCalendarEvent));
                                break;
                            case CalendarSynchronizerOperation.AcceptEvent:
                                nativeRequests.AddRange(group
                                    .OfType<AcceptEventRequest>()
                                    .SelectMany(AcceptEvent));
                                break;
                            case CalendarSynchronizerOperation.DeclineEvent:
                                nativeRequests.AddRange(CreateDeclineEventBundles(group));
                                break;
                            case CalendarSynchronizerOperation.TentativeEvent:
                                nativeRequests.AddRange(group
                                    .OfType<TentativeEventRequest>()
                                    .SelectMany(TentativeEvent));
                                break;
                            case CalendarSynchronizerOperation.UpdateEvent:
                                nativeRequests.AddRange(group
                                    .OfType<UpdateCalendarEventRequest>()
                                    .SelectMany(UpdateCalendarEvent));
                                break;
                            case CalendarSynchronizerOperation.ChangeStartAndEndDate:
                                nativeRequests.AddRange(group
                                    .OfType<ChangeStartAndEndDateRequest>()
                                    .SelectMany(ChangeStartAndEndDate));
                                break;
                            case CalendarSynchronizerOperation.DeleteEvent:
                                nativeRequests.AddRange(group
                                    .OfType<DeleteCalendarEventRequest>()
                                    .SelectMany(DeleteCalendarEvent));
                                break;
                            default:
                                break;
                        }
                    }
                }

                // Remove processed calendar requests from queue
                RemoveQueuedRequests(requestCopies);

                Logger.Debug("Prepared {NativeRequestCount} native calendar requests for account {AccountId}", nativeRequests.Count, Account.Id);

                try
                {
                    await ExecuteNativeRequestsAsync(nativeRequests, cancellationToken).ConfigureAwait(false);
                    LogTracedRequests("provider-batch-completed", requestCopies);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogTracedRequests("provider-batch-failed", requestCopies, ex);
                    throw;
                }
                finally
                {
                    UntrackProcessedRequests(requestCopies);
                    Messenger.Send(new SynchronizationActionsCompleted(Account.Id));

                    // A successful provider call does not guarantee a server-sourced echo of the item,
                    // so completion itself must end the optimistic busy state.
                    var completedCalendarItemIds = requestCopies
                        .OfType<ICalendarActionRequest>()
                        .Where(request => request.LocalCalendarItemId.HasValue)
                        .Select(request => request.LocalCalendarItemId.Value)
                        .Distinct()
                        .ToArray();

                    if (completedCalendarItemIds.Length > 0)
                    {
                        Messenger.Send(new CalendarItemOperationsCompleted(Account.Id, completedCalendarItemIds));
                    }
                }

                // Let servers to finish their job. Sometimes the servers don't respond immediately.
                shouldDelayExecution = requestCopies.Any(a => a.ResynchronizationDelay > 0);

                if (shouldDelayExecution)
                {
                    maxExecutionDelay = requestCopies.Aggregate(0, (max, next) => Math.Max(max, next.ResynchronizationDelay));
                }
            }

            if (shouldDelayExecution)
            {
                await Task.Delay(maxExecutionDelay, cancellationToken);
            }

            CurrentSynchronizationProgressCategory = SynchronizationProgressCategory.Calendar;
            var synchronizationResult = await SynchronizeCalendarEventsInternalAsync(options, cancellationToken);
            return FinalizeCalendarResult(synchronizationResult);
        }
        catch (OperationCanceledException)
        {
            return FinalizeCalendarResult(CalendarSynchronizationResult.Canceled);
        }
        catch (AuthenticationAttentionException)
        {
            throw;
        }
        catch (Exception ex)
        {
            CaptureSynchronizationIssue(SynchronizationIssue.FromException(ex, "CalendarSync"));
            return FinalizeCalendarResult(CalendarSynchronizationResult.Failed(ex));
        }
        finally
        {
            if (calendarRequestsWereExecuting && State == AccountSynchronizerState.ExecutingRequests)
            {
                ResetSyncProgress();
                State = AccountSynchronizerState.Idle;
            }
        }
    }

    /// <summary>
    /// Updates unread item counts for some folders and account.
    /// Sends a message that shell can pick up and update the UI.
    /// </summary>
    private void PublishUnreadItemChanges()
        => Messenger.Send(new RefreshUnreadCountsMessage(Account.Id));

    // A provider can fail one send without throwing; its revert clears IsUiChangeApplied, which tells the two apart.
    private void ReportScheduledSendAttempts(IEnumerable<IRequestBase> requests, Exception exception)
    {
        foreach (var request in requests.OfType<SendDraftRequest>())
        {
            if (request.Request.ScheduledSendId is not { } scheduledSendId)
                continue;

            var succeeded = exception == null && request.IsUiChangeApplied;
            Messenger.Send(new ScheduledSendAttempted(scheduledSendId, succeeded, succeeded ? null : exception?.Message));
        }
    }

    private void ReportSendAttempts(IEnumerable<IRequestBase> requests, Exception exception)
    {
        foreach (var request in requests.OfType<SendDraftRequest>())
        {
            if (request.Item is { } mail)
                Messenger.Send(new MailSendAttempted(mail.UniqueId, Account.Id, exception == null && request.IsUiChangeApplied));
        }
    }

    private void LogTracedRequests(string stage, IEnumerable<IRequestBase> requests, Exception exception = null)
    {
        foreach (var request in requests.Where(request => request?.Trace != null))
        {
            if (exception == null)
            {
                Logger.Information(
                    "Request trace {RequestSource}/{RequestMessageId}: {RequestStage} {RequestType} for account {AccountId}",
                    request.Trace.Source,
                    request.Trace.MessageId,
                    stage,
                    request.GetType().Name,
                    Account.Id);
            }
            else
            {
                Logger.Error(
                    exception,
                    "Request trace {RequestSource}/{RequestMessageId}: {RequestStage} {RequestType} for account {AccountId}",
                    request.Trace.Source,
                    request.Trace.MessageId,
                    stage,
                    request.GetType().Name,
                    Account.Id);
            }
        }
    }

    /// <summary>
    /// Attempts to find out the best possible synchronization options after the batch request execution.
    /// </summary>
    /// <param name="requests">Requests that were executed.</param>
    /// <param name="existingSynchronizationId">Current synchronization identifier.</param>
    /// <returns>New synchronization options with minimal HTTP effort.</returns>
    private MailSynchronizationOptions GetSynchronizationOptionsAfterRequestExecution(List<IRequestBase> requests, Guid existingSynchronizationId)
    {
        if (requests.All(a => a is ICategoryActionRequest or MailCategoryAssignmentRequest))
        {
            return new MailSynchronizationOptions
            {
                AccountId = Account.Id,
                Id = existingSynchronizationId,
                Type = MailSynchronizationType.FoldersOnly
            };
        }

        List<Guid> synchronizationFolderIds = requests
                .Where(a => a is ICustomFolderSynchronizationRequest)
                .Cast<ICustomFolderSynchronizationRequest>()
                .SelectMany(a => a.SynchronizationFolderIds)
                .ToList();

        var options = new MailSynchronizationOptions()
        {
            AccountId = Account.Id,
        };

        options.Id = existingSynchronizationId;

        if (synchronizationFolderIds.Count > 0)
        {
            // Gather FolderIds to synchronize.

            options.Type = MailSynchronizationType.CustomFolders;
            options.SynchronizationFolderIds = synchronizationFolderIds;
        }
        else
        {
            // At this point it's a mix of everything. Do full sync.
            options.Type = MailSynchronizationType.FullFolders;
        }

        return options;
    }

    /// <summary>
    /// Checks if the mail synchronization should be queued or not.
    /// </summary>
    /// <param name="options">New mail sync request.</param>
    /// <returns>Whether sync should be queued or not.</returns>
    private bool ShouldQueueMailSynchronization(MailSynchronizationOptions options)
    {
        // Multiple IMAPIdle requests are ignored.
        if (options.Type == MailSynchronizationType.IMAPIdle &&
            PendingSynchronizationRequest.Any(a => a.Key.Type == MailSynchronizationType.IMAPIdle))
        {
            OnIdleSynchronizationDeferred();
            return false;
        }

        // Executing requests may trigger idle sync.
        // If there are pending execute requests cancel idle change.

        // TODO: Ideally this check should only work for Inbox execute requests.
        // Check if request folders contains Inbox.

        if (options.Type == MailSynchronizationType.IMAPIdle &&
            PendingSynchronizationRequest.Any(a => a.Key.Type == MailSynchronizationType.ExecuteRequests))
        {
            OnIdleSynchronizationDeferred();
            return false;
        }

        return true;
    }

    protected virtual void OnIdleSynchronizationDeferred() { }

    /// <summary>Runs after a mail pass returns, on the sync path; overrides must hand any slow work off.</summary>
    protected virtual void OnMailSynchronizationCompleted(MailSynchronizationResult result) { }

    #region Mail/Folder Operations

    public virtual bool DelaySendOperationSynchronization() => false;
    public virtual List<IRequestBundle<TBaseRequest>> Move(BatchMoveRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> ChangeFlag(BatchChangeFlagRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> ChangeJunkState(BatchChangeJunkStateRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> MarkRead(BatchMarkReadRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> Delete(BatchDeleteRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> AlwaysMoveTo(BatchAlwaysMoveToRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> MoveToFocused(BatchMoveToFocusedRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> CreateDraft(CreateDraftRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> SendDraft(SendDraftRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> SendReadReceipt(SendReadReceiptRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> SendUnsubscribeMail(SendUnsubscribeMailRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> CancelScheduledSend(CancelScheduledSendRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));

    protected virtual Task MarkDraftSyncFailedAsync(Guid mailUniqueId, string error) => Task.CompletedTask;
    public virtual List<IRequestBundle<TBaseRequest>> Archive(BatchArchiveRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> RenameFolder(RenameFolderRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> EmptyFolder(EmptyFolderRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> MarkFolderAsRead(MarkFolderAsReadRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> DeleteFolder(DeleteFolderRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> CreateSubFolder(CreateSubFolderRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> CreateRootFolder(CreateRootFolderRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> MoveFolder(MoveFolderRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> UpdateCategories(BatchMailCategoryAssignmentRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    // A provider without categories of its own keeps them on the device, where the change
    // is already stored. There is nothing to send.
    public virtual List<IRequestBundle<TBaseRequest>> CreateCategory(MailCategoryCreateRequest request) => [];
    public virtual List<IRequestBundle<TBaseRequest>> UpdateCategory(MailCategoryUpdateRequest request) => [];
    public virtual List<IRequestBundle<TBaseRequest>> DeleteCategory(MailCategoryDeleteRequest request) => [];

    #endregion

    #region Calendar Operations

    public virtual List<IRequestBundle<TBaseRequest>> CreateCalendarEvent(CreateCalendarEventRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> UpdateCalendarEvent(UpdateCalendarEventRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> ChangeStartAndEndDate(ChangeStartAndEndDateRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> DeleteCalendarEvent(DeleteCalendarEventRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> AcceptEvent(AcceptEventRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));
    public virtual List<IRequestBundle<TBaseRequest>> DeclineEvent(DeclineEventRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));

    /// <summary>Bundles for the queued decline requests. A provider that sends its own decline request type overrides it.</summary>
    protected virtual IEnumerable<IRequestBundle<TBaseRequest>> CreateDeclineEventBundles(IEnumerable<IRequestBase> requests)
        => requests.OfType<DeclineEventRequest>().SelectMany(DeclineEvent);

    public virtual List<IRequestBundle<TBaseRequest>> TentativeEvent(TentativeEventRequest request) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));

    #endregion


    public virtual Task<DraftUpdateIdentity> UpdateDraftAsync(DraftUpdateSnapshot snapshot, MailCopy draft, CancellationToken cancellationToken = default)
        => Task.FromResult<DraftUpdateIdentity>(null);

    /// <summary>
    /// Downloads a single missing message from synchronizer and saves it to given FileId from IMailItem.
    /// </summary>
    /// <param name="mailItem">Mail item that its mime file does not exist on the disk.</param>
    /// <param name="transferProgress">Optional download progress for IMAP synchronizer.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public virtual Task DownloadMissingMimeMessageAsync(MailCopy mailItem, ITransferProgress transferProgress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));

    public virtual bool SupportsMailImport => false;

    public virtual bool SupportsOnlineSearch => true;

    public virtual Task<MailImportResult> ImportMailAsync(MailImportPackage package, CancellationToken cancellationToken = default) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));

    public virtual IMailImportSession OpenMailImportSession() => new MailImportSession(this);

    /// <summary>
    /// Downloads a calendar attachment from the provider.
    /// </summary>
    /// <param name="calendarItem">Calendar item the attachment belongs to.</param>
    /// <param name="attachment">Attachment metadata to download.</param>
    /// <param name="localFilePath">Local file path to save the attachment to.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public virtual Task DownloadCalendarAttachmentAsync(
        Wino.Core.Domain.Entities.Calendar.CalendarItem calendarItem,
        Wino.Core.Domain.Entities.Calendar.CalendarAttachment attachment,
        string localFilePath,
        CancellationToken cancellationToken = default) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));

    /// <summary>
    /// Performs an online search for the given query text in the given folders.
    /// Downloads the missing messages from the server.
    /// </summary>
    /// <param name="queryText">Query to search for.</param>
    /// <param name="folders">Which folders to include in.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="NotSupportedException"></exception>
    public virtual Task<List<MailCopy>> OnlineSearchAsync(RemoteMailSearchCriteria criteria, List<IMailItemFolder> folders, CancellationToken cancellationToken = default) => throw new NotSupportedException(string.Format(Translator.Exception_UnsupportedSynchronizerOperation, this.GetType()));

    public virtual Task KillSynchronizerAsync()
    {
        IsDisposing = true;
        CancelAllSynchronizations();

        return Task.CompletedTask;
    }

    public virtual Task ReleaseServerSessionsAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    protected void CancelAllSynchronizations()
    {
        foreach (var request in PendingSynchronizationRequest)
        {
            try { request.Value.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    private MailSynchronizationResult FinalizeMailResult(MailSynchronizationResult result)
        => (result ?? MailSynchronizationResult.Empty).MergeIssues(GetCapturedSynchronizationIssues());

    private CalendarSynchronizationResult FinalizeCalendarResult(CalendarSynchronizationResult result)
        => (result ?? CalendarSynchronizationResult.Empty).MergeIssues(GetCapturedSynchronizationIssues());
}
