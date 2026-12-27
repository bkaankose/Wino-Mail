#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MailItem;
using Wino.Services.Extensions;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Core.Services.Mcp;

/// <summary>Creates, changes and sends drafts for the MCP server the way the composer does, without opening it.</summary>
public sealed class McpMailWriter(
    IMailService mails,
    IFolderService folders,
    IAccountService accounts,
    ISignatureService signatures,
    IPreferencesService preferences,
    IWinoRequestDelegator requests,
    IDraftSaveService draftSaves,
    IDraftUpdateCoordinator draftUpdates,
    DraftUpdateRegistry registry,
    IScheduledSendService scheduledSends)
{
    private const string Gap = "<div><br></div><div><br></div>";

    internal McpBody? ReadBody(McpToolArgs args) => McpMailContent.ReadBody(args, preferences.ComposerFont, preferences.ComposerFontSize);

    /// <summary>The whole body of a new mail: HTML goes out as it is, plain text gets the user's signature.</summary>
    internal async Task<string> CompleteBodyAsync(MailAccount account, McpBody? body)
    {
        if (body is { IsPlainText: false })
            return body.Html;

        var html = McpMailContent.MarkText(body?.Html ?? string.Empty);
        if (account.Preferences is { IsSignatureEnabled: true, SignatureIdForNewMessages: { } signatureId }
            && await signatures.GetSignatureAsync(signatureId).ConfigureAwait(false) is { HtmlBody: { Length: > 0 } signature })
            html += Gap + signature;
        return html;
    }

    internal async Task<(MailCopy Draft, MimeMessage Message)> CreateAsync(MailAccount account, Action<MimeMessage> complete)
        => await CreateAsync(account, new DraftCreationOptions { Reason = DraftCreationReason.Empty }, complete, null).ConfigureAwait(false);

    internal Task<(MailCopy Draft, MimeMessage Message)> CreateReplyAsync(MailCopy mail, MimeMessage original, DraftCreationReason reason, Action<MimeMessage> complete)
        => CreateAsync(mail.AssignedAccount, new DraftCreationOptions
        {
            Reason = reason,
            ReferencedMessage = new ReferencedMessage { MailCopy = mail, MimeMessage = original }
        }, complete, mail);

    private async Task<(MailCopy Draft, MimeMessage Message)> CreateAsync(MailAccount account, DraftCreationOptions options, Action<MimeMessage> complete, MailCopy? reference)
    {
        if (await folders.GetSpecialFolderByAccountIdAsync(account.Id, SpecialFolderType.Draft).ConfigureAwait(false) is null)
            throw new McpInputException("This account has no Drafts folder. The user can set one in the account's settings in Wino.");

        options.IsCreatedInBackground = true;
        options.CompleteMessage = complete;
        var (draft, base64) = await mails.CreateDraftAsync(account.Id, options).ConfigureAwait(false);
        await requests.ExecuteAsync(reference is null
            ? new DraftPreparationRequest(account, draft, base64, options.Reason)
            : new DraftPreparationRequest(account, draft, base64, options.Reason, reference)).ConfigureAwait(false);

        draft.AssignedAccount ??= account;
        return (draft, base64.GetMimeMessageFromBase64());
    }

    internal bool IsOpenInComposer(MailCopy draft) => registry.Get(draft.AssignedAccount.Id, draft.UniqueId).Mapping.IsObserved;

    /// <summary>Stores a changed draft and queues it for the server. False when the draft is gone.</summary>
    internal async Task<bool> SaveAsync(MailCopy draft, MimeMessage message)
    {
        var accountId = draft.AssignedAccount.Id;
        var saveLock = registry.Get(accountId, draft.UniqueId).SaveLock;
        await saveLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var from = message.From.Mailboxes.FirstOrDefault();
            var metadata = new MailCopy
            {
                UniqueId = draft.UniqueId,
                FileId = draft.FileId,
                Id = draft.Id,
                FolderId = draft.FolderId,
                MessageId = draft.MessageId,
                Subject = message.Subject ?? string.Empty,
                PreviewText = message.TextBody ?? string.Empty,
                FromAddress = from?.Address ?? draft.FromAddress,
                FromName = from?.Name ?? draft.FromName,
                HasAttachments = message.HasMailAttachments(),
                ToDisplay = MailRecipientDisplay.Format(message.To.Mailboxes.Select(static mailbox => ((string?)mailbox.Name, (string?)mailbox.Address))) ?? string.Empty,
                Importance = draft.Importance,
                IsDraft = true
            };

            using var stream = new MemoryStream();
            await message.WriteToAsync(stream).ConfigureAwait(false);
            return await draftSaves.SaveAsync(new DraftUpdateSnapshot(accountId, draft.UniqueId, stream.ToArray()), metadata).ConfigureAwait(false);
        }
        finally
        {
            saveLock.Release();
        }
    }

    /// <summary>Queues a draft for sending. Call only after the user approved this content.</summary>
    internal async Task SendAsync(MailCopy draft, MimeMessage message)
    {
        var account = draft.AssignedAccount;
        var draftFolder = draft.AssignedFolder ?? await folders.GetFolderAsync(draft.FolderId).ConfigureAwait(false);
        var sentFolder = draftFolder is null ? null : await folders.GetSpecialFolderInMailboxAsync(draftFolder, SpecialFolderType.Sent).ConfigureAwait(false);
        var alias = await SendingAliasAsync(account.Id, message).ConfigureAwait(false);
        if (draftFolder is null || sentFolder is null || alias is null)
            throw new McpInputException("This account cannot send mail now: its Sent folder or its address is missing. The user can check the account's settings in Wino. The mail is saved in Drafts.");

        await scheduledSends.CancelAsync(draft.UniqueId).ConfigureAwait(false);
        if (await draftUpdates.StopAsync(account.Id, draft.UniqueId).ConfigureAwait(false) is { } current)
            DraftUpdateIdentity.From(current).Apply(draft);

        await requests.ExecuteAsync(new SendDraftPreparationRequest(draft, alias, sentFolder, draftFolder, account.Preferences, message.GetBase64MimeMessage())).ConfigureAwait(false);
    }

    /// <summary>True once the server took the mails: the drafts are gone or are no longer drafts.</summary>
    internal async Task<bool> WaitUntilSentAsync(IReadOnlyList<MailCopy> drafts, TimeSpan timeout, CancellationToken ct)
    {
        var waiting = drafts.Select(static draft => draft.UniqueId).ToList();
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var stored = await mails.GetMailCopiesByUniqueIdsAsync(waiting).ConfigureAwait(false);
            waiting = stored.Where(static mail => mail.IsDraft).Select(static mail => mail.UniqueId).ToList();
            if (waiting.Count == 0)
                return true;
            if (DateTime.UtcNow >= deadline)
                return false;

            await Task.Delay(TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
        }
    }

    internal async Task<MailboxAddress?> SenderAsync(MailAccount account)
        => await accounts.GetPrimaryAccountAliasAsync(account.Id).ConfigureAwait(false) is { } alias
            ? new MailboxAddress(string.IsNullOrWhiteSpace(alias.AliasSenderName) ? account.SenderName : alias.AliasSenderName, alias.AliasAddress)
            : null;

    private async Task<MailAccountAlias?> SendingAliasAsync(Guid accountId, MimeMessage message)
    {
        var from = message.From.Mailboxes.FirstOrDefault()?.Address;
        var aliases = await accounts.GetAccountAliasesAsync(accountId).ConfigureAwait(false) ?? [];
        return aliases.Find(alias => string.Equals(alias.AliasAddress, from, StringComparison.OrdinalIgnoreCase))
               ?? await accounts.GetPrimaryAccountAliasAsync(accountId).ConfigureAwait(false);
    }
}
