#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Mcp;
using Wino.Services.Extensions;

namespace Wino.Core.Services.Mcp;

internal sealed partial class McpTools
{
    private const int MaximumRecipients = 50;
    private const string SavedAsDraft = "Saved in Drafts. It is not sent.";
    private static readonly TimeSpan SendWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MappingWait = TimeSpan.FromSeconds(20);

    // ---- new mail ------------------------------------------------------------------------------------------------

    private sealed record NewMail(List<MailboxAddress> To, List<MailboxAddress> Cc, List<MailboxAddress> Bcc, string Subject, McpBody? Body, string Html, List<McpFile> Files)
    {
        public int RecipientCount => To.Count + Cc.Count + Bcc.Count;

        public void Fill(MimeMessage message, MailboxAddress? onlyTo = null)
        {
            if (onlyTo is not null)
                message.To.Add(onlyTo);
            else
            {
                message.To.AddRange(To);
                message.Cc.AddRange(Cc);
                message.Bcc.AddRange(Bcc);
            }

            message.Subject = Subject;
            McpMailContent.SetBody(message, Html, Files, keepsAttachments: false);
        }
    }

    private async Task<NewMail> ReadNewMailAsync(MailAccount account, McpToolArgs args)
    {
        var body = _writer.ReadBody(args);
        var mail = new NewMail(args.Addresses("to"), args.Addresses("cc"), args.Addresses("bcc"), args.String("subject") ?? string.Empty, body,
            await _writer.CompleteBodyAsync(account, body).ConfigureAwait(false), McpMailContent.ReadAttachments(args.Strings("attachments")));
        if (mail.RecipientCount > MaximumRecipients)
            throw new McpInputException($"One call can have at most {MaximumRecipients} recipients. Ask the user before you send to more people.");
        return mail;
    }

    private async Task<McpToolResult> SendMailAsync(McpCall call)
    {
        var account = await RequireAccountAsync(call.Args.RequiredId("account_id"), call.Ct).ConfigureAwait(false);
        var mail = await ReadNewMailAsync(account, call.Args).ConfigureAwait(false);
        var isSeparate = call.Args.Bool("separate") == true;
        if (isSeparate && mail.Cc.Count + mail.Bcc.Count > 0)
            throw new McpInputException("With 'separate', put all addresses in 'to'. 'cc' and 'bcc' cannot be used.");

        if (FindMissing(mail.RecipientCount, mail.Subject, mail.Body?.IsEmpty != false) is { } missing)
            return missing;
        if (McpMailContent.FindPlaceholder(mail.Subject, mail.Html) is { } placeholder)
            return PlaceholderProblem(placeholder);

        var issues = await _checks.FindAsync(McpMailContent.TextOf(mail.Html), mail.Files.Count, isReply: false, mail.RecipientCount, call.Ct).ConfigureAwait(false);
        if (issues.Count > 0 && !call.IsRepeatedAfterFix)
            return ChecksProblem(issues);

        var from = await _writer.SenderAsync(account).ConfigureAwait(false);
        using (var trial = new MimeMessage())
        {
            mail.Fill(trial);
            if (_checks.SizeProblem(account, trial) is { } tooLarge)
                return McpToolResult.NeedsFix(tooLarge);
        }

        var canSeparate = mail.To.Count > 1 && mail.Cc.Count + mail.Bcc.Count == 0;
        var answer = await call.AskAsync(CreateSendRequest(call, new McpApprovalMail(
            from is null ? account.Address : Person(from.Name, from.Address),
            Display(mail.To), Display(mail.Cc), Display(mail.Bcc), mail.Subject, mail.Html,
            mail.Files.ConvertAll(static file => new McpApprovalAttachment(file.Name, file.Folder)),
            canSeparate, isSeparate && canSeparate), mail.RecipientCount, issues), WaitingText(issues)).ConfigureAwait(false);

        if (answer.AddedFiles.Count > 0)
            mail.Files.AddRange(McpMailContent.ReadAttachments(answer.AddedFiles));

        if (answer.EditInWino)
        {
            var (draft, _) = await _writer.CreateAsync(account, message => mail.Fill(message)).ConfigureAwait(false);
            await WaitUntilShownAsync(_executor.ShowMailAsync(draft)).ConfigureAwait(false);
            return Declined("The user opened this mail in Wino to change and send it themselves. Do not send it again.");
        }

        if (!answer.IsApproved)
            return Declined();

        var sent = new List<MailCopy>();
        try
        {
            foreach (var recipient in answer.SendsSeparately && canSeparate ? mail.To.ConvertAll(static to => (MailboxAddress?)to) : [null])
            {
                var (draft, message) = await _writer.CreateAsync(account, target => mail.Fill(target, recipient)).ConfigureAwait(false);
                await _writer.SendAsync(draft, message).ConfigureAwait(false);
                sent.Add(draft);
            }
        }
        catch (Exception ex) when (sent.Count > 0 && ex is not OperationCanceledException)
        {
            Logger.Error(ex, "Only a part of the separate mails could be queued.");
            return McpToolResult.Fail($"Only {sent.Count} of {mail.To.Count} mails were sent, to: {string.Join(", ", mail.To.Take(sent.Count).Select(static to => to.Address))}. Tell the user.");
        }

        Record(call, sent.Count > 1 || mail.RecipientCount > 1 ? Translator.McpActivity_SendToMany : Translator.McpActivity_Send, account.Name,
            mail.RecipientCount > 1 ? mail.RecipientCount : mail.To.Concat(mail.Cc).Concat(mail.Bcc).First().Address);
        return await SentResultAsync(sent, sent.Count > 1
            ? $"{sent.Count} mails were sent, one to each person."
            : mail.RecipientCount > 1 ? $"One mail was sent to {mail.RecipientCount} people." : "The mail was sent.", call.Ct).ConfigureAwait(false);
    }

    private async Task<McpToolResult> SentResultAsync(List<MailCopy> drafts, string detail, CancellationToken ct)
        => await _writer.WaitUntilSentAsync(drafts, SendWait, ct).ConfigureAwait(false)
            ? McpToolResult.Done(detail)
            : McpToolResult.Done("The user approved it, and Wino is sending it now. The server did not confirm it yet. The user can look in the Sent folder.");

    private static McpApprovalRequest CreateSendRequest(McpCall call, McpApprovalMail mail, int recipientCount, List<McpDraftIssue> issues)
        => new(Guid.NewGuid(), McpApprovalKind.SendMail, call.App.Name,
            recipientCount > 1
                ? string.Format(CultureInfo.CurrentCulture, Translator.McpApproval_SendToManyTitle, call.App.Name, recipientCount)
                : string.Format(CultureInfo.CurrentCulture, Translator.McpApproval_SendTitle, call.App.Name),
            issues.Count > 0 ? Translator.DraftCheckDialog_SendAnyway : Translator.McpApproval_Send, Translator.McpApproval_DontSend)
        {
            Mail = mail,
            Warnings = issues.ConvertAll(static issue => issue.Warning)
        };

    private static string? WaitingText(List<McpDraftIssue> issues)
        => issues.Count > 0 ? "Wino shows the mail and the warning to the user. Call again with the same input to get the answer." : null;

    private static List<string> Display(IEnumerable<MailboxAddress> addresses) => addresses.Select(static mailbox => Person(mailbox.Name, mailbox.Address)).ToList();

    private static McpToolResult? FindMissing(int recipientCount, string? subject, bool isBodyEmpty)
    {
        var missing = Missing(recipientCount, subject, isBodyEmpty);
        if (missing.Length == 0)
            return null;

        var names = missing.Select(static name => name == "to" ? "recipient" : name).ToList();
        var list = names.Count == 1 ? $"no {names[0]}" : $"no {string.Join(", no ", names.Take(names.Count - 1))} and no {names[^1]}";
        return McpToolResult.NeedsFix($"The mail has {list}. Ask the user for {(names.Count == 1 ? "it" : "them")}, then call again.", missing);
    }

    private static string[] Missing(int recipientCount, string? subject, bool isBodyEmpty)
    {
        var missing = new List<string>();
        if (recipientCount == 0)
            missing.Add("to");
        if (string.IsNullOrWhiteSpace(subject))
            missing.Add("subject");
        if (isBodyEmpty)
            missing.Add("body");
        return [.. missing];
    }

    private static McpToolResult PlaceholderProblem(string placeholder)
        => McpToolResult.NeedsFix($"The mail still has the placeholder {placeholder}. Fill it in or ask the user, then call again.");

    private static McpToolResult ChecksProblem(List<McpDraftIssue> issues) => McpToolResult.Json(writer =>
    {
        writer.WriteString("status", "needs_fix");
        writer.WriteStartArray("checks");
        foreach (var issue in issues)
        {
            writer.WriteStartObject();
            writer.WriteString("check", issue.Name);
            writer.WriteString("detail", issue.Detail);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteString("detail", "Correct the mail or ask the user. If the mail is right as it is, call again with the same input; Wino then shows the warning to the user.");
    }) with { IsNeedsFix = true };

    // ---- drafts --------------------------------------------------------------------------------------------------

    private async Task<McpToolResult> CreateDraftAsync(McpCall call)
    {
        var account = await RequireAccountAsync(call.Args.RequiredId("account_id"), call.Ct).ConfigureAwait(false);
        var mail = await ReadNewMailAsync(account, call.Args).ConfigureAwait(false);
        var (draft, _) = await _writer.CreateAsync(account, message => mail.Fill(message)).ConfigureAwait(false);
        Record(call, Translator.McpActivity_Draft, account.Name);

        var missing = Missing(mail.RecipientCount, mail.Subject, mail.Body?.IsEmpty != false);
        return McpToolResult.Json(writer =>
        {
            writer.WriteString("status", "done");
            writer.WriteString("draft_id", draft.UniqueId);
            if (missing.Length > 0)
            {
                writer.WriteStartArray("missing");
                foreach (var name in missing)
                    writer.WriteStringValue(name);
                writer.WriteEndArray();
            }
            writer.WriteString("detail", SavedAsDraft);
        });
    }

    private async Task<McpToolResult> CreateReplyAsync(McpCall call)
    {
        var args = call.Args;
        var mail = await RequireMailAsync(args.RequiredId("mail_id")).ConfigureAwait(false);
        if (mail.IsDraft)
            throw new McpInputException("This mail is a draft. Use update_draft to change it.");

        var reason = args.RequiredString("kind") switch
        {
            "reply" => DraftCreationReason.Reply,
            "reply_all" => DraftCreationReason.ReplyAll,
            "forward" => DraftCreationReason.Forward,
            _ => throw new McpInputException("'kind' must be reply, reply_all or forward.")
        };
        var to = args.Addresses("to");
        if (reason == DraftCreationReason.Forward && to.Count == 0)
            throw new McpInputException("A forward needs 'to'. Ask the user who must get it.");
        if (reason != DraftCreationReason.Forward && to.Count > 0)
            throw new McpInputException("Wino sets the recipients of a reply. Leave 'to' out, or change the draft with update_draft.");

        var body = _writer.ReadBody(args);
        var files = McpMailContent.ReadAttachments(args.Strings("attachments"));
        var original = await _executor.ReadMessageAsync(mail, call.Ct).ConfigureAwait(false)
            ?? throw new McpInputException("Wino could not download the original mail. Tell the user.");

        var (draft, message) = await _writer.CreateReplyAsync(mail, original, reason, target =>
        {
            target.To.AddRange(to);
            McpMailContent.SetBody(target, McpMailContent.MarkText(body?.Html ?? string.Empty) + (target.HtmlBody ?? string.Empty), files, keepsAttachments: true);
        }).ConfigureAwait(false);

        Record(call, Translator.McpActivity_Draft, mail.AssignedAccount.Name);
        return McpToolResult.Json(writer =>
        {
            writer.WriteString("status", "done");
            writer.WriteString("draft_id", draft.UniqueId);
            WriteAddresses(writer, "to", message.To);
            if (message.Cc.Count > 0)
                WriteAddresses(writer, "cc", message.Cc);
            writer.WriteString("detail", SavedAsDraft);
        });
    }

    private async Task<McpToolResult> UpdateDraftAsync(McpCall call)
    {
        var args = call.Args;
        var (draft, message) = await RequireDraftAsync(call).ConfigureAwait(false);
        var isChanged = false;
        foreach (var (name, list) in new[] { ("to", message.To), ("cc", message.Cc), ("bcc", message.Bcc) })
        {
            if (!args.Has(name))
                continue;

            var addresses = args.Addresses(name);
            list.Clear();
            list.AddRange(addresses);
            isChanged = true;
        }

        if (args.Text("subject") is { } subject)
        {
            message.Subject = subject.Trim();
            isChanged = true;
        }

        var body = _writer.ReadBody(args);
        var files = args.Has("attachments") ? McpMailContent.ReadAttachments(args.Strings("attachments")) : null;
        if (body is not null || files is not null)
        {
            var html = message.HtmlBody ?? string.Empty;
            if (body is not null)
            {
                html = McpMailContent.ReplaceText(html, body.Html)
                    ?? (string.IsNullOrEmpty(message.InReplyTo) && message.References.Count == 0
                        ? await _writer.CompleteBodyAsync(draft.AssignedAccount, body).ConfigureAwait(false)
                        : throw new McpInputException("Wino cannot tell your text from the original mail in this draft. Create a new reply with create_reply."));
            }

            McpMailContent.SetBody(message, html, files, keepsAttachments: files is null);
            isChanged = true;
        }

        if (!isChanged)
            throw new McpInputException("Nothing changes. Give at least one field.");
        if (!await _writer.SaveAsync(draft, message).ConfigureAwait(false))
            throw new McpInputException("This draft does not exist now. The user sent or deleted it.");

        Record(call, Translator.McpActivity_UpdateDraft, draft.AssignedAccount.Name);
        return McpToolResult.Json(writer =>
        {
            writer.WriteString("status", "done");
            writer.WriteString("draft_id", draft.UniqueId);
        });
    }

    private async Task<McpToolResult> SendDraftAsync(McpCall call)
    {
        var (draft, message) = await RequireDraftAsync(call).ConfigureAwait(false);
        var account = draft.AssignedAccount;
        var recipientCount = message.To.Mailboxes.Count() + message.Cc.Mailboxes.Count() + message.Bcc.Mailboxes.Count();
        var html = McpMailContent.SelfContainedHtml(message);
        // The text of a reply is what stands above the quoted mail, so an empty reply counts as a missing body.
        if (FindMissing(recipientCount, message.Subject, McpMailContent.IsTextEmpty(message.HtmlBody ?? html)) is { } missing)
            return missing;
        if (McpMailContent.FindPlaceholder(message.Subject, McpMailContent.TextOf(message.HtmlBody ?? html)) is { } placeholder)
            return PlaceholderProblem(placeholder);
        if (_checks.SizeProblem(account, message) is { } tooLarge)
            return McpToolResult.NeedsFix(tooLarge);

        var attachments = message.GetMailAttachments();
        var issues = await _checks.FindAsync(McpMailContent.TextOf(message.HtmlBody ?? html), attachments.Count,
            isReply: !string.IsNullOrEmpty(message.InReplyTo), recipientCount, call.Ct).ConfigureAwait(false);
        if (issues.Count > 0 && !call.IsRepeatedAfterFix)
            return ChecksProblem(issues);

        var from = message.From.Mailboxes.FirstOrDefault();
        var answer = await call.AskAsync(CreateSendRequest(call, new McpApprovalMail(
            from is null ? account.Address : Person(from.Name, from.Address),
            Display(message.To.Mailboxes), Display(message.Cc.Mailboxes), Display(message.Bcc.Mailboxes), message.Subject ?? string.Empty, html,
            attachments.ConvertAll(static part => new McpApprovalAttachment(part.FileName ?? "attachment", string.Empty)),
            CanSendSeparately: false, SendsSeparately: false), recipientCount, issues), WaitingText(issues)).ConfigureAwait(false);

        if (answer.EditInWino)
        {
            await WaitUntilShownAsync(_executor.ShowMailAsync(draft)).ConfigureAwait(false);
            return Declined("The user opened this draft in Wino to change and send it themselves. Do not send it again.");
        }

        if (!answer.IsApproved)
            return Declined();

        if (answer.AddedFiles.Count > 0)
            McpMailContent.SetBody(message, message.HtmlBody ?? html, McpMailContent.ReadAttachments(answer.AddedFiles), keepsAttachments: true);

        // The user can take minutes to answer; the draft may have changed or gone in that time.
        var current = await _mails.GetSingleMailItemAsync(draft.UniqueId).ConfigureAwait(false);
        if (current is not { IsDraft: true, AssignedAccount: not null } || _writer.IsOpenInComposer(current))
            throw new McpInputException("The user sent, deleted or opened this draft in the meantime. It was not sent again.");

        await _writer.SendAsync(current, message).ConfigureAwait(false);
        Record(call, recipientCount > 1 ? Translator.McpActivity_SendToMany : Translator.McpActivity_Send, account.Name,
            recipientCount > 1 ? recipientCount : message.To.Mailboxes.Concat(message.Cc.Mailboxes).Concat(message.Bcc.Mailboxes).First().Address);
        return await SentResultAsync([current], "The mail was sent.", call.Ct).ConfigureAwait(false);
    }

    /// <summary>A draft that Wino can change or send: not open in the composer, not encrypted, and known to the server.</summary>
    private async Task<(MailCopy Draft, MimeMessage Message)> RequireDraftAsync(McpCall call)
    {
        var id = call.Args.RequiredId("draft_id");
        var draft = await RequireMailAsync(id).ConfigureAwait(false);
        if (!draft.IsDraft)
            throw new McpInputException("This mail is not a draft.");
        if (_writer.IsOpenInComposer(draft))
            throw new McpInputException("The user has this draft open in Wino. Ask the user to close it or to send it there.");

        var deadline = DateTime.UtcNow + MappingWait;
        while (draft.IsLocalDraft && DateTime.UtcNow < deadline)
        {
            await Task.Delay(500, call.Ct).ConfigureAwait(false);
            draft = await RequireMailAsync(id).ConfigureAwait(false);
        }

        if (draft.IsLocalDraft)
            throw new McpInputException("The mail server did not save this draft yet. Wait a minute and try again.");

        var message = await _executor.ReadMessageAsync(draft, call.Ct).ConfigureAwait(false)
            ?? throw new McpInputException("Wino could not read this draft. Tell the user.");
        if (message.Headers.Contains(Constants.OpenPgpDraftHeader))
            throw new McpInputException("This draft is encrypted. Only the user can change or send it, in Wino.");
        return (draft, message);
    }
}
