using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using CommunityToolkit.Mvvm.Messaging;
using MailKit;
using MimeKit;
using MoreLinq;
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
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Requests;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Domain.Models.Tasks;
using Wino.Core.Extensions;
using Wino.Core.Helpers;
using Wino.Core.Integration.Processors;
using Wino.Core.Misc;
using Wino.Core.Requests.Bundles;
using Wino.Core.Requests.Contact;
using Wino.Core.Requests;
using Wino.Core.Requests.Calendar;
using Wino.Core.Requests.Folder;
using Wino.Core.Requests.Mail;
using Wino.Core.Requests.Tasks;
using MailBodyLocator = Wino.Core.Domain.Models.Intelligence.MailBodyLocator;
using Wino.Services;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Synchronizers;
using Wino.Providers.Gmail.Extensions;
using Wino.Providers.Gmail.Google;
using Wino.Providers.Gmail.Google.Apis.Calendar.v3.Data;
using Wino.Providers.Gmail.Google.Apis.Gmail.v1;
using Wino.Providers.Gmail.Google.Apis.Gmail.v1.Data;
using Wino.Providers.Gmail.Http;
using Wino.Providers.Gmail.Integration.Processors;
using Wino.Providers.Gmail.Interfaces;
using Wino.Providers.Gmail.Synchronizers.Errors.Gmail;
using Wino.Services.Extensions;
using Wino.Services.Models.MailItem;
using Wino.Tuval.Mime.Structure;
using DriveFile = global::Wino.Providers.Gmail.Google.Apis.Drive.v3.Data.File;
using GmailFilter = global::Wino.Providers.Gmail.Google.Apis.Gmail.v1.Data.Filter;
using GmailMessagePart = global::Wino.Providers.Gmail.Google.Apis.Gmail.v1.Data.MessagePart;
using GoogleCalendarService = Wino.Providers.Gmail.Google.CalendarService;
using Wino.Mail.Contracts.Content;

namespace Wino.Providers.Gmail.Synchronizers;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Message))]
[JsonSerializable(typeof(Label))]
[JsonSerializable(typeof(Draft))]
[JsonSerializable(typeof(Event))]
public partial class GmailSynchronizerJsonContext : JsonSerializerContext;

/// <summary>
/// Gmail synchronizer implementation using Gmail History API for efficient incremental sync.
///
/// SYNCHRONIZATION STRATEGY:
/// - Initial sync: Downloads up to 15c00 messages PER FOLDER with metadata only.
///   Uses a global HashSet to track downloaded message IDs, avoiding duplicate downloads
///   when messages have multiple labels. Each folder gets its full quota of messages.
/// - Incremental sync: Uses ONLY History API to get changes since last sync.
///   No per-folder downloads during incremental sync - this is the proper Gmail sync approach.
/// - Messages are downloaded with metadata only during initial sync (no MIME content)
/// - New messages during incremental sync are downloaded with full MIME content
/// - MIME files for initial sync messages are downloaded on-demand when user reads a message
///
/// Key implementation details:
/// - PerformInitialreync: Downloads messages per-folder with global deduplication
/// - SynchronizeDeltaAsync: Processes incremental changes using History API with pagination
/// - Handles 404/410 errors (history expired) by triggering full resync
/// - CreateMinimalMailCopyAsync: Extracts MailCopy fields from Gmail Metadata format
/// - DownloadMissingMimeMessageAsync: Downloads raw MIME only when explicitly requested
/// </summary>
public partial class GmailSynchronizer : WinoSynchronizer<IGoogleApiRequest, Message, Event, global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Person>, IProviderMailFilterSynchronizer, ISemanticMailBodySynchronizer
{
    public override uint BatchModificationSize => 1000;

    /// <summary>
    /// Legacy page size hint kept for compatibility with shared synchronizer contracts.
    /// Gmail initial sync now downloads all messages inside the selected cutoff window.
    /// </summary>
    public override uint InitialMessageDownloadCountPerFolder => 1500;

    // It's actually 100. But Gmail SDK has internal bug for Out of Memory exception.
    // https://github.com/googleapis/google-api-dotnet-client/issues/2603
    private const uint MaximumAllowedBatchRequestSize = 10;

    private readonly HttpClient _googleHttpClient;
    private readonly HttpClient _googleProviderFeatureHttpClient;
    private readonly GmailService _gmailService;
    private readonly GmailService _gmailFilterService;
    private readonly GoogleCalendarService _calendarService;
    private readonly SemaphoreSlim _calendarMetadataSynchronizationSemaphore = new(1, 1);
    private readonly DriveService _driveService;
    private readonly PeopleServiceService _peopleService;
    private readonly IContactService _contactService;
    private readonly IPictureStorageService _contactPictureFileService;
    private readonly ICardDavSynchronizationEngine _cardDavSynchronizationEngine;
    private readonly ITaskService _taskService;
    private readonly GoogleTasksClient _googleTasksClient;
    private readonly LocalTaskSynchronizer _localTaskSynchronizer;
    private readonly LocalContactSynchronizer _localContactSynchronizer;

    private readonly IGmailChangeProcessor _gmailChangeProcessor;
    private readonly IGmailSynchronizerErrorHandlerFactory _gmailSynchronizerErrorHandlerFactory;
    private readonly IMailFilterExecutor _mailFilterExecutor;
    private readonly ILogger _logger = Log.ForContext<GmailSynchronizer>();

    // Keeping a reference for quick access to the virtual archive folder.
    private Guid? archiveFolderId;
    private bool _isFolderStructureChanged;

    public GmailSynchronizer(MailAccount account,
                                                          IMessenger messenger,
                             RequestUiChangeCoordinator uiChanges,
IGmailAuthenticator authenticator,
                             IGmailChangeProcessor gmailChangeProcessor,
                             IGmailSynchronizerErrorHandlerFactory gmailSynchronizerErrorHandlerFactory,
                             IMailFilterExecutor mailFilterExecutor = null,
                             IContactService contactService = null,
                             IPictureStorageService contactPictureFileService = null,
                             ITaskService taskService = null,
                             ICardDavSynchronizationEngine cardDavSynchronizationEngine = null)
        : this(
            account,
            messenger,
            uiChanges,
            gmailChangeProcessor,
            gmailSynchronizerErrorHandlerFactory,
            new GmailClientMessageHandler(authenticator, account),
            mailFilterExecutor,
            new GmailClientMessageHandler(authenticator, account, [ProviderFeature.MailFilters]),
            contactService,
            contactPictureFileService,
            taskService,
            cardDavSynchronizationEngine)
    {
    }

    internal GmailSynchronizer(
        MailAccount account,
                IMessenger messenger,
        RequestUiChangeCoordinator uiChanges,
IGmailChangeProcessor gmailChangeProcessor,
        IGmailSynchronizerErrorHandlerFactory gmailSynchronizerErrorHandlerFactory,
        HttpMessageHandler googleMessageHandler,
        IMailFilterExecutor mailFilterExecutor = null,
        HttpMessageHandler providerFeatureMessageHandler = null,
        IContactService contactService = null,
        IPictureStorageService contactPictureFileService = null,
        ITaskService taskService = null,
        ICardDavSynchronizationEngine cardDavSynchronizationEngine = null) : base(account, messenger, uiChanges)
    {
        _googleHttpClient = new HttpClient(googleMessageHandler, disposeHandler: true);
        _gmailService = new GmailService(_googleHttpClient);
        if (providerFeatureMessageHandler == null)
        {
            _gmailFilterService = _gmailService;
        }
        else
        {
            _googleProviderFeatureHttpClient = new HttpClient(providerFeatureMessageHandler, disposeHandler: true);
            _gmailFilterService = new GmailService(_googleProviderFeatureHttpClient);
        }
        _peopleService = new PeopleServiceService(_googleHttpClient);
        _calendarService = new GoogleCalendarService(_googleHttpClient);
        _driveService = new DriveService(_googleHttpClient);

        _gmailChangeProcessor = gmailChangeProcessor;
        _gmailSynchronizerErrorHandlerFactory = gmailSynchronizerErrorHandlerFactory;
        _mailFilterExecutor = mailFilterExecutor;
        _contactService = contactService;
        _localContactSynchronizer = new LocalContactSynchronizer(contactService, contactPictureFileService);
        _contactPictureFileService = contactPictureFileService;
        _taskService = taskService;
        _localTaskSynchronizer = new LocalTaskSynchronizer(taskService);
        _googleTasksClient = new GoogleTasksClient(_googleHttpClient);
        _cardDavSynchronizationEngine = cardDavSynchronizationEngine;
    }

    protected override Task ExecuteContactRequestsInternalAsync(IReadOnlyList<IContactActionRequest> requests, CancellationToken cancellationToken = default)
        => Account.ContactIntegrationSource switch
        {
            AccountIntegrationSource.Local => _localContactSynchronizer.ExecuteRequestsAsync(requests, cancellationToken),
            AccountIntegrationSource.Provider when Account.IsContactAccessGranted => ExecuteGmailContactRequestsAsync(requests, cancellationToken),
            AccountIntegrationSource.Dav when _cardDavSynchronizationEngine is not null => _cardDavSynchronizationEngine.ExecuteRequestsAsync(Account, requests, cancellationToken),
            _ => throw new InvalidOperationException(Translator.Synchronizer_ContactsUnavailable)
        };

    protected override Task<ContactSynchronizationResult> SynchronizeContactsInternalAsync(ContactSynchronizationOptions options, CancellationToken cancellationToken = default)
        => Account.ContactIntegrationSource switch
        {
            AccountIntegrationSource.Local => _localContactSynchronizer.SynchronizeAsync(options, cancellationToken),
            AccountIntegrationSource.Provider when Account.IsContactAccessGranted => SynchronizeGmailContactsAsync(options, cancellationToken),
            AccountIntegrationSource.Dav when _cardDavSynchronizationEngine is not null => _cardDavSynchronizationEngine.SynchronizeAsync(Account, options, cancellationToken),
            _ => Task.FromResult(ContactSynchronizationResult.Failed(new InvalidOperationException(Translator.Synchronizer_ContactsUnavailable)))
        };

    protected override async Task ExecuteTaskRequestsInternalAsync(IReadOnlyList<ITaskActionRequest> requests, CancellationToken cancellationToken = default)
    {
        if (Account.TaskIntegrationSource == AccountIntegrationSource.Local || requests.All(IsLocalTaskRequest))
        {
            await _localTaskSynchronizer.ExecuteRequestsAsync(requests, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (Account.TaskIntegrationSource != AccountIntegrationSource.Provider || !Account.IsTaskAccessGranted || _taskService is null)
            throw new InvalidOperationException(Translator.Synchronizer_TasksUnavailable);

        try
        {
            await ExecuteGoogleTaskRequestsAsync(requests, cancellationToken).ConfigureAwait(false);
        }
        catch (GoogleApiException ex) when (IsTaskAuthenticationFailure(ex))
        {
            await MarkTaskAuthorizationRequiredAsync().ConfigureAwait(false);
            throw new AuthenticationAttentionException(Account);
        }
    }

    protected override async Task<TaskSynchronizationResult> SynchronizeTasksInternalAsync(TaskSynchronizationOptions options, CancellationToken cancellationToken = default)
    {
        if (Account.TaskIntegrationSource == AccountIntegrationSource.Local)
            return await _localTaskSynchronizer.SynchronizeAsync(options, cancellationToken).ConfigureAwait(false);

        if (Account.TaskIntegrationSource != AccountIntegrationSource.Provider || !Account.IsTaskAccessGranted || _taskService is null)
            return TaskSynchronizationResult.Failed(new InvalidOperationException(Translator.Synchronizer_TasksUnavailable));

        try
        {
            return await SynchronizeGoogleTasksAsync(options, cancellationToken).ConfigureAwait(false);
        }
        catch (GoogleApiException ex) when (IsTaskAuthenticationFailure(ex))
        {
            await MarkTaskAuthorizationRequiredAsync().ConfigureAwait(false);
            throw new AuthenticationAttentionException(Account);
        }
    }

    private static bool IsLocalTaskRequest(ITaskActionRequest request)
        => request is TaskActionRequest taskRequest &&
           (taskRequest.List?.SourceKind ??
            taskRequest.Task?.SourceKind ??
            taskRequest.Step?.SourceKind ??
            taskRequest.Group?.SourceKind) == TaskSourceKind.Local;

    // Google Tasks shares one daily quota across every installation, so a mutation never triggers a pull: each one
    // already commits the provider's IDs and ETags through the change processor.
    protected override bool ShouldReconcileTaskRequests(IReadOnlyList<ITaskActionRequest> requests) => false;

    protected override bool ShouldReconcileTasksAfterRequestFailure
        => Account.TaskIntegrationSource != AccountIntegrationSource.Provider;

    private static bool IsTaskAuthenticationFailure(GoogleApiException exception)
        => GmailAuthenticationFailedHandler.IsAuthenticationFailure(exception);

    private async Task MarkTaskAuthorizationRequiredAsync()
    {
        Account.IsTaskReauthorizationRequired = true;
        if (_taskService is not null)
            await _taskService.MarkTaskListsReadOnlyAsync(Account.Id, TaskSourceKind.Gmail).ConfigureAwait(false);
    }

    private async Task ExecuteGoogleTaskRequestsAsync(IReadOnlyList<ITaskActionRequest> requests, CancellationToken cancellationToken)
    {
        foreach (var request in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (request.Operation)
            {
                case TaskSynchronizerOperation.CreateList:
                    {
                        var localList = (request as TaskActionRequest)?.List
                                        ?? await _taskService.GetTaskListAsync(request.TaskListId ?? Guid.Empty).ConfigureAwait(false);
                        if (localList is null)
                            throw new InvalidOperationException($"Task list {request.TaskListId} is unavailable for creation.");
                        var remote = await _googleTasksClient.CreateTaskListAsync(localList.Title, cancellationToken).ConfigureAwait(false);
                        var mapped = MapGoogleList(remote);

                        PreserveRequestedTaskListState(mapped, localList);
                        await _gmailChangeProcessor.CommitTaskListMutationAsync(localList.Id, mapped, false).ConfigureAwait(false);
                        break;
                    }
                case TaskSynchronizerOperation.UpdateList:
                    {
                        var requestedList = (request as TaskActionRequest)?.List;
                        var storedList = await _taskService.GetTaskListAsync(request.TaskListId ?? Guid.Empty).ConfigureAwait(false);
                        var localList = RequestEntityCloner.TaskList(requestedList ?? storedList);
                        ApplyStoredTaskListIdentity(localList, storedList);
                        if (localList?.RemoteId is null)
                            throw new InvalidOperationException($"Task list {request.TaskListId} is unavailable for update.");
                        var remote = await _googleTasksClient.UpdateTaskListAsync(localList.RemoteId, localList.Title, localList.RemoteVersion, cancellationToken).ConfigureAwait(false);
                        var mapped = MapGoogleList(remote);

                        PreserveRequestedTaskListState(mapped, localList);
                        await _gmailChangeProcessor.CommitTaskListMutationAsync(localList.Id, mapped, false).ConfigureAwait(false);
                        break;
                    }
                case TaskSynchronizerOperation.DeleteList:
                    {
                        var requestedList = (request as TaskActionRequest)?.List
                                            ?? (request as TaskActionRequest)?.OriginalList;
                        var storedList = await _taskService.GetTaskListAsync(request.TaskListId ?? Guid.Empty).ConfigureAwait(false);
                        var localList = RequestEntityCloner.TaskList(requestedList ?? storedList);
                        ApplyStoredTaskListIdentity(localList, storedList);
                        if (localList?.RemoteId is null)
                            throw new InvalidOperationException($"Task list {request.TaskListId} is unavailable for deletion.");
                        await _googleTasksClient.DeleteTaskListAsync(localList.RemoteId, localList.RemoteVersion, cancellationToken).ConfigureAwait(false);
                        await _gmailChangeProcessor.CommitTaskListMutationAsync(localList.Id, null, true).ConfigureAwait(false);
                        break;
                    }
                case TaskSynchronizerOperation.CreateTask:
                case TaskSynchronizerOperation.UpdateTask:
                case TaskSynchronizerOperation.DeleteTask:
                    await ExecuteGoogleTaskMutationAsync(request, cancellationToken).ConfigureAwait(false);
                    break;
                case TaskSynchronizerOperation.CreateStep:
                case TaskSynchronizerOperation.UpdateStep:
                case TaskSynchronizerOperation.DeleteStep:
                    await ExecuteGoogleStepMutationAsync(request, cancellationToken).ConfigureAwait(false);
                    break;
                case TaskSynchronizerOperation.CreateGroup:
                case TaskSynchronizerOperation.UpdateGroup:
                    await _taskService.CompleteTaskListGroupMutationAsync(
                        (request as TaskActionRequest).Group.Id, (request as TaskActionRequest).Group, false).ConfigureAwait(false);
                    break;
                case TaskSynchronizerOperation.DeleteGroup:
                    await _taskService.CompleteTaskListGroupMutationAsync(
                        (request as TaskActionRequest).Group.Id, null, true).ConfigureAwait(false);
                    break;
                case TaskSynchronizerOperation.UpdateListPlacement:
                    await _taskService.CompleteTaskListPlacementMutationAsync(
                        (request as TaskActionRequest).List.Id, (request as TaskActionRequest).List).ConfigureAwait(false);
                    break;
            }

            MarkTaskRequestProcessed(request);
        }
    }

    private async Task ExecuteGoogleTaskMutationAsync(ITaskActionRequest request, CancellationToken cancellationToken)
    {
        var typedRequest = request as TaskActionRequest;
        var requestedTask = typedRequest?.Task ?? typedRequest?.OriginalTask;
        var storedTask = await _taskService.GetTaskAsync(request.TaskId ?? Guid.Empty).ConfigureAwait(false);
        var localTask = RequestEntityCloner.Task(requestedTask ?? storedTask);
        if (localTask is null)
            throw new InvalidOperationException($"Task {request.TaskId} is unavailable for {request.Operation}.");

        ApplyStoredTaskIdentity(localTask, storedTask);

        var list = await _taskService.GetTaskListAsync(localTask.TaskListId).ConfigureAwait(false);
        if (list?.RemoteId is null)
            throw new InvalidOperationException($"Task list {localTask.TaskListId} is unavailable for {request.Operation}.");

        if (request.Operation == TaskSynchronizerOperation.DeleteTask)
        {
            if (localTask.RemoteId is not null)
                await _googleTasksClient.DeleteTaskAsync(list.RemoteId, localTask.RemoteId, localTask.RemoteVersion, cancellationToken).ConfigureAwait(false);

            await _gmailChangeProcessor
                .CommitTaskMutationAsync(localTask.Id, null, true, localTask, request.Operation)
                .ConfigureAwait(false);
            return;
        }

        var payload = BuildGoogleTask(localTask);
        var originalTask = storedTask ?? typedRequest?.OriginalTask;
        var isMoving = request.Operation == TaskSynchronizerOperation.UpdateTask &&
                       originalTask is not null &&
                       originalTask.TaskListId != localTask.TaskListId &&
                       !string.IsNullOrWhiteSpace(originalTask.RemoteId);
        GoogleTask remote;
        var movedSteps = new List<GoogleTask>();

        if (isMoving)
        {
            var sourceList = await _taskService.GetTaskListAsync(originalTask.TaskListId).ConfigureAwait(false);
            if (sourceList?.RemoteId is null)
                throw new InvalidOperationException($"Source task list {originalTask.TaskListId} is unavailable for moving task {localTask.Id}.");

            remote = await _googleTasksClient.CreateTaskAsync(list.RemoteId, payload, cancellationToken: cancellationToken).ConfigureAwait(false);
            foreach (var step in localTask.Steps.OrderBy(step => step.Order))
            {
                movedSteps.Add(await _googleTasksClient
                    .CreateTaskAsync(list.RemoteId, BuildGoogleStep(step), remote.Id, cancellationToken)
                    .ConfigureAwait(false));
            }

            await _googleTasksClient
                .DeleteTaskAsync(sourceList.RemoteId, originalTask.RemoteId, originalTask.RemoteVersion, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            remote = localTask.RemoteId is null
                ? await _googleTasksClient.CreateTaskAsync(list.RemoteId, payload, cancellationToken: cancellationToken).ConfigureAwait(false)
                : await _googleTasksClient.UpdateTaskAsync(list.RemoteId, localTask.RemoteId, payload, localTask.RemoteVersion, cancellationToken).ConfigureAwait(false);
        }

        var mapped = MapGoogleTask(remote, list, movedSteps);

        PreserveRequestedTaskState(mapped, localTask);
        if (isMoving)
            CorrelateMovedGoogleSteps(mapped, localTask);
        await _gmailChangeProcessor
            .CommitTaskMutationAsync(localTask.Id, mapped, false, localTask, request.Operation)
            .ConfigureAwait(false);
    }

    private static void CorrelateMovedGoogleSteps(AccountTask mapped, AccountTask requested)
    {
        for (var index = 0; index < Math.Min(mapped.Steps.Count, requested.Steps.Count); index++)
        {
            mapped.Steps[index].Id = requested.Steps[index].Id;
            mapped.Steps[index].TaskId = requested.Id;
        }
    }

    private async Task ExecuteGoogleStepMutationAsync(ITaskActionRequest request, CancellationToken cancellationToken)
    {
        var typedRequest = request as TaskActionRequest;
        var storedTask = await _taskService.GetTaskAsync(request.TaskId ?? Guid.Empty).ConfigureAwait(false);
        var task = RequestEntityCloner.Task(typedRequest?.Task ?? storedTask);
        ApplyStoredTaskIdentity(task, storedTask);
        var list = task is null ? null : await _taskService.GetTaskListAsync(task.TaskListId).ConfigureAwait(false);
        var requestedStep = typedRequest?.Step;
        var step = RequestEntityCloner.TaskStep(requestedStep);
        var storedStep = storedTask?.Steps.FirstOrDefault(item => item.Id == requestedStep?.Id);
        ApplyStoredStepIdentity(step, storedStep);
        if (task is null || list?.RemoteId is null || task.RemoteId is null || step is null)
            return;

        if (request.Operation == TaskSynchronizerOperation.DeleteStep)
        {
            if (step.RemoteId is null)
                throw new InvalidOperationException($"Step {step.Id} has no provider identity for deletion.");

            await _googleTasksClient.DeleteTaskAsync(list.RemoteId, step.RemoteId, step.RemoteVersion, cancellationToken).ConfigureAwait(false);

            await _gmailChangeProcessor
                .CommitTaskStepMutationAsync(step.Id, null, true, step, request.Operation)
                .ConfigureAwait(false);
            return;
        }

        var payload = BuildGoogleStep(step);
        GoogleTask remote;
        if (step.RemoteId is null)
        {
            if (request.Operation != TaskSynchronizerOperation.CreateStep)
                throw new InvalidOperationException($"Step {step.Id} has no provider identity for {request.Operation}.");

            remote = await _googleTasksClient
                .CreateTaskAsync(list.RemoteId, payload, task.RemoteId, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            remote = await _googleTasksClient
                .UpdateTaskAsync(list.RemoteId, step.RemoteId, payload, step.RemoteVersion, cancellationToken)
                .ConfigureAwait(false);
        }
        await _gmailChangeProcessor.CommitTaskStepMutationAsync(step.Id, new AccountTaskStep
            {
                Id = step.Id,
                TaskId = step.TaskId,
                MailAccountId = step.MailAccountId,
                SourceKind = step.SourceKind,
                RemoteId = remote.Id,
                RemoteVersion = remote.Etag,
                Title = remote.Title ?? step.Title,
                IsCompleted = string.Equals(remote.Status, "completed", StringComparison.OrdinalIgnoreCase),
                Order = step.Order
            }, false, step, request.Operation)
            .ConfigureAwait(false);
    }

    private static void ApplyStoredTaskIdentity(AccountTask requested, AccountTask stored)
    {
        if (requested is null || stored is null)
            return;

        requested.RemoteId = stored.RemoteId ?? requested.RemoteId;
        requested.RemoteVersion = stored.RemoteVersion ?? requested.RemoteVersion;
    }

    private static void ApplyStoredStepIdentity(AccountTaskStep requested, AccountTaskStep stored)
    {
        if (requested is null || stored is null)
            return;

        requested.RemoteId = stored.RemoteId ?? requested.RemoteId;
        requested.RemoteVersion = stored.RemoteVersion ?? requested.RemoteVersion;
    }

    private static void PreserveRequestedTaskListState(AccountTaskList mapped, AccountTaskList requested)
    {
        mapped.Id = requested.Id;
        mapped.MailAccountId = requested.MailAccountId;
        mapped.SourceKind = requested.SourceKind;
        mapped.IsDefault = requested.IsDefault;
        mapped.ColorHex = requested.ColorHex;
        mapped.GroupId = requested.GroupId;
        mapped.SortOrder = requested.SortOrder;
        mapped.RemoteOrder = requested.RemoteOrder;
    }

    private static void PreserveRequestedTaskState(AccountTask mapped, AccountTask requested)
    {
        mapped.Id = requested.Id;
        mapped.MailAccountId = requested.MailAccountId;
        mapped.TaskListId = requested.TaskListId;
        mapped.SourceKind = requested.SourceKind;
        mapped.IsImportant = requested.IsImportant;
        mapped.MyDayDateUtc = requested.MyDayDateUtc;

        foreach (var step in mapped.Steps ?? [])
        {
            step.TaskId = requested.Id;
            step.MailAccountId = requested.MailAccountId;
            step.SourceKind = requested.SourceKind;
        }
    }

    private static void ApplyStoredTaskListIdentity(AccountTaskList requested, AccountTaskList stored)
    {
        if (requested is null || stored is null)
            return;

        requested.RemoteId = stored.RemoteId ?? requested.RemoteId;
        requested.RemoteVersion = stored.RemoteVersion ?? requested.RemoteVersion;
    }

    private async Task<TaskSynchronizationResult> SynchronizeGoogleTasksAsync(TaskSynchronizationOptions options, CancellationToken cancellationToken)
    {
        var syncStart = DateTimeOffset.UtcNow;
        var existingLists = (await _taskService.GetTaskListsAsync(Account.Id).ConfigureAwait(false))
            .Where(list => list.SourceKind == TaskSourceKind.Gmail)
            .ToList();
        var remoteLists = await _googleTasksClient.GetTaskListsAsync(cancellationToken).ConfigureAwait(false);
        var remoteIds = remoteLists.Select(list => list.Id).Where(id => id is not null).ToHashSet(StringComparer.Ordinal);
        var deleted = existingLists.Count(list => list.PendingMutation == TaskPendingMutation.None &&
                                                  list.RemoteId is not null && !remoteIds.Contains(list.RemoteId));

        await _taskService.ApplyTaskTopologyDeltaAsync(new TaskTopologyDelta
        {
            MailAccountId = Account.Id,
            SourceKind = TaskSourceKind.Gmail,
            Lists = remoteLists.Where(remote => !string.IsNullOrWhiteSpace(remote.Id)).Select(remote => new AccountTaskList
            {
                MailAccountId = Account.Id,
                SourceKind = TaskSourceKind.Gmail,
                RemoteId = remote.Id,
                RemoteVersion = remote.Etag,
                Title = remote.Title ?? "Tasks",
                IsReadOnly = false
            }).ToList(),
            ReconcileLists = true
        }).ConfigureAwait(false);

        var changed = 0;
        var synchronizedLists = (await _taskService.GetTaskListsAsync(Account.Id).ConfigureAwait(false))
            .Where(list => list.SourceKind == TaskSourceKind.Gmail && !string.IsNullOrWhiteSpace(list.RemoteId))
            .ToDictionary(list => list.RemoteId, StringComparer.Ordinal);
        foreach (var remoteList in remoteLists.Where(list => !string.IsNullOrWhiteSpace(list.Id)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!synchronizedLists.TryGetValue(remoteList.Id, out var list))
                continue;
            var taskResult = await SynchronizeGoogleTaskListAsync(list, options.Type is TaskSynchronizationType.Full or TaskSynchronizationType.Strict, syncStart, cancellationToken).ConfigureAwait(false);
            changed += taskResult.ChangedCount;
            deleted += taskResult.DeletedCount;
        }

        return TaskSynchronizationResult.Completed(remoteLists.Count, changed, deleted);
    }

    private async Task<TaskSynchronizationResult> SynchronizeGoogleTaskListAsync(AccountTaskList list, bool full, DateTimeOffset syncStart, CancellationToken cancellationToken)
    {
        var updatedMin = full || list.WatermarkUtc is not DateTime watermark
            ? (DateTimeOffset?)null
            : new DateTimeOffset(watermark, TimeSpan.Zero).Subtract(TimeSpan.FromMinutes(5));
        var remoteTasks = await _googleTasksClient.GetTasksAsync(list.RemoteId, updatedMin, cancellationToken).ConfigureAwait(false);
        var current = await _taskService.GetTasksAsync(listId: list.Id).ConfigureAwait(false);
        var currentByRemoteId = current.Where(task => !string.IsNullOrWhiteSpace(task.RemoteId))
            .ToDictionary(task => task.RemoteId, StringComparer.Ordinal);
        var currentStepIds = current.SelectMany(task => task.Steps ?? [])
            .Where(step => !string.IsNullOrWhiteSpace(step.RemoteId))
            .Select(step => step.RemoteId)
            .ToHashSet(StringComparer.Ordinal);
        var childrenByParent = remoteTasks.Where(task => !task.Deleted && !string.IsNullOrWhiteSpace(task.Parent))
            .GroupBy(task => task.Parent).ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var deletedTaskIds = new HashSet<string>(StringComparer.Ordinal);
        var deletedStepIds = new HashSet<string>(StringComparer.Ordinal);
        var changedTasks = new Dictionary<string, AccountTask>(StringComparer.Ordinal);
        var changed = 0;

        foreach (var remote in remoteTasks)
        {
            if (remote?.Id is null)
                continue;
            if (remote.Deleted)
            {
                if (!string.IsNullOrWhiteSpace(remote.Parent) || currentStepIds.Contains(remote.Id))
                    deletedStepIds.Add(remote.Id);
                else
                    deletedTaskIds.Add(remote.Id);
                continue;
            }
            if (!string.IsNullOrWhiteSpace(remote.Parent))
                continue;

            var children = childrenByParent.TryGetValue(remote.Id, out var remoteChildren)
                ? remoteChildren
                : [];
            var mapped = MapGoogleTask(remote, list, children);
            var hasExistingParent = currentByRemoteId.TryGetValue(remote.Id, out var existingParent);

            // A mapped task carries a fresh Guid. Adopting the stored identity keeps the row stable
            // across syncs and stops a reconciliation racing a create from doubling the task.
            if (hasExistingParent)
                mapped.Id = existingParent.Id;

            if (!full && hasExistingParent && children.Count > 0)
                mapped.Steps = MergeGoogleChildren(existingParent, children);

            changedTasks[remote.Id] = mapped;
            changed++;
        }

        // Google returns changed child tasks independently from their parent task when
        // updatedMin is used. Merge those children into the cached parent instead of
        // dropping them as non-root tasks.
        if (!full)
        {
            foreach (var remoteChild in remoteTasks.Where(task => !task.Deleted && !string.IsNullOrWhiteSpace(task.Parent)))
            {
                if (changedTasks.TryGetValue(remoteChild.Parent, out var parent))
                {
                    parent.Steps = MergeGoogleChildren(parent, [remoteChild]);
                    continue;
                }

                if (!currentByRemoteId.TryGetValue(remoteChild.Parent, out var existingParent))
                    continue;

                var parentSnapshot = RequestEntityCloner.Task(existingParent);
                parentSnapshot.Steps = MergeGoogleChildren(existingParent, [remoteChild]);
                changedTasks[remoteChild.Parent] = parentSnapshot;
                changed++;
            }
        }

        await _taskService.ApplyTaskHierarchyDeltaAsync(new TaskHierarchyDelta
        {
            TaskListId = list.Id,
            Tasks = changedTasks.Values.ToList(),
            DeletedTaskRemoteIds = deletedTaskIds,
            DeletedStepRemoteIds = deletedStepIds,
            AuthoritativeStepParentRemoteIds = full ? changedTasks.Keys.ToList() : [],
            IsFullSnapshot = full,
            WatermarkUtc = syncStart.UtcDateTime
        }).ConfigureAwait(false);
        return TaskSynchronizationResult.Completed(changedTasks.Count, changed, deletedTaskIds.Count + deletedStepIds.Count);
    }

    private static AccountTaskList MapGoogleList(GoogleTaskList remote)
        => new()
        {
            RemoteId = remote?.Id,
            RemoteVersion = remote?.Etag,
            Title = remote?.Title ?? "Tasks",
            SourceKind = TaskSourceKind.Gmail
        };

    private static AccountTask MapGoogleTask(GoogleTask remote, AccountTaskList list, IReadOnlyList<GoogleTask> children = null)
    {
        var task = new AccountTask
        {
            MailAccountId = list.MailAccountId,
            TaskListId = list.Id,
            SourceKind = TaskSourceKind.Gmail,
            RemoteId = remote.Id,
            RemoteVersion = remote.Etag,
            Title = remote.Title ?? string.Empty,
            Notes = remote.Notes,
            DueDate = remote.Due?.Date,
            IsCompleted = string.Equals(remote.Status, "completed", StringComparison.OrdinalIgnoreCase),
            CompletedAtUtc = remote.Completed?.UtcDateTime,
            RemoteOrder = remote.Position,
            PendingMutation = TaskPendingMutation.None
        };
        task.Steps = (children ?? [])
            .OrderBy(child => child.Position, StringComparer.Ordinal)
            .Select((child, index) => MapGoogleStep(child, task, index))
            .ToList();
        return task;
    }

    private static List<AccountTaskStep> MergeGoogleChildren(AccountTask parent, IReadOnlyList<GoogleTask> children)
    {
        var merged = (parent?.Steps ?? [])
            .Where(step => !string.IsNullOrWhiteSpace(step.RemoteId))
            .ToDictionary(step => step.RemoteId, StringComparer.Ordinal);
        var nextOrder = merged.Count == 0 ? 0 : merged.Values.Max(step => step.Order) + 1;

        foreach (var child in children ?? [])
        {
            if (child?.Id is null)
                continue;

            var order = merged.TryGetValue(child.Id, out var existing) ? existing.Order : nextOrder++;
            merged[child.Id] = MapGoogleStep(child, parent, order);
        }

        return merged.Values.OrderBy(step => step.Order).ToList();
    }

    private static AccountTaskStep MapGoogleStep(GoogleTask remote, AccountTask parent, int order)
        => new()
        {
            TaskId = parent.Id,
            MailAccountId = parent.MailAccountId,
            SourceKind = TaskSourceKind.Gmail,
            RemoteId = remote.Id,
            RemoteVersion = remote.Etag,
            Title = remote.Title ?? string.Empty,
            IsCompleted = string.Equals(remote.Status, "completed", StringComparison.OrdinalIgnoreCase),
            Order = order,
            PendingMutation = TaskPendingMutation.None
        };

    private static GoogleTask BuildGoogleTask(AccountTask task)
        => new()
        {
            Title = task.Title,
            Notes = task.Notes,
            Status = task.IsCompleted ? "completed" : "needsAction",
            Due = task.DueDate is DateTime due
                ? new DateTimeOffset(DateTime.SpecifyKind(due.Date, DateTimeKind.Utc))
                : null,
            Parent = null
        };

    private static GoogleTask BuildGoogleStep(AccountTaskStep step)
        => new()
        {
            Title = step.Title,
            Status = step.IsCompleted ? "completed" : "needsAction"
        };

    private const string GoogleContactFields = "names,emailAddresses,phoneNumbers,addresses,organizations,birthdays,nicknames,fileAses,biographies,urls,imClients,relations,photos,metadata,memberships";
    private const string UserContactGroupType = "USER_CONTACT_GROUP";

    private async Task<ContactSynchronizationResult> SynchronizeGmailContactsAsync(ContactSynchronizationOptions options, CancellationToken cancellationToken)
    {
        if (_contactService is null)
            return ContactSynchronizationResult.Failed(new InvalidOperationException("Contact storage is unavailable."));

        var book = await _contactService.GetOrCreateProviderAddressBookAsync(
            Account.Id, ContactSourceKind.Gmail, "people/me/connections", Account.Name, true).ConfigureAwait(false);
        var isFull = options.Type == ContactSynchronizationType.Full || string.IsNullOrWhiteSpace(book.DeltaToken);
        var downloaded = new List<global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Person>();
        string pageToken = null;
        string nextSyncToken = null;

        try
        {
            // The lists come first: the contacts say which of them they are in.
            await SynchronizeGmailContactGroupsAsync(book, cancellationToken).ConfigureAwait(false);

            do
            {
                var request = _peopleService.Connections.List("people/me");
                request.PersonFields = GoogleContactFields;
                request.PageSize = 1000;
                request.PageToken = pageToken;
                request.SyncToken = isFull ? null : book.DeltaToken;
                var response = await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                downloaded.AddRange(response?.Connections ?? []);
                pageToken = response?.NextPageToken;
                nextSyncToken = response?.NextSyncToken ?? nextSyncToken;
            }
            while (!string.IsNullOrWhiteSpace(pageToken));
        }
        // A sync token is refused when it expired (410) or was made for other fields (400).
        catch (GoogleApiException ex) when (!isFull && (int)ex.HttpStatusCode is 410 or 400)
        {
            return await SynchronizeGmailContactsAsync(new ContactSynchronizationOptions
            {
                AccountId = options.AccountId,
                AddressBookId = book.Id,
                Type = ContactSynchronizationType.Full
            }, cancellationToken).ConfigureAwait(false);
        }

        var active = downloaded.Where(person => person.Metadata?.Deleted != true).Select(person => MapGoogleContact(person, book)).ToList();
        var existingContacts = await _contactService.GetContactsByAddressBookAsync(book.Id).ConfigureAwait(false);
        await DownloadGoogleContactPhotosAsync(active, existingContacts, cancellationToken).ConfigureAwait(false);
        var deletedIds = downloaded.Where(person => person.Metadata?.Deleted == true).Select(person => person.ResourceName).Where(id => !string.IsNullOrWhiteSpace(id)).ToList();
        if (isFull)
            await _contactService.ReplaceAddressBookAsync(book.Id, active, nextSyncToken).ConfigureAwait(false);
        else
            await _contactService.ApplyDeltaAsync(book.Id, new ContactSynchronizationBatch(active, deletedIds, nextSyncToken), commitDeltaToken: true).ConfigureAwait(false);

        return ContactSynchronizationResult.Completed(active.Count, active.Count, deletedIds.Count);
    }

    private async Task DownloadGoogleContactPhotosAsync(
        IReadOnlyList<AccountContact> contacts,
        IReadOnlyList<AccountContact> existingContacts,
        CancellationToken cancellationToken)
    {
        if (_contactPictureFileService is null)
            return;

        var existingByRemoteId = existingContacts
            .Where(contact => !string.IsNullOrWhiteSpace(contact.RemoteId))
            .ToDictionary(contact => contact.RemoteId, StringComparer.Ordinal);
        var pending = new List<AccountContact>();

        foreach (var contact in contacts.Where(contact => !string.IsNullOrWhiteSpace(contact.RemotePhotoKey)))
        {
            if (existingByRemoteId.TryGetValue(contact.RemoteId ?? string.Empty, out var existing) &&
                existing.ContactPictureFileId.HasValue &&
                string.Equals(existing.RemotePhotoKey, contact.RemotePhotoKey, StringComparison.Ordinal))
            {
                contact.ContactPictureFileId = existing.ContactPictureFileId;
                continue;
            }

            pending.Add(contact);
        }

        await Parallel.ForEachAsync(
            pending,
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
            async (contact, token) =>
            {
                try
                {
                    var bytes = await _googleHttpClient.GetByteArrayAsync(contact.RemotePhotoKey, token).ConfigureAwait(false);
                    if (bytes?.Length > 0)
                        contact.ContactPictureFileId = await _contactPictureFileService.SavePictureAsync(PictureKind.Contact, bytes).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { _logger.Warning(ex, "Failed to cache Gmail contact photo {RemoteId}.", contact.RemoteId); }
            }).ConfigureAwait(false);
    }

    private async Task ExecuteGmailContactRequestsAsync(IReadOnlyList<IContactActionRequest> requests, CancellationToken cancellationToken)
    {
        if (_contactService is null)
            throw new InvalidOperationException("Contact storage is unavailable.");

        foreach (var request in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (request is ContactListRequest listRequest)
            {
                await ExecuteGmailContactListRequestAsync(listRequest, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (request is ContactCategoryRequest categoryRequest)
            {
                // Google contacts have no categories; they are kept on the device.
                await _contactService.SetContactCategoriesAsync(categoryRequest.LocalContactId, categoryRequest.CategoryNames).ConfigureAwait(false);
                continue;
            }

            var typedRequest = request as ContactActionRequest;
            var local = typedRequest?.Contact;

            if (request.Operation != ContactSynchronizerOperation.Create && string.IsNullOrWhiteSpace(local?.RemoteId))
                local = await _contactService.GetContactAsync(request.LocalContactId).ConfigureAwait(false)
                        ?? typedRequest?.OriginalContact
                        ?? local;

            if (local is null && request.Operation != ContactSynchronizerOperation.Delete)
                throw new InvalidOperationException($"Contact {request.LocalContactId} is unavailable for {request.Operation}.");

            try
            {
                switch (request.Operation)
                {
                    case ContactSynchronizerOperation.Create:
                        {
                            var create = _peopleService.People.CreateContact(MapToGoogleContact(local));
                            create.PersonFields = GoogleContactFields;
                            var created = await create.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                            var book = (await _contactService.GetAddressBooksAsync(Account.Id).ConfigureAwait(false)).First(item => item.Id == request.AddressBookId);
                            var mapped = MapGoogleContact(created, book);

                            PreserveRequestedContactState(mapped, local);
                            await _gmailChangeProcessor.CommitContactMutationAsync(local.Id, mapped, false).ConfigureAwait(false);
                            break;
                        }
                    case ContactSynchronizerOperation.Update:
                        {
                            var currentRequest = _peopleService.People.Get(local.RemoteId);
                            currentRequest.PersonFields = GoogleContactFields;
                            var current = await currentRequest.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                            MergeCommonFields(current, local, typedRequest?.OriginalContact);
                            var updated = await _peopleService.People.UpdateContact(local.RemoteId, current).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                            var book = (await _contactService.GetAddressBooksAsync(Account.Id).ConfigureAwait(false)).First(item => item.Id == request.AddressBookId);
                            var mapped = MapGoogleContact(updated, book);

                            PreserveRequestedContactState(mapped, local);
                            await _gmailChangeProcessor.CommitContactMutationAsync(local.Id, mapped, false).ConfigureAwait(false);
                            break;
                        }
                    case ContactSynchronizerOperation.Delete:
                        if (!string.IsNullOrWhiteSpace(local?.RemoteId))
                            await _peopleService.People.DeleteContact(local.RemoteId).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                        if (local is not null)
                            await _gmailChangeProcessor.CommitContactMutationAsync(local.Id, null, true).ConfigureAwait(false);
                        break;
                    case ContactSynchronizerOperation.SetPhoto:
                        await UpdateGoogleContactPhotoAsync(local.RemoteId, request.Photo, delete: false, cancellationToken).ConfigureAwait(false);
                        var photoContact = RequestEntityCloner.Contact(local);
                        photoContact.ContactPictureFileId = await _contactPictureFileService.SavePictureAsync(PictureKind.Contact, request.Photo).ConfigureAwait(false);
                        await _gmailChangeProcessor.CommitContactMutationAsync(local.Id, photoContact, false).ConfigureAwait(false);
                        break;
                    case ContactSynchronizerOperation.DeletePhoto:
                        await UpdateGoogleContactPhotoAsync(local.RemoteId, null, delete: true, cancellationToken).ConfigureAwait(false);
                        var noPhotoContact = RequestEntityCloner.Contact(local);
                        noPhotoContact.ContactPictureFileId = null;
                        await _gmailChangeProcessor.CommitContactMutationAsync(local.Id, noPhotoContact, false).ConfigureAwait(false);
                        break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.Error(ex, "Gmail contact request {Operation} failed for contact {ContactId}.",
                    request.Operation, request.LocalContactId);
                throw;
            }
        }
    }

    /// <summary>
    /// Google calls a contact list a contact group. Only the groups the user made are lists;
    /// the system groups ("My Contacts", "Starred") are not.
    /// </summary>
    private async Task SynchronizeGmailContactGroupsAsync(ContactAddressBook book, CancellationToken cancellationToken)
    {
        var lists = new List<ContactList>();
        string pageToken = null;

        do
        {
            var request = _peopleService.ContactGroups.List();
            request.PageToken = pageToken;
            var response = await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);

            lists.AddRange((response?.ContactGroups ?? [])
                .Where(group => group.GroupType == UserContactGroupType && group.Metadata?.Deleted != true && !string.IsNullOrWhiteSpace(group.ResourceName))
                .Select(group => new ContactList { Name = group.Name, RemoteId = group.ResourceName }));
            pageToken = response?.NextPageToken;
        }
        while (!string.IsNullOrWhiteSpace(pageToken));

        await _contactService.ReplaceRemoteListsAsync(Account.Id, book.Id, lists).ConfigureAwait(false);
    }

    private async Task ExecuteGmailContactListRequestAsync(ContactListRequest request, CancellationToken cancellationToken)
    {
        // The stored list knows its contact group. A request can be older than that.
        var groupId = (await _contactService.GetContactListAsync(request.List.Id).ConfigureAwait(false))?.RemoteId;

        switch (request.Operation)
        {
            case ContactSynchronizerOperation.CreateList:
            {
                var created = await _peopleService.ContactGroups.Create(request.List.Name).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                request.List.RemoteId = created.ResourceName;
                break;
            }
            case ContactSynchronizerOperation.RenameList:
                await _peopleService.ContactGroups.Update(RequireGroupId(groupId, request), request.List.Name).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                break;
            case ContactSynchronizerOperation.DeleteList:
                // A list that never reached Google only has to go from the device.
                if (!string.IsNullOrWhiteSpace(groupId))
                    await _peopleService.ContactGroups.Delete(groupId).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                break;
            case ContactSynchronizerOperation.UpdateListMembers:
            {
                var added = await GetGoogleContactIdsAsync(request.AddedContactIds).ConfigureAwait(false);
                var removed = await GetGoogleContactIdsAsync(request.RemovedContactIds).ConfigureAwait(false);

                // Google takes at most 1000 names per call, added and removed together.
                foreach (var chunk in added.Select(id => (Id: id, IsAdded: true)).Concat(removed.Select(id => (Id: id, IsAdded: false))).Chunk(1000))
                {
                    await _peopleService.ContactGroups.ModifyMembers(
                        RequireGroupId(groupId, request),
                        [.. chunk.Where(item => item.IsAdded).Select(item => item.Id)],
                        [.. chunk.Where(item => !item.IsAdded).Select(item => item.Id)]).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                }

                break;
            }
        }

        await request.CommitAsync(_contactService).ConfigureAwait(false);
    }

    private static string RequireGroupId(string groupId, ContactListRequest request)
        => string.IsNullOrWhiteSpace(groupId)
            ? throw new InvalidOperationException($"Contact list {request.List.Id} has no Google contact group for {request.Operation}.")
            : groupId;

    private async Task<List<string>> GetGoogleContactIdsAsync(IReadOnlyList<Guid> contactIds)
    {
        var remoteIds = new List<string>(contactIds.Count);

        foreach (var contactId in contactIds)
        {
            var contact = await _contactService.GetContactAsync(contactId).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(contact?.RemoteId))
                throw new InvalidOperationException($"Contact {contactId} is not stored at Google yet.");

            remoteIds.Add(contact.RemoteId);
        }

        return remoteIds;
    }

    private static void PreserveRequestedContactState(AccountContact mapped, AccountContact requested)
    {
        mapped.Id = requested.Id;
        mapped.MailAccountId = requested.MailAccountId;
        mapped.AddressBookId = requested.AddressBookId;
        mapped.IsFavorite = requested.IsFavorite;
        mapped.ContactPictureFileId = requested.ContactPictureFileId;
    }

    private async Task UpdateGoogleContactPhotoAsync(string remoteId, byte[] photo, bool delete, CancellationToken cancellationToken)
    {
        var escaped = Uri.EscapeDataString(remoteId).Replace("%2F", "/", StringComparison.OrdinalIgnoreCase);
        var verb = delete ? "deleteContactPhoto" : "updateContactPhoto";
        using var message = new HttpRequestMessage(HttpMethod.Patch, $"https://people.googleapis.com/v1/{escaped}:{verb}");
        if (!delete)
            message.Content = GoogleJsonContent.Create(new global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.UpdateContactPhotoRequest { PhotoBytes = Convert.ToBase64String(photo ?? []) }, GoogleApiJsonContext.Default.UpdateContactPhotoRequest);
        using var response = await _googleHttpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        await GoogleApiErrorParser.ThrowIfUnsuccessfulAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private AccountContact MapGoogleContact(global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Person person, ContactAddressBook book)
    {
        var name = person.Names?.FirstOrDefault(item => item.Metadata?.Primary == true) ?? person.Names?.FirstOrDefault();
        var organization = person.Organizations?.FirstOrDefault(item => item.Metadata?.Primary == true) ?? person.Organizations?.FirstOrDefault();
        var birthday = person.Birthdays?.FirstOrDefault()?.Date;
        var contact = new AccountContact
        {
            Id = Guid.NewGuid(),
            MailAccountId = Account.Id,
            AddressBookId = book.Id,
            SourceKind = ContactSourceKind.Gmail,
            RemoteId = person.ResourceName,
            RemoteVersion = person.Etag,
            RemotePhotoKey = person.Photos?.FirstOrDefault(item => item.Metadata?.Primary == true)?.Url,
            DisplayName = GetGoogleContactDisplayName(name),
            HonorificPrefix = name?.HonorificPrefix,
            GivenName = name?.GivenName,
            MiddleName = name?.MiddleName,
            Surname = name?.FamilyName,
            HonorificSuffix = name?.HonorificSuffix,
            Nickname = person.Nicknames?.FirstOrDefault()?.Value,
            FileAs = person.FileAses?.FirstOrDefault()?.Value,
            CompanyName = organization?.Name,
            Department = organization?.Department,
            JobTitle = organization?.Title,
            OfficeLocation = organization?.Location,
            Profession = organization?.JobDescription,
            BirthdayYear = birthday?.Year,
            BirthdayMonth = birthday?.Month,
            BirthdayDay = birthday?.Day,
            Notes = person.Biographies?.FirstOrDefault()?.Value,
            Website = person.Urls?.FirstOrDefault()?.Value
        };
        contact.EmailAddresses = person.EmailAddresses?.Take(3).Select((item, index) => new ContactEmailAddress { Id = Guid.NewGuid(), ContactId = contact.Id, Address = item.Value, NormalizedAddress = ContactEmailAddress.Normalize(item.Value), Label = item.Type, Order = index, IsPrimary = item.Metadata?.Primary == true || index == 0 }).ToList() ?? [];
        contact.PhoneNumbers = person.PhoneNumbers?.Select((item, index) => new ContactPhoneNumber { Id = Guid.NewGuid(), ContactId = contact.Id, Number = item.Value, Kind = MapPhoneKind(item.Type), Order = index, IsPrimary = item.Metadata?.Primary == true || index == 0 }).ToList() ?? [];
        contact.PostalAddresses = person.Addresses?.GroupBy(item => MapAddressKind(item.Type)).Select(group => group.First()).Take(3).Select(item => new ContactPostalAddress { Id = Guid.NewGuid(), ContactId = contact.Id, Kind = MapAddressKind(item.Type), PostOfficeBox = item.PoBox, Street = item.StreetAddress, City = item.City, Region = item.Region, PostalCode = item.PostalCode, Country = item.Country }).ToList() ?? [];
        contact.ImAddresses = person.ImClients?.Select((item, index) => new ContactImAddress { Id = Guid.NewGuid(), ContactId = contact.Id, Address = item.Username, Protocol = item.Protocol, Order = index }).ToList() ?? [];
        contact.Relations = person.Relations?.Where(item => TryMapRelation(item.Type, out _)).Select((item, index) => new ContactRelation { Id = Guid.NewGuid(), ContactId = contact.Id, Kind = MapRelation(item.Type), Name = item.Person, Order = index }).ToList() ?? [];

        // Absent when the response was not asked for memberships; the stored ones are kept then.
        contact.ListRemoteIds = person.Memberships?
            .Select(item => item.ContactGroupMembership?.ContactGroupResourceName)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToList();
        return contact;
    }

    internal static global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Person MapToGoogleContact(AccountContact contact)
    {
        var person = new global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Person { ResourceName = contact.RemoteId, Etag = contact.RemoteVersion };
        MergeCommonFields(person, contact);
        return person;
    }

    internal static void MergeCommonFields(global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Person person, AccountContact contact, AccountContact original = null)
    {
        var currentName = person.Names?.FirstOrDefault(item => item.Metadata?.Primary == true) ?? person.Names?.FirstOrDefault();
        var requestedDisplayName = string.IsNullOrWhiteSpace(contact.DisplayName) ? null : contact.DisplayName.Trim();
        var displayNameChanged = original is null || !string.Equals(requestedDisplayName, original.DisplayName?.Trim(), StringComparison.Ordinal);
        var structuredNameChanged = original is not null &&
                                    (!string.Equals(contact.HonorificPrefix?.Trim(), original.HonorificPrefix?.Trim(), StringComparison.Ordinal) ||
                                     !string.Equals(contact.GivenName?.Trim(), original.GivenName?.Trim(), StringComparison.Ordinal) ||
                                     !string.Equals(contact.MiddleName?.Trim(), original.MiddleName?.Trim(), StringComparison.Ordinal) ||
                                     !string.Equals(contact.Surname?.Trim(), original.Surname?.Trim(), StringComparison.Ordinal) ||
                                     !string.Equals(contact.HonorificSuffix?.Trim(), original.HonorificSuffix?.Trim(), StringComparison.Ordinal));
        var unstructuredName = displayNameChanged
            ? requestedDisplayName
            : structuredNameChanged
                ? null
                : currentName?.UnstructuredName;

        var googleName = new global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Name
        {
            UnstructuredName = unstructuredName,
            HonorificPrefix = contact.HonorificPrefix,
            GivenName = contact.GivenName,
            MiddleName = contact.MiddleName,
            FamilyName = contact.Surname,
            HonorificSuffix = contact.HonorificSuffix
        };
        var hasName = new[]
        {
            googleName.UnstructuredName,
            googleName.HonorificPrefix,
            googleName.GivenName,
            googleName.MiddleName,
            googleName.FamilyName,
            googleName.HonorificSuffix
        }.Any(value => !string.IsNullOrWhiteSpace(value));
        person.Names = hasName ? [googleName] : [];
        person.EmailAddresses = contact.EmailAddresses.Select(item => new global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.EmailAddress { Value = item.Address, Type = item.Label }).ToList();
        person.PhoneNumbers = contact.PhoneNumbers.Select(item => new global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.PhoneNumber { Value = item.Number, Type = item.Kind.ToString().ToLowerInvariant() }).ToList();
        person.Addresses = contact.PostalAddresses.Select(item => new global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Address { Type = item.Kind == ContactPostalAddressKind.Business ? "work" : item.Kind.ToString().ToLowerInvariant(), PoBox = item.PostOfficeBox, StreetAddress = item.Street, City = item.City, Region = item.Region, PostalCode = item.PostalCode, Country = item.Country }).ToList();
        person.Organizations = [new() { Name = contact.CompanyName, Department = contact.Department, Title = contact.JobTitle, Location = contact.OfficeLocation, JobDescription = contact.Profession }];
        person.Birthdays = contact.BirthdayMonth.HasValue && contact.BirthdayDay.HasValue ? [new() { Date = new() { Year = contact.BirthdayYear, Month = contact.BirthdayMonth, Day = contact.BirthdayDay } }] : [];
        person.Nicknames = string.IsNullOrWhiteSpace(contact.Nickname) ? [] : [new() { Value = contact.Nickname }];
        person.FileAses = string.IsNullOrWhiteSpace(contact.FileAs) ? [] : [new() { Value = contact.FileAs }];
        person.Biographies = string.IsNullOrWhiteSpace(contact.Notes) ? [] : [new() { Value = contact.Notes, ContentType = "TEXT_PLAIN" }];
        person.Urls = string.IsNullOrWhiteSpace(contact.Website) ? [] : [new() { Value = contact.Website }];
        person.ImClients = contact.ImAddresses.Select(item => new global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.ImClient { Username = item.Address, Protocol = item.Protocol }).ToList();
        person.Relations = contact.Relations.Select(item => new global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Relation { Person = item.Name, Type = item.Kind.ToString().ToLowerInvariant() }).ToList();
    }

    internal static string GetGoogleContactDisplayName(global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Name name)
        => !string.IsNullOrWhiteSpace(name?.UnstructuredName) ? name.UnstructuredName : name?.DisplayName;

    private static ContactPhoneKind MapPhoneKind(string value) => value?.ToLowerInvariant() switch { "work" => ContactPhoneKind.Work, "mobile" => ContactPhoneKind.Mobile, _ => ContactPhoneKind.Home };
    private static ContactPostalAddressKind MapAddressKind(string value) => value?.ToLowerInvariant() switch { "work" => ContactPostalAddressKind.Business, "other" => ContactPostalAddressKind.Other, _ => ContactPostalAddressKind.Home };
    private static bool TryMapRelation(string value, out ContactRelationKind kind) { kind = MapRelation(value); return value?.ToLowerInvariant() is "manager" or "assistant" or "spouse" or "child"; }
    private static ContactRelationKind MapRelation(string value) => value?.ToLowerInvariant() switch { "manager" => ContactRelationKind.Manager, "assistant" => ContactRelationKind.Assistant, "spouse" => ContactRelationKind.Spouse, _ => ContactRelationKind.Child };

    public override async Task<ProfileInformation> GetProfileInformationAsync()
    {
        var profileRequest = _peopleService.People.Get("people/me");
        profileRequest.PersonFields = "names,photos,emailAddresses";

        var profilePictureResult = ProfilePictureFetchResult.FetchFailed;

        global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Person userProfile = null;

        try
        {
            userProfile = await profileRequest.ExecuteAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to fetch Gmail People profile for {Name}. Falling back to Gmail profile APIs.", Account.Name);
        }

        var primarySendAs = await GetPrimarySendAsAsync().ConfigureAwait(false);
        var gmailProfileAddress = await GetGmailProfileAddressAsync().ConfigureAwait(false);

        var address = GetPrimaryProfileEmail(userProfile)
            ?? primarySendAs?.SendAsEmail
            ?? gmailProfileAddress
            ?? Account.Address;

        // The People request above may have failed, leaving userProfile null.
        var senderName = userProfile?.Names?
            .FirstOrDefault(name => name?.Metadata?.Primary == true)?.DisplayName;

        senderName = string.IsNullOrWhiteSpace(senderName)
            ? userProfile?.Names?.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name?.DisplayName))?.DisplayName
            : senderName;

        senderName = string.IsNullOrWhiteSpace(senderName)
            ? primarySendAs?.DisplayName
            : senderName;

        senderName = string.IsNullOrWhiteSpace(senderName)
            ? Account.SenderName
            : senderName;

        senderName = string.IsNullOrWhiteSpace(senderName)
            ? GetDisplayNameFallback(address)
            : senderName;

        var profilePicture = userProfile?.Photos?
            .FirstOrDefault(photo => !string.IsNullOrWhiteSpace(photo?.Url))?
            .Url ?? string.Empty;

        if (!string.IsNullOrEmpty(profilePicture))
        {
            try
            {
                var pictureBytes = await GetProfilePictureAsync(_googleHttpClient, profilePicture).ConfigureAwait(false);
                profilePictureResult = ProfilePictureFetchResult.Downloaded(pictureBytes);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to fetch Gmail profile picture for {Name}", Account.Name);
            }
        }
        else if (userProfile != null)
        {
            profilePictureResult = ProfilePictureFetchResult.ConfirmedAbsent;
        }

        return new ProfileInformation(senderName, profilePictureResult, address);
    }

    private async Task<SendAs> GetPrimarySendAsAsync()
    {
        try
        {
            var sendAsListResponse = await _gmailService.Users.Settings.SendAs.List("me").ExecuteAsync().ConfigureAwait(false);

            return sendAsListResponse?.SendAs?
                .FirstOrDefault(sendAs => sendAs?.IsPrimary == true)
                ?? sendAsListResponse?.SendAs?.FirstOrDefault(sendAs => sendAs?.IsDefault == true)
                ?? sendAsListResponse?.SendAs?.FirstOrDefault();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to fetch Gmail send-as profile fallback for {Name}", Account.Name);
            return null;
        }
    }

    private async Task<string> GetGmailProfileAddressAsync()
    {
        try
        {
            var profile = await _gmailService.Users.GetProfile("me").ExecuteAsync().ConfigureAwait(false);
            return profile?.EmailAddress;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to fetch Gmail profile address fallback for {Name}", Account.Name);
            return null;
        }
    }

    private static string GetPrimaryProfileEmail(global::Wino.Providers.Gmail.Google.Apis.PeopleService.v1.Data.Person userProfile)
        => userProfile?.EmailAddresses?
            .FirstOrDefault(email => email?.Metadata?.Primary == true)?.Value
            ?? userProfile?.EmailAddresses?.FirstOrDefault(email => !string.IsNullOrWhiteSpace(email?.Value))?.Value;

    private static string GetDisplayNameFallback(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return string.Empty;

        var atIndex = address.IndexOf('@');
        return atIndex > 0 ? address[..atIndex] : address;
    }

    protected override async Task SynchronizeAliasesAsync()
    {
        var sendAsListRequest = _gmailService.Users.Settings.SendAs.List("me");
        var sendAsListResponse = await sendAsListRequest.ExecuteAsync();
        var remoteAliases = sendAsListResponse.GetRemoteAliases();

        await _gmailChangeProcessor.UpdateRemoteAliasInformationAsync(Account, remoteAliases).ConfigureAwait(false);
    }

    protected override async Task<MailSynchronizationResult> SynchronizeMailsInternalAsync(MailSynchronizationOptions options, CancellationToken cancellationToken = default)
    {
        _logger.Information("Internal mail synchronization started for {Name}", Account.Name);

        var downloadedMessageIds = new List<string>();
        var shouldRunLocalFilters = false;
        var folderResults = new List<FolderSyncResult>();

        try
        {
            _isFolderStructureChanged = false;

            // Make sure that virtual archive folder exists before all.
            if (!archiveFolderId.HasValue)
                await InitializeArchiveFolderAsync().ConfigureAwait(false);

            // Gmail must always synchronize folders before because it doesn't have a per-folder sync.
            _logger.Information("Synchronizing folders for {Name}", Account.Name);
            UpdateSyncProgress(0, 0, "Synchronizing folders...");

            try
            {
                await SynchronizeFoldersAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (GoogleApiException googleException) when (googleException.Message.Contains("Mail service not enabled"))
            {
                throw new GmailServiceDisabledException();
            }

            if (_isFolderStructureChanged)
            {
                Messenger.Send(new AccountFolderConfigurationUpdated(Account.Id));
            }

            _logger.Information("Synchronizing folders for {Name} is completed", Account.Name);
            UpdateSyncProgress(0, 0, "Folders synchronized");

            // Stop synchronization at this point if type is only folder metadata sync.
            if (options.Type == MailSynchronizationType.FoldersOnly) return MailSynchronizationResult.Empty;

            cancellationToken.ThrowIfCancellationRequested();

            bool isInitialSync = string.IsNullOrEmpty(Account.SynchronizationDeltaIdentifier);

            _logger.Debug("Is initial synchronization: {IsInitialSync}", isInitialSync);

            if (options.RangeBackfillTarget is { } backfillRange)
            {
                if (isInitialSync)
                    throw new InvalidOperationException("The first mail synchronization has not finished.");

                // The history cursor is left alone: the next delta replays whatever changed meanwhile.
                UpdateSyncProgress(0, 0, "Downloading older mail...");
                await PerformInitialSyncAsync(backfillRange, skipStoredInFolder: true, cancellationToken).ConfigureAwait(false);
                await MapArchivedMailsAsync(Account.GetMailSynchronizationCutoffUtc(backfillRange), cancellationToken).ConfigureAwait(false);

                var allFolders = await _gmailChangeProcessor.GetSynchronizationFoldersAsync(options).ConfigureAwait(false);
                foreach (var folder in allFolders.Where(f => f.RemoteFolderId != ServiceConstants.ARCHIVE_LABEL_ID))
                {
                    folderResults.Add(FolderSyncResult.Successful(folder.Id, folder.FolderName, 0));
                }
            }
            else if (isInitialSync)
            {
                downloadedMessageIds = await PerformInitialSyncWithHistoryAsync(options, cancellationToken).ConfigureAwait(false);

                // Create successful folder results for all folders
                var allFolders = await _gmailChangeProcessor.GetSynchronizationFoldersAsync(options).ConfigureAwait(false);
                foreach (var folder in allFolders.Where(f => f.RemoteFolderId != ServiceConstants.ARCHIVE_LABEL_ID))
                {
                    folderResults.Add(FolderSyncResult.Successful(folder.Id, folder.FolderName, 0));
                }
            }
            else
            {
                // INCREMENTAL SYNC: Use ONLY History API - no per-folder downloads.
                // This is the proper Gmail sync strategy as recommended by Google.
                UpdateSyncProgress(0, 0, "Synchronizing changes...");
                var deltaResult = await SynchronizeDeltaAsync(options, cancellationToken).ConfigureAwait(false);
                downloadedMessageIds.AddRange(deltaResult.DownloadedMessageIds);

                // If history sync was reset due to expired history ID, we need to do initial sync
                if (deltaResult.RequiresFullResync)
                {
                    _logger.Warning("History ID expired. Performing full resync for {Name}", Account.Name);
                    downloadedMessageIds = await PerformInitialSyncWithHistoryAsync(options, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    shouldRunLocalFilters = true;
                }

                UpdateSyncProgress(0, 0, "Changes synchronized");

                // Create folder results for incremental sync
                var allFolders = await _gmailChangeProcessor.GetSynchronizationFoldersAsync(options).ConfigureAwait(false);
                foreach (var folder in allFolders.Where(f => f.RemoteFolderId != ServiceConstants.ARCHIVE_LABEL_ID))
                {
                    folderResults.Add(FolderSyncResult.Successful(folder.Id, folder.FolderName, 0));
                }
            }

            // Map Gmail Draft resource IDs for all drafts.
            // Gmail's Messages API doesn't expose Draft IDs, so we query the Drafts API separately.
            // This ensures DraftId is correctly set for both Wino-created and externally-created drafts.
            await MapDraftIdsAsync(cancellationToken).ConfigureAwait(false);

        }
        catch (OperationCanceledException)
        {
            _logger.Information("Synchronization was canceled for {Name}", Account.Name);
            return MailSynchronizationResult.Canceled;
        }
        catch (AuthenticationAttentionException)
        {
            // The synchronization manager marks the account and asks the user to sign in again.
            throw;
        }
        catch (GoogleApiException ex) when (GmailAuthenticationFailedHandler.IsAuthenticationFailure(ex))
        {
            _logger.Warning("Google rejected the credentials or scopes of {Name}; a new sign-in is required.", Account.Name);
            throw new AuthenticationAttentionException(Account);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Synchronization failed for {Name}", Account.Name);
            return MailSynchronizationResult.Failed(ex);
        }

        // Get all unread new downloaded items for notifications
        var suppressedIds = _mailFilterExecutor == null || !shouldRunLocalFilters
            ? new HashSet<string>(StringComparer.Ordinal)
            : await _mailFilterExecutor.ProcessNewMessagesAsync(Account.Id, downloadedMessageIds, cancellationToken).ConfigureAwait(false);
        var unreadNewItems = await _gmailChangeProcessor.GetDownloadedUnreadMailsAsync(Account.Id, downloadedMessageIds).ConfigureAwait(false);
        unreadNewItems.RemoveAll(item => suppressedIds.Contains(item.Id));

        return MailSynchronizationResult.CompletedWithFolderResults(unreadNewItems, folderResults);
    }

    /// <summary>
    /// Result of delta synchronization using History API.
    /// </summary>
    private record DeltaSyncResult(List<string> DownloadedMessageIds, bool RequiresFullResync);

    private async Task<List<string>> PerformInitialSyncWithHistoryAsync(MailSynchronizationOptions options, CancellationToken cancellationToken)
    {
        // Capture the baseline before enumeration. Replay changes made while the snapshot was downloaded.
        var profile = await _gmailService.Users.GetProfile("me").ExecuteAsync(cancellationToken).ConfigureAwait(false);
        var baseline = profile.HistoryId ?? throw new InvalidOperationException("Gmail returned no history cursor.");
        var downloadedIds = await PerformInitialSyncAsync(Account.InitialSynchronizationRange, skipStoredInFolder: false, cancellationToken).ConfigureAwait(false);
        var delta = await SynchronizeDeltaAsync(options, cancellationToken, baseline).ConfigureAwait(false);

        if (delta.RequiresFullResync)
            throw new InvalidOperationException("Gmail history expired during initial synchronization. Synchronization will retry.");

        downloadedIds.AddRange(delta.DownloadedMessageIds);
        return downloadedIds.Distinct(StringComparer.Ordinal).ToList();
    }

    internal static string BuildGmailSearchQuery(string queryText, DateTime? cutoffDateUtc)
    {
        var afterTerm = cutoffDateUtc.HasValue
            ? $"after:{FormatGmailSearchDate(cutoffDateUtc.Value)}"
            : null;

        if (string.IsNullOrWhiteSpace(queryText))
            return afterTerm;

        return string.IsNullOrEmpty(afterTerm)
            ? queryText
            : $"{queryText} {afterTerm}";
    }

    private static string FormatGmailSearchDate(DateTime value)
        => value.ToUniversalTime().ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture);

    private static string FormatGoogleCalendarDate(DateTime value)
        => value.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// Performs initial synchronization by downloading messages per-folder.
    /// Messages are filtered by the range's cutoff date when present,
    /// and duplicates are avoided globally because Gmail messages can have multiple labels.
    /// A backfill (<paramref name="skipStoredInFolder"/>) skips messages the folder already stores, and fetches the
    /// raw MIME of a draft only when the message is stored nowhere yet.
    /// </summary>
    private async Task<List<string>> PerformInitialSyncAsync(InitialSynchronizationRange range, bool skipStoredInFolder, CancellationToken cancellationToken)
    {
        // Track all downloaded message IDs globally to avoid duplicate downloads
        var downloadedMessageIds = new HashSet<string>();
        var insertedMessageIds = new HashSet<string>(StringComparer.Ordinal);
        var initialSynchronizationCutoffDateUtc = Account.GetMailSynchronizationCutoffUtc(range);
        var queryText = BuildGmailSearchQuery(null, initialSynchronizationCutoffDateUtc);

        _logger.Information("Performing initial sync for {Name} - downloading messages per folder", Account.Name);

        try
        {
            // Get all folders to sync (exclude virtual ARCHIVE folder)
            var folders = await _gmailChangeProcessor.GetLocalFoldersAsync(Account.Id).ConfigureAwait(false);
            var syncableFolders = folders
                .Where(f => f.IsSynchronizationEnabled && f.RemoteFolderId != ServiceConstants.ARCHIVE_LABEL_ID)
                .OrderByDescending(f => f.SpecialFolderType == SpecialFolderType.Draft || f.RemoteFolderId == ServiceConstants.DRAFT_LABEL_ID)
                .ToList();

            var totalFolders = syncableFolders.Count;
            var totalMessagesDownloaded = 0;

            for (int i = 0; i < totalFolders; i++)
            {
                var folder = syncableFolders[i];
                cancellationToken.ThrowIfCancellationRequested();

                UpdateSyncProgress(totalFolders, totalFolders - (i + 1), $"Syncing {folder.FolderName}...");

                _logger.Debug("Downloading messages for folder {FolderName} (label: {LabelId})", folder.FolderName, folder.RemoteFolderId);

                var folderDownloaded = 0;
                string pageToken = null;
                var existingMails = await _gmailChangeProcessor.GetMailsByFolderIdAsync(folder.Id).ConfigureAwait(false);
                var remoteIds = new HashSet<string>(StringComparer.Ordinal);
                var storedInFolderIds = skipStoredInFolder ? existingMails.Select(mail => mail.Id).ToHashSet(StringComparer.Ordinal) : null;

                do
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var request = _gmailService.Users.Messages.List("me");
                    request.LabelIds = new global::Wino.Providers.Gmail.Google.Apis.Util.Repeatable<string>(new[] { folder.RemoteFolderId });
                    request.IncludeSpamTrash = true;
                    request.MaxResults = 500; // API max is 500
                    request.PageToken = pageToken;
                    request.Q = queryText;

                    var response = await request.ExecuteAsync(cancellationToken);

                    if (response.Messages != null && response.Messages.Count > 0)
                    {
                        remoteIds.UnionWith(response.Messages.Select(message => message.Id));
                        // Filter out already downloaded messages to avoid duplicates
                        var newMessageIds = response.Messages
                            .Select(m => m.Id)
                            .Where(id => !downloadedMessageIds.Contains(id) && storedInFolderIds?.Contains(id) != true)
                            .ToList();

                        if (newMessageIds.Count > 0)
                        {
                            // Draft folder needs MIME during initial sync so compose can open immediately.
                            bool shouldDownloadRawMime = folder.SpecialFolderType == SpecialFolderType.Draft || folder.RemoteFolderId == ServiceConstants.DRAFT_LABEL_ID;
                            var existingIds = await _gmailChangeProcessor.AreMailsExistsAsync(newMessageIds).ConfigureAwait(false);

                            if (shouldDownloadRawMime && skipStoredInFolder)
                            {
                                var storedElsewhere = existingIds.ToHashSet(StringComparer.Ordinal);
                                await DownloadMessagesInBatchAsync(
                                    newMessageIds.Where(storedElsewhere.Contains).ToList(),
                                    downloadRawMime: false,
                                    cancellationToken: cancellationToken).ConfigureAwait(false);
                                await DownloadMessagesInBatchAsync(
                                    newMessageIds.Where(id => !storedElsewhere.Contains(id)).ToList(),
                                    downloadRawMime: true,
                                    cancellationToken: cancellationToken).ConfigureAwait(false);
                            }
                            else
                            {
                                await DownloadMessagesInBatchAsync(
                                    newMessageIds,
                                    downloadRawMime: shouldDownloadRawMime,
                                    cancellationToken: cancellationToken).ConfigureAwait(false);
                            }

                            var persistedIds = await _gmailChangeProcessor.AreMailsExistsAsync(newMessageIds).ConfigureAwait(false);
                            insertedMessageIds.UnionWith(persistedIds.Except(existingIds, StringComparer.Ordinal));

                            foreach (var id in newMessageIds)
                            {
                                downloadedMessageIds.Add(id);
                            }

                            folderDownloaded += newMessageIds.Count;
                            totalMessagesDownloaded += newMessageIds.Count;
                        }

                        _logger.Debug("Folder {FolderName}: Downloaded {New} new messages ({Total} total in folder)",
                            folder.FolderName, newMessageIds.Count, folderDownloaded);
                    }

                    pageToken = response.NextPageToken;

                } while (!string.IsNullOrEmpty(pageToken));

                // Confirm missing membership directly: a date-limited listing alone cannot prove deletion.
                foreach (var existing in existingMails.Where(mail => !mail.IsLocalDraft && !remoteIds.Contains(mail.Id)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Message current;
                    try
                    {
                        current = await CreateSingleMessageGet(existing.Id).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (GoogleApiException ex) when (ex.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
                    {
                        await _gmailChangeProcessor.DeleteMailAsync(Account.Id, existing.Id).ConfigureAwait(false);
                        continue;
                    }

                    if (current?.LabelIds == null)
                        throw new InvalidOperationException($"Gmail returned no labels for message {existing.Id}.");

                    if (!current.LabelIds.Contains(folder.RemoteFolderId))
                        await _gmailChangeProcessor.DeleteAssignmentAsync(Account.Id, existing.Id, folder.RemoteFolderId).ConfigureAwait(false);
                }

                _logger.Information("Folder {FolderName}: Downloaded {Count} messages", folder.FolderName, folderDownloaded);
                UpdateSyncProgress(totalFolders, 0, Translator.SyncAction_SynchronizingAccount);
            }

            _logger.Information("Initial sync completed. Downloaded {Count} unique messages for {Name}", downloadedMessageIds.Count, Account.Name);
        }
        catch (GoogleApiException ex) when (ex.HttpStatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            _logger.Warning("Rate limit exceeded during initial sync. Retrying after delay.");
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error during initial sync for {Name}", Account.Name);
            throw;
        }

        return insertedMessageIds.ToList();
    }

    /// <summary>
    /// Performs incremental synchronization using Gmail History API.
    /// This is the recommended approach for Gmail sync after initial sync is complete.
    /// Returns a result indicating downloaded messages and whether a full resync is needed.
    /// </summary>
    private async Task<DeltaSyncResult> SynchronizeDeltaAsync(MailSynchronizationOptions options, CancellationToken cancellationToken = default, ulong? baseline = null)
    {
        var downloadedMessageIds = new List<string>();

        if (!baseline.HasValue && !ulong.TryParse(Account.SynchronizationDeltaIdentifier, out _))
            return new DeltaSyncResult(downloadedMessageIds, RequiresFullResync: true);

        var startHistoryId = baseline ?? ulong.Parse(Account.SynchronizationDeltaIdentifier, CultureInfo.InvariantCulture);
        ulong? finalHistoryId = null;
        var hasChanges = baseline.HasValue || _isFolderStructureChanged;
        var historyRecordCount = 0;

        _logger.Debug("Starting Gmail history synchronization from {HistoryId} for {Name}", startHistoryId, Account.Name);

        try
        {
            string pageToken = null;

            do
            {
                cancellationToken.ThrowIfCancellationRequested();

                var historyRequest = _gmailService.Users.History.List("me");
                historyRequest.StartHistoryId = startHistoryId;

                if (!string.IsNullOrEmpty(pageToken))
                    historyRequest.PageToken = pageToken;

                ListHistoryResponse historyResponse;
                try
                {
                    historyResponse = await historyRequest.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (GoogleApiException ex) when (ex.HttpStatusCode == System.Net.HttpStatusCode.NotFound || (int)ex.HttpStatusCode == 410)
                {
                    Account.SynchronizationDeltaIdentifier = await _gmailChangeProcessor
                        .UpdateAccountDeltaSynchronizationIdentifierAsync(Account.Id, null).ConfigureAwait(false);
                    return new DeltaSyncResult(downloadedMessageIds, RequiresFullResync: true);
                }

                if (historyResponse.History != null)
                {
                    historyRecordCount += historyResponse.History.Count;
                    hasChanges |= historyResponse.History.Count > 0;
                    var addedMessageIds = new List<string>();

                    // Collect all added messages first
                    foreach (var historyRecord in historyResponse.History)
                    {
                        if (historyRecord.MessagesAdded != null)
                        {
                            addedMessageIds.AddRange(historyRecord.MessagesAdded.Select(ma => ma.Message.Id));
                        }

                        // A message outside the initial date range can first appear through a label change.
                        if (historyRecord.LabelsAdded != null)
                            addedMessageIds.AddRange(historyRecord.LabelsAdded.Select(change => change.Message.Id));
                    }

                    // Process added messages in batches if any
                    // During delta sync, download with Raw format to get MIME content for new messages
                    if (addedMessageIds.Count != 0)
                    {
                        // Deduplicate message IDs
                        var uniqueAddedIds = addedMessageIds.Distinct().ToList();
                        var existingIds = await _gmailChangeProcessor.AreMailsExistsAsync(uniqueAddedIds).ConfigureAwait(false);
                        uniqueAddedIds = uniqueAddedIds.Except(existingIds, StringComparer.Ordinal).ToList();
                        await DownloadMessagesInBatchAsync(
                            uniqueAddedIds,
                            downloadRawMime: true,
                            suppressMatchingLocalFilters: true,
                            cancellationToken).ConfigureAwait(false);
                        var persistedIds = await _gmailChangeProcessor.AreMailsExistsAsync(uniqueAddedIds).ConfigureAwait(false);
                        downloadedMessageIds.AddRange(persistedIds);
                    }

                    // Process other history changes (label changes, deletions)
                    await ProcessHistoryChangesAsync(historyResponse).ConfigureAwait(false);
                }

                finalHistoryId = historyResponse.HistoryId;
                pageToken = historyResponse.NextPageToken;

            } while (!string.IsNullOrEmpty(pageToken));

            cancellationToken.ThrowIfCancellationRequested();
            if (!finalHistoryId.HasValue)
                throw new InvalidOperationException("Gmail returned no final history cursor.");

            if (hasChanges)
            {
                var cutoff = Account.InitialSynchronizationRange.ToCutoffDateUtc(Account.CreatedAt ?? DateTime.UtcNow);
                await MapArchivedMailsAsync(cutoff, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await UpdateAccountSyncIdentifierAsync(finalHistoryId).ConfigureAwait(false);

            _logger.Debug("Gmail history synchronization completed for {Name}: {StartHistoryId} -> {StoredHistoryId}, {HistoryRecordCount} history records applied",
                Account.Name, startHistoryId, Account.SynchronizationDeltaIdentifier, historyRecordCount);
            _logger.Information("Delta sync completed. Downloaded {Count} new messages for {Name}", downloadedMessageIds.Count, Account.Name);

            return new DeltaSyncResult(downloadedMessageIds, RequiresFullResync: false);
        }
        catch (GoogleApiException ex) when (ex.HttpStatusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            _logger.Warning("Rate limit exceeded during delta sync for {Name}. Retrying after delay.", Account.Name);
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            throw;
        }
    }

    protected override async Task<CalendarSynchronizationResult> SynchronizeCalendarEventsInternalAsync(CalendarSynchronizationOptions options, CancellationToken cancellationToken = default)
    {
        if (Account.CalendarIntegrationSource == AccountIntegrationSource.Local)
            return CalendarSynchronizationResult.Empty;

        if (Account.CalendarIntegrationSource != AccountIntegrationSource.Provider || !Account.IsCalendarAccessGranted)
            return CalendarSynchronizationResult.Failed(new InvalidOperationException(Translator.Synchronizer_CalendarUnavailable));

        _logger.Information("Internal calendar synchronization started for {Name}", Account.Name);

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            await SynchronizeCalendarsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GoogleApiException ex) when (GmailAuthenticationFailedHandler.IsAuthenticationFailure(ex))
        {
            // A token without the calendar scopes fails here on every sync until the user signs in again.
            _logger.Warning("Google rejected the calendar credentials or scopes of {Name}; a new sign-in is required.", Account.Name);
            throw new AuthenticationAttentionException(Account);
        }

        if (options?.Type == CalendarSynchronizationType.CalendarMetadata)
            return CalendarSynchronizationResult.Empty;

        bool isInitialSync = string.IsNullOrEmpty(Account.SynchronizationDeltaIdentifier);

        _logger.Debug("Is initial synchronization: {IsInitialSync}", isInitialSync);

        var localCalendars = (await _gmailChangeProcessor.GetAccountCalendarsAsync(Account.Id).ConfigureAwait(false))
            .Where(c => c.IsSynchronizationEnabled)
            .ToList();

        var totalCalendars = localCalendars.Count;
        if (totalCalendars > 0)
        {
            UpdateSyncProgress(totalCalendars, totalCalendars, Translator.SyncAction_SynchronizingCalendarEvents);
        }

        for (int i = 0; i < totalCalendars; i++)
        {
            var calendar = localCalendars[i];

            try
            {
                var download = await DownloadCalendarEventsAsync(calendar, cancellationToken).ConfigureAwait(false);
                var allEvents = download.Events;

                var eventByRemoteId = allEvents
                    .Where(e => !string.IsNullOrWhiteSpace(e.Id))
                    .GroupBy(e => e.Id, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

                var allEventsProcessed = true;

                foreach (var @event in OrderCalendarEventsForPersistence(allEvents))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        await EnsureRecurringParentProcessedAsync(calendar, @event, eventByRemoteId, cancellationToken).ConfigureAwait(false);
                        await _gmailChangeProcessor.ManageCalendarEventAsync(@event, calendar, Account).ConfigureAwait(false);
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
                            CalendarId = calendar.Id,
                            CalendarName = calendar.Name,
                            OperationType = "CalendarEventSync",
                            Severity = SynchronizerErrorSeverity.Recoverable
                        };

                        _ = await _gmailSynchronizerErrorHandlerFactory.HandleErrorAsync(errorContext).ConfigureAwait(false);
                        CaptureSynchronizationIssue(errorContext);
                        _logger.Error(ex, "Failed to process Gmail event {EventId} for calendar {CalendarName}", @event.Id, calendar.Name);
                        allEventsProcessed = false;
                    }
                }

                if (allEventsProcessed)
                {
                    if (download.IsFullDownload)
                    {
                        // A full download replaces the window: local rows inside it that Google
                        // no longer returns were deleted (or moved out) while no delta was tracked.
                        var remoteIds = new HashSet<string>(
                            allEvents.Where(e => !string.IsNullOrWhiteSpace(e.Id)).Select(e => e.Id),
                            StringComparer.Ordinal);

                        await _gmailChangeProcessor
                            .ReconcileCalendarEventsAsync(calendar, download.WindowStartUtc, download.WindowEndUtc, remoteIds)
                            .ConfigureAwait(false);
                    }

                    await _gmailChangeProcessor.UpdateAccountCalendarAsync(calendar).ConfigureAwait(false);
                }

                UpdateSyncProgress(totalCalendars, totalCalendars - (i + 1), Translator.SyncAction_SynchronizingCalendarEvents);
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
                    CalendarId = calendar.Id,
                    CalendarName = calendar.Name,
                    OperationType = "CalendarSync"
                };

                _ = await _gmailSynchronizerErrorHandlerFactory.HandleErrorAsync(errorContext).ConfigureAwait(false);
                CaptureSynchronizationIssue(errorContext);

                if (!errorContext.CanContinueSync)
                    throw;

                UpdateSyncProgress(totalCalendars, totalCalendars - (i + 1), Translator.SyncAction_SynchronizingCalendarEvents);
            }
        }

        return CalendarSynchronizationResult.Empty;
    }

    private sealed record CalendarDownloadResult(
        List<Event> Events,
        bool IsFullDownload,
        DateTimeOffset WindowStartUtc,
        DateTimeOffset WindowEndUtc);

    private async Task<CalendarDownloadResult> DownloadCalendarEventsAsync(
        AccountCalendar calendar,
        CancellationToken cancellationToken)
    {
        // Google keeps the timeMin/timeMax of the initial request attached to the sync token,
        // so the tracked window never moves on its own. Re-anchor with a fresh full download
        // once the window end gets close. Tokens stored before window anchoring re-anchor once.
        var (currentSyncToken, storedWindowEndUtc) = CalendarSyncWindowToken.Decode(calendar.SynchronizationDeltaToken);

        if (!string.IsNullOrWhiteSpace(currentSyncToken) &&
            CalendarSyncWindowToken.RequiresReanchor(storedWindowEndUtc, DateTimeOffset.UtcNow))
        {
            _logger.Information(
                "Re-anchoring Google calendar {CalendarName} in {Name} to a new synchronization window.",
                calendar.Name,
                Account.Name);

            currentSyncToken = null;
        }

        try
        {
            return await DownloadCalendarEventsAsync(calendar, currentSyncToken, storedWindowEndUtc, cancellationToken).ConfigureAwait(false);
        }
        catch (GoogleApiException ex) when (
            !string.IsNullOrWhiteSpace(currentSyncToken) &&
            ex.HttpStatusCode == System.Net.HttpStatusCode.Gone)
        {
            // Google invalidates calendar sync tokens independently from OAuth access tokens.
            // Persist the reset before retrying so a cancelled/failed full sync cannot leave the
            // account permanently retrying the rejected token.
            _logger.Warning(
                ex,
                "Calendar sync token expired for {CalendarName} in {Name}. Retrying with a full sync.",
                calendar.Name,
                Account.Name);

            calendar.SynchronizationDeltaToken = null;
            await _gmailChangeProcessor.UpdateAccountCalendarAsync(calendar).ConfigureAwait(false);

            return await DownloadCalendarEventsAsync(calendar, null, null, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<CalendarDownloadResult> DownloadCalendarEventsAsync(
        AccountCalendar calendar,
        string syncToken,
        DateTimeOffset? storedWindowEndUtc,
        CancellationToken cancellationToken)
    {
        var request = _calendarService.Events.List(calendar.RemoteCalendarId);

        // Fetch individual event instances (including recurring event occurrences)
        // rather than recurring event masters. This ensures we get all occurrences
        // as separate events that can be stored and displayed directly.
        request.SingleEvents = true;
        request.ShowDeleted = true;

        var nowUtc = DateTimeOffset.UtcNow;
        var windowStartUtc = nowUtc.AddYears(-1);
        var windowEndUtc = nowUtc.AddYears(2);
        var isFullDownload = string.IsNullOrWhiteSpace(syncToken);

        if (!isFullDownload)
        {
            request.SyncToken = syncToken;
            windowEndUtc = storedWindowEndUtc ?? windowEndUtc;
        }
        else
        {
            // Bounding the expansion keeps unbounded series from producing thousands of
            // instances per full download. The window matches CalDAV and Outlook.
            request.TimeMinDateTimeOffset = windowStartUtc;
            request.TimeMaxDateTimeOffset = windowEndUtc;
        }

        string nextPageToken;
        string nextSyncToken = null;
        var allEvents = new List<Event>();

        do
        {
            var events = await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);

            if (events.Items != null)
            {
                allEvents.AddRange(events.Items);
            }

            nextPageToken = events.NextPageToken;
            nextSyncToken = events.NextSyncToken;
            request.PageToken = nextPageToken;
        }
        while (!string.IsNullOrEmpty(nextPageToken));

        calendar.SynchronizationDeltaToken = string.IsNullOrWhiteSpace(nextSyncToken)
            ? null
            : CalendarSyncWindowToken.Encode(nextSyncToken, windowEndUtc);

        return new CalendarDownloadResult(allEvents, isFullDownload, windowStartUtc, windowEndUtc);
    }

    private static IEnumerable<Event> OrderCalendarEventsForPersistence(IEnumerable<Event> events)
        => events
            .OrderBy(e => !string.IsNullOrWhiteSpace(e.RecurringEventId))
            .ThenByDescending(e => !string.IsNullOrWhiteSpace(GoogleIntegratorExtensions.GetRecurrenceString(e)))
            .ThenBy(e => GoogleIntegratorExtensions.GetEventDateTimeOffset(e.Start) ?? DateTimeOffset.MinValue);

    private async Task EnsureRecurringParentProcessedAsync(
        AccountCalendar calendar,
        Event calendarEvent,
        Dictionary<string, Event> eventByRemoteId,
        CancellationToken cancellationToken)
    {
        var recurringEventId = calendarEvent?.RecurringEventId;
        if (string.IsNullOrWhiteSpace(recurringEventId))
            return;

        var parentItem = await _gmailChangeProcessor.GetCalendarItemAsync(calendar.Id, recurringEventId).ConfigureAwait(false);
        if (parentItem != null)
            return;

        if (!eventByRemoteId.TryGetValue(recurringEventId, out var parentEvent))
        {
            try
            {
                parentEvent = await _calendarService.Events.Get(calendar.RemoteCalendarId, recurringEventId)
                    .ExecuteAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (GoogleApiException ex) when (ex.HttpStatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone)
            {
                // The series no longer exists (for example the user was removed from it).
                // The child is skipped for good; there is nothing to retry.
                _logger.Warning(ex,
                    "Recurring parent {ParentRemoteEventId} for child {ChildRemoteEventId} in calendar {CalendarName} no longer exists.",
                    recurringEventId,
                    calendarEvent.Id,
                    calendar.Name);
            }
            // Any other failure (throttling, 5xx, network) propagates so the sync token is not
            // advanced past this child. The next synchronization retries the parent fetch.

            if (parentEvent != null && !string.IsNullOrWhiteSpace(parentEvent.Id))
            {
                eventByRemoteId[parentEvent.Id] = parentEvent;
            }
        }

        if (parentEvent == null)
        {
            _logger.Warning(
                "Recurring parent {ParentRemoteEventId} is still missing for child {ChildRemoteEventId} in calendar {CalendarName}",
                recurringEventId,
                calendarEvent.Id,
                calendar.Name);
            return;
        }

        await _gmailChangeProcessor.ManageCalendarEventAsync(parentEvent, calendar, Account).ConfigureAwait(false);
    }

    private async Task SynchronizeCalendarsAsync(CancellationToken cancellationToken = default)
    {
        // Invitation mail can discover calendars concurrently with normal calendar sync.
        await _calendarMetadataSynchronizationSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SynchronizeCalendarMetadataInternalAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _calendarMetadataSynchronizationSemaphore.Release();
        }
    }

    private async Task SynchronizeCalendarMetadataInternalAsync(CancellationToken cancellationToken)
    {
        var calendarListRequest = _calendarService.CalendarList.List();
        var calendarListResponse = await calendarListRequest.ExecuteAsync(cancellationToken).ConfigureAwait(false);

        if (calendarListResponse.Items == null)
        {
            _logger.Warning("No calendars found for {Name}", Account.Name);
            return;
        }

        var localCalendars = await _gmailChangeProcessor.GetAccountCalendarsAsync(Account.Id).ConfigureAwait(false);
        var remotePrimaryCalendarId = GetPrimaryCalendarId(calendarListResponse.Items);
        var usedCalendarColors = new HashSet<string>(
            await _gmailChangeProcessor.GetPrecedingAccountsCalendarColorsAsync(Account.Id).ConfigureAwait(false),
            StringComparer.OrdinalIgnoreCase);

        List<AccountCalendar> insertedCalendars = new();
        List<AccountCalendar> updatedCalendars = new();
        List<AccountCalendar> deletedCalendars = new();

        // 1. Handle deleted calendars.

        foreach (var calendar in localCalendars)
        {
            var remoteCalendar = calendarListResponse.Items.FirstOrDefault(a => a.Id == calendar.RemoteCalendarId);
            if (remoteCalendar == null)
            {
                // Local calendar doesn't exists remotely. Delete local copy.

                await _gmailChangeProcessor.DeleteAccountCalendarAsync(calendar).ConfigureAwait(false);
                deletedCalendars.Add(calendar);
            }
        }

        // Delete the deleted folders from local list.
        deletedCalendars.ForEach(a => localCalendars.Remove(a));

        // 2. Handle update/insert based on remote calendars.
        foreach (var calendar in calendarListResponse.Items)
        {
            var existingLocalCalendar = localCalendars.FirstOrDefault(a => a.RemoteCalendarId == calendar.Id);
            if (existingLocalCalendar == null)
            {
                // Insert new calendar.
                var remoteBackgroundColor = GetRemoteGmailCalendarBackgroundColor(calendar);
                var fallbackColor = ColorHelpers.GetDistinctFlatColorHex(usedCalendarColors, remoteBackgroundColor);
                var localCalendar = calendar.AsCalendar(Account.Id, fallbackColor);
                localCalendar.IsPrimary = string.Equals(localCalendar.RemoteCalendarId, remotePrimaryCalendarId, StringComparison.OrdinalIgnoreCase);
                localCalendar.BackgroundColorHex = ResolveSynchronizedCalendarBackgroundColor(remoteBackgroundColor, localCalendar, usedCalendarColors);
                localCalendar.TextColorHex = ColorHelpers.GetReadableTextColorHex(localCalendar.BackgroundColorHex);
                usedCalendarColors.Add(localCalendar.BackgroundColorHex);
                insertedCalendars.Add(localCalendar);
            }
            else
            {
                // Update existing calendar. Right now we only update the name.
                var resolvedColor = ResolveSynchronizedCalendarBackgroundColor(GetRemoteGmailCalendarBackgroundColor(calendar), existingLocalCalendar, usedCalendarColors);
                if (ShouldUpdateCalendar(calendar, existingLocalCalendar, remotePrimaryCalendarId, resolvedColor) ||
                    !string.Equals(existingLocalCalendar.BackgroundColorHex, resolvedColor, StringComparison.OrdinalIgnoreCase))
                {
                    existingLocalCalendar.Name = calendar.Summary;
                    existingLocalCalendar.TimeZone = calendar.TimeZone;
                    existingLocalCalendar.BackgroundColorHex = resolvedColor;
                    existingLocalCalendar.TextColorHex = ColorHelpers.GetReadableTextColorHex(existingLocalCalendar.BackgroundColorHex);
                    existingLocalCalendar.IsPrimary = string.Equals(existingLocalCalendar.RemoteCalendarId, remotePrimaryCalendarId, StringComparison.OrdinalIgnoreCase);
                    existingLocalCalendar.IsReadOnly = !string.Equals(calendar.AccessRole, "owner", StringComparison.OrdinalIgnoreCase)
                                                      && !string.Equals(calendar.AccessRole, "writer", StringComparison.OrdinalIgnoreCase);

                    updatedCalendars.Add(existingLocalCalendar);
                }
                else
                {
                    // Remove it from the local folder list to skip additional calendar updates.
                    localCalendars.Remove(existingLocalCalendar);
                }

                usedCalendarColors.Add(resolvedColor);
            }
        }

        // 3.Process changes in order-> Insert, Update. Deleted ones are already processed.
        foreach (var calendar in insertedCalendars)
        {
            await _gmailChangeProcessor.InsertAccountCalendarAsync(calendar).ConfigureAwait(false);
        }

        foreach (var calendar in updatedCalendars)
        {
            await _gmailChangeProcessor.UpdateAccountCalendarAsync(calendar).ConfigureAwait(false);
        }

        if (insertedCalendars.Any() || deletedCalendars.Any() || updatedCalendars.Any())
        {
            // TODO: Notify calendar updates.
            // Messenger.Send(new AccountFolderConfigurationUpdated(Account.Id));
        }
    }

    private async Task InitializeArchiveFolderAsync()
    {
        var localFolders = await _gmailChangeProcessor.GetLocalFoldersAsync(Account.Id).ConfigureAwait(false);

        // Handling of Gmail special virtual Archive folder.
        // We will generate a new virtual folder if doesn't exist.

        if (!localFolders.Any(a => a.SpecialFolderType == SpecialFolderType.Archive && a.RemoteFolderId == ServiceConstants.ARCHIVE_LABEL_ID))
        {
            archiveFolderId = Guid.NewGuid();

            var archiveFolder = new MailItemFolder()
            {
                FolderName = "Archive", // will be localized. N/A
                RemoteFolderId = ServiceConstants.ARCHIVE_LABEL_ID,
                Id = archiveFolderId.Value,
                MailAccountId = Account.Id,
                SpecialFolderType = SpecialFolderType.Archive,
                IsSynchronizationEnabled = true,
                IsSystemFolder = true,
                IsSticky = true,
                IsHidden = false,
                ShowUnreadCount = true
            };

            await _gmailChangeProcessor.InsertFolderAsync(archiveFolder).ConfigureAwait(false);
            _isFolderStructureChanged = true;

            // Migration-> User might've already have another special folder for Archive.
            // We must remove that type assignment.
            // This code can be removed after sometime.

            var otherArchiveFolders = localFolders.Where(a => a.SpecialFolderType == SpecialFolderType.Archive && a.Id != archiveFolderId.Value).ToList();

            if (otherArchiveFolders.Any())
            {
                _isFolderStructureChanged = true;
            }

            foreach (var otherArchiveFolder in otherArchiveFolders)
            {
                otherArchiveFolder.SpecialFolderType = SpecialFolderType.Other;
                await _gmailChangeProcessor.UpdateFolderAsync(otherArchiveFolder).ConfigureAwait(false);
            }
        }
        else
        {
            archiveFolderId = localFolders.First(a => a.SpecialFolderType == SpecialFolderType.Archive && a.RemoteFolderId == ServiceConstants.ARCHIVE_LABEL_ID).Id;
        }
    }

    private async Task SynchronizeFoldersAsync(CancellationToken cancellationToken = default)
    {
        var localFolders = await _gmailChangeProcessor.GetLocalFoldersAsync(Account.Id).ConfigureAwait(false);
        var folderRequest = _gmailService.Users.Labels.List("me");

        var labelsResponse = await folderRequest.ExecuteAsync(cancellationToken).ConfigureAwait(false);

        if (labelsResponse.Labels == null)
        {
            _logger.Warning("No folders found for {Name}", Account.Name);
            return;
        }

        List<MailItemFolder> insertedFolders = new();
        List<MailItemFolder> updatedFolders = new();
        List<MailItemFolder> deletedFolders = new();

        // 1. Handle deleted labels.
        foreach (var localFolder in localFolders)
        {
            // Category folder is virtual folder for Wino. Skip it.
            if (localFolder.SpecialFolderType == SpecialFolderType.Category) continue;

            // Gmail's Archive folder is virtual older for Wino. Skip it.
            if (localFolder.SpecialFolderType == SpecialFolderType.Archive) continue;

            var remoteFolder = labelsResponse.Labels.FirstOrDefault(a => a.Id == localFolder.RemoteFolderId);

            if (remoteFolder == null)
            {
                // Local folder doesn't exists remotely. Delete local copy.
                await _gmailChangeProcessor.DeleteFolderAsync(Account.Id, localFolder.RemoteFolderId).ConfigureAwait(false);

                deletedFolders.Add(localFolder);
            }
        }

        // Delete the deleted folders from local list.
        deletedFolders.ForEach(a => localFolders.Remove(a));

        // 2. Handle update/insert based on remote folders.
        foreach (var remoteFolder in labelsResponse.Labels)
        {
            var existingLocalFolder = localFolders.FirstOrDefault(a => a.RemoteFolderId == remoteFolder.Id);

            if (existingLocalFolder == null)
            {
                // Insert new folder.
                var localFolder = remoteFolder.GetLocalFolder(labelsResponse, Account.Id);

                insertedFolders.Add(localFolder);
            }
            else
            {
                var parentRemoteFolderId = GoogleIntegratorExtensions.GetParentRemoteFolderId(remoteFolder, labelsResponse);
                var isParentChanged = !string.Equals(existingLocalFolder.ParentRemoteFolderId ?? string.Empty, parentRemoteFolderId, StringComparison.Ordinal);

                if (isParentChanged || ShouldUpdateFolder(remoteFolder, existingLocalFolder))
                {
                    existingLocalFolder.ParentRemoteFolderId = parentRemoteFolderId;
                    existingLocalFolder.FolderName = GoogleIntegratorExtensions.GetFolderName(remoteFolder.Name);
                    existingLocalFolder.TextColorHex = remoteFolder.Color?.TextColor;
                    existingLocalFolder.BackgroundColorHex = remoteFolder.Color?.BackgroundColor;

                    updatedFolders.Add(existingLocalFolder);
                }
                else
                {
                    // Remove it from the local folder list to skip additional folder updates.
                    localFolders.Remove(existingLocalFolder);
                }
            }
        }

        // 3.Process changes in order-> Insert, Update. Deleted ones are already processed.
        foreach (var folder in insertedFolders)
        {
            await _gmailChangeProcessor.InsertFolderAsync(folder).ConfigureAwait(false);
        }

        foreach (var folder in updatedFolders)
        {
            await _gmailChangeProcessor.UpdateFolderAsync(folder).ConfigureAwait(false);
        }

        if (insertedFolders.Any() || deletedFolders.Any() || updatedFolders.Any())
        {
            _isFolderStructureChanged = true;
        }
    }

    private bool ShouldUpdateCalendar(CalendarListEntry calendarListEntry, AccountCalendar accountCalendar, string remotePrimaryCalendarId, string remoteBackgroundColor)
    {
        var remoteCalendarName = calendarListEntry.Summary;
        var remoteTimeZone = calendarListEntry.TimeZone;
        var remoteTextColor = ColorHelpers.GetReadableTextColorHex(remoteBackgroundColor);
        var remoteIsPrimary = string.Equals(calendarListEntry.Id, remotePrimaryCalendarId, StringComparison.OrdinalIgnoreCase);
        var remoteIsReadOnly = !string.Equals(calendarListEntry.AccessRole, "owner", StringComparison.OrdinalIgnoreCase)
                               && !string.Equals(calendarListEntry.AccessRole, "writer", StringComparison.OrdinalIgnoreCase);

        bool isNameChanged = !string.Equals(accountCalendar.Name, remoteCalendarName, StringComparison.OrdinalIgnoreCase);
        bool isTimeZoneChanged = !string.Equals(accountCalendar.TimeZone, remoteTimeZone, StringComparison.OrdinalIgnoreCase);
        bool isBackgroundColorChanged = !string.Equals(accountCalendar.BackgroundColorHex, remoteBackgroundColor, StringComparison.OrdinalIgnoreCase);
        bool isTextColorChanged = !string.Equals(accountCalendar.TextColorHex, remoteTextColor, StringComparison.OrdinalIgnoreCase);
        bool isPrimaryChanged = accountCalendar.IsPrimary != remoteIsPrimary;
        bool isReadOnlyChanged = accountCalendar.IsReadOnly != remoteIsReadOnly;

        return isNameChanged || isTimeZoneChanged || isBackgroundColorChanged || isTextColorChanged || isPrimaryChanged || isReadOnlyChanged;
    }

    private static string GetRemoteGmailCalendarBackgroundColor(CalendarListEntry calendarListEntry)
        => string.IsNullOrWhiteSpace(calendarListEntry?.BackgroundColor) ? null : calendarListEntry.BackgroundColor;

    private static string ResolveSynchronizedCalendarBackgroundColor(
        string remoteBackgroundColor,
        AccountCalendar accountCalendar,
        ISet<string> usedCalendarColors)
        => ColorHelpers.ResolveDistinctCalendarColor(remoteBackgroundColor, accountCalendar, usedCalendarColors);

    private string GetPrimaryCalendarId(IList<CalendarListEntry> remoteCalendars)
    {
        if (remoteCalendars == null || remoteCalendars.Count == 0)
            return string.Empty;

        var explicitPrimary = remoteCalendars.FirstOrDefault(c => c.Primary.GetValueOrDefault());
        if (explicitPrimary != null)
            return explicitPrimary.Id;

        var byPrimaryKeyword = remoteCalendars.FirstOrDefault(c => string.Equals(c.Id, "primary", StringComparison.OrdinalIgnoreCase));
        if (byPrimaryKeyword != null)
            return byPrimaryKeyword.Id;

        var byAccountAddress = remoteCalendars.FirstOrDefault(c => string.Equals(c.Id, Account.Address, StringComparison.OrdinalIgnoreCase));
        if (byAccountAddress != null)
            return byAccountAddress.Id;

        return remoteCalendars.First().Id;
    }

    private bool ShouldUpdateFolder(Label remoteFolder, MailItemFolder existingLocalFolder)
    {
        var remoteFolderName = GoogleIntegratorExtensions.GetFolderName(remoteFolder.Name);
        var localFolderName = existingLocalFolder.FolderName ?? string.Empty;

        bool isNameChanged = !localFolderName.Equals(remoteFolderName, StringComparison.Ordinal);
        bool isColorChanged = existingLocalFolder.BackgroundColorHex != remoteFolder.Color?.BackgroundColor ||
                existingLocalFolder.TextColorHex != remoteFolder.Color?.TextColor;

        return isNameChanged || isColorChanged;
    }

    /// <summary>
    /// Returns a single get request to retrieve the message with the given id.
    /// Includes MIME part headers when calendar access is enabled so nested invitations are detected.
    /// </summary>
    /// <param name="messageId">Message to download.</param>
    /// <returns>Get request for message metadata and, when needed, MIME structure.</returns>
    private UsersResource.MessagesResource.GetRequest CreateSingleMessageGet(string messageId)
    {
        var singleRequest = _gmailService.Users.Messages.Get("me", messageId);

        // The part tree (no body data) gives the attachment flag and, with provider calendar, the invitation type.
        // Deeper parts come in full so unusually nested files and invitations are still found.
        singleRequest.Format = UsersResource.MessagesResource.GetRequest.FormatEnum.Full;
        singleRequest.Fields = "id,threadId,labelIds,snippet,historyId,internalDate,sizeEstimate,payload(mimeType,headers,filename,parts(mimeType,headers,filename,parts(mimeType,headers,filename,parts(mimeType,headers,filename,parts))))";

        return singleRequest;
    }

    /// <summary>
    /// Returns a single get request to retrieve the message with Raw format (includes MIME).
    /// Used during delta sync to download full message content.
    /// </summary>
    /// <param name="messageId">Message to download.</param>
    /// <returns>Get request for message with Raw format.</returns>
    private UsersResource.MessagesResource.GetRequest CreateSingleMessageGetRaw(string messageId)
    {
        var singleRequest = _gmailService.Users.Messages.Get("me", messageId);

        // Use Raw format to get full MIME content
        singleRequest.Format = UsersResource.MessagesResource.GetRequest.FormatEnum.Raw;

        return singleRequest;
    }

    /// <summary>
    /// Processes the delta changes for the given history changes.
    /// Message downloads are not handled here since it's better to batch them.
    /// </summary>
    /// <param name="listHistoryResponse">List of history changes.</param>
    private async Task ProcessHistoryChangesAsync(ListHistoryResponse listHistoryResponse)
    {
        _logger.Debug("Processing delta change {HistoryId} for {Name}", listHistoryResponse.HistoryId.GetValueOrDefault(), Account.Name);

        var pendingStateUpdates = new List<MailCopyStateUpdate>();
        var pendingAssignmentCreates = new Dictionary<string, MailFolderAssignmentUpdate>(StringComparer.Ordinal);
        var pendingAssignmentDeletes = new Dictionary<string, MailFolderAssignmentUpdate>(StringComparer.Ordinal);
        var deletedMessageIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var history in listHistoryResponse.History)
        {
            // Handle label additions.
            if (history.LabelsAdded is not null)
            {
                foreach (var addedLabel in history.LabelsAdded)
                {
                    await HandleLabelAssignmentAsync(addedLabel, pendingStateUpdates, pendingAssignmentCreates, pendingAssignmentDeletes).ConfigureAwait(false);
                }
            }

            // Handle label removals.
            if (history.LabelsRemoved is not null)
            {
                foreach (var removedLabel in history.LabelsRemoved)
                {
                    await HandleLabelRemovalAsync(removedLabel, pendingStateUpdates, pendingAssignmentCreates, pendingAssignmentDeletes).ConfigureAwait(false);
                }
            }

            // Handle removed messages.
            if (history.MessagesDeleted is not null)
            {
                foreach (var deletedMessage in history.MessagesDeleted)
                {
                    var messageId = deletedMessage.Message.Id;

                    _logger.Debug("Processing message deletion for {MessageId}", messageId);

                    deletedMessageIds.Add(messageId);
                }
            }
        }

        if (pendingStateUpdates.Count > 0)
        {
            await _gmailChangeProcessor.ApplyMailStateUpdatesAsync(pendingStateUpdates).ConfigureAwait(false);
        }

        if (pendingAssignmentCreates.Count > 0)
        {
            await _gmailChangeProcessor.CreateAssignmentsAsync(Account.Id, pendingAssignmentCreates.Values.ToList()).ConfigureAwait(false);
        }

        if (pendingAssignmentDeletes.Count > 0)
        {
            await _gmailChangeProcessor.DeleteAssignmentsAsync(Account.Id, pendingAssignmentDeletes.Values.ToList()).ConfigureAwait(false);
        }

        if (deletedMessageIds.Count > 0)
        {
            await _gmailChangeProcessor.DeleteMailsAsync(Account.Id, deletedMessageIds).ConfigureAwait(false);
        }
    }

    private static string GetAssignmentChangeKey(string messageId, string labelId)
        => $"{messageId}\u001f{labelId}";

    private static void QueueAssignmentChange(
        Dictionary<string, MailFolderAssignmentUpdate> creates,
        Dictionary<string, MailFolderAssignmentUpdate> deletes,
        MailFolderAssignmentUpdate assignment,
        bool shouldCreate)
    {
        if (assignment == null ||
            string.IsNullOrWhiteSpace(assignment.MailCopyId) ||
            string.IsNullOrWhiteSpace(assignment.RemoteFolderId))
        {
            return;
        }

        var key = GetAssignmentChangeKey(assignment.MailCopyId, assignment.RemoteFolderId);

        if (shouldCreate)
        {
            deletes.Remove(key);
            creates[key] = assignment;
        }
        else
        {
            creates.Remove(key);
            deletes[key] = assignment;
        }
    }

    private async Task HandleArchiveAssignmentAsync(
        string archivedMessageId,
        Dictionary<string, MailFolderAssignmentUpdate> pendingAssignmentCreates,
        Dictionary<string, MailFolderAssignmentUpdate> pendingAssignmentDeletes)
    {
        if (!archiveFolderId.HasValue)
            return;

        // Ignore if the message is already in the archive.
        bool archived = await _gmailChangeProcessor.IsMailExistsInFolderAsync(archivedMessageId, archiveFolderId.Value).ConfigureAwait(false);

        if (archived) return;

        _logger.Debug("Processing archive assignment for message {Id}", archivedMessageId);
        QueueAssignmentChange(
            pendingAssignmentCreates,
            pendingAssignmentDeletes,
            new MailFolderAssignmentUpdate(archivedMessageId, ServiceConstants.ARCHIVE_LABEL_ID),
            shouldCreate: true);
    }

    private async Task HandleUnarchiveAssignmentAsync(
        string unarchivedMessageId,
        Dictionary<string, MailFolderAssignmentUpdate> pendingAssignmentCreates,
        Dictionary<string, MailFolderAssignmentUpdate> pendingAssignmentDeletes)
    {
        if (!archiveFolderId.HasValue)
            return;

        // Ignore if the message is not in the archive.
        bool archived = await _gmailChangeProcessor.IsMailExistsInFolderAsync(unarchivedMessageId, archiveFolderId.Value).ConfigureAwait(false);
        if (!archived) return;

        _logger.Debug("Processing un-archive assignment for message {Id}", unarchivedMessageId);
        QueueAssignmentChange(
            pendingAssignmentCreates,
            pendingAssignmentDeletes,
            new MailFolderAssignmentUpdate(unarchivedMessageId, ServiceConstants.ARCHIVE_LABEL_ID),
            shouldCreate: false);
    }

    private async Task HandleLabelAssignmentAsync(
        HistoryLabelAdded addedLabel,
        List<MailCopyStateUpdate> pendingStateUpdates,
        Dictionary<string, MailFolderAssignmentUpdate> pendingAssignmentCreates,
        Dictionary<string, MailFolderAssignmentUpdate> pendingAssignmentDeletes)
    {
        var messageId = addedLabel.Message.Id;

        _logger.Debug("Processing label assignment for message {MessageId}", messageId);

        foreach (var labelId in addedLabel.LabelIds)
        {
            // ARCHIVE is a virtual folder - handle it separately
            if (labelId == ServiceConstants.ARCHIVE_LABEL_ID)
            {
                await HandleArchiveAssignmentAsync(messageId, pendingAssignmentCreates, pendingAssignmentDeletes).ConfigureAwait(false);
                continue;
            }

            // When UNREAD label is added mark the message as un-read.
            if (labelId == ServiceConstants.UNREAD_LABEL_ID)
                pendingStateUpdates.Add(new MailCopyStateUpdate(messageId, IsRead: false));

            // When STARRED label is added mark the message as flagged.
            if (labelId == ServiceConstants.STARRED_LABEL_ID)
                pendingStateUpdates.Add(new MailCopyStateUpdate(messageId, IsFlagged: true));

            QueueAssignmentChange(
                pendingAssignmentCreates,
                pendingAssignmentDeletes,
                new MailFolderAssignmentUpdate(messageId, labelId),
                shouldCreate: true);
        }
    }

    private async Task HandleLabelRemovalAsync(
        HistoryLabelRemoved removedLabel,
        List<MailCopyStateUpdate> pendingStateUpdates,
        Dictionary<string, MailFolderAssignmentUpdate> pendingAssignmentCreates,
        Dictionary<string, MailFolderAssignmentUpdate> pendingAssignmentDeletes)
    {
        var messageId = removedLabel.Message.Id;

        _logger.Debug("Processing label removed for message {MessageId}", messageId);

        foreach (var labelId in removedLabel.LabelIds)
        {
            // ARCHIVE is a virtual folder - handle it separately
            if (labelId == ServiceConstants.ARCHIVE_LABEL_ID)
            {
                await HandleUnarchiveAssignmentAsync(messageId, pendingAssignmentCreates, pendingAssignmentDeletes).ConfigureAwait(false);
                continue;
            }

            // When UNREAD label is removed mark the message as read.
            if (labelId == ServiceConstants.UNREAD_LABEL_ID)
                pendingStateUpdates.Add(new MailCopyStateUpdate(messageId, IsRead: true));

            // When STARRED label is removed mark the message as un-flagged.
            if (labelId == ServiceConstants.STARRED_LABEL_ID)
                pendingStateUpdates.Add(new MailCopyStateUpdate(messageId, IsFlagged: false));

            QueueAssignmentChange(
                pendingAssignmentCreates,
                pendingAssignmentDeletes,
                new MailFolderAssignmentUpdate(messageId, labelId),
                shouldCreate: false);
        }
    }

    /// <summary>
    /// Prepares Gmail Draft object from Google SDK.
    /// If provided, ThreadId ties the draft to a thread. Used when replying messages.
    /// If provided, DraftId updates the draft instead of creating a new one.
    /// </summary>
    /// <param name="mimeMessage">MailKit MimeMessage to include as raw message into Gmail request.</param>
    /// <param name="messageThreadId">ThreadId that this draft should be tied to.</param>
    /// <param name="messageDraftId">Existing DraftId from Gmail to update existing draft.</param>
    /// <returns></returns>
    private Draft PrepareGmailDraft(MimeMessage mimeMessage, string messageThreadId = "", string messageDraftId = "")
    {
        mimeMessage.Prepare(EncodingConstraint.None);

        var mimeString = mimeMessage.ToString();
        var base64UrlEncodedMime = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(mimeString));

        var nativeMessage = new Message()
        {
            Raw = base64UrlEncodedMime,
        };

        if (!string.IsNullOrEmpty(messageThreadId))
            nativeMessage.ThreadId = messageThreadId;

        var draft = new Draft()
        {
            Message = nativeMessage,
            Id = messageDraftId
        };

        return draft;
    }

    #region Mail Integrations

    /// <summary>
    /// Gmail's batchModify and batchDelete accept at most 1000 message ids per call.
    /// </summary>
    private const int MaximumGmailBatchMessageIdCount = 1000;

    /// <summary>
    /// Archive is a virtual Wino folder for Gmail ("not in INBOX"). Its RemoteFolderId is not a Gmail label.
    /// </summary>
    private static bool IsGmailArchiveFolder(IMailItemFolder folder)
        => folder?.SpecialFolderType == SpecialFolderType.Archive || folder?.RemoteFolderId == ServiceConstants.ARCHIVE_LABEL_ID;

    /// <summary>
    /// True when the id can be sent to Gmail in addLabelIds/removeLabelIds.
    /// </summary>
    private static bool IsGmailLabelId(string labelId)
        => !string.IsNullOrWhiteSpace(labelId) && labelId != ServiceConstants.ARCHIVE_LABEL_ID;

    /// <summary>
    /// Builds Gmail batchModify/batchDelete bundles for mail requests. Items without a Gmail message id
    /// (local-only drafts, empty ids) are left out, and when no id remains no network call is made:
    /// the request completes as a no-op and the next synchronization reconciles local state.
    /// </summary>
    private List<IRequestBundle<IGoogleApiRequest>> CreateMessageIdBatchBundles<TRequest>(
        BatchCollection<TRequest> request,
        Func<List<string>, IGoogleApiRequest> createNetworkCall)
        where TRequest : MailRequestBase, IUIChangeRequest
    {
        var messageIds = request
            .Where(item => item?.Item != null && !item.Item.IsLocalDraft && !string.IsNullOrWhiteSpace(item.Item.Id))
            .Select(item => item.Item.Id)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (messageIds.Count == 0)
        {
            _logger.Debug("Skipping Gmail {Operation} for {Name}: none of the {Count} items has a Gmail message id.",
                typeof(TRequest).Name, Account.Name, request.Count);
            return [];
        }

        var bundles = new List<IRequestBundle<IGoogleApiRequest>>();

        foreach (var chunk in messageIds.Chunk(MaximumGmailBatchMessageIdCount))
        {
            bundles.Add(new HttpRequestBundle<IGoogleApiRequest>(createNetworkCall(new List<string>(chunk)), request));
        }

        return bundles;
    }

    private List<IRequestBundle<IGoogleApiRequest>> CreateBatchModifyBundles<TRequest>(
        BatchCollection<TRequest> request,
        List<string> addLabelIds,
        List<string> removeLabelIds)
        where TRequest : MailRequestBase, IUIChangeRequest
    {
        var labelsToAdd = addLabelIds?.Where(IsGmailLabelId).Distinct(StringComparer.Ordinal).ToList() ?? new List<string>();
        var labelsToRemove = removeLabelIds?.Where(IsGmailLabelId).Distinct(StringComparer.Ordinal).ToList() ?? new List<string>();

        // Nothing to change on Gmail's side.
        if (labelsToAdd.Count == 0 && labelsToRemove.Count == 0)
            return [];

        return CreateMessageIdBatchBundles(request, ids => _gmailService.Users.Messages.BatchModify(new BatchModifyMessagesRequest
        {
            Ids = ids,
            AddLabelIds = labelsToAdd.Count == 0 ? null : labelsToAdd,
            RemoveLabelIds = labelsToRemove.Count == 0 ? null : labelsToRemove
        }, "me"));
    }

    public override List<IRequestBundle<IGoogleApiRequest>> Move(BatchMoveRequest request)
    {
        if (request.Count == 0)
            return [];

        var toFolder = request[0].ToFolder;
        var fromFolder = request[0].FromFolder;

        // Sent label can't be removed from mails for Gmail.
        // They are automatically assigned by Gmail.
        // When you delete sent mail from gmail web portal, it's moved to Trash
        // but still has Sent label. It's just hidden from the user.
        // Proper assignments will be done later on CreateAssignment call to mimic this behavior.

        var addLabelIds = new List<string>();
        var removeLabelIds = new List<string>();

        if (IsGmailArchiveFolder(toFolder))
        {
            // Archive is virtual: there is no ARCHIVE label to add. Moving into it is archiving,
            // which for Gmail means dropping INBOX (as Archive does) and the source label, so the
            // message ends up "in:archive" and MapArchivedMailsAsync assigns it to the Archive folder.
            if (IsGmailArchiveFolder(fromFolder))
                return [];

            removeLabelIds.Add(ServiceConstants.INBOX_LABEL_ID);

            if (fromFolder?.SpecialFolderType != SpecialFolderType.Sent)
                removeLabelIds.Add(fromFolder?.RemoteFolderId);
        }
        else
        {
            addLabelIds.Add(toFolder?.RemoteFolderId);

            // Archived item is being moved to different folder.
            // We can't remove ARCHIVE label because it's a virtual folder and does not exist in Gmail.
            // We just add the target label and Gmail will handle the rest.
            // Only remove the source label if it is not the Sent folder.
            if (!IsGmailArchiveFolder(fromFolder) && fromFolder?.SpecialFolderType != SpecialFolderType.Sent)
                removeLabelIds.Add(fromFolder?.RemoteFolderId);
        }

        return CreateBatchModifyBundles(request, addLabelIds, removeLabelIds);
    }

    public override List<IRequestBundle<IGoogleApiRequest>> ChangeFlag(BatchChangeFlagRequest request)
    {
        if (request.Count == 0)
            return [];

        var labelIds = new List<string> { ServiceConstants.STARRED_LABEL_ID };

        return request[0].IsFlagged
            ? CreateBatchModifyBundles(request, labelIds, null)
            : CreateBatchModifyBundles(request, null, labelIds);
    }

    public override List<IRequestBundle<IGoogleApiRequest>> ChangeJunkState(BatchChangeJunkStateRequest request)
    {
        if (request.Count == 0)
            return [];

        var spam = new List<string> { ServiceConstants.SPAM_LABEL_ID };
        var inbox = new List<string> { ServiceConstants.INBOX_LABEL_ID };

        return request[0].IsJunk
            ? CreateBatchModifyBundles(request, spam, inbox)
            : CreateBatchModifyBundles(request, inbox, spam);
    }

    public override List<IRequestBundle<IGoogleApiRequest>> MarkRead(BatchMarkReadRequest request)
    {
        if (request.Count == 0)
            return [];

        var labelIds = new List<string> { ServiceConstants.UNREAD_LABEL_ID };

        return request[0].IsRead
            ? CreateBatchModifyBundles(request, null, labelIds)
            : CreateBatchModifyBundles(request, labelIds, null);
    }

    public override List<IRequestBundle<IGoogleApiRequest>> Delete(BatchDeleteRequest request)
        => CreateMessageIdBatchBundles(request, ids => _gmailService.Users.Messages.BatchDelete(new BatchDeleteMessagesRequest
        {
            Ids = ids
        }, "me"));

    public override List<IRequestBundle<IGoogleApiRequest>> CreateDraft(CreateDraftRequest singleRequest)
    {
        Draft draft = null;

        // It's new mail. Not a reply
        if (singleRequest.DraftPreperationRequest.ReferenceMailCopy == null)
            draft = PrepareGmailDraft(singleRequest.DraftPreperationRequest.CreatedLocalDraftMimeMessage);
        else
            draft = PrepareGmailDraft(singleRequest.DraftPreperationRequest.CreatedLocalDraftMimeMessage,
                singleRequest.DraftPreperationRequest.ReferenceMailCopy.ThreadId,
                singleRequest.DraftPreperationRequest.ReferenceMailCopy.DraftId);

        var networkCall = _gmailService.Users.Drafts.Create(draft, "me");

        return [new HttpRequestBundle<IGoogleApiRequest>(networkCall, singleRequest, singleRequest)];
    }

    public override List<IRequestBundle<IGoogleApiRequest>> Archive(BatchArchiveRequest request)
    {
        if (request.Count == 0)
            return [];

        var inbox = new List<string> { ServiceConstants.INBOX_LABEL_ID };

        return request[0].IsArchiving
            ? CreateBatchModifyBundles(request, null, inbox)
            : CreateBatchModifyBundles(request, inbox, null);
    }

    public override List<IRequestBundle<IGoogleApiRequest>> SendDraft(SendDraftRequest singleDraftRequest)
    {

        var message = new Message();

        if (!string.IsNullOrEmpty(singleDraftRequest.Item.ThreadId))
        {
            message.ThreadId = singleDraftRequest.Item.ThreadId;
        }

        // Local draft mapping header must never leak to recipients.
        singleDraftRequest.Request.Mime.Headers.Remove(Wino.Core.Domain.Constants.WinoLocalDraftHeader);
        singleDraftRequest.Request.Mime.Headers.Remove(Wino.Core.Domain.Constants.LegacyWinoLocalDraftHeader);

        singleDraftRequest.Request.Mime.Prepare(EncodingConstraint.None);

        var mimeString = singleDraftRequest.Request.Mime.ToString();
        var base64UrlEncodedMime = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(mimeString));
        message.Raw = base64UrlEncodedMime;

        var draft = new Draft()
        {
            Id = singleDraftRequest.Request.MailItem.DraftId,
            Message = message
        };

        var networkCall = _gmailService.Users.Drafts.Send(draft, "me");

        return [new HttpRequestBundle<IGoogleApiRequest>(networkCall, singleDraftRequest, singleDraftRequest)];
    }

    // users.messages.send takes the raw message as it is, so the multipart/report structure reaches the recipient intact.
    public override List<IRequestBundle<IGoogleApiRequest>> SendReadReceipt(SendReadReceiptRequest request)
    {
        request.Receipt.Prepare(EncodingConstraint.None);

        var message = new Message
        {
            Raw = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(request.Receipt.ToString()))
        };

        if (!string.IsNullOrEmpty(request.Item.ThreadId))
            message.ThreadId = request.Item.ThreadId;

        var networkCall = _gmailService.Users.Messages.Send(message, "me");

        return [new HttpRequestBundle<IGoogleApiRequest>(networkCall, request, request)];
    }

    public override List<IRequestBundle<IGoogleApiRequest>> SendUnsubscribeMail(SendUnsubscribeMailRequest request)
    {
        request.Message.Prepare(EncodingConstraint.None);

        var networkCall = _gmailService.Users.Messages.Send(
            new Message { Raw = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(request.Message.ToString())) }, "me");

        return [new HttpRequestBundle<IGoogleApiRequest>(networkCall, request, request)];
    }

    public override async Task<List<MailCopy>> OnlineSearchAsync(RemoteMailSearchCriteria criteria, List<IMailItemFolder> folders, CancellationToken cancellationToken = default)
    {
        var queryText = BuildOnlineSearchQuery(criteria);
        if (string.IsNullOrWhiteSpace(queryText))
            return [];

        var distinctFolders = folders?
            .Where(folder => folder != null)
            .GroupBy(folder => folder.Id)
            .Select(group => group.First())
            .ToList();

        var messageIds = new HashSet<string>(StringComparer.Ordinal);

        async Task CollectMessageIdsAsync(UsersResource.MessagesResource.ListRequest request)
        {
            string pageToken = null;

            do
            {
                if (!string.IsNullOrEmpty(pageToken))
                {
                    request.PageToken = pageToken;
                }

                var response = await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                if (response.Messages == null || response.Messages.Count == 0) break;

                foreach (var message in response.Messages)
                {
                    if (!string.IsNullOrEmpty(message.Id))
                    {
                        messageIds.Add(message.Id);
                    }
                }

                pageToken = response.NextPageToken;
            } while (!string.IsNullOrEmpty(pageToken));
        }

        bool hasScopedQuery = queryText.StartsWith("label:", StringComparison.OrdinalIgnoreCase) ||
                              queryText.StartsWith("in:", StringComparison.OrdinalIgnoreCase);

        if (hasScopedQuery || distinctFolders?.Count == 0)
        {
            var request = _gmailService.Users.Messages.List("me");
            request.Q = queryText;
            request.MaxResults = 500;

            await CollectMessageIdsAsync(request).ConfigureAwait(false);
        }
        else
        {
            foreach (var folder in distinctFolders)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var request = _gmailService.Users.Messages.List("me");
                request.MaxResults = 500;

                if (IsGmailArchiveFolder(folder))
                {
                    // Gmail archive is virtual. Query via search operator instead of label id.
                    request.Q = $"in:archive {queryText}".Trim();
                }
                else
                {
                    request.Q = queryText;
                    request.LabelIds = new List<string> { folder.RemoteFolderId };
                }

                await CollectMessageIdsAsync(request).ConfigureAwait(false);
            }
        }

        if (messageIds.Count == 0)
            return [];

        var messageIdList = messageIds.ToList();

        // Do not download messages that already exist locally.
        var existingMessageIds = await _gmailChangeProcessor.AreMailsExistsAsync(messageIdList).ConfigureAwait(false);
        var messagesToDownload = messageIdList.Except(existingMessageIds, StringComparer.Ordinal);

        // Download missing messages in batch with metadata only.
        await DownloadMessagesInBatchAsync(messagesToDownload, cancellationToken).ConfigureAwait(false);

        // Get results from database and return.
        return await _gmailChangeProcessor.GetMailCopiesAsync(messageIdList).ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads multiple messages in batches with metadata only (no MIME) and creates mail packages.
    /// Uses Gmail batch API to download up to MaximumAllowedBatchRequestSize messages per request.
    /// Used for initial sync where MIME is not needed.
    /// </summary>
    /// <param name="messageIds">List of Gmail message IDs to download</param>
    /// <param name="cancellationToken">Cancellation token</param>
    private async Task DownloadMessagesInBatchAsync(IEnumerable<string> messageIds, CancellationToken cancellationToken = default)
    {
        await DownloadMessagesInBatchAsync(
            messageIds,
            downloadRawMime: false,
            suppressMatchingLocalFilters: false,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads multiple messages in batches with optional MIME content and creates mail packages.
    /// Uses Gmail batch API to download up to MaximumAllowedBatchRequestSize messages per request.
    /// </summary>
    /// <param name="messageIds">List of Gmail message IDs to download</param>
    /// <param name="downloadRawMime">True to download Raw format with MIME, false for Metadata only</param>
    /// <param name="cancellationToken">Cancellation token</param>
    private async Task DownloadMessagesInBatchAsync(
        IEnumerable<string> messageIds,
        bool downloadRawMime,
        bool suppressMatchingLocalFilters = false,
        CancellationToken cancellationToken = default)
    {
        var messageIdList = messageIds.ToList();
        if (messageIdList.Count == 0) return;

        // Split into batches based on MaximumAllowedBatchRequestSize
        var batches = messageIdList.Batch((int)MaximumAllowedBatchRequestSize);

        foreach (var batch in batches)
        {
            var downloadedMessages = new List<Message>();
            var missingMessageIds = new List<string>();
            var failures = new List<Exception>();
            var pendingMessageIds = batch.ToList();

            for (var attempt = 0; ; attempt++)
            {
                var batchRequest = new GoogleBatchRequest(_gmailService);
                var throttledMessageIds = new List<string>();
                var throttledErrors = new List<Exception>();
                TimeSpan? retryAfter = null;

                foreach (var messageId in pendingMessageIds)
                {
                    var request = downloadRawMime ? CreateSingleMessageGetRaw(messageId) : CreateSingleMessageGet(messageId);

                    batchRequest.Queue<Message>(request, (message, error, index, httpMessage) =>
                    {
                        if (error != null)
                        {
                            var failure = new InvalidOperationException($"Gmail message {messageId} download failed ({error.Code}): {error.Message}");

                            if (error.Code == 404)
                                missingMessageIds.Add(messageId);
                            else if (IsGmailThrottlingError(error.Code, error.Errors?.Select(detail => detail?.Reason), error.Message))
                            {
                                throttledMessageIds.Add(messageId);
                                throttledErrors.Add(failure);

                                var serverDelay = GetRetryAfter(httpMessage);
                                if (serverDelay.HasValue && (!retryAfter.HasValue || serverDelay > retryAfter))
                                    retryAfter = serverDelay;
                            }
                            else
                                failures.Add(failure);
                        }
                        else if (message != null)
                            downloadedMessages.Add(message);
                        else
                            failures.Add(new InvalidOperationException($"Gmail returned an empty response for message {messageId}."));
                    });
                }

                try
                {
                    await batchRequest.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (GoogleApiException ex) when (attempt < MaximumGmailDownloadRetryCount
                                                    && IsGmailThrottlingError((int)ex.HttpStatusCode, ex.Error?.Errors?.Select(detail => detail?.Reason), ex.Message))
                {
                    // The whole batch call was throttled before any part was processed; retry all pending ids.
                    throttledMessageIds = pendingMessageIds;
                    throttledErrors = [ex];
                }

                cancellationToken.ThrowIfCancellationRequested();

                if (failures.Count > 0)
                    throw new AggregateException("Gmail batch download failed; the history cursor was not advanced.", failures);

                if (throttledMessageIds.Count == 0)
                    break;

                if (attempt >= MaximumGmailDownloadRetryCount)
                    throw new AggregateException("Gmail batch download was throttled after retries; the history cursor was not advanced.", throttledErrors);

                var delay = GetGmailRetryDelay(attempt, retryAfter);

                _logger.Warning("Gmail throttled {Count} message downloads for {Name}. Retrying in {Delay} (attempt {Attempt}/{MaxAttempts}).",
                    throttledMessageIds.Count, Account.Name, delay, attempt + 1, MaximumGmailDownloadRetryCount);

                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                pendingMessageIds = throttledMessageIds;
            }

            if (missingMessageIds.Count > 0)
                await _gmailChangeProcessor.DeleteMailsAsync(Account.Id, missingMessageIds).ConfigureAwait(false);

            // Process all downloaded messages
            var pendingPackages = new List<NewMailItemPackage>();

            foreach (var gmailMessage in downloadedMessages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    // Create mail packages from metadata/raw.
                    // If Gmail response is Raw format, CreateNewMailPackagesAsync will parse MIME and
                    // include it in package(s) so it can be saved to disk.
                    var packages = await CreateNewMailPackagesAsync(gmailMessage, null, cancellationToken).ConfigureAwait(false);

                    if (packages != null)
                    {
                        var shouldSuppressUiChange = false;
                        if (suppressMatchingLocalFilters && _mailFilterExecutor != null)
                        {
                            foreach (var package in packages)
                            {
                                if (await _mailFilterExecutor
                                    .ShouldSuppressNewMessageAsync(
                                        Account.Id,
                                        package.AssignedRemoteFolderId,
                                        package.Copy,
                                        cancellationToken)
                                    .ConfigureAwait(false))
                                {
                                    shouldSuppressUiChange = true;
                                    break;
                                }
                            }
                        }

                        foreach (var package in packages)
                        {
                            pendingPackages.Add(shouldSuppressUiChange
                                ? package with { SuppressUiChange = true }
                                : package);
                        }
                    }

                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Failed to process downloaded message {MessageId}", gmailMessage.Id);
                    throw;
                }
            }

            if (pendingPackages.Count > 0)
            {
                await _gmailChangeProcessor.CreateMailsAsync(Account.Id, pendingPackages).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Retries for throttled batch downloads. With exponential backoff (4, 8, 16, 32 s) this spans
    /// Gmail's per-minute per-user quota window.
    /// </summary>
    private const int MaximumGmailDownloadRetryCount = 4;

    private static readonly TimeSpan MaximumGmailRetryDelay = TimeSpan.FromSeconds(60);

    /// <summary>
    /// 429, 503 and the 403 rate-limit/quota variants are transient and worth retrying after a delay.
    /// </summary>
    internal static bool IsGmailThrottlingError(int statusCode, IEnumerable<string> reasons, string message)
    {
        if (statusCode is 429 or 503)
            return true;

        if (statusCode != 403)
            return false;

        if (reasons != null && reasons.Any(reason =>
                string.Equals(reason, "rateLimitExceeded", StringComparison.OrdinalIgnoreCase)
                || string.Equals(reason, "userRateLimitExceeded", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return message != null
               && (message.Contains("Quota exceeded", StringComparison.OrdinalIgnoreCase)
                   || message.Contains("Rate Limit Exceeded", StringComparison.OrdinalIgnoreCase));
    }

    private static TimeSpan? GetRetryAfter(HttpResponseMessage response)
    {
        var retryAfter = response?.Headers?.RetryAfter;
        if (retryAfter == null)
            return null;

        if (retryAfter.Delta.HasValue)
            return retryAfter.Delta.Value;

        if (retryAfter.Date.HasValue)
        {
            var delay = retryAfter.Date.Value - DateTimeOffset.UtcNow;
            return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
        }

        return null;
    }

    private static TimeSpan GetGmailRetryDelay(int attempt, TimeSpan? retryAfter)
    {
        var backoff = TimeSpan.FromSeconds(4 * Math.Pow(2, attempt))
                      + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 1000));

        var delay = retryAfter.HasValue && retryAfter.Value > backoff ? retryAfter.Value : backoff;
        return delay > MaximumGmailRetryDelay ? MaximumGmailRetryDelay : delay;
    }

    /// <summary>
    /// Downloads a single message by ID with metadata only (no MIME) and creates mail packages.
    /// </summary>
    /// <param name="messageId">Gmail message ID to download</param>
    /// <param name="cancellationToken">Cancellation token</param>
    private async Task DownloadSingleMessageMetadataAsync(string messageId, CancellationToken cancellationToken = default)
    {
        var request = CreateSingleMessageGet(messageId);
        var gmailMessage = await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);

        if (gmailMessage == null)
        {
            _logger.Warning("Failed to download message metadata for {MessageId}", messageId);
            return;
        }

        // Create mail packages from metadata
        var packages = await CreateNewMailPackagesAsync(gmailMessage, null, cancellationToken).ConfigureAwait(false);

        if (packages != null && packages.Count > 0)
        {
            await _gmailChangeProcessor.CreateMailsAsync(Account.Id, packages).ConfigureAwait(false);
        }

    }

    public async Task<SemanticMailContent> GetSemanticBodyAsync(
        MailBodyLocator locator,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(locator);

        var providerMessageId = locator.ProviderMessageId ?? locator.RemoteMessageId;
        var request = _gmailService.Users.Messages.Get("me", providerMessageId);
        request.Format = UsersResource.MessagesResource.GetRequest.FormatEnum.Full;
        request.Fields = "payload(headers,mimeType,filename,body(data,attachmentId),parts(headers,mimeType,filename,body(data,attachmentId),parts(headers,mimeType,filename,body(data,attachmentId),parts(headers,mimeType,filename,body(data,attachmentId),parts))))";

        var message = await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        var parts = new List<GmailMessagePart>();
        CollectSemanticTextParts(message?.Payload, parts);
        var selected = parts.FirstOrDefault(part => string.Equals(part.MimeType, "text/plain", StringComparison.OrdinalIgnoreCase))
            ?? parts.FirstOrDefault(part => string.Equals(part.MimeType, "text/html", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Gmail message contains no indexable text body part.");

        var data = selected.Body?.Data;
        if (string.IsNullOrWhiteSpace(data) && !string.IsNullOrWhiteSpace(selected.Body?.AttachmentId))
        {
            var body = await _gmailService.Users.Messages.Attachments
                .Get("me", providerMessageId, selected.Body.AttachmentId)
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);
            data = body?.Data;
        }

        if (string.IsNullOrWhiteSpace(data))
        {
            throw new InvalidOperationException("Gmail text body part contains no data.");
        }

        var format = string.Equals(selected.MimeType, "text/html", StringComparison.OrdinalIgnoreCase)
            ? MailBodyFormat.Html
            : MailBodyFormat.PlainText;
        return new SemanticMailContent(
            new MailBodyContent(format, Encoding.UTF8.GetString(Base64Url.DecodeFromChars(data))),
            ParseSemanticFrom(message?.Payload),
            ParseSemanticRecipients(message?.Payload, "To"),
            ParseSemanticRecipients(message?.Payload, "Cc"),
            ParseSemanticAttachments(message?.Payload));
    }

    /// <summary>
    /// The part tree of a Gmail message as the renderer's MIME shape, so the attachment flag follows the same rule as
    /// IMAP and the attachment index: inline images of the body are not files, nested files are.
    /// </summary>
    private static MimeShape ToMimeShape(GmailMessagePart part)
    {
        string? Header(string name)
            => part.Headers?.FirstOrDefault(header => name.Equals(header.Name, StringComparison.OrdinalIgnoreCase))?.Value;

        var mediaType = string.IsNullOrEmpty(part.MimeType) ? "application/octet-stream" : part.MimeType;
        ContentDisposition.TryParse(Header("Content-Disposition") ?? string.Empty, out var disposition);
        ContentType.TryParse(Header("Content-Type") ?? string.Empty, out var contentType);

        var children = part.Parts?.Where(static child => child != null).Select(ToMimeShape).ToList() ?? [];
        if (children.Count > 0 || mediaType.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase))
        {
            string? start = null;
            contentType?.Parameters.TryGetValue("start", out start);
            return new MimeShape(mediaType, disposition?.Disposition, null, null, children, start);
        }

        var fileName = !string.IsNullOrEmpty(part.Filename) ? part.Filename : disposition?.FileName ?? contentType?.Name;
        var contentId = Header("Content-ID") is { } id ? MailHeaderExtensions.StripAngleBrackets(id) : null;

        return new MimeShape(mediaType, disposition?.Disposition, fileName, contentId, []);
    }

    private static IReadOnlyList<SemanticMailAttachment> ParseSemanticAttachments(GmailMessagePart? root)
    {
        if (root is null)
            return [];
        var attachments = new List<SemanticMailAttachment>();
        var pending = new Stack<GmailMessagePart>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var part = pending.Pop();
            if (!string.IsNullOrWhiteSpace(part.Filename))
                attachments.Add(new SemanticMailAttachment(part.Filename, part.MimeType ?? string.Empty));
            if (part.Parts is null)
                continue;
            foreach (var child in part.Parts)
                pending.Push(child);
        }
        return attachments;
    }

    internal static string BuildOnlineSearchQuery(RemoteMailSearchCriteria criteria)
    {
        var terms = new List<string>();
        if (!string.IsNullOrWhiteSpace(criteria.Query)) terms.Add(criteria.Query.Trim());
        if (!string.IsNullOrWhiteSpace(criteria.Sender)) terms.Add($"from:({criteria.Sender.Trim()})");
        if (!string.IsNullOrWhiteSpace(criteria.Subject)) terms.Add($"subject:({criteria.Subject.Trim()})");

        // A yyyy/MM/dd date means midnight Pacific time to Gmail. Epoch seconds are exact.
        if (criteria.ReceivedAfterUtc is { } after) terms.Add($"after:{after.ToUnixTimeSeconds()}");
        if (criteria.ReceivedBeforeUtc is { } before) terms.Add($"before:{before.ToUnixTimeSeconds()}");
        if (criteria.HasAttachments) terms.Add("has:attachment");
        if (!string.IsNullOrWhiteSpace(criteria.AttachmentFileName)) terms.Add($"filename:({criteria.AttachmentFileName.Trim()})");
        if (criteria.ReadStatus == MailReadStatusFilter.Unread) terms.Add("is:unread");
        if (criteria.ReadStatus == MailReadStatusFilter.Read) terms.Add("is:read");
        if (criteria.IsFlagged) terms.Add("is:starred");
        return string.Join(' ', terms);
    }

    private static IReadOnlyList<global::Wino.Mail.Contracts.Content.MailAddress> ParseSemanticFrom(GmailMessagePart part)
    {
        var value = part?.Headers?.FirstOrDefault(x => string.Equals(x.Name, "From", StringComparison.OrdinalIgnoreCase))?.Value;
        return !string.IsNullOrWhiteSpace(value) && InternetAddressList.TryParse(value, out var addresses)
            ? addresses.Mailboxes.Select(x => new global::Wino.Mail.Contracts.Content.MailAddress(x.Address, x.Name)).ToArray()
            : [];
    }

    private static IReadOnlyList<string> ParseSemanticRecipients(GmailMessagePart part, string headerName)
    {
        var value = part?.Headers?.FirstOrDefault(x => string.Equals(x.Name, headerName, StringComparison.OrdinalIgnoreCase))?.Value;
        return !string.IsNullOrWhiteSpace(value) && InternetAddressList.TryParse(value, out var addresses)
            ? addresses.Mailboxes.Select(x => x.Address).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray()
            : [];
    }

    private static void CollectSemanticTextParts(GmailMessagePart part, ICollection<GmailMessagePart> parts)
    {
        if (part is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(part.Filename) &&
            (string.Equals(part.MimeType, "text/plain", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(part.MimeType, "text/html", StringComparison.OrdinalIgnoreCase)))
        {
            parts.Add(part);
        }

        if (part.Parts is null)
        {
            return;
        }

        foreach (var child in part.Parts)
        {
            CollectSemanticTextParts(child, parts);
        }
    }

    public override async Task DownloadMissingMimeMessageAsync(MailCopy mailItem,
                                                           ITransferProgress transferProgress = null,
                                                           CancellationToken cancellationToken = default)
    {
        try
        {
            var request = _gmailService.Users.Messages.Get("me", mailItem.Id);
            request.Format = UsersResource.MessagesResource.GetRequest.FormatEnum.Raw;

            var gmailMessage = await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            var mimeMessage = gmailMessage.GetGmailMimeMessage();

            if (mimeMessage == null)
            {
                _logger.Warning("Tried to download Gmail Raw Mime with {Id} id and server responded without a data.", mailItem.Id);
                return;
            }

            await _gmailChangeProcessor.SaveMimeFileAsync(mailItem.FileId, mimeMessage, Account.Id, mailItem.Id).ConfigureAwait(false);
        }
        catch (GoogleApiException ex) when (ex.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
        {
            _logger.Warning("Gmail message {MailId} not found (404) during MIME download. Deleting locally.", mailItem.Id);
            await _gmailChangeProcessor.DeleteMailAsync(Account.Id, mailItem.Id).ConfigureAwait(false);
            throw new SynchronizerEntityNotFoundException(ex.Message);
        }
    }

    public override async Task DownloadCalendarAttachmentAsync(
        Wino.Core.Domain.Entities.Calendar.CalendarItem calendarItem,
        Wino.Core.Domain.Entities.Calendar.CalendarAttachment attachment,
        string localFilePath,
        CancellationToken cancellationToken = default)
    {
        try
        {
            // Gmail calendar attachments are stored in Google Drive
            // RemoteAttachmentId contains either FileId or FileUrl
            // For simplicity, we'll try to download from the FileId/FileUrl

            if (string.IsNullOrEmpty(attachment.RemoteAttachmentId))
            {
                _logger.Error("RemoteAttachmentId is empty for attachment {AttachmentId}", attachment.Id);
                throw new InvalidOperationException("RemoteAttachmentId is required to download Gmail calendar attachment.");
            }

            // Gmail calendar attachments are links to Google Drive files
            // The attachment.RemoteAttachmentId is either a FileId or FileUrl
            // Since we can't directly download from Calendar API, this would require Drive API access
            // For now, throw NotSupportedException as Gmail attachments require additional Drive API setup

            _logger.Warning("Gmail calendar attachment download requires Google Drive API access. FileId/URL: {RemoteId}", attachment.RemoteAttachmentId);
            throw new NotSupportedException("Gmail calendar attachments are stored in Google Drive and require additional API configuration to download.");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error downloading Gmail calendar attachment {AttachmentId}", attachment.Id);
            throw;
        }
    }

    public override List<IRequestBundle<IGoogleApiRequest>> RenameFolder(RenameFolderRequest request)
    {
        var label = new Label()
        {
            Name = request.NewFolderName
        };

        var networkCall = _gmailService.Users.Labels.Update(label, "me", request.Folder.RemoteFolderId);

        return [new HttpRequestBundle<IGoogleApiRequest>(networkCall, request, request)];
    }

    public override List<IRequestBundle<IGoogleApiRequest>> EmptyFolder(EmptyFolderRequest request)
    {
        // Create batch delete request.

        var deleteRequests = request.MailsToDelete.Select(a => new DeleteRequest(a));

        return Delete(new BatchDeleteRequest(deleteRequests));
    }

    public override List<IRequestBundle<IGoogleApiRequest>> MarkFolderAsRead(MarkFolderAsReadRequest request)
        => MarkRead(new BatchMarkReadRequest(request.MailsToMarkRead.Select(a => new MarkReadRequest(a, true))));

    public override List<IRequestBundle<IGoogleApiRequest>> DeleteFolder(DeleteFolderRequest request)
    {
        var networkCall = _gmailService.Users.Labels.Delete("me", request.Folder.RemoteFolderId);
        return [new HttpRequestBundle<IGoogleApiRequest>(networkCall, request, request)];
    }

    public override List<IRequestBundle<IGoogleApiRequest>> CreateSubFolder(CreateSubFolderRequest request)
    {
        var parentLabelName = request.Folder.FolderName;

        try
        {
            var parentLabel = _gmailService.Users.Labels.Get("me", request.Folder.RemoteFolderId).Execute();
            if (!string.IsNullOrWhiteSpace(parentLabel?.Name))
            {
                parentLabelName = parentLabel.Name;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to resolve full parent label name for {FolderId}. Falling back to local folder name.", request.Folder.RemoteFolderId);
        }

        var label = new Label()
        {
            Name = $"{parentLabelName}/{request.NewFolderName}"
        };

        var networkCall = _gmailService.Users.Labels.Create(label, "me");
        return [new HttpRequestBundle<IGoogleApiRequest>(networkCall, request, request)];
    }

    /// <summary>
    /// Gmail nests labels by name ("Parent/Child") and renames nothing but the label it is given, so the label and each
    /// label below it are renamed one by one. If a call fails part-way, the labels renamed so far keep their new
    /// names and the others keep the old ones; the folder synchronization that follows shows that state.
    /// </summary>
    public override List<IRequestBundle<IGoogleApiRequest>> MoveFolder(MoveFolderRequest request)
    {
        IList<Label> labels;

        try
        {
            labels = _gmailService.Users.Labels.List("me").Execute().Labels ?? [];
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to read the Gmail labels; folder {FolderId} is not moved.", request.Folder.RemoteFolderId);
            return [];
        }

        var movedLabel = labels.FirstOrDefault(label => label.Id == request.Folder.RemoteFolderId);
        var parentLabel = request.NewParentFolder == null ? null : labels.FirstOrDefault(label => label.Id == request.NewParentFolder.RemoteFolderId);

        if (movedLabel?.Name == null || (request.NewParentFolder != null && parentLabel?.Name == null))
        {
            _logger.Warning("Gmail label {FolderId} or its new parent no longer exists; nothing is moved.", request.Folder.RemoteFolderId);
            return [];
        }

        var oldName = movedLabel.Name;
        var leafName = oldName[(oldName.LastIndexOf('/') + 1)..];
        var newName = parentLabel == null ? leafName : $"{parentLabel.Name}/{leafName}";

        var bundles = new List<IRequestBundle<IGoogleApiRequest>>
        {
            new HttpRequestBundle<IGoogleApiRequest>(_gmailService.Users.Labels.Update(RenamedLabel(movedLabel, newName), "me", movedLabel.Id), request, request)
        };

        var oldPrefix = oldName + "/";

        foreach (var childLabel in labels.Where(label => label.Name != null && label.Name.StartsWith(oldPrefix, StringComparison.Ordinal)))
        {
            var childName = $"{newName}/{childLabel.Name[oldPrefix.Length..]}";

            bundles.Add(new HttpRequestBundle<IGoogleApiRequest>(_gmailService.Users.Labels.Update(RenamedLabel(childLabel, childName), "me", childLabel.Id), request, request));
        }

        return bundles;
    }

    private static Label RenamedLabel(Label label, string name) => new()
    {
        Name = name,
        Color = label.Color,
        LabelListVisibility = label.LabelListVisibility,
        MessageListVisibility = label.MessageListVisibility
    };

    public override List<IRequestBundle<IGoogleApiRequest>> CreateRootFolder(CreateRootFolderRequest request)
    {
        var label = new Label()
        {
            Name = request.NewFolderName
        };

        var networkCall = _gmailService.Users.Labels.Create(label, "me");
        return [new HttpRequestBundle<IGoogleApiRequest>(networkCall, request, request)];
    }

    #endregion

    #region Request Execution

    public override async Task ExecuteNativeRequestsAsync(List<IRequestBundle<IGoogleApiRequest>> batchedRequests,
                                                          CancellationToken cancellationToken = default)
    {
        // First apply all UI changes immediately before any batching.
        // This ensures UI reflects changes right away, regardless of batch processing.
        ApplyOptimisticUiChanges(batchedRequests);

        // Batch requests per Google service instance. Calendar requests must be queued against
        // CalendarService, otherwise Gmail's batch endpoint will reject Calendar REST paths.
        var requestGroups = batchedRequests.GroupBy(bundle => bundle.NativeRequest.Service);

        foreach (var requestGroup in requestGroups)
        {
            var batchedBundles = requestGroup.Batch((int)MaximumAllowedBatchRequestSize);

            foreach (var bundle in batchedBundles)
            {
                var nativeBatchRequest = new GoogleBatchRequest(requestGroup.Key);
                var bundleTasks = new List<Task>();

                foreach (var requestBundle in bundle)
                {
                    // UI changes are already applied above before batching.
                    nativeBatchRequest.Queue<object>(requestBundle.NativeRequest, (content, error, index, message)
                        => bundleTasks.Add(ProcessSingleNativeRequestResponseAsync(requestBundle, error, message, cancellationToken)));
                }

                await nativeBatchRequest.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                await Task.WhenAll(bundleTasks).ConfigureAwait(false);
            }
        }
    }

    private async Task ProcessGmailGoogleRequestErrorAsync(GoogleRequestError error, IRequestBundle<IGoogleApiRequest> bundle)
    {
        if (error == null) return;

        if (bundle?.UIChangeRequest is CreateDraftRequest createDraftRequest)
        {
            await _gmailChangeProcessor
                .MarkDraftSyncFailedAsync(createDraftRequest.Item.UniqueId, error.Message)
                .ConfigureAwait(false);
        }

        var isEntityNotFound = IsKnownGmailEntityNotFoundError(error, bundle);

        // Create error context
        var errorContext = new SynchronizerErrorContext
        {
            Account = Account,
            ErrorCode = error.Code,
            ErrorMessage = error.Message,
            RequestBundle = bundle,
            Request = bundle.Request,
            IsEntityNotFound = isEntityNotFound,
            AdditionalData = new Dictionary<string, object>
            {
                { "Error", error }
            }
        };

        // Try to handle the error with registered handlers
        var handled = await HandleRequestErrorAsync(_gmailSynchronizerErrorHandlerFactory, errorContext).ConfigureAwait(false);

        if (handled)
        {
            if (ShouldRevertOptimisticMailStateChange(bundle?.UIChangeRequest))
            {
                UiChanges.RevertBundle(bundle);
            }

            return;
        }

        // If not handled by any specific handler, apply default error handling
        if (!handled)
        {
            CaptureSynchronizationIssue(errorContext);

            // OutOfMemoryException is a known bug in Gmail SDK.
            if (error.Code == 0)
            {
                UiChanges.RevertBundle(bundle);
                throw new OutOfMemoryException(error.Message);
            }

            // Entity not found.
            if (isEntityNotFound)
            {
                UiChanges.RevertBundle(bundle);
                throw new SynchronizerEntityNotFoundException(error.Message);
            }

            if (!string.IsNullOrEmpty(error.Message))
            {
                UiChanges.RevertBundle(bundle);
                error.Errors?.ForEach(error => _logger.Error("Unknown Gmail SDK error for {Name}\n{Error}", Account.Name, error));

                throw new SynchronizerException(error.Message);
            }
        }
    }

    private static bool IsKnownGmailEntityNotFoundError(
        GoogleRequestError error,
        IRequestBundle<IGoogleApiRequest> bundle)
    {
        if (error?.Code != 404 || bundle?.UIChangeRequest == null)
            return false;

        if (!IsExistingEntityOperation(bundle.UIChangeRequest))
            return false;

        var message = error.Message?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(message))
            return false;

        var normalizedMessage = message.ToLowerInvariant();
        return normalizedMessage.Contains("requested entity")
               || normalizedMessage.Contains("message not found")
               || normalizedMessage.Contains("thread not found")
               || normalizedMessage.Contains("draft not found")
               || normalizedMessage.Contains("label not found")
               || normalizedMessage.Contains("event not found")
               || normalizedMessage.Contains("calendar not found");
    }

    protected override Task MarkDraftSyncFailedAsync(Guid mailUniqueId, string error)
        => _gmailChangeProcessor.MarkDraftSyncFailedAsync(mailUniqueId, error);

    private static bool IsExistingEntityOperation(IUIChangeRequest request)
        => request is BatchDeleteRequest
           || request is BatchMoveRequest
           || request is BatchChangeJunkStateRequest
           || request is BatchChangeFlagRequest
           || request is BatchMarkReadRequest
           || request is BatchArchiveRequest
           || request is DeleteRequest
           || request is MoveRequest
           || request is ChangeJunkStateRequest
           || request is ChangeFlagRequest
           || request is MarkReadRequest
           || request is ArchiveRequest
           || request is RenameFolderRequest
           || request is DeleteFolderRequest
           || request is AcceptEventRequest
           || request is DeclineEventRequest
           || request is OutlookDeclineEventRequest
           || request is TentativeEventRequest
           || request is UpdateCalendarEventRequest
           || request is DeleteCalendarEventRequest;

    private static bool ShouldRevertOptimisticMailStateChange(IUIChangeRequest request)
        => request is BatchMarkReadRequest
        || request is MarkReadRequest
        || request is BatchChangeJunkStateRequest
        || request is ChangeJunkStateRequest
        || request is BatchChangeFlagRequest
        || request is ChangeFlagRequest;

    private bool ShouldUpdateSyncIdentifier(ulong? historyId)
    {
        if (historyId == null) return false;

        var newHistoryId = historyId.Value;
        var currentSynchronizationIdentifier = Account.SynchronizationDeltaIdentifier;

        if (string.IsNullOrWhiteSpace(currentSynchronizationIdentifier))
            return true;

        if (!ulong.TryParse(currentSynchronizationIdentifier, out ulong currentIdentifier))
        {
            _logger.Warning("Current Gmail history ID '{HistoryId}' is invalid for {Name}. Replacing it with {NewHistoryId}.",
                currentSynchronizationIdentifier, Account.Name, newHistoryId);
            return true;
        }

        return newHistoryId > currentIdentifier;
    }

    private async Task UpdateAccountSyncIdentifierAsync(ulong? historyId)
    {
        if (ShouldUpdateSyncIdentifier(historyId))
        {
            Account.SynchronizationDeltaIdentifier = await _gmailChangeProcessor.UpdateAccountDeltaSynchronizationIdentifierAsync(Account.Id, historyId.Value.ToString());
        }
    }

    private async Task ProcessSingleNativeRequestResponseAsync(IRequestBundle<IGoogleApiRequest> bundle,
                                                               GoogleRequestError error,
                                                               HttpResponseMessage httpResponseMessage,
                                                               CancellationToken cancellationToken = default)
    {
        if (error != null)
        {
            await ProcessGmailGoogleRequestErrorAsync(error, bundle).ConfigureAwait(false);
            return;
        }

        await PersistSuccessfulMailStateChangesAsync(bundle).ConfigureAwait(false);

        if (bundle?.UIChangeRequest is SendReadReceiptRequest readReceiptRequest)
        {
            await _gmailChangeProcessor.SaveReadReceiptSentAsync(readReceiptRequest.AccountId, readReceiptRequest.OriginalMessageId).ConfigureAwait(false);
            return;
        }

        if (bundle?.UIChangeRequest is SendUnsubscribeMailRequest unsubscribeMailRequest)
        {
            await _gmailChangeProcessor.SaveUnsubscribeMailSentAsync(unsubscribeMailRequest.MailingListId).ConfigureAwait(false);
            return;
        }

        // Deleting a series master also removes its occurrences; the next sync reports a deleted
        // occurrence as a cancelled instance, which stays hidden.
        if (bundle?.UIChangeRequest is DeleteCalendarEventRequest deleteCalendarEventRequest)
        {
            await _gmailChangeProcessor.DeleteCalendarItemAsync(deleteCalendarEventRequest.Item.Id).ConfigureAwait(false);
            return;
        }

        if (bundle?.UIChangeRequest is UpdateCalendarEventRequest updateCalendarEventRequest)
        {
            await _gmailChangeProcessor.PersistUpdatedCalendarEventAsync(
                updateCalendarEventRequest.Item,
                updateCalendarEventRequest.Attendees,
                updateCalendarEventRequest.Reminders).ConfigureAwait(false);
            return;
        }

        if (bundle is HttpRequestBundle<IGoogleApiRequest, Message> messageBundle)
        {
            var gmailMessage = await messageBundle.DeserializeBundleAsync(httpResponseMessage, GmailSynchronizerJsonContext.Default.Message, cancellationToken).ConfigureAwait(false);

            if (gmailMessage == null) return;

            // Create mail packages from the downloaded message
            var packages = await CreateNewMailPackagesAsync(gmailMessage, null, cancellationToken).ConfigureAwait(false);

            if (packages != null && packages.Count > 0)
            {
                await _gmailChangeProcessor.CreateMailsAsync(Account.Id, packages).ConfigureAwait(false);
            }

        }
        else if (bundle is HttpRequestBundle<IGoogleApiRequest, Label> folderBundle)
        {
            // TODO: Handle new Gmail Label added or updated.
        }
        else if (bundle is HttpRequestBundle<IGoogleApiRequest, Event> eventBundle && eventBundle.Request is CreateCalendarEventRequest createCalendarEventRequest)
        {
            var createdEvent = await eventBundle.DeserializeBundleAsync(httpResponseMessage, GmailSynchronizerJsonContext.Default.Event, cancellationToken).ConfigureAwait(false);

            if (createdEvent == null || string.IsNullOrWhiteSpace(createdEvent.Id))
                return;

            if (!string.IsNullOrWhiteSpace(createdEvent.HangoutLink))
            {
                createCalendarEventRequest.PreparedItem.DirectJoinLink = createdEvent.HangoutLink;
            }

            await _gmailChangeProcessor.PersistCreatedCalendarEventAsync(
                createCalendarEventRequest.PreparedItem,
                createCalendarEventRequest.PreparedEvent.Attendees,
                createCalendarEventRequest.PreparedEvent.Reminders,
                createdEvent.Id).ConfigureAwait(false);

            await UploadCalendarEventAttachmentsAsync(createCalendarEventRequest, createdEvent, cancellationToken).ConfigureAwait(false);
        }
        else if (bundle is HttpRequestBundle<IGoogleApiRequest, Draft> draftBundle && draftBundle.Request is CreateDraftRequest createDraftRequest)
        {
            // New draft mail is created.

            var messageDraft = await draftBundle.DeserializeBundleAsync(httpResponseMessage, GmailSynchronizerJsonContext.Default.Draft, cancellationToken).ConfigureAwait(false);

            if (messageDraft == null) return;

            var localDraftCopy = createDraftRequest.DraftPreperationRequest.CreatedLocalDraftCopy;

            // Here we have DraftId, MessageId and ThreadId.
            // Update the local copy properties and re-synchronize to get the original message and update history.

            // We don't fetch the single message here because it may skip some of the history changes when the
            // fetch updates the historyId. Therefore we need to re-synchronize to get the latest history changes
            // which will have the original message downloaded eventually.

            var isMapped = await _gmailChangeProcessor
                .MapLocalDraftAsync(Account.Id, localDraftCopy.UniqueId, messageDraft.Message.Id, messageDraft.Id, messageDraft.Message.ThreadId)
                .ConfigureAwait(false);

            if (!isMapped)
            {
                // The user discarded the local draft while the create request was in flight.
                // Remove the remote draft immediately so the following folder sync cannot
                // download it as a new item and resurrect it in the Drafts list.
                await _gmailService.Users.Drafts.Delete("me", messageDraft.Id)
                    .ExecuteAsync(cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            var options = new MailSynchronizationOptions()
            {
                AccountId = Account.Id,
                Type = MailSynchronizationType.FullFolders
            };

            await SynchronizeMailsInternalAsync(options, cancellationToken);
        }
    }

    private async Task PersistSuccessfulMailStateChangesAsync(IRequestBundle<IGoogleApiRequest> bundle)
    {
        switch (bundle.UIChangeRequest)
        {
            case BatchMarkReadRequest batchMarkReadRequest:
                await _gmailChangeProcessor.ApplyMailStateUpdatesAsync(
                    batchMarkReadRequest.Select(request => new MailCopyStateUpdate(request.Item.Id, IsRead: request.IsRead)))
                    .ConfigureAwait(false);
                break;

            case MarkReadRequest markReadRequest:
                await _gmailChangeProcessor.ApplyMailStateUpdatesAsync(
                    [new MailCopyStateUpdate(markReadRequest.Item.Id, IsRead: markReadRequest.IsRead)])
                    .ConfigureAwait(false);
                break;

            case BatchChangeFlagRequest batchChangeFlagRequest:
                await _gmailChangeProcessor.ApplyMailStateUpdatesAsync(
                    batchChangeFlagRequest.Select(request => new MailCopyStateUpdate(request.Item.Id, IsFlagged: request.IsFlagged)))
                    .ConfigureAwait(false);
                break;

            case ChangeFlagRequest changeFlagRequest:
                await _gmailChangeProcessor.ApplyMailStateUpdatesAsync(
                    [new MailCopyStateUpdate(changeFlagRequest.Item.Id, IsFlagged: changeFlagRequest.IsFlagged)])
                    .ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Gmail Archive is a special folder that is not visible in the Gmail web interface.
    /// We need to handle it separately.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    private async Task MapArchivedMailsAsync(DateTime? initialSynchronizationCutoffDateUtc, CancellationToken cancellationToken)
    {
        if (!archiveFolderId.HasValue) return;

        var request = _gmailService.Users.Messages.List("me");
        request.Q = BuildGmailSearchQuery("in:archive", initialSynchronizationCutoffDateUtc);
        request.MaxResults = 500;

        string pageToken = null;

        var archivedMessageIds = new HashSet<string>(StringComparer.Ordinal);

        do
        {
            if (!string.IsNullOrEmpty(pageToken)) request.PageToken = pageToken;

            var response = await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            if (response.Messages == null) break;

            foreach (var message in response.Messages)
            {
                if (!string.IsNullOrEmpty(message.Id))
                {
                    archivedMessageIds.Add(message.Id);
                }
            }

            pageToken = response.NextPageToken;
        } while (!string.IsNullOrEmpty(pageToken));

        var result = await _gmailChangeProcessor.GetGmailArchiveComparisonResultAsync(archiveFolderId.Value, archivedMessageIds.ToList()).ConfigureAwait(false);

        var addedArchiveIds = result.Added.Distinct(StringComparer.Ordinal).ToList();
        var removedArchiveIds = result.Removed.Distinct(StringComparer.Ordinal).ToList();

        if (addedArchiveIds.Count > 0)
        {
            // Archive sync can surface messages that were never downloaded before.
            // Download metadata first so assignment creation can succeed.
            var existingBeforeDownload = await _gmailChangeProcessor.AreMailsExistsAsync(addedArchiveIds).ConfigureAwait(false);
            var missingArchiveIds = addedArchiveIds.Except(existingBeforeDownload, StringComparer.Ordinal).ToList();

            if (missingArchiveIds.Count > 0)
            {
                await DownloadMessagesInBatchAsync(missingArchiveIds, cancellationToken).ConfigureAwait(false);
            }

            var existingAfterDownload = await _gmailChangeProcessor.AreMailsExistsAsync(addedArchiveIds).ConfigureAwait(false);
            var pendingArchiveCreates = new Dictionary<string, MailFolderAssignmentUpdate>(StringComparer.Ordinal);
            var pendingArchiveDeletes = new Dictionary<string, MailFolderAssignmentUpdate>(StringComparer.Ordinal);

            foreach (var archiveAddedItem in existingAfterDownload)
            {
                await HandleArchiveAssignmentAsync(archiveAddedItem, pendingArchiveCreates, pendingArchiveDeletes).ConfigureAwait(false);
            }

            if (pendingArchiveCreates.Count > 0)
            {
                await _gmailChangeProcessor.CreateAssignmentsAsync(Account.Id, pendingArchiveCreates.Values.ToList()).ConfigureAwait(false);
            }
        }

        var pendingArchiveRemovals = new Dictionary<string, MailFolderAssignmentUpdate>(StringComparer.Ordinal);
        var pendingArchiveCreateOverrides = new Dictionary<string, MailFolderAssignmentUpdate>(StringComparer.Ordinal);

        foreach (var unAarchivedRemovedItem in removedArchiveIds)
        {
            await HandleUnarchiveAssignmentAsync(unAarchivedRemovedItem, pendingArchiveCreateOverrides, pendingArchiveRemovals).ConfigureAwait(false);
        }

        if (pendingArchiveRemovals.Count > 0)
        {
            await _gmailChangeProcessor.DeleteAssignmentsAsync(Account.Id, pendingArchiveRemovals.Values.ToList()).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Maps existing Gmail Draft resources to local mail copies.
    /// This uses indexed search, therefore it's quite fast.
    /// It's safe to execute this after each Draft creation + batch message download.
    /// </summary>
    private async Task MapDraftIdsAsync(CancellationToken cancellationToken = default)
    {
        // Check if account has any draft locally.
        // There is no point to send this query if there are no local drafts.

        bool hasLocalDrafts = await _gmailChangeProcessor.HasAccountAnyDraftAsync(Account.Id).ConfigureAwait(false);

        if (!hasLocalDrafts) return;

        var drafts = await _gmailService.Users.Drafts.List("me").ExecuteAsync(cancellationToken);

        if (drafts.Drafts == null)
        {
            _logger.Information("There are no drafts to map for {Name}", Account.Name);

            return;
        }

        foreach (var draft in drafts.Drafts)
        {
            await _gmailChangeProcessor.MapLocalDraftAsync(draft.Message.Id, draft.Id, draft.Message.ThreadId);
        }
    }

    protected override Task<MailCopy> CreateMinimalMailCopyAsync(Message gmailMessage, MailItemFolder assignedFolder, CancellationToken cancellationToken = default)
    {
        bool isUnread = gmailMessage.GetIsUnread();
        bool isFocused = gmailMessage.GetIsFocused();
        bool isFlagged = gmailMessage.GetIsFlagged();
        bool isDraft = gmailMessage.GetIsDraft();

        // Try to get the most accurate date from Gmail's InternalDate first, then fallback to Date header
        DateTime creationDate = DateTime.UtcNow;

        if (gmailMessage.InternalDate.HasValue)
        {
            // Gmail's InternalDate is in milliseconds since Unix epoch
            creationDate = DateTimeOffset.FromUnixTimeMilliseconds(gmailMessage.InternalDate.Value).UtcDateTime;
        }
        else
        {
            // Fallback to parsing the Date header
            var dateHeaderValue = gmailMessage.Payload?.Headers?.FirstOrDefault(h => h.Name.Equals("Date", StringComparison.OrdinalIgnoreCase))?.Value;
            if (!string.IsNullOrEmpty(dateHeaderValue) && DateTime.TryParse(dateHeaderValue, out var parsedDate))
            {
                creationDate = parsedDate.ToUniversalTime();
            }
        }

        // Extract From header and parse name/address
        var fromHeaderValue = gmailMessage.Payload?.Headers?.FirstOrDefault(h => h.Name.Equals("From", StringComparison.OrdinalIgnoreCase))?.Value ?? "";
        var (fromName, fromAddress) = ExtractNameAndEmailFromHeader(fromHeaderValue);
        var toHeaderValue = gmailMessage.Payload?.Headers?.FirstOrDefault(h => h.Name.Equals("To", StringComparison.OrdinalIgnoreCase))?.Value;
        var toDisplay = !string.IsNullOrWhiteSpace(toHeaderValue) && InternetAddressList.TryParse(toHeaderValue, out var toAddresses)
            ? MailRecipientDisplay.Format(toAddresses.Mailboxes.Select(mailbox => (mailbox.Name, mailbox.Address)))
            : null;

        // Detect calendar invitation by checking Content-Type header (only if calendar access granted)
        var itemType = Account.IsCalendarAccessGranted ? GetMailItemTypeFromPayload(gmailMessage.Payload) : MailItemType.Mail;

        var copy = new MailCopy()
        {
            CreationDate = creationDate,
            Subject = HttpUtility.HtmlDecode(gmailMessage.Payload?.Headers?.FirstOrDefault(h => h.Name.Equals("Subject", StringComparison.OrdinalIgnoreCase))?.Value ?? ""),
            FromName = HttpUtility.HtmlDecode(fromName),
            FromAddress = fromAddress,
            ToDisplay = toDisplay,
            PreviewText = HttpUtility.HtmlDecode(gmailMessage.Snippet ?? "").Trim(),
            ThreadId = gmailMessage.ThreadId,
            Importance = MailImportance.Normal, // Default importance without MIME parsing
            Id = gmailMessage.Id,
            IsDraft = isDraft,
            HasAttachments = gmailMessage.Payload is { } payload && ToMimeShape(payload).HasMailAttachments(),
            IsRead = !isUnread,
            IsReadReceiptRequested = HasReadReceiptRequest(gmailMessage.Payload?.Headers),
            IsFlagged = isFlagged,
            IsFocused = isFocused,
            InReplyTo = MailHeaderExtensions.StripAngleBrackets(gmailMessage.Payload?.Headers?.FirstOrDefault(h => h.Name.Equals("In-Reply-To", StringComparison.OrdinalIgnoreCase))?.Value),
            MessageId = MailHeaderExtensions.StripAngleBrackets(gmailMessage.Payload?.Headers?.FirstOrDefault(h => h.Name.Equals("Message-Id", StringComparison.OrdinalIgnoreCase))?.Value),
            References = MailHeaderExtensions.NormalizeReferences(gmailMessage.Payload?.Headers?.FirstOrDefault(h => h.Name.Equals("References", StringComparison.OrdinalIgnoreCase))?.Value),
            FileId = Guid.NewGuid(),
            ItemType = itemType,
            MessageSize = gmailMessage.SizeEstimate
        };

        // Note: DraftId is NOT set here. Gmail's Draft resource ID is separate from ThreadId
        // and can only be obtained from the Drafts API (not Messages API).
        // DraftId is populated by:
        // - MapLocalDraftAsync (for Wino-created drafts, from CreateDraft response)
        // - MapDraftIdsAsync (for all drafts, from Drafts.List API)

        return Task.FromResult(copy);
    }

    /// <summary>
    /// Enriches a MailCopy with fields extracted from a parsed MimeMessage.
    /// This is needed when messages are downloaded with Raw format (delta sync),
    /// because the Gmail API does not populate Payload.Headers in Raw format.
    /// Fields already populated (non-null/non-empty) are NOT overwritten.
    /// </summary>
    private static void EnrichMailCopyFromMime(MailCopy copy, MimeMessage mime)
    {
        if (copy == null || mime == null) return;

        if (string.IsNullOrEmpty(copy.Subject))
            copy.Subject = mime.Subject ?? string.Empty;

        if (string.IsNullOrEmpty(copy.FromName))
        {
            var from = mime.From.Mailboxes.FirstOrDefault();
            if (from != null)
                copy.FromName = from.Name ?? string.Empty;
        }

        if (string.IsNullOrEmpty(copy.FromAddress))
        {
            var from = mime.From.Mailboxes.FirstOrDefault();
            if (from != null)
                copy.FromAddress = from.Address ?? string.Empty;
        }

        copy.ToDisplay ??= MailRecipientDisplay.Format(mime.To.Mailboxes.Select(mailbox => (mailbox.Name, mailbox.Address)));

        if (string.IsNullOrEmpty(copy.MessageId))
            copy.MessageId = MailHeaderExtensions.NormalizeMessageId(mime.Headers[HeaderId.MessageId]);

        if (!copy.IsReadReceiptRequested)
            copy.IsReadReceiptRequested = mime.HasReadReceiptRequest();

        if (string.IsNullOrEmpty(copy.InReplyTo))
            copy.InReplyTo = MailHeaderExtensions.NormalizeMessageId(mime.InReplyTo);

        if (string.IsNullOrEmpty(copy.References) && mime.References?.Count > 0)
            copy.References = MailHeaderExtensions.JoinStoredReferences(mime.References);

        if (!copy.HasAttachments && mime.HasMailAttachments())
            copy.HasAttachments = true;

        if (copy.Importance == MailImportance.Normal)
        {
            copy.Importance = mime.Importance switch
            {
                MessageImportance.High => MailImportance.High,
                MessageImportance.Low => MailImportance.Low,
                _ => MailImportance.Normal
            };
        }
    }

    /// <summary>
    /// Determines MailItemType based on Gmail message headers.
    /// Gmail doesn't have EventMessage type like Outlook, but calendar invitations can be detected
    /// by checking Content-Type header for text/calendar or multipart/alternative with text/calendar part.
    /// </summary>
    private static MailItemType GetMailItemTypeFromHeaders(IList<MessagePartHeader> headers)
    {
        var header = headers?.FirstOrDefault(h => string.Equals(h.Name, "Content-Type", StringComparison.OrdinalIgnoreCase))?.Value;
        return !string.IsNullOrWhiteSpace(header) && ContentType.TryParse(header, out var contentType)
            ? GetCalendarMailItemType(contentType)
            : MailItemType.Mail;
    }

    private static MailItemType GetMailItemTypeFromPayload(GmailMessagePart part)
    {
        if (part == null)
            return MailItemType.Mail;

        var itemType = GetMailItemTypeFromHeaders(part.Headers);
        if (itemType != MailItemType.Mail)
            return itemType;

        if (part.Parts != null)
        {
            foreach (var child in part.Parts)
            {
                itemType = GetMailItemTypeFromPayload(child);
                if (itemType != MailItemType.Mail)
                    return itemType;
            }
        }

        return MailItemType.Mail;
    }

    private static bool HasCalendarHint(global::Wino.Providers.Gmail.Google.Apis.Gmail.v1.Data.MessagePart part)
        => part != null
           && (MailInvitationReader.IsCalendarHint(part.MimeType, part.Filename) || part.Parts?.Any(HasCalendarHint) == true);

    private static MailItemType GetCalendarMailItemType(ContentType contentType)
    {
        if (contentType?.IsMimeType("text", "calendar") != true)
            return MailItemType.Mail;

        return contentType.Parameters["method"]?.Trim().ToUpperInvariant() switch
        {
            "REQUEST" or null or "" => MailItemType.CalendarInvitation,
            "CANCEL" => MailItemType.CalendarCancellation,
            "REPLY" => MailItemType.CalendarResponse,
            _ => MailItemType.Mail
        };
    }

    /// <summary>
    /// Extracts name and email address from a header value like "Name <email@domain.com>" or "email@domain.com"
    /// </summary>
    private static (string name, string email) ExtractNameAndEmailFromHeader(string headerValue)
    {
        if (string.IsNullOrEmpty(headerValue))
            return ("", "");

        // Try to match "Name <email@domain.com>" format
        var match = System.Text.RegularExpressions.Regex.Match(headerValue, @"^(.+?)\s*<(.+?)>$");
        if (match.Success)
        {
            var name = match.Groups[1].Value.Trim().Trim('"');
            var email = match.Groups[2].Value.Trim();
            return (name, email);
        }

        // If no angle brackets, assume the whole value is the email with no name
        var emailOnly = headerValue.Trim();
        return ("", emailOnly);
    }

    private static bool HasReadReceiptRequest(IList<MessagePartHeader> headers)
        => headers?.Any(h => h.Name.Equals(Wino.Core.Domain.Constants.DispositionNotificationToHeader, StringComparison.OrdinalIgnoreCase)
                             && !string.IsNullOrWhiteSpace(h.Value)) == true;

    private static bool LooksLikeReadReceipt(IList<MessagePartHeader> headers)
    {
        var contentType = headers?.FirstOrDefault(h => h.Name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))?.Value;
        return !string.IsNullOrWhiteSpace(contentType)
               && contentType.Contains("disposition-notification", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<AccountContact> ExtractContactsFromGmailMessage(Message message, MimeMessage mimeMessage)
    {
        var contacts = new Dictionary<string, AccountContact>(StringComparer.OrdinalIgnoreCase);

        AddFromHeaders(message?.Payload?.Headers);

        if (mimeMessage != null)
        {
            AddFromInternetAddressList(mimeMessage.From);
            AddFromInternetAddressList(mimeMessage.To);
            AddFromInternetAddressList(mimeMessage.Cc);
            AddFromInternetAddressList(mimeMessage.Bcc);
            AddFromInternetAddressList(mimeMessage.ReplyTo);

            if (mimeMessage.Sender is MailboxAddress senderMailbox)
            {
                AddContact(senderMailbox.Address, senderMailbox.Name);
            }
        }

        return contacts.Values.ToList();

        void AddFromHeaders(IList<MessagePartHeader> headers)
        {
            if (headers == null || headers.Count == 0) return;

            AddFromHeader("From");
            AddFromHeader("Sender");
            AddFromHeader("To");
            AddFromHeader("Cc");
            AddFromHeader("Bcc");
            AddFromHeader("Reply-To");

            void AddFromHeader(string headerName)
            {
                var headerValue = headers
                    .FirstOrDefault(h => h.Name.Equals(headerName, StringComparison.OrdinalIgnoreCase))
                    ?.Value;

                if (string.IsNullOrWhiteSpace(headerValue)) return;

                try
                {
                    var addresses = InternetAddressList.Parse(headerValue);
                    foreach (var mailbox in addresses.Mailboxes)
                    {
                        AddContact(mailbox.Address, mailbox.Name);
                    }
                }
                catch
                {
                    var (name, email) = ExtractNameAndEmailFromHeader(headerValue);
                    AddContact(email, name);
                }
            }
        }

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

    /// <summary>
    /// Creates new mail packages for the given message.
    /// AssignedFolder is null since the LabelId is parsed out of the Message.
    /// If Gmail Message includes Raw payload, MIME is parsed and attached to packages.
    /// </summary>
    /// <param name="message">Gmail message to create package for (must have Metadata format).</param>
    /// <param name="assignedFolder">Null, not used.</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>New mail package that change processor can use to insert new mail into database.</returns>
    public override async Task<List<NewMailItemPackage>> CreateNewMailPackagesAsync(Message message,
                                                                              MailItemFolder assignedFolder,
                                                                              CancellationToken cancellationToken = default)
    {
        var packageList = new List<NewMailItemPackage>();
        MimeMessage mimeMessage = null;

        // Raw format is used in delta sync and does not populate Payload.Headers.
        // Parse MIME from Raw so we can resolve draft mapping header and persist mime content.
        if (!string.IsNullOrEmpty(message?.Raw))
        {
            try
            {
                mimeMessage = message.GetGmailMimeMessage();
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to parse MIME from raw Gmail message {MessageId}", message?.Id);
                throw;
            }
        }

        // Create base MailCopy from the available metadata and MIME part headers.
        var baseMailCopy = await CreateMinimalMailCopyAsync(message, assignedFolder, cancellationToken);

        // Initial sync metadata flow does not include MIME, but calendar mail needs MIME for date
        // rendering and invitation-to-calendar mapping. Any calendar part or .ics file is enough.
        if (mimeMessage == null &&
            (baseMailCopy?.ItemType == MailItemType.CalendarInvitation || HasCalendarHint(message?.Payload) || LooksLikeReadReceipt(message?.Payload?.Headers)) &&
            !string.IsNullOrEmpty(message?.Id))
        {
            try
            {
                var rawRequest = _gmailService.Users.Messages.Get("me", message.Id);
                rawRequest.Format = UsersResource.MessagesResource.GetRequest.FormatEnum.Raw;

                var rawMessage = await rawRequest.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(rawMessage?.Raw))
                {
                    mimeMessage = rawMessage.GetGmailMimeMessage();
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to fetch raw MIME for Gmail message {MessageId}", message.Id);
                throw;
            }
        }

        if (mimeMessage != null)
        {
            // Raw responses don't include metadata headers. Backfill important fields from MIME.
            EnrichMailCopyFromMime(baseMailCopy, mimeMessage);

            if (Account.IsCalendarAccessGranted)
            {
                baseMailCopy.ItemType = mimeMessage.BodyParts
                    .Select(part => GetCalendarMailItemType(part.ContentType))
                    .FirstOrDefault(type => type != MailItemType.Mail);
            }
        }

        await TryMapCalendarInvitationAsync(baseMailCopy, mimeMessage, cancellationToken).ConfigureAwait(false);

        var extractedContacts = ExtractContactsFromGmailMessage(message, mimeMessage);

        // Check for local draft mapping using the draft id header (current or legacy name).
        // For Metadata format we read from Payload.Headers.
        // For Raw format (Payload is null), we read from parsed MIME headers.
        if (baseMailCopy.IsDraft)
        {
            var draftIdHeader = message.Payload?.Headers?.FirstOrDefault(h => Wino.Core.Domain.Constants.IsLocalDraftHeader(h.Name))?.Value
                                ?? mimeMessage?.Headers?.FirstOrDefault(h => Wino.Core.Domain.Constants.IsLocalDraftHeader(h.Field))?.Value;

            if (!string.IsNullOrEmpty(draftIdHeader) && Guid.TryParse(draftIdHeader, out _))
            {
                if (Guid.TryParse(draftIdHeader, out Guid localDraftCopyUniqueId))
                {
                    // This message belongs to existing local draft copy.
                    // Map remote ids to local copy and skip creating duplicate rows.
                    bool isMappingSuccessful = await _gmailChangeProcessor.MapLocalDraftAsync(
                        Account.Id,
                        localDraftCopyUniqueId,
                        baseMailCopy.Id,
                        baseMailCopy.DraftId,
                        baseMailCopy.ThreadId).ConfigureAwait(false);

                    if (isMappingSuccessful)
                    {
                        var refreshed = await _gmailChangeProcessor.RefreshMappedDraftMetadataAsync(
                            Account.Id, localDraftCopyUniqueId, baseMailCopy).ConfigureAwait(false);

                        // Keep local draft MIME in sync with the fetched remote raw MIME if available.
                        if (refreshed && mimeMessage != null)
                        {
                            var mappedDraftCopies = await _gmailChangeProcessor.GetMailCopiesAsync([baseMailCopy.Id]).ConfigureAwait(false);
                            if (mappedDraftCopies != null)
                            {
                                var savedFileIds = new HashSet<Guid>();
                                foreach (var mappedCopy in mappedDraftCopies)
                                {
                                    if (mappedCopy.FileId == Guid.Empty || !savedFileIds.Add(mappedCopy.FileId))
                                        continue;

                                    await _gmailChangeProcessor.SaveMimeFileAsync(mappedCopy.FileId, mimeMessage, Account.Id, baseMailCopy.Id).ConfigureAwait(false);
                                }
                            }
                        }

                        return null;
                    }

                    var alreadyExistsInAssignedFolder = assignedFolder is not null &&
                        await _gmailChangeProcessor
                            .IsMailExistsInFolderAsync(baseMailCopy.Id, assignedFolder.Id)
                            .ConfigureAwait(false);
                    var localDraftStillExists = await _gmailChangeProcessor
                        .IsMailExistsAsync(Account.Id, localDraftCopyUniqueId)
                        .ConfigureAwait(false);

                    if (alreadyExistsInAssignedFolder || localDraftStillExists)
                    {
                        _logger.Debug("Skipping duplicate remote draft {RemoteId} for local draft {LocalId}",
                            baseMailCopy.Id, localDraftCopyUniqueId);
                        return null;
                    }
                }
            }
        }

        // For Gmail, a single mail can have multiple labels (folders).
        // Each label requires a separate MailCopy entry in the database with:
        // - Same Id, UniqueId, FileId (shared across all copies)
        // - Different FolderId (one per label)
        // ARCHIVE label is excluded here as it's virtual and handled by MapArchivedMailsAsync
        if (message.LabelIds is not null)
        {
            // Generate shared identifiers that will be the same for all copies of this mail
            var sharedId = baseMailCopy.Id;
            var sharedFileId = baseMailCopy.FileId;

            foreach (var labelId in message.LabelIds)
            {
                // Skip ARCHIVE label - it's virtual and handled separately
                if (labelId == ServiceConstants.ARCHIVE_LABEL_ID)
                    continue;

                // Create a new MailCopy instance for each label to avoid shared reference issues
                var mailCopyForLabel = await CreateMinimalMailCopyAsync(message, assignedFolder, cancellationToken);

                if (mimeMessage != null)
                {
                    EnrichMailCopyFromMime(mailCopyForLabel, mimeMessage);
                }

                // Ensure all copies share the same Id and FileId
                mailCopyForLabel.Id = sharedId;
                mailCopyForLabel.FileId = sharedFileId;

                packageList.Add(new NewMailItemPackage(mailCopyForLabel, mimeMessage, labelId, extractedContacts));
            }
        }

        return packageList;
    }

    private async Task TryMapCalendarInvitationAsync(MailCopy baseMailCopy, MimeMessage mimeMessage, CancellationToken cancellationToken)
    {
        if (!Account.IsCalendarAccessGranted || Account.CalendarIntegrationSource != AccountIntegrationSource.Provider)
            return;

        if (baseMailCopy == null || baseMailCopy.ItemType != MailItemType.CalendarInvitation || mimeMessage == null)
            return;

        var invitationUid = mimeMessage.ExtractInvitationUid();
        if (string.IsNullOrWhiteSpace(invitationUid))
            return;

        List<AccountCalendar> calendars;
        try
        {
            calendars = await _gmailChangeProcessor.GetAccountCalendarsAsync(Account.Id).ConfigureAwait(false);
            if (calendars == null || calendars.Count == 0)
            {
                await SynchronizeCalendarsAsync(cancellationToken).ConfigureAwait(false);
                calendars = await _gmailChangeProcessor.GetAccountCalendarsAsync(Account.Id).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to load calendars for Gmail invitation mail {MailCopyId}", baseMailCopy.Id);
            return;
        }

        if (calendars == null)
            return;

        foreach (var calendar in calendars
            .Where(c => c.IsSynchronizationEnabled && !string.IsNullOrWhiteSpace(c.RemoteCalendarId))
            .OrderByDescending(c => c.IsPrimary))
        {
            try
            {
                var listRequest = _calendarService.Events.List(calendar.RemoteCalendarId);
                listRequest.ICalUID = invitationUid;
                listRequest.MaxResults = 1;
                listRequest.SingleEvents = false;

                var listResponse = await listRequest.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                var matchedEvent = listResponse?.Items?.FirstOrDefault();
                if (matchedEvent == null || string.IsNullOrWhiteSpace(matchedEvent.Id))
                    continue;

                await _gmailChangeProcessor.ManageCalendarEventAsync(matchedEvent, calendar, Account).ConfigureAwait(false);

                var localCalendarItem = await _gmailChangeProcessor.GetCalendarItemAsync(calendar.Id, matchedEvent.Id).ConfigureAwait(false);
                if (localCalendarItem == null)
                    continue;

                await _gmailChangeProcessor.UpsertMailInvitationCalendarMappingAsync(new MailInvitationCalendarMapping()
                {
                    Id = Guid.NewGuid(),
                    AccountId = Account.Id,
                    MailCopyId = baseMailCopy.Id,
                    InvitationUid = invitationUid,
                    CalendarId = calendar.Id,
                    CalendarItemId = localCalendarItem.Id,
                    CalendarRemoteEventId = matchedEvent.Id
                }).ConfigureAwait(false);

                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to map Gmail calendar invitation mail {MailCopyId} for calendar {CalendarId}", baseMailCopy.Id, calendar.Id);
            }
        }
    }

    #endregion

    #region Calendar Operations

    public override List<IRequestBundle<IGoogleApiRequest>> CreateCalendarEvent(CreateCalendarEventRequest request)
    {
        var calendarItem = request.PreparedItem;
        var attendees = request.PreparedEvent.Attendees;
        var reminders = request.PreparedEvent.Reminders;
        var calendar = request.AssignedCalendar;

        var googleEvent = CreateGoogleCalendarEvent(
            calendarItem,
            attendees,
            reminders,
            includeEventId: true,
            includeStatus: true,
            includeEmptyRecurrence: false);

        if (calendarItem.Visibility == CalendarItemVisibility.Private)
        {
            googleEvent.Visibility = "private";
        }

        if (request.ComposeResult.IsOnlineMeeting)
        {
            // The request id makes a retried insert reuse the same Meet conference.
            googleEvent.ConferenceData = new ConferenceData
            {
                CreateRequest = new CreateConferenceRequest
                {
                    RequestId = calendarItem.Id.ToString("N"),
                    ConferenceSolutionKey = new ConferenceSolutionKey { Type = "hangoutsMeet" }
                }
            };
        }

        var insertRequest = _calendarService.Events.Insert(googleEvent, calendar.RemoteCalendarId);
        insertRequest.SendUpdates = attendees.Count > 0
            ? global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.InsertRequest.SendUpdatesEnum.All
            : global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.InsertRequest.SendUpdatesEnum.None;

        if (googleEvent.ConferenceData != null)
        {
            insertRequest.ConferenceDataVersion = 1;
        }

        return [new HttpRequestBundle<IGoogleApiRequest, Event>(insertRequest, request)];
    }

    public override List<IRequestBundle<IGoogleApiRequest>> AcceptEvent(AcceptEventRequest request)
    {
        var calendarItem = request.Item;
        var calendar = calendarItem.AssignedCalendar;

        if (calendar == null)
        {
            throw new InvalidOperationException("Calendar item must have an assigned calendar");
        }

        var remoteEventId = calendarItem.RemoteEventId.GetProviderRemoteEventId();
        if (string.IsNullOrEmpty(remoteEventId))
        {
            throw new InvalidOperationException("Cannot accept event without remote event ID");
        }

        // For Gmail, we need to patch the event with the user's response status
        // Get the current user's email from the account
        var userEmail = Account.Address;

        var patchRequest = _calendarService.Events.Patch(
            CreateGoogleRsvpPatch(userEmail, "accepted", request.ResponseMessage),
            calendar.RemoteCalendarId,
            remoteEventId);

        // Send updates to other attendees if there's a message
        patchRequest.SendUpdates = !string.IsNullOrEmpty(request.ResponseMessage)
            ? global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.PatchRequest.SendUpdatesEnum.All
            : global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.PatchRequest.SendUpdatesEnum.None;

        return [new HttpRequestBundle<IGoogleApiRequest>(patchRequest, request)];
    }

    public override List<IRequestBundle<IGoogleApiRequest>> DeclineEvent(DeclineEventRequest request)
    {
        var calendarItem = request.Item;
        var calendar = calendarItem.AssignedCalendar;

        if (calendar == null)
        {
            throw new InvalidOperationException("Calendar item must have an assigned calendar");
        }

        var remoteEventId = calendarItem.RemoteEventId.GetProviderRemoteEventId();
        if (string.IsNullOrEmpty(remoteEventId))
        {
            throw new InvalidOperationException("Cannot decline event without remote event ID");
        }

        var userEmail = Account.Address;

        var patchRequest = _calendarService.Events.Patch(
            CreateGoogleRsvpPatch(userEmail, "declined", request.ResponseMessage),
            calendar.RemoteCalendarId,
            remoteEventId);

        patchRequest.SendUpdates = !string.IsNullOrEmpty(request.ResponseMessage)
            ? global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.PatchRequest.SendUpdatesEnum.All
            : global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.PatchRequest.SendUpdatesEnum.None;

        return [new HttpRequestBundle<IGoogleApiRequest>(patchRequest, request)];
    }

    public override List<IRequestBundle<IGoogleApiRequest>> TentativeEvent(TentativeEventRequest request)
    {
        var calendarItem = request.Item;
        var calendar = calendarItem.AssignedCalendar;

        if (calendar == null)
        {
            throw new InvalidOperationException("Calendar item must have an assigned calendar");
        }

        var remoteEventId = calendarItem.RemoteEventId.GetProviderRemoteEventId();
        if (string.IsNullOrEmpty(remoteEventId))
        {
            throw new InvalidOperationException("Cannot tentatively accept event without remote event ID");
        }

        var userEmail = Account.Address;

        var patchRequest = _calendarService.Events.Patch(
            CreateGoogleRsvpPatch(userEmail, "tentative", request.ResponseMessage),
            calendar.RemoteCalendarId,
            remoteEventId);

        patchRequest.SendUpdates = !string.IsNullOrEmpty(request.ResponseMessage)
            ? global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.PatchRequest.SendUpdatesEnum.All
            : global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.PatchRequest.SendUpdatesEnum.None;

        return [new HttpRequestBundle<IGoogleApiRequest>(patchRequest, request)];
    }

    public override List<IRequestBundle<IGoogleApiRequest>> UpdateCalendarEvent(UpdateCalendarEventRequest request)
    {
        var calendarItem = request.Item;
        var attendees = request.Attendees;
        var reminders = request.Reminders;

        // Get the calendar for this event
        var calendar = calendarItem.AssignedCalendar;
        if (calendar == null)
        {
            throw new InvalidOperationException("Calendar item must have an assigned calendar");
        }

        var remoteEventId = calendarItem.RemoteEventId.GetProviderRemoteEventId();
        if (string.IsNullOrEmpty(remoteEventId))
        {
            throw new InvalidOperationException("Cannot update event without remote event ID");
        }

        var googleEvent = CreateGoogleCalendarEvent(
            calendarItem,
            attendees,
            reminders,
            includeEventId: false,
            includeStatus: false,
            includeEmptyRecurrence: true);

        // Patch preserves provider-managed fields (attachments, conference data and reminders
        // when they were not part of this update) while still allowing explicit empty lists
        // to clear attendees and recurrence.
        var updateRequest = _calendarService.Events.Patch(googleEvent, calendar.RemoteCalendarId, remoteEventId);

        // Removing the last attendee still requires a notification update.
        updateRequest.SendUpdates = (attendees?.Count > 0 || request.OriginalAttendees?.Count > 0)
            ? global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.PatchRequest.SendUpdatesEnum.All
            : global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.PatchRequest.SendUpdatesEnum.None;

        return [new HttpRequestBundle<IGoogleApiRequest>(updateRequest, request)];
    }

    public override List<IRequestBundle<IGoogleApiRequest>> ChangeStartAndEndDate(ChangeStartAndEndDateRequest request)
        => UpdateCalendarEvent(request);

    public override List<IRequestBundle<IGoogleApiRequest>> DeleteCalendarEvent(DeleteCalendarEventRequest request)
    {
        var calendarItem = request.Item;

        // Get the calendar for this event
        var calendar = calendarItem.AssignedCalendar;
        if (calendar == null)
        {
            throw new InvalidOperationException("Calendar item must have an assigned calendar");
        }

        var remoteEventId = calendarItem.RemoteEventId.GetProviderRemoteEventId();
        if (string.IsNullOrEmpty(remoteEventId))
        {
            throw new InvalidOperationException("Cannot delete event without remote event ID");
        }

        var deleteRequest = _calendarService.Events.Delete(calendar.RemoteCalendarId, remoteEventId);

        // Send cancellation notifications to attendees
        deleteRequest.SendUpdates = global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.DeleteRequest.SendUpdatesEnum.All;

        return [new HttpRequestBundle<IGoogleApiRequest>(deleteRequest, request)];
    }

    #endregion

    public override async Task KillSynchronizerAsync()
    {
        await base.KillSynchronizerAsync();

        _gmailService.Dispose();
        if (!ReferenceEquals(_gmailFilterService, _gmailService))
            _gmailFilterService.Dispose();
        _peopleService.Dispose();
        _calendarService.Dispose();
        _driveService.Dispose();
        _googleHttpClient.Dispose();
        _googleProviderFeatureHttpClient?.Dispose();
    }

    private async Task UploadCalendarEventAttachmentsAsync(CreateCalendarEventRequest request, Event createdEvent, CancellationToken cancellationToken)
    {
        var composeAttachments = request.ComposeResult.Attachments ?? [];
        if (composeAttachments.Count == 0)
            return;

        if (composeAttachments.Count > 25)
            throw new InvalidOperationException("Google Calendar supports at most 25 attachments per event.");

        var eventAttachments = createdEvent.Attachments?
            .Where(attachment => attachment != null && !string.IsNullOrWhiteSpace(attachment.FileUrl))
            .ToList() ?? [];

        foreach (var attachment in composeAttachments.Where(a => !string.IsNullOrWhiteSpace(a.FilePath) && File.Exists(a.FilePath)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            eventAttachments.Add(await UploadAttachmentToDriveAsync(attachment, cancellationToken).ConfigureAwait(false));
        }

        if (eventAttachments.Count == 0)
            return;

        var patchRequest = _calendarService.Events.Patch(new Event
        {
            Attachments = eventAttachments
        }, request.AssignedCalendar.RemoteCalendarId, createdEvent.Id);

        patchRequest.SupportsAttachments = true;
        patchRequest.SendUpdates = global::Wino.Providers.Gmail.Google.Apis.Calendar.v3.EventsResource.PatchRequest.SendUpdatesEnum.None;

        await patchRequest.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<EventAttachment> UploadAttachmentToDriveAsync(
        Wino.Core.Domain.Models.Calendar.CalendarEventComposeAttachmentDraft attachment,
        CancellationToken cancellationToken)
    {
        var fileName = string.IsNullOrWhiteSpace(attachment.FileName)
            ? Path.GetFileName(attachment.FilePath)
            : attachment.FileName;
        var contentType = MimeTypes.GetMimeType(fileName);

        await using var fileStream = File.OpenRead(attachment.FilePath);

        var uploadRequest = _driveService.Files.Create(new DriveFile
        {
            Name = fileName,
            MimeType = contentType
        }, fileStream, contentType);
        uploadRequest.Fields = "id,name,mimeType,webViewLink";

        var uploadProgress = await uploadRequest.UploadAsync(cancellationToken).ConfigureAwait(false);

        if (uploadProgress.Status != GoogleUploadStatus.Completed)
        {
            throw new InvalidOperationException(
                $"Failed to upload '{fileName}' to Google Drive. Upload status: {uploadProgress.Status}.");
        }

        var uploadedFile = uploadRequest.ResponseBody;
        if (uploadedFile == null || string.IsNullOrWhiteSpace(uploadedFile.Id) || string.IsNullOrWhiteSpace(uploadedFile.WebViewLink))
        {
            throw new InvalidOperationException($"Google Drive did not return a valid attachment link for '{fileName}'.");
        }

        return new EventAttachment
        {
            FileId = uploadedFile.Id,
            FileUrl = uploadedFile.WebViewLink,
            MimeType = uploadedFile.MimeType ?? contentType,
            Title = uploadedFile.Name ?? fileName
        };
    }

    private static Event CreateGoogleRsvpPatch(string attendeeEmail, string responseStatus, string comment)
        => new()
        {
            // Google patch replaces arrays wholesale unless attendeesOmitted is true.
            // Marking this as a partial attendee list preserves every other guest.
            AttendeesOmitted = true,
            Attendees =
            [
                new EventAttendee
                {
                    Email = attendeeEmail,
                    ResponseStatus = responseStatus,
                    Comment = comment
                }
            ]
        };

    private static Event CreateGoogleCalendarEvent(
        CalendarItem calendarItem,
        IReadOnlyCollection<CalendarEventAttendee> attendees,
        IReadOnlyCollection<Reminder> reminders,
        bool includeEventId,
        bool includeStatus,
        bool includeEmptyRecurrence)
    {
        var googleEvent = new Event
        {
            Id = includeEventId ? calendarItem.Id.ToString("N").ToLowerInvariant() : null,
            Summary = calendarItem.Title,
            Description = calendarItem.Description,
            Location = calendarItem.Location,
            // Event status is not the attendee's response status. Updates must leave it
            // untouched; RSVP changes use attendees[].responseStatus instead.
            Status = includeStatus ? "confirmed" : null,
            Transparency = calendarItem.ShowAs == CalendarItemShowAs.Free ? "transparent" : "opaque",
            Attendees = attendees?
                .Select(attendee => new EventAttendee
                {
                    Email = attendee.Email,
                    DisplayName = attendee.Name,
                    Optional = attendee.IsOptionalAttendee
                })
                .ToList()
        };

        if (calendarItem.IsAllDayEvent)
        {
            googleEvent.Start = new EventDateTime
            {
                Date = FormatGoogleCalendarDate(calendarItem.StartDate),
                TimeZone = NormalizeGoogleTimeZoneId(calendarItem.StartTimeZone)
            };
            googleEvent.End = new EventDateTime
            {
                Date = FormatGoogleCalendarDate(calendarItem.EndDate),
                TimeZone = NormalizeGoogleTimeZoneId(calendarItem.EndTimeZone ?? calendarItem.StartTimeZone)
            };
        }
        else
        {
            var startTimeZone = NormalizeGoogleTimeZoneId(calendarItem.StartTimeZone);
            var endTimeZoneId = calendarItem.EndTimeZone ?? calendarItem.StartTimeZone;
            var endTimeZone = NormalizeGoogleTimeZoneId(endTimeZoneId);

            googleEvent.Start = new EventDateTime
            {
                DateTimeDateTimeOffset = new DateTimeOffset(
                    DateTime.SpecifyKind(calendarItem.StartDate, DateTimeKind.Unspecified),
                    ResolveOffset(calendarItem.StartDate, calendarItem.StartTimeZone)),
                TimeZone = startTimeZone
            };
            googleEvent.End = new EventDateTime
            {
                DateTimeDateTimeOffset = new DateTimeOffset(
                    DateTime.SpecifyKind(calendarItem.EndDate, DateTimeKind.Unspecified),
                    ResolveOffset(calendarItem.EndDate, endTimeZoneId)),
                TimeZone = endTimeZone
            };
        }

        if (reminders != null)
        {
            googleEvent.Reminders = new Event.RemindersData
            {
                UseDefault = false,
                Overrides = ReminderSyncPlan.Split(reminders, CalendarCapabilities.Gmail).Server
                    .Select(reminder => new EventReminder
                    {
                        Method = reminder.ReminderType == CalendarItemReminderType.Email ? "email" : "popup",
                        Minutes = (int)(reminder.DurationInSeconds / 60)
                    })
                    .ToList()
            };
        }

        // Recurrence is owned by the series master. Sending it on an occurrence can
        // make providers reject an otherwise valid instance edit.
        if (!calendarItem.IsRecurringChild &&
            (includeEmptyRecurrence || !string.IsNullOrWhiteSpace(calendarItem.Recurrence)))
        {
            googleEvent.Recurrence = string.IsNullOrWhiteSpace(calendarItem.Recurrence)
                ? []
                : calendarItem.Recurrence
                    .Split(Wino.Core.Domain.Constants.CalendarEventRecurrenceRuleSeperator, StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.Trim())
                    .Where(line => !string.IsNullOrWhiteSpace(line))
                    .ToList();
        }

        return googleEvent;
    }

    private static TimeSpan ResolveOffset(DateTime dateTime, string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
            return TimeSpan.Zero;

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId).GetUtcOffset(dateTime);
        }
        catch
        {
            return TimeSpan.Zero;
        }
    }

    private static string NormalizeGoogleTimeZoneId(string timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
            return timeZoneId;

        if (timeZoneId.Contains('/'))
            return timeZoneId;

        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(timeZoneId, out var ianaTimeZoneId))
            return ianaTimeZoneId;

        return timeZoneId;
    }

    #region Provider mail filters

    public async Task<IReadOnlyList<MailFilter>> GetProviderFiltersAsync(CancellationToken cancellationToken = default)
    {
        var response = await _gmailFilterService.Users.Settings.Filters.List("me")
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);

        return response?.Filter?
            .Where(filter => filter != null)
            .Select((filter, index) => ToMailFilter(filter, index))
            .ToList() ?? [];
    }

    public async Task<MailFilter> CreateProviderFilterAsync(
        MailFilter filter,
        CancellationToken cancellationToken = default)
    {
        var created = await _gmailFilterService.Users.Settings.Filters
            .Create(ToGmailFilter(filter), "me")
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);

        return created == null
            ? throw new InvalidOperationException("Gmail did not return the created filter.")
            : CopyLocalMetadata(ToMailFilter(created, 0), filter);
    }

    public async Task<MailFilter> UpdateProviderFilterAsync(
        MailFilter filter,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filter.RemoteId))
            throw new InvalidOperationException("The Gmail filter has no remote identifier.");

        // Gmail has no update endpoint. Create the replacement first, delete the old
        // filter second, and remove the replacement if the second operation fails.
        var created = await _gmailFilterService.Users.Settings.Filters
            .Create(ToGmailFilter(filter), "me")
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);

        if (created == null || string.IsNullOrWhiteSpace(created.Id))
            throw new InvalidOperationException("Gmail did not return the replacement filter.");

        try
        {
            await DeleteProviderFilterAsync(filter.RemoteId, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                await DeleteProviderFilterAsync(created.Id, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception rollbackException)
            {
                _logger.Error(
                    rollbackException,
                    "Failed to roll back replacement Gmail filter {FilterId} for account {AccountId}.",
                    created.Id,
                    Account.Id);
            }

            throw;
        }

        return CopyLocalMetadata(ToMailFilter(created, 0), filter);
    }

    public async Task DeleteProviderFilterAsync(string remoteId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(remoteId))
            throw new ArgumentException("A remote Gmail filter identifier is required.", nameof(remoteId));

        await _gmailFilterService.Users.Settings.Filters.Delete("me", remoteId)
            .ExecuteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static MailFilter ToMailFilter(GmailFilter gmailFilter, int index)
    {
        var filter = new MailFilter
        {
            ManagementType = MailFilterManagementType.Provider,
            RemoteId = gmailFilter.Id,
            Name = $"Gmail filter {index + 1}",
            IsEnabled = true,
            Sequence = index,
            IsReadOnly = true,
            ProviderSummary = BuildGmailSummary(gmailFilter)
        };

        var criteria = gmailFilter.Criteria;
        if (!string.IsNullOrWhiteSpace(criteria?.From))
            AddGmailCondition(filter, MailFilterConditionField.FromAddress, criteria.From);
        if (!string.IsNullOrWhiteSpace(criteria?.Subject))
            AddGmailCondition(filter, MailFilterConditionField.Subject, criteria.Subject);
        if (!string.IsNullOrWhiteSpace(criteria?.Query))
            AddGmailCondition(filter, MailFilterConditionField.PreviewText, criteria.Query);
        if (criteria?.HasAttachment is bool hasAttachment)
        {
            filter.Conditions.Add(new MailFilterCondition
            {
                Field = MailFilterConditionField.HasAttachments,
                Operator = MailFilterConditionOperator.Equals,
                Value = hasAttachment.ToString()
            });
        }

        var addLabels = gmailFilter.Action?.AddLabelIds?.ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var removeLabels = gmailFilter.Action?.RemoveLabelIds?.ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (removeLabels.Contains("UNREAD"))
            AddGmailAction(filter, MailFilterActionType.MarkRead);
        else if (addLabels.Contains("UNREAD"))
            AddGmailAction(filter, MailFilterActionType.MarkUnread);

        if (addLabels.Contains("STARRED"))
            AddGmailAction(filter, MailFilterActionType.SetFlag);
        else if (removeLabels.Contains("STARRED"))
            AddGmailAction(filter, MailFilterActionType.ClearFlag);

        if (addLabels.Contains("TRASH"))
            AddGmailAction(filter, MailFilterActionType.SoftDelete);
        else if (addLabels.Contains("SPAM"))
            AddGmailAction(filter, MailFilterActionType.MoveToJunk);
        else if (removeLabels.Contains("SPAM"))
            AddGmailAction(filter, MailFilterActionType.MarkAsNotJunk);
        else if (removeLabels.Contains("INBOX"))
        {
            var targetLabel = addLabels.FirstOrDefault(label => !IsStateLabel(label));
            AddGmailAction(
                filter,
                targetLabel == null ? MailFilterActionType.Archive : MailFilterActionType.Move,
                targetLabel);
        }

        return filter;
    }

    private static GmailFilter ToGmailFilter(MailFilter filter)
    {
        if (filter.StopProcessing || filter.MatchMode != MailFilterMatchMode.All)
            throw new NotSupportedException("Gmail filters do not support stop processing or match-any behavior.");

        var criteria = new FilterCriteria();
        var queryParts = new List<string>();
        foreach (var condition in filter.Conditions.OrderBy(condition => condition.Order))
        {
            if (!IsGmailFilterConditionSupported(condition))
            {
                throw new NotSupportedException(
                    $"{condition.Field} with {condition.Operator} is not supported by Gmail filters.");
            }

            switch (condition.Field)
            {
                case MailFilterConditionField.FromAddress:
                    criteria.From = condition.Value;
                    break;
                case MailFilterConditionField.Subject:
                    criteria.Subject = condition.Value;
                    break;
                case MailFilterConditionField.PreviewText:
                    queryParts.Add(condition.Value);
                    break;
                case MailFilterConditionField.HasAttachments:
                    criteria.HasAttachment = bool.TryParse(condition.Value, out var hasAttachment) && hasAttachment;
                    break;
                case MailFilterConditionField.Importance:
                    queryParts.Add(string.Equals(condition.Value, "High", StringComparison.OrdinalIgnoreCase)
                        ? "is:important"
                        : "-is:important");
                    break;
                default:
                    throw new NotSupportedException($"{condition.Field} is not supported by Gmail filters.");
            }
        }

        if (queryParts.Count > 0)
            criteria.Query = string.Join(" ", queryParts);

        var addLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var removeLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in filter.Actions.OrderBy(action => action.Order))
        {
            switch (action.Type)
            {
                case MailFilterActionType.MarkRead:
                    removeLabels.Add("UNREAD");
                    break;
                case MailFilterActionType.MarkUnread:
                    addLabels.Add("UNREAD");
                    break;
                case MailFilterActionType.SetFlag:
                    addLabels.Add("STARRED");
                    break;
                case MailFilterActionType.ClearFlag:
                    removeLabels.Add("STARRED");
                    break;
                case MailFilterActionType.Move:
                    removeLabels.Add("INBOX");

                    // Moving to the virtual Archive folder is archiving: there is no ARCHIVE label to add.
                    if (IsGmailLabelId(action.TargetRemoteFolderId))
                        addLabels.Add(action.TargetRemoteFolderId);
                    break;
                case MailFilterActionType.Archive:
                    removeLabels.Add("INBOX");
                    break;
                case MailFilterActionType.MoveToJunk:
                    removeLabels.Add("INBOX");
                    addLabels.Add("SPAM");
                    break;
                case MailFilterActionType.MarkAsNotJunk:
                    removeLabels.Add("SPAM");
                    addLabels.Add("INBOX");
                    break;
                case MailFilterActionType.SoftDelete:
                    removeLabels.Add("INBOX");
                    addLabels.Add("TRASH");
                    break;
                default:
                    throw new NotSupportedException($"{action.Type} is not supported by Gmail filters.");
            }
        }

        return new GmailFilter
        {
            Criteria = criteria,
            Action = new FilterAction
            {
                AddLabelIds = addLabels.Count == 0 ? null : addLabels.ToList(),
                RemoveLabelIds = removeLabels.Count == 0 ? null : removeLabels.ToList()
            }
        };
    }

    private static MailFilter CopyLocalMetadata(MailFilter providerFilter, MailFilter source)
    {
        providerFilter.Id = source.Id;
        providerFilter.MailAccountId = source.MailAccountId;
        providerFilter.Name = source.Name;
        providerFilter.IsWinoCreated = source.IsWinoCreated;
        providerFilter.IsReadOnly = false;
        providerFilter.CreatedAtUtc = source.CreatedAtUtc;
        return providerFilter;
    }

    private static void AddGmailCondition(
        MailFilter filter,
        MailFilterConditionField field,
        string value)
        => filter.Conditions.Add(new MailFilterCondition
        {
            Field = field,
            Operator = MailFilterConditionOperator.Contains,
            Value = value
        });

    private static void AddGmailAction(
        MailFilter filter,
        MailFilterActionType type,
        string targetRemoteFolderId = null)
        => filter.Actions.Add(new MailFilterAction
        {
            Type = type,
            TargetRemoteFolderId = targetRemoteFolderId
        });

    private static bool IsStateLabel(string label)
        => label is "INBOX" or "UNREAD" or "STARRED" or "IMPORTANT" or "TRASH" or "SPAM";

    private static bool IsGmailFilterConditionSupported(MailFilterCondition condition)
        => condition.Field switch
        {
            MailFilterConditionField.FromAddress
                or MailFilterConditionField.Subject
                or MailFilterConditionField.PreviewText => condition.Operator == MailFilterConditionOperator.Contains,
            MailFilterConditionField.HasAttachments
                or MailFilterConditionField.Importance => condition.Operator == MailFilterConditionOperator.Equals,
            _ => false
        };

    private static string BuildGmailSummary(GmailFilter filter)
    {
        var criteriaCount = new[]
        {
            filter.Criteria?.From,
            filter.Criteria?.Subject,
            filter.Criteria?.Query,
            filter.Criteria?.NegatedQuery
        }.Count(value => !string.IsNullOrWhiteSpace(value))
            + (filter.Criteria?.HasAttachment.HasValue == true ? 1 : 0);
        var actionCount = (filter.Action?.AddLabelIds?.Count ?? 0)
            + (filter.Action?.RemoveLabelIds?.Count ?? 0)
            + (!string.IsNullOrWhiteSpace(filter.Action?.Forward) ? 1 : 0);
        return string.Format(Translator.MailFilters_ProviderSummary, criteriaCount, actionCount);
    }

    #endregion
}
