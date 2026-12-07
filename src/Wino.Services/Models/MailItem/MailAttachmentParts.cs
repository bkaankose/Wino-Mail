#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MimeKit;
using MimeKit.Cryptography;
using MimeKit.IO;
using MimeKit.Tnef;

namespace Wino.Services.Models.MailItem;

public sealed record MailAttachmentPart(int PartIndex, MimePart Part, bool IsInline);

/// <param name="IsComplete">False when S/MIME content was not or could not be opened, so parts may be missing.</param>
public sealed record MailAttachmentPartList(List<MailAttachmentPart> Parts, bool IsComplete);

/// <summary>
/// The one enumeration of a message's attachment parts. The reader, the attachment index and the person hub all
/// use it, so a part's <see cref="MailAttachmentPart.PartIndex"/> means the same part everywhere.
/// </summary>
/// <remarks>
/// Everything about the walk stays in this file: it follows the renderer's BodyVisitor (Wino.Tuval.Mime) and is
/// meant to be replaced by a call into the renderer's MIME layer in one place.
/// </remarks>
public static class MailAttachmentParts
{
    public const int ParserVersion = 1;
    public const int IncompleteParserVersion = 0;

    private const string FallbackFileName = "attachment.bin";
    private const string FallbackMessageFileName = "message.eml";
    private const int MaxMessageFileNameLength = 100;

    /// <param name="secureMimeContextFactory">
    /// Null: encrypted S/MIME content is not opened and the list is marked incomplete. Opaque signed content is
    /// still unwrapped, as the renderer does without a certificate context.
    /// </param>
    public static MailAttachmentPartList Enumerate(MimeMessage? message, Func<SecureMimeContext>? secureMimeContextFactory)
    {
        var walker = new Walker(secureMimeContextFactory);

        if (message?.Body is { } body)
            walker.Visit(body);

        return new MailAttachmentPartList(walker.Parts, walker.IsComplete);
    }

    public static long MeasureDecodedSize(MimePart part)
    {
        if (part.Content == null)
            return 0;

        using var measure = new MeasuringStream();
        part.Content.DecodeTo(measure);
        return measure.Length;
    }

    public static string DisplayFileName(MimePart part)
        => string.IsNullOrWhiteSpace(part.FileName) ? FallbackFileName : part.FileName;

    /*
     * Rules, in BodyVisitor's visiting order:
     * - multipart/alternative: only the best body candidate is walked (html 4, plain 3, other text 2, calendar 1;
     *   the last of equal scores wins).
     * - multipart/related: the root is walked; every other part is an attachment when it is marked as one and an
     *   inline resource otherwise. Those parts are not walked further.
     * - multipart/signed: only the signed content (part 0) is walked.
     * - other multiparts: every child in order.
     * - the first text part that is not marked as an attachment is the body and is not listed.
     * - message/rfc822: an attachment, listed as a .eml file, never walked into.
     * - TNEF (winmail.dat): its extracted attachments are listed instead of it.
     * - application/pkcs7-mime: signed, encrypted or compressed content is opened and walked.
     * - any other part: an attachment when marked as one, otherwise inline. S/MIME signature and envelope parts are
     *   never listed.
     */
    private sealed class Walker(Func<SecureMimeContext>? secureMimeContextFactory)
    {
        private readonly HashSet<MimeEntity> _seen = new(ReferenceEqualityComparer.Instance);
        private bool _hasBody;

        public List<MailAttachmentPart> Parts { get; } = [];

        public bool IsComplete { get; private set; } = true;

        public void Visit(MimeEntity? entity)
        {
            switch (entity)
            {
                case null:
                    return;
                case MultipartAlternative alternative:
                    VisitAlternative(alternative);
                    return;
                case MultipartRelated related:
                    VisitRelated(related);
                    return;
                case MultipartSigned signed:
                    if (signed.Count > 0)
                        Visit(signed[0]);
                    return;
                case Multipart multipart:
                    foreach (var child in multipart)
                        Visit(child);
                    return;
                case MessagePart messagePart:
                    AddMessage(messagePart);
                    return;
                case TextPart text:
                    if (!text.IsAttachment && !_hasBody)
                    {
                        _hasBody = true;
                        return;
                    }

                    AddPart(text);
                    return;
                case TnefPart tnef:
                    VisitTnef(tnef);
                    return;
                case ApplicationPkcs7Mime secureMime:
                    VisitSecureMime(secureMime);
                    return;
                case MimePart part:
                    AddPart(part);
                    return;
            }
        }

        private void VisitAlternative(MultipartAlternative alternative)
        {
            MimeEntity? best = null;
            var bestScore = 0;

            foreach (var child in alternative)
            {
                var score = Score(child);

                if (score > 0 && score >= bestScore)
                {
                    best = child;
                    bestScore = score;
                }
            }

            Visit(best);
        }

        private void VisitRelated(MultipartRelated related)
        {
            var root = related.Root;
            Visit(root);

            foreach (var child in related)
            {
                if (ReferenceEquals(child, root))
                    continue;

                if (child is MessagePart messagePart && child.IsAttachment)
                    AddMessage(messagePart);
                else if (child is MimePart part)
                    AddPart(part);
            }
        }

        private void VisitTnef(TnefPart tnef)
        {
            List<MimeEntity> extracted;

            try
            {
                extracted = [.. tnef.ExtractAttachments()];
            }
            catch (Exception ex) when (ex is FormatException or IOException or InvalidOperationException or ArgumentException or NotSupportedException or TnefException)
            {
                return;
            }

            foreach (var entity in extracted)
            {
                if (entity is MessagePart messagePart)
                    AddMessage(messagePart);
                else if (entity is MimePart part)
                    AddPart(part);
            }
        }

        private void VisitSecureMime(ApplicationPkcs7Mime secureMime)
        {
            if (secureMimeContextFactory == null)
            {
                if (secureMime.SecureMimeType == SecureMimeType.SignedData && UnwrapOpaqueSigned(secureMime) is { } unwrapped)
                {
                    Visit(unwrapped);
                    return;
                }

                IsComplete = false;
                return;
            }

            try
            {
                using var context = secureMimeContextFactory();

                switch (secureMime.SecureMimeType)
                {
                    case SecureMimeType.SignedData:
                        secureMime.Verify(context, out var signedContent);
                        Visit(signedContent);
                        return;

                    case SecureMimeType.EnvelopedData:
                    case SecureMimeType.AuthEnvelopedData:
                        Visit(secureMime.Decrypt(context));
                        return;

                    case SecureMimeType.CompressedData:
                        Visit(secureMime.Decompress(context));
                        return;
                }
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                IsComplete = false;
            }
        }

        private static MimeEntity? UnwrapOpaqueSigned(ApplicationPkcs7Mime part)
        {
            try
            {
                if (part.Content == null)
                    return null;

                using var encoded = new MemoryStream();
                part.Content.DecodeTo(encoded);

                var cms = new System.Security.Cryptography.Pkcs.SignedCms();
                cms.Decode(encoded.ToArray());

                var content = cms.ContentInfo.Content;
                if (content.Length == 0)
                    return null;

                using var stream = new MemoryStream(content);
                return MimeEntity.Load(stream);
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException or IOException or InvalidOperationException or ArgumentException)
            {
                return null;
            }
        }

        private void AddPart(MimePart part)
        {
            if (IsSecurityPart(part) || !_seen.Add(part))
                return;

            Parts.Add(new MailAttachmentPart(Parts.Count, part, IsInline: !part.IsAttachment));
        }

        // The forwarded message becomes a message/rfc822 part with a file name, so every consumer handles it as a file.
        private void AddMessage(MessagePart messagePart)
        {
            if (messagePart.Message == null || !_seen.Add(messagePart))
                return;

            var stream = new MemoryStream();
            messagePart.Message.WriteTo(stream);
            stream.Position = 0;

            var file = new MimePart("message", "rfc822")
            {
                Content = new MimeContent(stream),
                ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                ContentId = messagePart.ContentId,
                FileName = GetMessageFileName(messagePart)
            };

            Parts.Add(new MailAttachmentPart(Parts.Count, file, IsInline: false));
        }

        private static string GetMessageFileName(MessagePart messagePart)
        {
            var declared = messagePart.ContentDisposition?.FileName ?? messagePart.ContentType?.Name;
            if (!string.IsNullOrWhiteSpace(declared))
                return declared.Trim();

            var subject = messagePart.Message?.Subject;
            if (string.IsNullOrWhiteSpace(subject))
                return FallbackMessageFileName;

            var invalid = Path.GetInvalidFileNameChars();
            var safe = new string(subject.Trim().Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();

            if (safe.Length > MaxMessageFileNameLength)
                safe = safe[..MaxMessageFileNameLength].TrimEnd();

            return string.IsNullOrEmpty(safe) ? FallbackMessageFileName : safe + ".eml";
        }

        private static int Score(MimeEntity entity)
        {
            if (entity.IsAttachment)
                return 0;

            return entity switch
            {
                TextPart text when text.ContentType.MimeType.Equals("text/calendar", StringComparison.OrdinalIgnoreCase) => 1,
                TextPart text when text.IsHtml => 4,
                TextPart text when text.IsPlain => 3,
                TextPart => 2,
                MultipartRelated related when related.Root != null => Score(related.Root),
                MultipartAlternative alternative => alternative.Count == 0 ? 0 : alternative.Max(Score),
                MultipartSigned signed when signed.Count > 0 => Score(signed[0]),
                _ => 0
            };
        }

        private static bool IsSecurityPart(MimePart part)
        {
            var mimeType = part.ContentType?.MimeType;

            return mimeType?.Equals("application/pkcs7-signature", StringComparison.OrdinalIgnoreCase) == true
                || mimeType?.Equals("application/x-pkcs7-signature", StringComparison.OrdinalIgnoreCase) == true
                || mimeType?.Equals("application/pkcs7-mime", StringComparison.OrdinalIgnoreCase) == true
                || mimeType?.Equals("application/x-pkcs7-mime", StringComparison.OrdinalIgnoreCase) == true
                || part.FileName?.Equals("smime.p7s", StringComparison.OrdinalIgnoreCase) == true
                || part.FileName?.Equals("smime.p7m", StringComparison.OrdinalIgnoreCase) == true;
        }

        private static bool IsRecoverable(Exception ex)
            => ex is DigitalSignatureVerifyException
                or CertificateNotFoundException
                or System.Security.Cryptography.CryptographicException
                or Org.BouncyCastle.Cms.CmsException
                or FormatException
                or IOException
                or InvalidOperationException
                or NotSupportedException
                or ArgumentException
                or InvalidCastException
                or ArithmeticException;
    }
}
