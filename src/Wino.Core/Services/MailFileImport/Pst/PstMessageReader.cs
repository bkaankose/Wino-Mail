#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MimeKit;
using MimeKit.Utils;

namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>
/// Builds the MIME of a message from its properties, because a PST file stores no MIME. The original transport headers
/// are kept when the file has them (received mail); sent mail gets its headers from the sender, the recipients and
/// the dates.
/// </summary>
internal sealed class PstMessageReader(PstFile file)
{
    private const int MaxEmbeddedDepth = 16;

    private const int FlagRead = 0x1;
    private const int FlagStatusFlagged = 2;

    private const int AttachByValue = 1;
    private const int AttachEmbeddedMessage = 5;

    private const int RecipientCc = 2;
    private const int RecipientBcc = 3;

    private const string LegacyHeaderBanner = "Microsoft Mail Internet Headers";

    private int _skippedAttachmentCount;

    public PstMessage Read(PstNode node)
    {
        _skippedAttachmentCount = 0;

        var properties = ReadProperties(node);
        var mime = ReadMime(node, properties, 0);
        var receivedUtc = GetTime(properties) ?? (mime.Date == default ? DateTime.UtcNow : mime.Date.UtcDateTime);

        return new PstMessage(
            mime,
            ((properties.GetInteger(PstPropertyId.MessageFlags) ?? FlagRead) & FlagRead) != 0,
            properties.GetInteger(PstPropertyId.FlagStatus) == FlagStatusFlagged,
            receivedUtc,
            _skippedAttachmentCount);
    }

    private PstPropertyBag ReadProperties(PstNode node)
    {
        var properties = PstPropertyContext.Read(file, node);

        properties.TextEncoding = PstText.GetEncoding(properties.GetInteger(PstPropertyId.MessageCodepage))
            ?? PstText.GetEncoding(properties.GetInteger(PstPropertyId.InternetCodepage))
            ?? PstText.DefaultEncoding;

        return properties;
    }

    private MimeMessage ReadMime(PstNode node, PstPropertyBag properties, int depth)
    {
        var message = new MimeMessage();
        message.Headers.Clear();

        AddTransportHeaders(message, properties);

        var subnodes = file.ReadSubnodes(node.SubnodeBlockId);

        AddMissingHeaders(message, node, properties, subnodes);
        message.Body = ReadBody(properties, subnodes, depth);

        return message;
    }

    private static void AddTransportHeaders(MimeMessage message, PstPropertyBag properties)
    {
        var text = properties.GetString(PstPropertyId.TransportMessageHeaders)?.TrimStart();

        if (text?.StartsWith(LegacyHeaderBanner, StringComparison.OrdinalIgnoreCase) == true)
            text = text[(text.IndexOf('\n') + 1)..];

        if (string.IsNullOrWhiteSpace(text))
            return;

        HeaderList headers;

        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text.TrimEnd() + "\r\n\r\n"));
            headers = HeaderList.Load(stream);
        }
        catch (FormatException)
        {
            return;
        }

        foreach (var header in headers)
        {
            // The body is built again, so the headers that describe the original body are wrong for it.
            if (!header.Field.StartsWith("Content-", StringComparison.OrdinalIgnoreCase) && header.Id != HeaderId.MimeVersion)
                message.Headers.Add(header);
        }
    }

    private void AddMissingHeaders(MimeMessage message, PstNode node, PstPropertyBag properties, Dictionary<uint, PstNode> subnodes)
    {
        if (message.From.Count == 0
            && (CreateAddress(properties, PstPropertyId.SentRepresentingName, PstPropertyId.SentRepresentingSmtpAddress, PstPropertyId.SentRepresentingEmailAddress)
                ?? CreateAddress(properties, PstPropertyId.SenderName, PstPropertyId.SenderSmtpAddress, PstPropertyId.SenderEmailAddress)) is { } from)
        {
            message.From.Add(from);
        }

        if (message.To.Count == 0 && message.Cc.Count == 0 && message.Bcc.Count == 0)
            AddRecipients(message, properties, subnodes);

        if (!message.Headers.Contains(HeaderId.Subject))
            message.Subject = GetSubject(properties);

        if (!message.Headers.Contains(HeaderId.Date)
            && (properties.GetTimeUtc(PstPropertyId.ClientSubmitTime) ?? GetTime(properties)) is { } sentUtc)
        {
            message.Date = new DateTimeOffset(sentUtc);
        }

        if (string.IsNullOrEmpty(message.MessageId))
        {
            var messageId = properties.GetString(PstPropertyId.InternetMessageId);

            // The same message gets the same id on every import, so a second import can be recognized.
            message.MessageId = MimeUtils.EnumerateReferences(messageId ?? string.Empty).FirstOrDefault()
                ?? $"{node.Id:x}.{GetTime(properties)?.Ticks ?? 0:x}@pst.invalid";
        }

        if (!message.Headers.Contains(HeaderId.InReplyTo)
            && MimeUtils.EnumerateReferences(properties.GetString(PstPropertyId.InReplyToId) ?? string.Empty).FirstOrDefault() is { } inReplyTo)
        {
            message.InReplyTo = inReplyTo;
        }

        if (!message.Headers.Contains(HeaderId.References))
        {
            foreach (var reference in MimeUtils.EnumerateReferences(properties.GetString(PstPropertyId.InternetReferences) ?? string.Empty))
                message.References.Add(reference);
        }

        if (!message.Headers.Contains(HeaderId.Importance))
        {
            switch (properties.GetInteger(PstPropertyId.Importance))
            {
                case 0:
                    message.Importance = MessageImportance.Low;
                    break;
                case 2:
                    message.Importance = MessageImportance.High;
                    break;
            }
        }
    }

    private void AddRecipients(MimeMessage message, PstPropertyBag properties, Dictionary<uint, PstNode> subnodes)
    {
        if (!subnodes.TryGetValue(PstNodeId.RecipientTable, out var table))
            return;

        foreach (var (_, recipient) in PstTableContext.Read(file, table))
        {
            recipient.TextEncoding = properties.TextEncoding;

            if (CreateAddress(recipient, PstPropertyId.DisplayName, PstPropertyId.SmtpAddress, PstPropertyId.EmailAddress) is not { } address)
                continue;

            var list = (recipient.GetInteger(PstPropertyId.RecipientType) & 0xF) switch
            {
                RecipientCc => message.Cc,
                RecipientBcc => message.Bcc,
                _ => message.To
            };

            list.Add(address);
        }
    }

    private static MailboxAddress? CreateAddress(PstPropertyBag properties, ushort nameId, ushort smtpAddressId, ushort emailAddressId)
    {
        var name = properties.GetString(nameId)?.Trim().Trim('\'');
        var address = properties.GetString(smtpAddressId)?.Trim();

        if (string.IsNullOrEmpty(address))
            address = properties.GetString(emailAddressId)?.Trim();

        // Exchange names people by a directory path, and Outlook keeps no SMTP address beside it in older files.
        if (address?.StartsWith('/') == true)
        {
            address = name?.Contains('@') == true ? name : GetExchangeAlias(address);
        }

        if (string.IsNullOrEmpty(address))
        {
            if (string.IsNullOrEmpty(name))
                return null;

            address = name.Contains('@') ? name : string.Empty;
        }

        address = new string(address.Where(character => !char.IsWhiteSpace(character) && !char.IsControl(character) && character is not ('<' or '>' or '"' or ',' or ';')).ToArray());

        return new MailboxAddress(Encoding.UTF8, string.Equals(name, address, StringComparison.OrdinalIgnoreCase) ? null : name, address);
    }

    private static string GetExchangeAlias(string path)
    {
        var alias = path[(path.LastIndexOf('=') + 1)..];
        var separator = alias.IndexOf('-');

        // Exchange Online puts a 32-digit id before the alias.
        return (separator == 32 ? alias[(separator + 1)..] : alias).ToLowerInvariant();
    }

    private static string GetSubject(PstPropertyBag properties)
    {
        var subject = properties.GetString(PstPropertyId.Subject) ?? string.Empty;

        // The character 1 and a length mark the "RE: " prefix (MS-PST 2.5.3.1.1.1).
        return subject.Length >= 2 && subject[0] == '\u0001' ? subject[2..] : subject;
    }

    private static DateTime? GetTime(PstPropertyBag properties)
        => properties.GetTimeUtc(PstPropertyId.MessageDeliveryTime)
           ?? properties.GetTimeUtc(PstPropertyId.ClientSubmitTime)
           ?? properties.GetTimeUtc(PstPropertyId.CreationTime);

    private MimeEntity ReadBody(PstPropertyBag properties, Dictionary<uint, PstNode> subnodes, int depth)
    {
        var attachments = ReadAttachments(properties, subnodes, depth);

        if (ReadSignedOrEncryptedBody(properties, attachments) is { } secured)
            return secured;

        var (html, text) = ReadText(properties);
        var builder = new BodyBuilder { HtmlBody = html, TextBody = text };

        foreach (var attachment in attachments)
        {
            if (html != null && attachment.ContentId is { Length: > 0 } contentId && html.Contains("cid:" + contentId, StringComparison.OrdinalIgnoreCase))
            {
                attachment.ContentDisposition ??= new ContentDisposition();
                attachment.ContentDisposition.Disposition = ContentDisposition.Inline;
                builder.LinkedResources.Add(attachment);
            }
            else
            {
                builder.Attachments.Add(attachment);
            }
        }

        return builder.ToMessageBody();
    }

    /// <summary>
    /// Outlook keeps the body of an S/MIME message as one attachment (MS-OXOSMIME 2.1): the whole multipart/signed
    /// entity, or the pkcs7 data. Put back as the body, the signature and the encryption stay valid.
    /// </summary>
    private static MimeEntity? ReadSignedOrEncryptedBody(PstPropertyBag properties, List<MimeEntity> attachments)
    {
        if (properties.GetString(PstPropertyId.MessageClass)?.StartsWith("IPM.Note.SMIME", StringComparison.OrdinalIgnoreCase) != true
            || attachments is not [MimePart { Content: { } content } part])
        {
            return null;
        }

        if (!part.ContentType.IsMimeType("multipart", "signed"))
            return part.ContentType.IsMimeType("application", "pkcs7-mime") || part.ContentType.IsMimeType("application", "x-pkcs7-mime") ? part : null;

        try
        {
            using var stream = content.Open();
            return MimeEntity.Load(stream) is Multipart signed ? signed : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static (string? Html, string? Text) ReadText(PstPropertyBag properties)
    {
        var html = ReadHtml(properties);
        var text = properties.GetString(PstPropertyId.Body);

        if (string.IsNullOrEmpty(html) && properties.GetBytes(PstPropertyId.RtfCompressed) is { Length: > 0 } rtf)
        {
            var fromRtf = RtfBody.Read(rtf);
            html = fromRtf.Html;

            if (string.IsNullOrEmpty(text))
                text = fromRtf.Text;
        }

        // An empty text body keeps a message without any body valid.
        return (string.IsNullOrEmpty(html) ? null : html, string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(html) ? null : text ?? string.Empty);
    }

    private static string? ReadHtml(PstPropertyBag properties)
    {
        if (properties.IsText(PstPropertyId.Html))
            return properties.GetString(PstPropertyId.Html);

        if (properties.GetBytes(PstPropertyId.Html) is not { Length: > 0 } data)
            return null;

        var encoding = PstText.GetEncoding(properties.GetInteger(PstPropertyId.InternetCodepage)) ?? properties.TextEncoding;
        return encoding.GetString(data).TrimStart('\uFEFF').TrimEnd('\0');
    }

    private List<MimeEntity> ReadAttachments(PstPropertyBag properties, Dictionary<uint, PstNode> subnodes, int depth)
    {
        var attachments = new List<MimeEntity>();

        if (!subnodes.TryGetValue(PstNodeId.AttachmentTable, out var table))
            return attachments;

        foreach (var (nodeId, _) in PstTableContext.Read(file, table))
        {
            if (!subnodes.TryGetValue(nodeId, out var node))
                throw new PstFormatException("An attachment is missing.");

            var attachment = PstPropertyContext.Read(file, node);
            attachment.TextEncoding = properties.TextEncoding;

            if (CreateAttachment(node, attachment, depth) is { } entity)
                attachments.Add(entity);
            else
                _skippedAttachmentCount++;
        }

        return attachments;
    }

    private MimeEntity? CreateAttachment(PstNode node, PstPropertyBag attachment, int depth)
    {
        var fileName = attachment.GetString(PstPropertyId.AttachLongFileName);
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = attachment.GetString(PstPropertyId.AttachFileName);
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = attachment.GetString(PstPropertyId.DisplayName);

        var method = attachment.GetInteger(PstPropertyId.AttachMethod) ?? AttachByValue;

        if (method == AttachEmbeddedMessage)
        {
            if (depth >= MaxEmbeddedDepth
                || attachment.GetObjectNodeId(PstPropertyId.AttachData) is not { } objectId
                || !file.ReadSubnodes(node.SubnodeBlockId).TryGetValue(objectId, out var embedded))
            {
                return null;
            }

            var message = ReadMime(embedded, ReadProperties(embedded), depth + 1);

            return new MessagePart("rfc822")
            {
                Message = message,
                ContentDisposition = new ContentDisposition(ContentDisposition.Attachment)
                {
                    FileName = (string.IsNullOrWhiteSpace(message.Subject) ? "message" : message.Subject) + ".eml"
                }
            };
        }

        if (method != AttachByValue || attachment.GetObjectNodeId(PstPropertyId.AttachData) != null || attachment.GetBytes(PstPropertyId.AttachData) is not { } data)
            return null;

        fileName = string.IsNullOrWhiteSpace(fileName) ? "attachment" : fileName.Trim();

        if (!ContentType.TryParse(attachment.GetString(PstPropertyId.AttachMimeTag) ?? string.Empty, out var contentType))
            contentType = ContentType.Parse(MimeTypes.GetMimeType(fileName));

        var part = new MimePart(contentType)
        {
            Content = new MimeContent(new MemoryStream(data, writable: false)),
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
            ContentTransferEncoding = ContentEncoding.Base64,
            FileName = fileName
        };

        if (attachment.GetString(PstPropertyId.AttachContentId)?.Trim().Trim('<', '>') is { Length: > 0 } contentId)
            part.ContentId = contentId;

        return part;
    }
}
