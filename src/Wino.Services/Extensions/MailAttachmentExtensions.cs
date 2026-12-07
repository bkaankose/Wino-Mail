using System;
using System.Collections.Generic;
using System.Linq;
using MailKit;
using MimeKit;

namespace Wino.Services.Extensions;

public static class MailAttachmentExtensions
{
    public static bool HasMailAttachments(this IMessageSummary messageSummary, MimeMessage mimeMessage = null)
        => mimeMessage != null
            ? mimeMessage.GetMailAttachments().Any()
            : HasMailAttachments(messageSummary?.Body);

    public static IEnumerable<MimePart> GetMailAttachments(this MimeMessage message)
    {
        if (message?.Body is not { } body)
            return [];

        return EnumerateMailAttachments(body, isRelatedResource: false);
    }

    public static bool IsMailAttachment(this MimePart part)
        => IsMailAttachment(part, isRelatedResource: false);

    public static bool HasMailAttachments(this BodyPart body)
        => HasMailAttachment(body, isRelatedResource: false);

    private static bool IsMailAttachment(MimePart part, bool isRelatedResource)
        => part != null
            && !IsSmimeSecurityPart(part.ContentType, part.FileName)
            && (part.IsAttachment || (!isRelatedResource && !string.IsNullOrWhiteSpace(part.FileName)));

    private static bool IsMailAttachment(BodyPartBasic part, bool isRelatedResource)
        => part != null
            && !IsSmimeSecurityPart(part.ContentType, part.FileName)
            && (part.IsAttachment || (!isRelatedResource && !string.IsNullOrWhiteSpace(part.FileName)));

    private static IEnumerable<MimePart> EnumerateMailAttachments(MimeEntity entity, bool isRelatedResource)
    {
        switch (entity)
        {
            case MultipartRelated related:
                if (related.Root is { } root)
                {
                    foreach (var part in EnumerateMailAttachments(root, isRelatedResource: false))
                        yield return part;
                }

                foreach (var child in related)
                {
                    if (ReferenceEquals(child, related.Root))
                        continue;

                    foreach (var part in EnumerateMailAttachments(child, isRelatedResource: true))
                        yield return part;
                }

                break;

            case Multipart multipart:
                foreach (var child in multipart)
                {
                    foreach (var part in EnumerateMailAttachments(child, isRelatedResource))
                        yield return part;
                }

                break;

            case MimePart part when IsMailAttachment(part, isRelatedResource):
                yield return part;
                break;
        }
    }

    private static bool HasMailAttachment(BodyPart body, bool isRelatedResource)
    {
        switch (body)
        {
            case BodyPartMultipart multipart:
                if (multipart.ContentType?.IsMimeType("multipart", "related") == true)
                {
                    var root = GetRelatedRoot(multipart);

                    foreach (var child in multipart.BodyParts)
                    {
                        if (HasMailAttachment(child, isRelatedResource: !ReferenceEquals(child, root)))
                            return true;
                    }

                    return false;
                }

                foreach (var child in multipart.BodyParts)
                {
                    if (HasMailAttachment(child, isRelatedResource))
                        return true;
                }

                return false;

            case BodyPartBasic basic:
                return IsMailAttachment(basic, isRelatedResource);

            default:
                return false;
        }
    }

    // Mirrors MimeKit's MultipartRelated.Root: the part named by the "start" parameter, else the first child.
    private static BodyPart GetRelatedRoot(BodyPartMultipart related)
    {
        var start = related.ContentType?.Parameters["start"]?.Trim('<', '>');

        if (!string.IsNullOrEmpty(start))
        {
            var match = related.BodyParts.FirstOrDefault(part =>
                part is BodyPartBasic basic
                && basic.ContentId?.Trim('<', '>').Equals(start, StringComparison.OrdinalIgnoreCase) == true);

            if (match != null)
                return match;
        }

        return related.BodyParts.FirstOrDefault();
    }

    private static bool IsSmimeSecurityPart(ContentType contentType, string fileName)
    {
        var mimeType = contentType?.MimeType;

        return mimeType?.Equals("application/pkcs7-signature", StringComparison.OrdinalIgnoreCase) == true
            || mimeType?.Equals("application/x-pkcs7-signature", StringComparison.OrdinalIgnoreCase) == true
            || mimeType?.Equals("application/pkcs7-mime", StringComparison.OrdinalIgnoreCase) == true
            || mimeType?.Equals("application/x-pkcs7-mime", StringComparison.OrdinalIgnoreCase) == true
            || fileName?.Equals("smime.p7s", StringComparison.OrdinalIgnoreCase) == true
            || fileName?.Equals("smime.p7m", StringComparison.OrdinalIgnoreCase) == true;
    }
}
