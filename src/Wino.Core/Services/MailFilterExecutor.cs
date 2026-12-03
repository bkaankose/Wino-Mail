using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Requests.Mail;
using Wino.Services.Interfaces;

namespace Wino.Core.Services;

public class MailFilterExecutor(
    IMailFilterService mailFilterService,
    IMailService mailService,
    IFolderService folderService,
    IWinoRequestProcessor requestProcessor,
    IWinoRequestDelegator requestDelegator,
    IAppLockService appLock,
    IMailCategoryService categoryService,
    IMailProviderRegistry providers,
    IMessenger messenger,
    IMailSnoozeService snoozeService = null,
    IIgnoredThreadService ignoredThreads = null) : IMailFilterExecutor
{
    private readonly ILogger _logger = Log.ForContext<MailFilterExecutor>();

    /// <summary>New mail of an ignored conversation lands in these folders; Sent, Drafts, Archive, Deleted and Junk keep theirs.</summary>
    private static bool IsIgnorableArrivalFolder(MailItemFolder folder)
        => folder?.SpecialFolderType is SpecialFolderType.Inbox or SpecialFolderType.Other;

    private async Task<bool> IsIgnoredArrivalAsync(Guid accountId, MailCopy message)
    {
        if (ignoredThreads == null || string.IsNullOrWhiteSpace(message?.ThreadId))
            return false;

        await ignoredThreads.InitializeAsync().ConfigureAwait(false);
        return ignoredThreads.IsIgnored(accountId, message.ThreadId);
    }

    public async Task<bool> ShouldSuppressNewMessageAsync(
        Guid accountId,
        string sourceRemoteFolderId,
        MailCopy message,
        CancellationToken cancellationToken = default)
    {
        if (message == null || string.IsNullOrWhiteSpace(sourceRemoteFolderId))
            return false;

        // A reply to an ignored conversation is archived after the synchronization; it never shows in the Inbox.
        if (await IsIgnoredArrivalAsync(accountId, message).ConfigureAwait(false))
        {
            var accountFolders = await folderService.GetFoldersAsync(accountId).ConfigureAwait(false);
            var sourceFolder = accountFolders.FirstOrDefault(folder =>
                string.Equals(folder.RemoteFolderId, sourceRemoteFolderId, StringComparison.OrdinalIgnoreCase));

            if (IsIgnorableArrivalFolder(sourceFolder) && accountFolders.Any(folder => folder.SpecialFolderType == SpecialFolderType.Archive))
                return true;
        }

        var filters = await mailFilterService
            .GetExecutableFiltersAsync(accountId, sourceRemoteFolderId, cancellationToken)
            .ConfigureAwait(false);

        if (filters.Count == 0)
            return false;

        var folders = await folderService.GetFoldersAsync(accountId).ConfigureAwait(false);
        var availableRemoteFolderIds = folders
            .Where(folder => !string.IsNullOrWhiteSpace(folder.RemoteFolderId))
            .Select(folder => folder.RemoteFolderId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        HashSet<Guid> categoryIds = null;
        foreach (var filter in filters)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Matches(filter, message))
                continue;

            if (await mailFilterService
                .HasExecutionAsync(filter.Id, message.Id, sourceRemoteFolderId, cancellationToken)
                .ConfigureAwait(false))
            {
                if (filter.StopProcessing)
                    return false;
                continue;
            }

            var actionableActions = filter.Actions
                .Where(action => ToMailOperation(action.Type) != MailOperation.None)
                .ToList();

            if (actionableActions.Count == 0)
            {
                if (filter.StopProcessing && filter.Actions.Any(action => action.Type == MailFilterActionType.AssignCategory))
                {
                    categoryIds ??= (await categoryService.GetCategoriesAsync(accountId).ConfigureAwait(false))
                        .Select(category => category.Id).ToHashSet();
                    if (filter.Actions.Any(action => action.Type == MailFilterActionType.AssignCategory
                        && action.TargetCategoryId is Guid id && categoryIds.Contains(id)))
                    {
                        return false;
                    }
                }
                continue;
            }

            var hasMissingTarget = actionableActions.Any(action =>
                !string.IsNullOrWhiteSpace(action.TargetRemoteFolderId)
                && !availableRemoteFolderIds.Contains(action.TargetRemoteFolderId));

            if (!hasMissingTarget)
                return true;
        }

        return false;
    }

    public async Task<IReadOnlySet<string>> ProcessNewMessagesAsync(
        Guid accountId,
        IEnumerable<string> remoteMessageIds,
        CancellationToken cancellationToken = default)
    {
        var ids = remoteMessageIds?
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList() ?? [];

        if (ids.Count == 0)
            return new HashSet<string>(StringComparer.Ordinal);

        var messages = await mailService.GetMailItemsAsync(ids).ConfigureAwait(false);
        var folders = await folderService.GetFoldersAsync(accountId).ConfigureAwait(false);
        var foldersById = folders.ToDictionary(folder => folder.Id);
        var foldersByRemoteId = folders
            .Where(folder => !string.IsNullOrWhiteSpace(folder.RemoteFolderId))
            .GroupBy(folder => folder.RemoteFolderId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var requests = new List<IRequestBase>();
        var categoryAssignments = new Dictionary<MailCopy, HashSet<MailCategory>>();
        Dictionary<Guid, MailCategory> accountCategories = null;
        var executions = new List<MailFilterExecution>();
        var suppressedIds = new HashSet<string>(StringComparer.Ordinal);
        var terminalMessageIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var message in messages.Where(message => message != null))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!foldersById.TryGetValue(message.FolderId, out var sourceFolder))
                continue;

            message.AssignedFolder = sourceFolder;
            if (message.AssignedAccount == null)
            {
                _logger.Warning(
                    "Skipping mail filters for message {MessageId}; account {AccountId} could not be hydrated.",
                    message.Id,
                    accountId);
                continue;
            }

            // An ignored conversation is archived and read on arrival, without a notification, before any filter runs.
            if (IsIgnorableArrivalFolder(sourceFolder) && await IsIgnoredArrivalAsync(accountId, message).ConfigureAwait(false))
            {
                var ignoredRequests = await PrepareIgnoredArrivalRequestsAsync(message).ConfigureAwait(false);
                if (ignoredRequests.Count > 0)
                {
                    requests.AddRange(ignoredRequests);
                    suppressedIds.Add(message.Id);
                    continue;
                }
            }

            // A new mail from someone else ends the snooze of its conversation; it shows with a normal notification.
            if (snoozeService != null
                && !string.IsNullOrWhiteSpace(message.ThreadId)
                && sourceFolder.SpecialFolderType is not (SpecialFolderType.Sent or SpecialFolderType.Draft))
            {
                await snoozeService.EndForThreadAsync(accountId, message.ThreadId).ConfigureAwait(false);
            }

            var filters = await mailFilterService
                .GetExecutableFiltersAsync(accountId, sourceFolder.RemoteFolderId, cancellationToken)
                .ConfigureAwait(false);

            foreach (var filter in filters)
            {
                if (terminalMessageIds.Contains(message.Id))
                    break;

                if (!Matches(filter, message))
                    continue;

                if (await mailFilterService
                    .HasExecutionAsync(filter.Id, message.Id, sourceFolder.RemoteFolderId, cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (filter.StopProcessing)
                        break;
                    continue;
                }

                var filterRequests = new List<IRequestBase>();
                var terminalActionQueued = false;
                var categories = new List<MailCategory>();

                foreach (var action in filter.Actions.OrderBy(action => action.Order))
                {
                    if (action.Type == MailFilterActionType.AssignCategory)
                    {
                        accountCategories ??= (await categoryService.GetCategoriesAsync(accountId).ConfigureAwait(false))
                            .ToDictionary(category => category.Id);
                        if (action.TargetCategoryId is Guid categoryId
                            && accountCategories.TryGetValue(categoryId, out var category))
                        {
                            categories.Add(category);
                        }
                        continue;
                    }

                    var operation = ToMailOperation(action.Type);
                    if (operation == MailOperation.None)
                        continue;

                    MailItemFolder targetFolder = null;
                    if (!string.IsNullOrWhiteSpace(action.TargetRemoteFolderId)
                        && !foldersByRemoteId.TryGetValue(action.TargetRemoteFolderId, out targetFolder))
                    {
                        _logger.Warning(
                            "Skipping mail filter {FilterId}; target folder {RemoteFolderId} no longer exists for account {AccountId}.",
                            filter.Id,
                            action.TargetRemoteFolderId,
                            accountId);
                        filterRequests.Clear();
                        categories.Clear();
                        break;
                    }

                    // A move without a destination used to open the folder picker here; nobody answers it during a sync.
                    if (operation == MailOperation.Move && targetFolder == null)
                    {
                        _logger.Warning("Skipping a move action of mail filter {FilterId}; it has no target folder.", filter.Id);
                        terminalActionQueued |= IsTerminal(action.Type);
                        continue;
                    }

                    var preparation = new MailOperationPreperationRequest(
                        operation,
                        message,
                        moveTargetFolder: targetFolder,
                        ignoreHardDeleteProtection: true);
                    var prepared = await requestProcessor.PrepareRequestsAsync(preparation).ConfigureAwait(false);
                    if (prepared?.Count > 0)
                        filterRequests.AddRange(prepared);

                    terminalActionQueued |= IsTerminal(action.Type);
                }

                if (filterRequests.Count == 0 && categories.Count == 0)
                    continue;

                if (categories.Count > 0)
                {
                    if (!categoryAssignments.TryGetValue(message, out var assignments))
                        categoryAssignments.Add(message, assignments = new HashSet<MailCategory>());

                    assignments.UnionWith(categories);
                }

                requests.AddRange(filterRequests);
                executions.Add(new MailFilterExecution
                {
                    MailFilterId = filter.Id,
                    MailAccountId = accountId,
                    RemoteMessageId = message.Id,
                    SourceRemoteFolderId = sourceFolder.RemoteFolderId,
                    State = MailFilterExecutionState.Pending
                });

                if (filterRequests.Count > 0)
                    suppressedIds.Add(message.Id);
                if (terminalActionQueued)
                    terminalMessageIds.Add(message.Id);
                if (filter.StopProcessing)
                    break;
            }
        }

        var localAssignments = new List<(MailCopy Message, MailCategory Category)>();
        foreach (var (message, categories) in categoryAssignments)
        {
            var traits = providers.GetTraits(message.AssignedAccount);
            var synced = categories.Where(category =>
                traits.SynchronizesCategoryAssignments && category.Source == traits.CategorySource).ToList();
            localAssignments.AddRange(categories.Except(synced).Select(category => (message, category)));

            if (synced.Count == 0)
                continue;

            var existing = await categoryService.GetCategoriesForMailAsync(accountId, new[] { message.UniqueId })
                .ConfigureAwait(false);
            if (synced.All(category => existing.Any(assigned => assigned.Id == category.Id)))
                continue;

            var names = existing.Where(category => category.Source == traits.CategorySource)
                .Concat(synced).Select(category => category.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            requests.Add(new MailCategoryAssignmentRequest(message, synced[0].Id, synced[0].Name, names, true)
            {
                IsFromFilter = true
            });
        }

        if (requests.Count > 0)
        {
            // Filters run during synchronization, which the app lock does not stop; they are not user actions.
            using (appLock.AllowActionsWhileLocked())
            {
                await requestDelegator.ExecuteAsync(accountId, requests).ConfigureAwait(false);
            }
        }

        foreach (var group in localAssignments.GroupBy(assignment => assignment.Category.Id))
        {
            await categoryService.AssignCategoryAsync(group.Key, group.Select(assignment => assignment.Message.UniqueId))
                .ConfigureAwait(false);
        }

        if (localAssignments.Count > 0)
            messenger.Send(new BulkMailUpdatedMessage(localAssignments.Select(assignment => assignment.Message).Distinct().ToList()));

        foreach (var execution in executions)
        {
            await mailFilterService.CreateExecutionAsync(execution, cancellationToken).ConfigureAwait(false);
        }

        return suppressedIds;
    }

    private async Task<List<IRequestBase>> PrepareIgnoredArrivalRequestsAsync(MailCopy message)
    {
        var prepared = new List<IRequestBase>();

        try
        {
            if (!message.IsRead)
            {
                var read = await requestProcessor
                    .PrepareRequestsAsync(new MailOperationPreperationRequest(MailOperation.MarkAsRead, message))
                    .ConfigureAwait(false);
                if (read?.Count > 0) prepared.AddRange(read);
            }

            var archive = await requestProcessor
                .PrepareRequestsAsync(new MailOperationPreperationRequest(MailOperation.Archive, message))
                .ConfigureAwait(false);
            if (archive?.Count > 0) prepared.AddRange(archive);
        }
        catch (Wino.Core.Domain.Exceptions.UnavailableSpecialFolderException)
        {
            _logger.Warning("A reply to an ignored conversation stays in place; the account has no Archive folder.");
            return [];
        }

        return prepared;
    }

    internal static bool Matches(MailFilter filter, MailCopy message)
    {
        if (filter.Conditions.Count == 0)
            return true;

        var results = filter.Conditions
            .OrderBy(condition => condition.Order)
            .Select(condition => Matches(condition, message));
        return filter.MatchMode == MailFilterMatchMode.All ? results.All(result => result) : results.Any(result => result);
    }

    private static bool Matches(MailFilterCondition condition, MailCopy message)
    {
        if (condition.Field == MailFilterConditionField.HasAttachments)
        {
            var expected = bool.TryParse(condition.Value, out var value) && value;
            return condition.Operator == MailFilterConditionOperator.NotEquals
                ? message.HasAttachments != expected
                : message.HasAttachments == expected;
        }

        if (condition.Field == MailFilterConditionField.Importance)
        {
            var expected = Enum.TryParse<MailImportance>(condition.Value, true, out var value)
                ? value
                : MailImportance.Normal;
            return condition.Operator == MailFilterConditionOperator.NotEquals
                ? message.Importance != expected
                : message.Importance == expected;
        }

        var expectedText = condition.Value ?? string.Empty;
        if (condition.Field == MailFilterConditionField.RecipientAddress)
        {
            if (message.ToAddresses == null)
                return false;

            var (comparison, negate) = condition.Operator switch
            {
                MailFilterConditionOperator.NotEquals => (MailFilterConditionOperator.Equals, true),
                MailFilterConditionOperator.NotContains => (MailFilterConditionOperator.Contains, true),
                _ => (condition.Operator, false)
            };

            var anyMatches = message.ToAddresses.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Any(address => CompareText(address, expectedText, comparison));
            return negate ? !anyMatches : anyMatches;
        }

        var actual = condition.Field switch
        {
            MailFilterConditionField.FromAddress => message.FromAddress,
            MailFilterConditionField.FromName => message.FromName,
            MailFilterConditionField.Subject => message.Subject,
            MailFilterConditionField.PreviewText => message.PreviewText,
            _ => string.Empty
        } ?? string.Empty;
        return CompareText(actual, expectedText, condition.Operator);
    }

    private static bool CompareText(string actual, string expectedText, MailFilterConditionOperator comparison)
        => comparison switch
        {
            MailFilterConditionOperator.Equals => string.Equals(actual, expectedText, StringComparison.OrdinalIgnoreCase),
            MailFilterConditionOperator.NotEquals => !string.Equals(actual, expectedText, StringComparison.OrdinalIgnoreCase),
            MailFilterConditionOperator.Contains => actual.Contains(expectedText, StringComparison.OrdinalIgnoreCase),
            MailFilterConditionOperator.NotContains => !actual.Contains(expectedText, StringComparison.OrdinalIgnoreCase),
            MailFilterConditionOperator.StartsWith => actual.StartsWith(expectedText, StringComparison.OrdinalIgnoreCase),
            MailFilterConditionOperator.EndsWith => actual.EndsWith(expectedText, StringComparison.OrdinalIgnoreCase),
            _ => false
        };

    private static MailOperation ToMailOperation(MailFilterActionType action)
        => action switch
        {
            MailFilterActionType.MarkRead => MailOperation.MarkAsRead,
            MailFilterActionType.MarkUnread => MailOperation.MarkAsUnread,
            MailFilterActionType.SetFlag => MailOperation.SetFlag,
            MailFilterActionType.ClearFlag => MailOperation.ClearFlag,
            MailFilterActionType.Move => MailOperation.Move,
            MailFilterActionType.Archive => MailOperation.Archive,
            MailFilterActionType.MoveToJunk => MailOperation.MoveToJunk,
            MailFilterActionType.MarkAsNotJunk => MailOperation.MarkAsNotJunk,
            MailFilterActionType.SoftDelete => MailOperation.SoftDelete,
            MailFilterActionType.HardDelete => MailOperation.HardDelete,
            _ => MailOperation.None
        };

    private static bool IsTerminal(MailFilterActionType action)
        => action is MailFilterActionType.Move
            or MailFilterActionType.Archive
            or MailFilterActionType.MoveToJunk
            or MailFilterActionType.MarkAsNotJunk
            or MailFilterActionType.SoftDelete
            or MailFilterActionType.HardDelete;
}
