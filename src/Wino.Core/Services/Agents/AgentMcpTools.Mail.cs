#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using Wino.Agent.Runtime.Plan;
using Wino.Agent.Runtime.Policy;
using Wino.Agent.Runtime.Resolve;

namespace Wino.Core.Services.Agents;

internal sealed partial class AgentMcpTools
{
    private const int MaxMailsPerChange = 100;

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
    };

    private static readonly HashSet<string> MovingChanges = new(StringComparer.Ordinal) { "archive", "unarchive", "delete", "mark_junk", "mark_not_junk" };

    private const string MovedNote = "Mails that changed folder get new ids. Use search_mail before acting on them again.";

    private IEnumerable<McpTool> MailTools() =>
    [
        new("update_mail", "Change mail",
            "Marks mails read or unread, flags, pins, archives, deletes (moves to deleted items) or marks them as junk. " +
            "Large or permanent changes are refused: the user does those in Wino.",
            """
            {"type":"object","properties":{
              "mail_ids":{"type":"array","items":{"type":"string"},"minItems":1,"maxItems":100,"description":"Ids from search_mail."},
              "change":{"type":"string","enum":["mark_read","mark_unread","flag","unflag","pin","unpin","archive","unarchive","delete","mark_junk","mark_not_junk"]}},
             "required":["mail_ids","change"],"additionalProperties":false}
            """,
            McpToolLevel.Organize, true, UpdateMailAsync),

        new("move_mail", "Move mail",
            "Moves mails to another folder of the same account.",
            """
            {"type":"object","properties":{
              "mail_ids":{"type":"array","items":{"type":"string"},"minItems":1,"maxItems":100},
              "folder_id":{"type":"string","description":"The destination, from list_folders."}},
             "required":["mail_ids","folder_id"],"additionalProperties":false}
            """,
            McpToolLevel.Organize, false, MoveMailAsync),

        new("create_draft", "Create draft",
            "Saves a new draft in the account's Drafts folder. It is not sent. With open_in_composer it also opens in Wino for the user to review.",
            """
            {"type":"object","properties":{
              "account_id":{"type":"string","description":"Required when the user has more than one account."},
              "to":{"type":"array","items":{"type":"string"},"description":"Addresses, or Name <address>."},
              "cc":{"type":"array","items":{"type":"string"}},
              "bcc":{"type":"array","items":{"type":"string"}},
              "subject":{"type":"string"},
              "body":{"type":"string","description":"Plain text."},
              "open_in_composer":{"type":"boolean","default":false}},
             "additionalProperties":false}
            """,
            McpToolLevel.Organize, false, CreateDraftAsync),

        new("create_reply_draft", "Create reply draft",
            "Saves a reply, reply to all or forward of a mail as a draft, quoting the original. It is not sent.",
            """
            {"type":"object","properties":{
              "mail_id":{"type":"string"},
              "kind":{"type":"string","enum":["reply","reply_all","forward"],"default":"reply"},
              "body":{"type":"string","description":"Plain text written above the quoted mail."},
              "to":{"type":"array","items":{"type":"string"},"description":"Recipients of a forward."},
              "open_in_composer":{"type":"boolean","default":false}},
             "required":["mail_id"],"additionalProperties":false}
            """,
            McpToolLevel.Organize, false, CreateReplyDraftAsync),

        new("send_draft", "Send draft",
            "Sends one draft that is already saved on the mail server. A draft created a moment ago is saved after Wino synchronizes it; retry after a few seconds if it is not ready.",
            """{"type":"object","properties":{"draft_id":{"type":"string","description":"The id create_draft or create_reply_draft returned, or a draft from search_mail with drafts_only."}},"required":["draft_id"],"additionalProperties":false}""",
            McpToolLevel.Send, true, SendDraftAsync),
    ];

    private async Task<McpToolResult> UpdateMailAsync(ToolArgs args, CancellationToken ct)
    {
        var change = args.RequiredString("change");
        if (!MailChanges.TryGetValue(change, out var action))
            throw new McpToolArgumentException($"'{change}' is not a change Wino knows.");

        var items = await MailRefsAsync(args.Ids("mail_ids")).ConfigureAwait(false);
        return await RunStepAsync(action, new StepTarget.MailItems(items), StepArgs.NoArgs.Instance, items.Count, change.Replace('_', ' '), false, ct,
            note: MovingChanges.Contains(change) ? MovedNote : null).ConfigureAwait(false);
    }

    private async Task<McpToolResult> MoveMailAsync(ToolArgs args, CancellationToken ct)
    {
        var items = await MailRefsAsync(args.Ids("mail_ids")).ConfigureAwait(false);
        var folderId = args.RequiredId("folder_id");
        foreach (var accountId in items.Select(static i => i.AccountId).OfType<Guid>().Distinct())
        {
            var folders = await _queries.GetFoldersAsync(accountId, ct).ConfigureAwait(false);
            if (!folders.Any(f => f.Id == folderId))
                throw new McpToolArgumentException("'folder_id' is not a folder of the account these mails are in. Use list_folders.");
        }

        return await RunStepAsync(AgentAction.MoveToFolder, new StepTarget.MailItems(items), new StepArgs.MailChangeArgs(DestinationFolderId: folderId),
            items.Count, "move", false, ct, note: MovedNote).ConfigureAwait(false);
    }

    private async Task<McpToolResult> CreateDraftAsync(ToolArgs args, CancellationToken ct)
    {
        var accountId = args.Id("account_id");
        if (accountId is Guid one)
            await RequireAccountAsync(one, ct).ConfigureAwait(false);
        else if ((await _queries.GetAccountsAsync(ct).ConfigureAwait(false)).Count > 1)
            throw new McpToolArgumentException("'account_id' is required because the user has more than one account.");

        var draft = new StepArgs.DraftArgs(
            accountId,
            Recipients(args, "to"),
            Recipients(args, "cc"),
            Recipients(args, "bcc"),
            args.String("subject"),
            args.String("body") is { } body ? new DraftBody(body, BodyKind.Dictated, null) : null,
            null, null, null,
            Send: false,
            OpenInComposer: args.Bool("open_in_composer"));

        return await RunStepAsync(AgentAction.CreateDraft, StepTarget.None.Instance, draft, null, "create a draft", false, ct,
            draft.OpenInComposer ? null : "Saved the draft in the Drafts folder. It is not sent.").ConfigureAwait(false);
    }

    private async Task<McpToolResult> CreateReplyDraftAsync(ToolArgs args, CancellationToken ct)
    {
        var items = await MailRefsAsync([args.RequiredId("mail_id")]).ConfigureAwait(false);
        var kind = args.String("kind") switch
        {
            null or "reply" => ReplyKind.Reply,
            "reply_all" => ReplyKind.ReplyAll,
            "forward" => ReplyKind.Forward,
            var other => throw new McpToolArgumentException($"'{other}' is not reply, reply_all or forward.")
        };

        var draft = new StepArgs.DraftArgs(
            items[0].AccountId,
            kind == ReplyKind.Forward ? Recipients(args, "to") : [],
            [],
            [],
            null,
            args.String("body") is { } body ? new DraftBody(body, BodyKind.Dictated, null) : null,
            kind, null, null,
            Send: false,
            OpenInComposer: args.Bool("open_in_composer"));

        return await RunStepAsync(AgentAction.CreateReplyDraft, new StepTarget.MailItems(items), draft, 1, "create a reply draft", false, ct,
            draft.OpenInComposer ? null : "Saved the draft in the Drafts folder. It is not sent.").ConfigureAwait(false);
    }

    private async Task<McpToolResult> SendDraftAsync(ToolArgs args, CancellationToken ct)
    {
        var draft = await RequireMailAsync(args.RequiredId("draft_id")).ConfigureAwait(false);
        if (!draft.IsDraft)
            return McpToolResult.Fail("This mail is not a draft.");
        if (draft.IsLocalDraft)
            return McpToolResult.Fail("This draft is not saved on the mail server yet. Wait a few seconds and try again.");

        var items = new List<ItemRef> { new(ItemKind.Draft, draft.AssignedAccount!.Id, draft.UniqueId.ToString()) };

        // The user's "Allow agents to send" switch is the confirmation the policy asks for, one draft at a time.
        return await RunStepAsync(AgentAction.SendDrafts, new StepTarget.MailItems(items), StepArgs.NoArgs.Instance, 1, "send a draft", true, ct).ConfigureAwait(false);
    }

    private async Task<List<ItemRef>> MailRefsAsync(IReadOnlyList<Guid> ids)
    {
        if (ids.Count == 0)
            throw new McpToolArgumentException("Name at least one mail id.");
        if (ids.Count > MaxMailsPerChange)
            throw new McpToolArgumentException($"Change at most {MaxMailsPerChange} mails at a time.");

        var items = new List<ItemRef>();
        foreach (var id in ids.Distinct())
        {
            var mail = await RequireMailAsync(id).ConfigureAwait(false);
            items.Add(new ItemRef(mail.IsDraft ? ItemKind.Draft : ItemKind.Mail, mail.AssignedAccount!.Id, mail.UniqueId.ToString()));
        }

        return items;
    }

    private static List<Recipient> Recipients(ToolArgs args, string name)
    {
        var recipients = new List<Recipient>();
        foreach (var text in args.Strings(name))
        {
            if (!MailboxAddress.TryParse(text, out var mailbox) || string.IsNullOrWhiteSpace(mailbox.Address) || !mailbox.Address.Contains('@'))
                throw new McpToolArgumentException($"'{text}' in '{name}' is not an email address.");
            recipients.Add(new Recipient(mailbox.Address, string.IsNullOrWhiteSpace(mailbox.Name) ? null : mailbox.Name));
        }

        return recipients;
    }

    /// <summary>
    /// Runs one change as a one-step plan: the assistant's policy decides the risk, and a step it would ask the user
    /// about is refused, because an MCP client cannot show the user Wino's confirmation.
    /// </summary>
    private async Task<McpToolResult> RunStepAsync(AgentAction action, StepTarget target, StepArgs stepArgs, int? count, string gloss, bool approvedBySetting, CancellationToken ct, string? doneDetail = null, string? note = null)
    {
        var index = await DomainIndex.LoadAsync(_queries, ct).ConfigureAwait(false);
        var assessment = PlanPolicy.Assess(action, target, stepArgs, count, index);
        if (assessment.NeedsConfirmation && !approvedBySetting)
            return McpToolResult.Fail(assessment.Permanent
                ? "This would delete mail permanently. Ask the user to do it in Wino."
                : "This change is too large to make without the user's confirmation. Ask the user to do it in Wino, or change fewer mails.");

        var step = new ResolvedStep(1, action, target, stepArgs, null, null, assessment.Risk, assessment.NeedsConfirmation, gloss, count, assessment.Permanent);
        var plan = new ResolvedPlan(Guid.NewGuid(), [step], gloss, 1, false);
        var outcome = (await _executor.ExecuteAsync(plan, NoProgress.Instance, ct).ConfigureAwait(false)).Steps[0];
        var detail = outcome.Detail?.Replace("**", string.Empty).Trim() ?? string.Empty;

        if (outcome.Status != StepStatus.Done)
            return McpToolResult.Fail(detail.Length > 0 ? detail : $"Wino could not {gloss}.");

        return Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("status", "done");
            writer.WriteString("detail", doneDetail ?? detail);
            if (note is not null)
                writer.WriteString("note", note);
            writer.WriteStartArray("items");
            foreach (var item in outcome.Touched)
            {
                writer.WriteStartObject();
                writer.WriteString("id", item.Id);
                writer.WriteString("kind", item.Kind.ToString().ToLowerInvariant());
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        });
    }

    private sealed class NoProgress : IProgress<StepOutcome>
    {
        public static readonly NoProgress Instance = new();

        public void Report(StepOutcome value)
        {
        }
    }
}
