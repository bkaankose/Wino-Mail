using System;
using System.Linq;
using System.Text;
using MailKit;
using MimeKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;

namespace Wino.Services.Extensions;

public static class MailkitClientExtensions
{
    public const char MailCopyUidSeparator = '_';

    public static uint ResolveUid(string mailCopyId)
    {
        if (string.IsNullOrWhiteSpace(mailCopyId))
            throw new ArgumentOutOfRangeException(nameof(mailCopyId), mailCopyId, "Invalid mailCopyId format.");

        var splitted = mailCopyId.Split(MailCopyUidSeparator);

        if (splitted.Length > 1 && uint.TryParse(splitted[1], out uint parsedUint)) return parsedUint;

        throw new ArgumentOutOfRangeException(nameof(mailCopyId), mailCopyId, "Invalid mailCopyId format.");
    }

    public static bool TryResolveUid(string mailCopyId, out uint uid)
    {
        uid = 0;

        if (string.IsNullOrWhiteSpace(mailCopyId))
            return false;

        var splitted = mailCopyId.Split(MailCopyUidSeparator);

        return splitted.Length > 1 && uint.TryParse(splitted[1], out uid);
    }

    public static uint ResolveUid(MailCopy mailCopy)
    {
        if (mailCopy?.ImapUid > 0)
            return mailCopy.ImapUid;

        return ResolveUid(mailCopy?.Id);
    }

    public static UniqueId ResolveUidStruct(string mailCopyId)
        => new UniqueId(ResolveUid(mailCopyId));

    public static UniqueId ResolveUidStruct(MailCopy mailCopy)
        => new UniqueId(ResolveUid(mailCopy));

    public static string CreateUid(Guid folderId, uint messageUid)
        => $"{folderId}{MailCopyUidSeparator}{messageUid}";

    public static MailImportance GetImportance(this MimeMessage messageSummary)
    {
        if (messageSummary.Headers != null && messageSummary.Headers.Contains(HeaderId.Importance))
        {
            var rawImportance = messageSummary.Headers[HeaderId.Importance];

            return rawImportance switch
            {
                "Low" => MailImportance.Low,
                "High" => MailImportance.High,
                _ => MailImportance.Normal,
            };
        }

        return MailImportance.Normal;
    }

    public static bool GetIsRead(this MessageFlags? flags)
        => flags.GetValueOrDefault().HasFlag(MessageFlags.Seen);

    public static bool GetIsFlagged(this MessageFlags? flags)
        => flags.GetValueOrDefault().HasFlag(MessageFlags.Flagged);

    public static string GetThreadId(this IMessageSummary messageSummary)
    {
        // First check whether we have the default values.

        if (!string.IsNullOrEmpty(messageSummary.ThreadId))
            return messageSummary.ThreadId;

        if (messageSummary.GMailThreadId != null)
            return messageSummary.GMailThreadId.ToString();

        return default;
    }

    public static string GetMessageId(this MimeMessage mimeMessage)
        => MailHeaderExtensions.NormalizeMessageId(mimeMessage.Headers[HeaderId.MessageId]);

    public static string GetReferences(this MessageIdList messageIdList)
        => MailHeaderExtensions.JoinStoredReferences(messageIdList);

    public static string GetInReplyTo(this MimeMessage mimeMessage)
    {
        if (mimeMessage.Headers.Contains(HeaderId.InReplyTo))
        {
            return MailHeaderExtensions.NormalizeMessageId(mimeMessage.Headers[HeaderId.InReplyTo]);
        }

        return string.Empty;
    }

    private static string GetPreviewText(this MimeMessage message)
    {
        if (string.IsNullOrEmpty(message.HtmlBody))
            return message.TextBody;
        else
            return HtmlAgilityPackExtensions.GetPreviewText(message.HtmlBody);
    }

    /// <param name="rawHeaders">
    /// The message's whole header section (BODY[HEADER]) when it was fetched; it takes precedence over the
    /// summary's HEADER.FIELDS and ENVELOPE, which some servers return with downgraded characters.
    /// </param>
    public static MailCopy GetMailDetails(this IMessageSummary messageSummary, MailItemFolder folder, MimeMessage mime = null, HeaderList rawHeaders = null)
    {
        // IMAP UIDs are unique only within a folder.
        // MailCopy.Id maps to {FolderId}_{UID} for deterministic folder-local identity.

        var envelope = messageSummary.Envelope;
        var headers = rawHeaders ?? messageSummary.Headers;
        var fallbackEncoding = mime == null ? MimeHeaderCharsetRecovery.GetBodyFallbackEncoding(messageSummary.Body) : null;

        var messageUid = CreateUid(folder.Id, messageSummary.UniqueId.Id);
        var subject = mime?.Subject ?? GetSummarySubject(messageSummary, headers, fallbackEncoding);
        var previewText = mime != null ? mime.GetPreviewText() : GetPreviewText(messageSummary, subject);

        // Prefer InternalDate (server received time). Fall back to envelope date and finally UTC now.
        var creationDate = messageSummary.InternalDate?.UtcDateTime
                           ?? envelope?.Date?.UtcDateTime
                           ?? DateTime.UtcNow;

        var messageId = MailHeaderExtensions.NormalizeMessageId(mime?.GetMessageId() ?? envelope?.MessageId);
        var fromName = mime != null ? GetActualSenderName(mime) : GetSummarySenderName(messageSummary, headers, fallbackEncoding);
        var fromAddress = mime != null ? GetActualSenderAddress(mime) : GetSummarySenderAddress(messageSummary, headers, fallbackEncoding);
        var references = mime?.References?.GetReferences() ?? messageSummary.References?.GetReferences();
        var inReplyTo = MailHeaderExtensions.NormalizeMessageId(mime != null ? mime.GetInReplyTo() : envelope?.InReplyTo);
        var threadId = ResolveThreadId(messageSummary, messageId, references, inReplyTo);
        var hasAttachments = messageSummary.HasMailAttachments(mime);
        var itemType = mime != null ? MailInvitationReader.GetItemType(mime) : MailInvitationReader.GetItemType(messageSummary.Body);
        var recipients = mime != null
            ? MailRecipientsText.Build(mime.To.Mailboxes.Concat(mime.Cc.Mailboxes).Select(mailbox => mailbox.Address))
            : MailRecipientsText.Build(messageSummary.GetDisplayAddresses(HeaderId.To, headers).Mailboxes
                .Concat(messageSummary.GetDisplayAddresses(HeaderId.Cc, headers).Mailboxes)
                .Select(mailbox => mailbox.Address));

        var copy = new MailCopy()
        {
            Id = messageUid,
            ImapUid = messageSummary.UniqueId.Id,
            ImapUidValidity = folder.UidValidity,
            CreationDate = creationDate,
            ThreadId = threadId,
            MessageId = messageId,
            Subject = subject,
            IsRead = messageSummary.Flags.GetIsRead(),
            IsReadReceiptRequested = mime?.HasReadReceiptRequest()
                                     ?? (messageSummary.Headers?.Contains(Constants.DispositionNotificationToHeader) == true
                                         && !string.IsNullOrWhiteSpace(messageSummary.Headers[Constants.DispositionNotificationToHeader])),
            IsFlagged = messageSummary.Flags.GetIsFlagged(),
            PreviewText = previewText,
            FromAddress = fromAddress,
            FromName = fromName,
            Recipients = recipients,
            IsFocused = false,
            Importance = mime != null ? mime.GetImportance() : MailImportance.Normal,
            References = references,
            InReplyTo = inReplyTo,
            HasAttachments = hasAttachments,
            FileId = Guid.NewGuid(),
            ItemType = itemType
        };

        return copy;
    }

    private static string ResolveThreadId(IMessageSummary messageSummary, string messageId, string references, string inReplyTo)
    {
        var serverThreadId = messageSummary.GetThreadId();
        if (!string.IsNullOrEmpty(serverThreadId))
            return serverThreadId;

        // Fallback threading for IMAP providers that do not expose a native ThreadId:
        // - Prefer root of References chain
        // - Then In-Reply-To
        // - Finally own Message-Id (single-message thread root)
        var rootReference = references?
            .Split(new[] { ';', ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(NormalizeThreadToken)
            .FirstOrDefault();

        if (!string.IsNullOrEmpty(rootReference))
            return rootReference;

        var normalizedInReplyTo = NormalizeThreadToken(inReplyTo);
        if (!string.IsNullOrEmpty(normalizedInReplyTo))
            return normalizedInReplyTo;

        var normalizedMessageId = NormalizeThreadToken(messageId);
        if (!string.IsNullOrEmpty(normalizedMessageId))
            return normalizedMessageId;

        return string.Empty;
    }

    private static string NormalizeThreadToken(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        value = value.Trim();

        if (value.StartsWith("<") && value.EndsWith(">") && value.Length > 2)
            value = value.Substring(1, value.Length - 2);

        return value;
    }

    private static string GetPreviewText(IMessageSummary messageSummary, string subjectFallback)
    {
        if (!string.IsNullOrWhiteSpace(messageSummary.PreviewText))
            return messageSummary.PreviewText;

        return subjectFallback ?? string.Empty;
    }

    /// <summary>
    /// The addresses of an address header as the list and contacts show them: parsed from the fetched header
    /// when there is one, otherwise from the ENVELOPE. Returns an empty list when neither has the header.
    /// </summary>
    public static InternetAddressList GetDisplayAddresses(this IMessageSummary messageSummary, HeaderId headerId, HeaderList rawHeaders = null)
    {
        var fallbackEncoding = MimeHeaderCharsetRecovery.GetBodyFallbackEncoding(messageSummary.Body);
        var parsed = GetHeaderAddresses(rawHeaders ?? messageSummary.Headers, headerId, fallbackEncoding);

        if (parsed != null)
            return parsed;

        var envelope = messageSummary.Envelope;
        var fromEnvelope = headerId switch
        {
            HeaderId.From => envelope?.From,
            HeaderId.Sender => envelope?.Sender,
            HeaderId.ReplyTo => envelope?.ReplyTo,
            HeaderId.To => envelope?.To,
            HeaderId.Cc => envelope?.Cc,
            HeaderId.Bcc => envelope?.Bcc,
            _ => null,
        };

        return fromEnvelope ?? new InternetAddressList();
    }

    /// <summary>
    /// Returns true when the subject or a display name that the summary yields may carry characters a server
    /// downgraded to '?' or U+FFFD in HEADER.FIELDS or ENVELOPE. The whole header section (BODY[HEADER]) is the
    /// stored octets and is not downgraded, so such messages are worth re-reading from it.
    /// </summary>
    public static bool MayHaveDowngradedHeaderText(this IMessageSummary messageSummary)
    {
        var fallbackEncoding = MimeHeaderCharsetRecovery.GetBodyFallbackEncoding(messageSummary.Body);

        if (MimeHeaderCharsetRecovery.MayBeDowngraded(GetSummarySubject(messageSummary, messageSummary.Headers, fallbackEncoding)))
            return true;

        foreach (var headerId in DisplayAddressHeaders)
        {
            if (messageSummary.GetDisplayAddresses(headerId).Mailboxes.Any(mailbox => MimeHeaderCharsetRecovery.MayBeDowngraded(mailbox.Name)))
                return true;
        }

        return false;
    }

    private static readonly HeaderId[] DisplayAddressHeaders = [HeaderId.From, HeaderId.Sender, HeaderId.ReplyTo, HeaderId.To, HeaderId.Cc, HeaderId.Bcc];

    private static string GetSummarySubject(IMessageSummary messageSummary, HeaderList headers, Encoding fallbackEncoding)
    {
        // Some servers replace non-ASCII characters of unencoded UTF-8 headers with '?' in ENVELOPE for clients
        // that did not enable UTF8=ACCEPT. The fetched header carries the original bytes.
        var header = FindRawHeader(headers, HeaderId.Subject);

        if (header != null)
            return MimeHeaderCharsetRecovery.GetRecoveredValue(header, fallbackEncoding) ?? string.Empty;

        return messageSummary.Envelope?.Subject ?? string.Empty;
    }

    private static string GetSummarySenderName(IMessageSummary messageSummary, HeaderList headers, Encoding fallbackEncoding)
    {
        var mailbox = GetHeaderSender(headers, fallbackEncoding);

        if (mailbox != null)
            return string.IsNullOrWhiteSpace(mailbox.Name) ? mailbox.Address : mailbox.Name;

        return GetEnvelopeSenderName(messageSummary.Envelope);
    }

    private static string GetSummarySenderAddress(IMessageSummary messageSummary, HeaderList headers, Encoding fallbackEncoding)
    {
        var address = GetHeaderSender(headers, fallbackEncoding)?.Address;

        return string.IsNullOrWhiteSpace(address) ? GetEnvelopeSenderAddress(messageSummary.Envelope) : address;
    }

    private static MailboxAddress GetHeaderSender(HeaderList headers, Encoding fallbackEncoding)
        => GetHeaderAddresses(headers, HeaderId.From, fallbackEncoding)?.Mailboxes.FirstOrDefault()
           ?? GetHeaderAddresses(headers, HeaderId.Sender, fallbackEncoding)?.Mailboxes.FirstOrDefault();

    private static InternetAddressList GetHeaderAddresses(HeaderList headers, HeaderId headerId, Encoding fallbackEncoding)
    {
        var header = FindRawHeader(headers, headerId);

        if (header == null)
            return null;

        if (MimeHeaderCharsetRecovery.TryGetRecoveredAddresses(header, fallbackEncoding, out var recovered))
            return recovered;

        return InternetAddressList.TryParse(ParserOptions.Default, header.RawValue, out var addresses)
            ? addresses
            : null;
    }

    private static Header FindRawHeader(HeaderList headers, HeaderId headerId)
        => headers?.FirstOrDefault(header => header.Id == headerId);

    private static string GetEnvelopeSenderName(Envelope envelope)
    {
        var mailbox = envelope?.From?.Mailboxes?.FirstOrDefault() ?? envelope?.Sender?.Mailboxes?.FirstOrDefault();
        if (mailbox == null)
            return Translator.UnknownSender;

        return string.IsNullOrWhiteSpace(mailbox.Name) ? mailbox.Address : mailbox.Name;
    }

    private static string GetEnvelopeSenderAddress(Envelope envelope)
    {
        var mailbox = envelope?.From?.Mailboxes?.FirstOrDefault() ?? envelope?.Sender?.Mailboxes?.FirstOrDefault();
        return mailbox?.Address ?? Translator.UnknownSender;
    }

    // TODO: Name and Address parsing should be handled better.
    // At some point Wino needs better contact management.

    public static string GetActualSenderName(MimeMessage message)
    {
        if (message == null)
            return string.Empty;

        return message.From.Mailboxes.FirstOrDefault()?.Name ?? message.Sender?.Name ?? Translator.UnknownSender;

        // From MimeKit

        // The "From" header specifies the author(s) of the message.
        // If more than one MimeKit.MailboxAddress is added to the list of "From" addresses,
        // the MimeKit.MimeMessage.Sender should be set to the single MimeKit.MailboxAddress
        // of the personal actually sending the message.

        // Also handle: https://stackoverflow.com/questions/46474030/mailkit-from-address

        //if (message.Sender != null)
        //    return string.IsNullOrEmpty(message.Sender.Name) ? message.Sender.Address : message.Sender.Name;
        //else if (message.From?.Mailboxes != null)
        //{
        //    var firstAvailableName = message.From.Mailboxes.FirstOrDefault(a => !string.IsNullOrEmpty(a.Name))?.Name;

        //    if (string.IsNullOrEmpty(firstAvailableName))
        //    {
        //        var firstAvailableAddress = message.From.Mailboxes.FirstOrDefault(a => !string.IsNullOrEmpty(a.Address))?.Address;

        //        if (!string.IsNullOrEmpty(firstAvailableAddress))
        //        {
        //            return firstAvailableAddress;
        //        }
        //    }

        //    return firstAvailableName;
        //}

        //// No sender, no from, I don't know what to do.
        //return Translator.UnknownSender;
    }

    // TODO: This is wrong.
    public static string GetActualSenderAddress(MimeMessage message)
    {
        return message.From.Mailboxes.FirstOrDefault()?.Address ?? message.Sender?.Address ?? Translator.UnknownSender;
        //if (mime == null)
        //    return string.Empty;

        //bool hasSingleFromMailbox = mime.From.Mailboxes.Count() == 1;

        //if (hasSingleFromMailbox)
        //    return mime.From.Mailboxes.First().GetAddress(idnEncode: true);
        //else if (mime.Sender != null)
        //    return mime.Sender.GetAddress(idnEncode: true);
        //else
        //    return Translator.UnknownSender;
    }
}
