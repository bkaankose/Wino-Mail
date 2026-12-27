#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.Agent.Runtime.Plan;
using Wino.Agent.Runtime.Policy;
using Wino.Agent.Runtime.Resolve;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Mcp;
using Wino.Core.Requests;
using Wino.Core.Requests.Tasks;

namespace Wino.Core.Services.Mcp;

internal sealed partial class McpTools
{
    private const int MaximumMails = 100;
    private const string MovedNote = "Moved mails can have new ids. Search again before you use them.";

    private static readonly Dictionary<string, AgentAction> MailChanges = new(StringComparer.Ordinal)
    {
        ["mark_read"] = AgentAction.MarkRead,
        ["mark_unread"] = AgentAction.MarkUnread,
        ["flag"] = AgentAction.Flag,
        ["unflag"] = AgentAction.Unflag,
        ["pin"] = AgentAction.Pin,
        ["unpin"] = AgentAction.Unpin,
        ["archive"] = AgentAction.Archive,
        ["unarchive"] = AgentAction.Unarchive,
        ["delete"] = AgentAction.Delete,
        ["mark_junk"] = AgentAction.MarkJunk,
        ["mark_not_junk"] = AgentAction.MarkNotJunk,
        ["add_category"] = AgentAction.Categorize,
        ["remove_category"] = AgentAction.Uncategorize
    };

    // ---- mail ----------------------------------------------------------------------------------------------------

    private async Task<McpToolResult> UpdateMailAsync(McpCall call)
    {
        var change = call.Args.RequiredString("change");
        if (!MailChanges.TryGetValue(change, out var action))
            throw new McpInputException($"'{change}' is not a change that Wino knows. Use one of: {string.Join(", ", MailChanges.Keys)}.");

        var mails = await RequireMailsAsync(call).ConfigureAwait(false);
        StepArgs args = StepArgs.NoArgs.Instance;
        var target = string.Empty;
        if (action is AgentAction.Categorize or AgentAction.Uncategorize)
        {
            var categoryId = call.Args.RequiredId("category_id");
            var category = await _categories.GetCategoryAsync(categoryId).ConfigureAwait(false);
            if (category is null || mails.Exists(mail => mail.AssignedAccount.Id != category.MailAccountId))
                throw new McpInputException("'category_id' is not a category of the account these mails are in. Call list_folders.");

            args = new StepArgs.MailChangeArgs(CategoryId: categoryId);
            target = category.Name;
        }

        if (action == AgentAction.Delete && mails.Exists(static mail => mail.AssignedFolder?.RoleInMailbox == SpecialFolderType.Deleted))
            throw new McpInputException("Some of these mails are already in the deleted folder. Only the user can delete them for good, in Wino.");

        var moves = action is AgentAction.Archive or AgentAction.Unarchive or AgentAction.Delete or AgentAction.MarkJunk or AgentAction.MarkNotJunk;
        var format = action switch
        {
            AgentAction.MarkRead => Translator.McpActivity_MarkRead,
            AgentAction.MarkUnread => Translator.McpActivity_MarkUnread,
            AgentAction.Flag => Translator.McpActivity_Flag,
            AgentAction.Unflag => Translator.McpActivity_Unflag,
            AgentAction.Pin => Translator.McpActivity_Pin,
            AgentAction.Unpin => Translator.McpActivity_Unpin,
            AgentAction.Archive => Translator.McpActivity_Archive,
            AgentAction.Unarchive => Translator.McpActivity_Unarchive,
            AgentAction.Delete => Translator.McpActivity_Delete,
            AgentAction.MarkJunk => Translator.McpActivity_Junk,
            AgentAction.MarkNotJunk => Translator.McpActivity_NotJunk,
            AgentAction.Categorize => Translator.McpActivity_AddCategory,
            _ => Translator.McpActivity_RemoveCategory
        };
        return await ChangeMailsAsync(call, action, mails, args, format, target, moves).ConfigureAwait(false);
    }

    private async Task<McpToolResult> MoveMailAsync(McpCall call)
    {
        var mails = await RequireMailsAsync(call).ConfigureAwait(false);
        var folderId = call.Args.RequiredId("folder_id");
        var folder = await _folders.GetFolderAsync(folderId).ConfigureAwait(false);
        if (folder is null || mails.Exists(mail => mail.AssignedAccount.Id != folder.MailAccountId))
            throw new McpInputException("'folder_id' is not a folder of the account these mails are in. Call list_folders.");
        if (folder.RoleInMailbox == SpecialFolderType.Deleted)
            throw new McpInputException("Use update_mail with 'delete' to delete mail.");

        return await ChangeMailsAsync(call, AgentAction.MoveToFolder, mails, new StepArgs.MailChangeArgs(DestinationFolderId: folderId),
            Translator.McpActivity_Move, folder.ResolvedDisplayName, true).ConfigureAwait(false);
    }

    private async Task<List<MailCopy>> RequireMailsAsync(McpCall call)
    {
        var mails = new List<MailCopy>();
        foreach (var id in call.Args.RequiredIds("mail_ids", MaximumMails))
            mails.Add(await RequireMailAsync(id).ConfigureAwait(false));
        return mails;
    }

    /// <summary>Runs one mail change through the assistant's plan executor; its policy decides which changes are so large that the user must agree.</summary>
    private async Task<McpToolResult> ChangeMailsAsync(McpCall call, AgentAction action, List<MailCopy> mails, StepArgs args, string activity, string activityTarget, bool moves)
    {
        var target = new StepTarget.MailItems(mails.ConvertAll(static mail => new ItemRef(mail.IsDraft ? ItemKind.Draft : ItemKind.Mail, mail.AssignedAccount.Id, mail.UniqueId.ToString())));
        var index = await DomainIndex.LoadAsync(_queries, call.Ct).ConfigureAwait(false);
        var assessment = PlanPolicy.Assess(action, target, args, mails.Count, index);
        var isDelete = action == AgentAction.Delete;
        // Wino has no way back for a deleted draft, so the user decides about every one of them.
        var drafts = isDelete ? mails.Count(static mail => mail.IsDraft) : 0;
        if (assessment.NeedsConfirmation || drafts > 0)
        {
            var request = new McpApprovalRequest(
                Guid.NewGuid(), McpApprovalKind.LargeChange, call.App.Name,
                string.Format(CultureInfo.CurrentCulture, drafts == 1 && mails.Count == 1 ? Translator.McpApproval_DeleteDraftTitle : isDelete ? Translator.McpApproval_DeleteTitle : action == AgentAction.Archive ? Translator.McpApproval_ArchiveTitle : Translator.McpApproval_ChangeTitle, call.App.Name, mails.Count),
                isDelete ? Translator.McpApproval_Delete : Translator.McpApproval_Allow,
                isDelete ? Translator.McpApproval_DontDelete : Translator.McpApproval_DontAllow)
            {
                Detail = !isDelete ? string.Empty
                    : drafts == 0 ? Translator.McpApproval_DeleteDetail
                    : drafts == mails.Count ? Translator.McpApproval_DeleteDraftsDetail
                    : string.Format(CultureInfo.CurrentCulture, Translator.McpApproval_DeleteSomeDraftsDetail, drafts),
                Facts = drafts == mails.Count ? DraftFacts(mails) : SenderFacts(mails)
            };
            if (!(await call.AskAsync(request).ConfigureAwait(false)).IsApproved)
                return Declined();
        }

        var step = new ResolvedStep(1, action, target, args, null, null, assessment.Risk, assessment.NeedsConfirmation || drafts > 0, "mcp", mails.Count, assessment.Permanent || drafts > 0);
        var outcome = (await _executor.ExecuteAsync(new ResolvedPlan(Guid.NewGuid(), [step], "mcp", 1, false), NoProgress.Instance, call.Ct).ConfigureAwait(false)).Steps[0];
        if (outcome.Status != StepStatus.Done)
            return McpToolResult.Fail(outcome.Detail?.Replace("**", string.Empty).Trim() is { Length: > 0 } reason ? reason : "Wino could not make this change. Tell the user.");

        Record(call, activity, AccountNames(mails), activityTarget);
        return McpToolResult.Json(writer =>
        {
            writer.WriteString("status", "done");
            writer.WriteNumber("changed", outcome.Touched.Count);
            if (moves)
                writer.WriteString("note", MovedNote);
        });
    }

    /// <summary>Who the mails are from, most mails first, so the user can judge a large change without a list of all mails.</summary>
    private static List<McpApprovalFact> SenderFacts(List<MailCopy> mails)
    {
        var senders = mails.GroupBy(static mail => string.IsNullOrWhiteSpace(mail.FromName) ? mail.FromAddress ?? string.Empty : mail.FromName, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(static group => group.Count()).ToList();
        var facts = senders.Take(6).Select(static group => new McpApprovalFact(group.Key, group.Count().ToString(CultureInfo.CurrentCulture))).ToList();
        if (senders.Count > 6)
            facts.Add(new McpApprovalFact(Translator.McpApproval_OtherSenders, senders.Skip(6).Sum(static group => group.Count()).ToString(CultureInfo.CurrentCulture)));
        return facts;
    }

    /// <summary>All drafts are from the user, so their subjects say more than their sender.</summary>
    private static List<McpApprovalFact> DraftFacts(List<MailCopy> drafts)
        => drafts.Take(6).Select(static draft => new McpApprovalFact(Translator.McpApproval_Subject,
            string.IsNullOrWhiteSpace(draft.Subject) ? Translator.MailItemNoSubject : draft.Subject)).ToList();

    private static string AccountNames(IEnumerable<MailCopy> mails)
        => string.Join(", ", mails.Select(static mail => mail.AssignedAccount.Name).Distinct(StringComparer.Ordinal));

    private static McpToolResult Declined(string detail = "The user declined. Do not try again unless the user asks.") => McpToolResult.Status("declined", detail);

    private sealed class NoProgress : IProgress<StepOutcome>
    {
        public static readonly NoProgress Instance = new();

        public void Report(StepOutcome value)
        {
        }
    }

    // ---- tasks ---------------------------------------------------------------------------------------------------

    private async Task<McpToolResult> CreateTaskAsync(McpCall call)
    {
        var args = call.Args;
        var title = args.RequiredString("title");
        AccountTaskList? list;
        if (args.Id("list_id") is { } listId)
            list = await RequireTaskListAsync(listId, call.Ct).ConfigureAwait(false);
        else
        {
            var shared = (await SharedAccountsAsync(call.Ct).ConfigureAwait(false)).Select(static account => account.Id).ToHashSet();
            var lists = (await _tasks.GetTaskListsAsync().ConfigureAwait(false) ?? []).Where(item => !item.IsReadOnly && shared.Contains(item.MailAccountId)).ToList();
            list = lists.Find(item => item.Id == _preferences.LastUsedTaskListId) ?? lists.Find(static item => item.IsDefault) ?? lists.FirstOrDefault();
        }

        if (list is null)
            throw new McpInputException("The user has no to-do list that Wino can change.");
        if (list.IsReadOnly)
            throw new McpInputException("This to-do list is read-only. Use another list from list_accounts.");

        var task = new AccountTask
        {
            Id = Guid.NewGuid(),
            MailAccountId = list.MailAccountId,
            TaskListId = list.Id,
            SourceKind = list.SourceKind,
            Title = title,
            Notes = args.String("notes") ?? string.Empty,
            DueDate = args.Date("due")?.Date,
            IsImportant = args.Bool("important") == true
        };

        await QueueTaskAsync(new TaskActionRequest(task.MailAccountId, TaskSynchronizerOperation.CreateTask, Task: task)).ConfigureAwait(false);
        Record(call, Translator.McpActivity_CreateTask, list.Title, title);
        return TaskResult(task.Id, await WaitForAsync<AccountTask>(async () => await _tasks.GetTaskAsync(task.Id).ConfigureAwait(false), call.Ct).ConfigureAwait(false) is not null);
    }

    private async Task<McpToolResult> UpdateTaskAsync(McpCall call)
    {
        var args = call.Args;
        var task = await _tasks.GetTaskAsync(args.RequiredId("task_id")).ConfigureAwait(false);
        if (task is null || !(await SharedAccountsAsync(call.Ct).ConfigureAwait(false)).Exists(account => account.Id == task.MailAccountId))
            throw new McpInputException("No task has this id now. Call list_tasks again.");
        if (await _tasks.GetTaskListAsync(task.TaskListId).ConfigureAwait(false) is not { IsReadOnly: false } list)
            throw new McpInputException("This task is in a read-only list. Only its owner can change it.");

        var original = RequestEntityCloner.Task(task);
        var desired = RequestEntityCloner.Task(task);
        if (args.String("title") is { } title)
            desired.Title = title;
        if (args.Text("notes") is { } notes)
            desired.Notes = notes;
        if (args.Date("due") is { } due)
            desired.DueDate = due.Date;
        else if (args.Has("due"))
            desired.DueDate = null;
        if (args.Bool("important") is { } important)
            desired.IsImportant = important;
        if (args.Bool("completed") is { } completed && completed != desired.IsCompleted)
        {
            desired.IsCompleted = completed;
            desired.CompletedAtUtc = completed ? DateTime.UtcNow : null;
        }

        await QueueTaskAsync(new TaskActionRequest(task.MailAccountId, TaskSynchronizerOperation.UpdateTask, Task: desired, OriginalTask: original)).ConfigureAwait(false);
        Record(call, Translator.McpActivity_UpdateTask, list.Title, desired.Title);
        return TaskResult(task.Id, await WaitForAsync(async () => await _tasks.GetTaskAsync(task.Id).ConfigureAwait(false) is { } stored && IsSameTask(stored, desired) ? stored : null, call.Ct).ConfigureAwait(false) is not null);
    }

    private Task QueueTaskAsync(TaskActionRequest request) => _requests.ExecuteAsync(request.MailAccountId, (IRequestBase[])[request]);

    /// <summary>
    /// Wino stores a change only after the server confirmed it, so an id works in the next call only from then on.
    /// Null when the server needs longer.
    /// </summary>
    private static async Task<T?> WaitForAsync<T>(Func<Task<T?>> readAsync, CancellationToken ct) where T : class
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            if (await readAsync().ConfigureAwait(false) is { } stored)
                return stored;
            await Task.Delay(TimeSpan.FromMilliseconds(400), ct).ConfigureAwait(false);
        }

        return null;
    }

    // The notes are left out: a server may write them in its own form.
    private static bool IsSameTask(AccountTask stored, AccountTask desired)
        => stored.Title == desired.Title && stored.DueDate?.Date == desired.DueDate?.Date && stored.IsImportant == desired.IsImportant && stored.IsCompleted == desired.IsCompleted;

    private static McpToolResult TaskResult(Guid id, bool isConfirmed) => McpToolResult.Json(writer =>
    {
        writer.WriteString("status", "done");
        writer.WriteString("task_id", id);
        if (!isConfirmed)
            writer.WriteString("note", "The server has not confirmed this yet. Look with list_tasks; do not send it again.");
    });
}
