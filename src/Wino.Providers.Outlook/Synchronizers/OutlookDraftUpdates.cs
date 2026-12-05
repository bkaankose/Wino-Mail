using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Graph.Models;
using MimeKit;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Extensions;
using Wino.Providers.Outlook.Extensions;
using Wino.Services.Models.MailItem;

namespace Wino.Providers.Outlook.Synchronizers;

public partial class OutlookSynchronizer
{
    private sealed record AttachmentFingerprint(string Name, string ContentType, bool Inline, string ContentId, string Hash);
    private sealed record CachedAttachment(DateTimeOffset? Modified, AttachmentFingerprint Fingerprint);
    private readonly ConcurrentDictionary<(string Message, string Attachment), CachedAttachment> _draftAttachmentCache = new();

    private static AttachmentFingerprint Fingerprint(FileAttachment file) => new(file.Name, file.ContentType,
        file.IsInline ?? false, file.ContentId ?? string.Empty, Convert.ToHexString(SHA256.HashData(file.ContentBytes ?? [])));

    internal static Message CreateDraftPatch(MimeMessage mime)
    {
        var message = mime.AsOutlookMessage(false);
        message.IsDraft = null;
        message.IsRead = null;
        message.ConversationId = null;
        message.InternetMessageHeaders = null;
        message.Subject ??= string.Empty;
        return message;
    }

    // PidTagDeferredSendTime: Exchange keeps the sent message in the Outbox and sends it at this time.
    internal static SingleValueLegacyExtendedProperty CreateDeferredSendTimeProperty(DateTime sendAtUtc) => new()
    {
        Id = "SystemTime 0x3FEF",
        Value = DateTime.SpecifyKind(sendAtUtc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)
    };

    public override async Task<DraftUpdateIdentity> UpdateDraftAsync(DraftUpdateSnapshot snapshot,
        MailCopy draft, CancellationToken cancellationToken = default)
    {
        using var mime = snapshot.OpenMime();
        var mailbox = await ResolveMailboxAsync(draft).ConfigureAwait(false);
        await SendInMailboxAsync(_graphClient.Me.Messages[draft.Id].ToPatchRequestInformation(CreateDraftPatch(mime)), mailbox,
            Message.CreateFromDiscriminatorValue, cancellationToken).ConfigureAwait(false);
        await ReconcileDraftAttachmentsAsync(draft.Id, mailbox, mime, cancellationToken).ConfigureAwait(false);
        return DraftUpdateIdentity.From(draft);
    }

    internal static bool SameDraftAttachment(FileAttachment left, FileAttachment right) =>
        left.ContentBytes != null && right.ContentBytes != null && Fingerprint(left) == Fingerprint(right);

    private async Task ReconcileDraftAttachmentsAsync(string messageId, string mailbox, MimeMessage mime, CancellationToken token)
    {
        var remaining = mime.ExtractAttachments();
        var existing = new List<Attachment>();
        var page = await SendInMailboxAsync(_graphClient.Me.Messages[messageId].Attachments.ToGetRequestInformation(
            options => options.QueryParameters.Select = ["id", "name", "contentType", "size", "isInline", "lastModifiedDateTime"]), mailbox,
            AttachmentCollectionResponse.CreateFromDiscriminatorValue, token).ConfigureAwait(false);
        while (page != null)
        {
            existing.AddRange(page.Value ?? []);
            if (string.IsNullOrEmpty(page.OdataNextLink)) break;
            page = await _graphClient.Me.Messages[messageId].Attachments.WithUrl(page.OdataNextLink)
                .GetAsync(cancellationToken: token).ConfigureAwait(false);
        }

        foreach (var attachment in existing)
        {
            token.ThrowIfCancellationRequested();
            var key = (messageId, attachment.Id);
            AttachmentFingerprint fingerprint = null;
            if (_draftAttachmentCache.TryGetValue(key, out var cached) && cached.Modified == attachment.LastModifiedDateTime)
                fingerprint = cached.Fingerprint;
            else
            {
                var full = attachment as FileAttachment;
                if (full != null && full.ContentBytes == null)
                    full = await SendInMailboxAsync(_graphClient.Me.Messages[messageId].Attachments[attachment.Id].ToGetRequestInformation(),
                        mailbox, Attachment.CreateFromDiscriminatorValue, token).ConfigureAwait(false) as FileAttachment;
                if (full?.ContentBytes != null)
                {
                    fingerprint = Fingerprint(full);
                    _draftAttachmentCache[key] = new(attachment.LastModifiedDateTime, fingerprint);
                }
            }

            var match = fingerprint == null ? null : remaining.FirstOrDefault(x => Fingerprint(x) == fingerprint);
            if (match != null) remaining.Remove(match);
            else
            {
                await SendNoContentInMailboxAsync(_graphClient.Me.Messages[messageId].Attachments[attachment.Id].ToDeleteRequestInformation(), mailbox, token).ConfigureAwait(false);
                _draftAttachmentCache.TryRemove(key, out _);
            }
        }

        foreach (var attachment in remaining)
            await UploadDraftAttachmentAsync(messageId, mailbox, attachment, token).ConfigureAwait(false);
    }

    private async Task UploadDraftAttachmentAsync(string messageId, string mailbox, FileAttachment attachment, CancellationToken token)
    {
        var bytes = attachment.ContentBytes ?? [];
        if (bytes.Length < SimpleAttachmentUploadLimitBytes)
        {
            await SendInMailboxAsync(_graphClient.Me.Messages[messageId].Attachments.ToPostRequestInformation(attachment), mailbox,
                Attachment.CreateFromDiscriminatorValue, token).ConfigureAwait(false);
            return;
        }
        if (bytes.Length > MaximumUploadSessionAttachmentSizeBytes)
            throw new InvalidOperationException("Draft attachment exceeds the provider limit.");

        var body = new Microsoft.Graph.Me.Messages.Item.Attachments.CreateUploadSession.CreateUploadSessionPostRequestBody
        {
            AttachmentItem = new AttachmentItem
            {
                AttachmentType = AttachmentType.File, Name = attachment.Name, Size = bytes.LongLength,
                ContentType = attachment.ContentType, ContentId = attachment.ContentId, IsInline = attachment.IsInline
            }
        };
        UploadSession session;
        try
        {
            session = await SendInMailboxAsync(_graphClient.Me.Messages[messageId].Attachments.CreateUploadSession.ToPostRequestInformation(body),
                mailbox, UploadSession.CreateFromDiscriminatorValue, token).ConfigureAwait(false);
        }
        catch (Microsoft.Kiota.Abstractions.ApiException ex) when (!string.IsNullOrEmpty(mailbox) && ex.ResponseStatusCode == 403)
        {
            // Graph refuses delegated upload sessions outside the signed-in user's own mailbox (a known Graph limit).
            throw new InvalidOperationException(Wino.Core.Domain.Translator.SharedMailbox_LargeAttachmentNotSupported, ex);
        }
        if (string.IsNullOrEmpty(session?.UploadUrl)) throw new InvalidOperationException("Draft upload session is unavailable.");

        try { await UploadAttachmentInChunksAsync(session.UploadUrl, bytes, token).ConfigureAwait(false); }
        catch
        {
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var client = new HttpClient();
            try
            {
                using var response = await client.DeleteAsync(session.UploadUrl, cleanup.Token).ConfigureAwait(false);
            }
            catch (Exception) { /* A session also expires on the server. Never log its URL. */ }
            throw;
        }
    }
}
