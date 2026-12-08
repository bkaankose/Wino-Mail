#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using MimeKit;
using MimeKit.Cryptography;
using Wino.Tuval.Mime.Structure;

namespace Wino.Services.Models.MailItem;

public sealed record MailAttachmentPart(int PartIndex, MimePart Part, bool IsInline);

/// <param name="IsComplete">False when S/MIME content was not or could not be opened, so parts may be missing.</param>
public sealed record MailAttachmentPartList(List<MailAttachmentPart> Parts, bool IsComplete);

/// <summary>
/// The attachment parts of a message as the renderer's MIME layer (<see cref="MimeAttachments"/>) decides them, so the
/// reader, the attachment index and the person hub mean the same part by a <see cref="MailAttachmentPart.PartIndex"/>.
/// </summary>
public static class MailAttachmentParts
{
    // Pinned on purpose instead of following MimeAttachments.RulesVersion: a new version makes the person hub index every
    // stored message again, and rule changes apply to new or opened mail only (no backfill, see docs/decisions.md).
    public const int ParserVersion = 1;
    public const int IncompleteParserVersion = 0;

    private const string FallbackFileName = "attachment.bin";

    /// <param name="secureMimeContextFactory">
    /// Null: encrypted S/MIME content is not opened and the list is marked incomplete. A caller that opens part N
    /// must enumerate in the same mode it indexed with.
    /// </param>
    public static MailAttachmentPartList Enumerate(MimeMessage? message, Func<SecureMimeContext>? secureMimeContextFactory)
    {
        if (message?.Body == null)
            return new MailAttachmentPartList([], true);

        var list = MimeAttachments.Enumerate(message, secureMimeContextFactory);
        var parts = new List<MailAttachmentPart>(list.Parts.Count);

        foreach (var part in list.Parts)
        {
            var mimePart = part.Entity switch
            {
                MimePart file => file,
                MessagePart attached => ToFile(attached, part.FileName),
                _ => null
            };

            if (mimePart != null)
                parts.Add(new MailAttachmentPart(part.PartIndex, mimePart, part.IsInline));
        }

        return new MailAttachmentPartList(parts, list.IsComplete);
    }

    public static long MeasureDecodedSize(MimePart part)
        => Math.Max(0, MimeAttachments.MeasureDecodedSize(part));

    public static string DisplayFileName(MimePart part)
        => string.IsNullOrWhiteSpace(part.FileName) ? FallbackFileName : part.FileName;

    // The attached message becomes a message/rfc822 part with the renderer's file name, so every consumer opens and
    // saves it as a file.
    private static MimePart? ToFile(MessagePart attached, string fileName)
    {
        if (attached.Message == null)
            return null;

        var stream = new MemoryStream();
        attached.Message.WriteTo(stream);
        stream.Position = 0;

        return new MimePart("message", "rfc822")
        {
            Content = new MimeContent(stream),
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
            ContentId = attached.ContentId,
            FileName = fileName
        };
    }
}
