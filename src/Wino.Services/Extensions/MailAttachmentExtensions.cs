#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using MailKit;
using MimeKit;
using MimeKit.Cryptography;
using Wino.Services.Models.MailItem;
using Wino.Tuval.Mime.Structure;

namespace Wino.Services.Extensions;

/// <summary>
/// The attachment rules of the renderer's MIME layer (<see cref="MimeAttachments"/>) for a downloaded message and for an
/// IMAP BODYSTRUCTURE, so the paperclip, forwarding and the reader agree on what a file is.
/// </summary>
public static class MailAttachmentExtensions
{
    public static bool HasMailAttachments(this IMessageSummary messageSummary, MimeMessage? mimeMessage = null)
    {
        if (mimeMessage != null)
            return mimeMessage.HasMailAttachments();

        if (messageSummary?.Body == null)
            return false;

        var shape = messageSummary.Body.ToMimeShape();

        // Null: a TNEF or S/MIME container that only its bytes can open. Keep the rule from before the shape walk: a
        // TNEF container sent as an attachment shows the paperclip, an encrypted message does not.
        return MimeAttachments.HasFiles(shape) ?? HasAttachedTnef(shape);
    }

    public static bool HasMailAttachments(this MimeMessage? message)
        => message?.Body != null && MimeAttachments.HasFiles(message);

    /// <summary>The paperclip rule for a part tree from a provider API, the same as for an IMAP BODYSTRUCTURE.</summary>
    public static bool HasMailAttachments(this MimeShape? shape)
        => shape != null && (MimeAttachments.HasFiles(shape) ?? HasAttachedTnef(shape));

    /// <summary>The files of a message: every part the reader lists that is not an inline resource of the body.</summary>
    public static List<MimePart> GetMailAttachments(this MimeMessage? message, Func<SecureMimeContext>? secureMimeContextFactory = null)
        => MailAttachmentParts.Enumerate(message, secureMimeContextFactory).Parts
            .Where(static part => !part.IsInline)
            .Select(static part => part.Part)
            .ToList();

    /// <summary>
    /// The files a BODYSTRUCTURE shows without the bytes. The renderer only answers whether there are any, so this lists
    /// the leaves its walk would count: attachments anywhere, and non-text parts outside a related body's resources and
    /// outside unselected alternatives. TNEF and S/MIME containers are not opened.
    /// </summary>
    public static List<MimeShape> GetMailAttachmentShapes(this BodyPart? body)
    {
        var files = new List<MimeShape>();
        if (body == null)
            return files;

        var shape = body.ToMimeShape();
        if (MimeAttachments.HasFiles(shape) == false)
            return files;

        CollectFiles(shape, files);
        return files;
    }

    public static MimeShape ToMimeShape(this BodyPart part)
    {
        var mediaType = part.ContentType?.MimeType ?? "application/octet-stream";

        if (part is BodyPartMultipart multipart)
        {
            string? start = null;
            multipart.ContentType?.Parameters.TryGetValue("start", out start);

            return new MimeShape(mediaType, multipart.ContentDisposition?.Disposition, null, null,
                multipart.BodyParts.Select(static child => child.ToMimeShape()).ToList(), start);
        }

        var basic = part as BodyPartBasic;
        var fileName = basic?.ContentDisposition?.FileName ?? part.ContentType?.Name;

        return new MimeShape(mediaType, basic?.ContentDisposition?.Disposition, fileName, basic?.ContentId, []);
    }

    private static void CollectFiles(MimeShape shape, List<MimeShape> files)
    {
        var type = shape.MediaType.ToLowerInvariant();

        if (type == "multipart/alternative")
        {
            var selected = shape.Children.LastOrDefault(static child => child.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase))
                ?? shape.Children.LastOrDefault(static child => !IsAttachment(child));
            if (selected != null)
                CollectFiles(selected, files);
            return;
        }

        if (type == "multipart/related")
        {
            for (var i = 0; i < shape.Children.Count; i++)
            {
                if (i == 0)
                    CollectFiles(shape.Children[i], files);
                else if (IsAttachment(shape.Children[i]))
                    files.Add(shape.Children[i]);
            }
            return;
        }

        if (type == "multipart/signed")
        {
            if (shape.Children.Count > 0)
                CollectFiles(shape.Children[0], files);
            return;
        }

        if (type.StartsWith("multipart/", StringComparison.Ordinal))
        {
            foreach (var child in shape.Children)
                CollectFiles(child, files);
            return;
        }

        if (IsContainer(type) || type.StartsWith("application/pkcs7-", StringComparison.Ordinal) || type.StartsWith("application/x-pkcs7-", StringComparison.Ordinal))
            return;

        if (IsAttachment(shape) || !type.StartsWith("text/", StringComparison.Ordinal))
            files.Add(shape);
    }

    private static bool HasAttachedTnef(MimeShape shape)
        => IsContainer(shape.MediaType.ToLowerInvariant()) && IsAttachment(shape) || shape.Children.Any(HasAttachedTnef);

    private static bool IsContainer(string type) => type is "application/ms-tnef" or "application/vnd.ms-tnef";

    private static bool IsAttachment(MimeShape shape)
        => string.Equals(shape.Disposition?.Trim(), ContentDisposition.Attachment, StringComparison.OrdinalIgnoreCase);
}
