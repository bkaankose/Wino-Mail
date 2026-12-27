#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MimeKit;
using MimeKit.Cryptography;

namespace Wino.Services.Security.OpenPgp;

/// <summary>Finds the OpenPGP content of a message and builds the message the user reads.</summary>
internal static class OpenPgpMessageParts
{
    internal sealed record EncryptedContent(byte[] Data, TextPart? InlinePart, string? Charset)
    {
        public bool IsInline => InlinePart is not null;
    }

    public static MultipartSigned? AsSigned(MimeEntity? entity)
        => entity is MultipartSigned { Count: 2 } signed && signed[1].ContentType.IsMimeType("application", "pgp-signature") ? signed : null;

    public static EncryptedContent? FindEncrypted(MimeEntity? body)
    {
        if (body is Multipart multipart && FindEncryptedPart(multipart) is { Content: not null } part)
            return new EncryptedContent(OpenPgpArmor.Decode(Decode(part)), null, null);

        // Only the first text of the message counts. A block in a quote or an attached file is not the message.
        var text = body as TextPart ?? (body as Multipart)?.BodyPartsInOrder().OfType<TextPart>().FirstOrDefault(static item => !item.IsAttachment);

        if (text is { IsPlain: true, Content: not null } && OpenPgpArmor.HasMessage(text.Text)
            && OpenPgpArmor.Read(text.Text).FirstOrDefault(static block => block.Type == OpenPgpArmor.Message) is { } armor)
        {
            return new EncryptedContent(armor.Data, text, armor.Charset);
        }

        return null;
    }

    public static MimeEntity CreateInlineBody(MimeEntity original, EncryptedContent encrypted, byte[] content)
    {
        var encoding = Encoding.UTF8;

        try
        {
            if (!string.IsNullOrEmpty(encrypted.Charset))
                encoding = Encoding.GetEncoding(encrypted.Charset);
        }
        catch (ArgumentException)
        {
        }

        var text = new TextPart("plain") { Text = encoding.GetString(content) };
        var attachments = original is Multipart multipart ? multipart.BodyPartsInOrder().Where(static part => part.IsAttachment).ToArray() : [];

        if (attachments.Length == 0)
            return text;

        var body = new Multipart("mixed") { text };
        foreach (var attachment in attachments)
            body.Add(attachment);
        return body;
    }

    /// <summary>The subject a client such as Thunderbird moves into the encrypted part.</summary>
    public static string? GetProtectedSubject(MimeEntity body)
        => body.ContentType.Parameters["protected-headers"] is not null || body.ContentType.Parameters["hp"] is not null
            ? body.Headers[HeaderId.Subject]
            : null;

    /// <summary>A copy of the message with another body. The original keeps the content that was received.</summary>
    public static MimeMessage WithBody(MimeMessage message, MimeEntity body, string? subject)
    {
        var copy = new MimeMessage();
        copy.Headers.Clear();

        foreach (var header in message.Headers)
            copy.Headers.Add(header.Clone());

        copy.Body = body;

        if (!string.IsNullOrWhiteSpace(subject))
            copy.Subject = subject;

        return copy;
    }

    public static byte[] Decode(MimePart part)
    {
        using var buffer = new MemoryStream();
        part.Content?.DecodeTo(buffer);
        return buffer.ToArray();
    }

    private static MimePart? FindEncryptedPart(Multipart multipart)
    {
        // Exchange servers rewrite multipart/encrypted as multipart/mixed and keep the two parts as attachments.
        if (multipart is not MultipartEncrypted && !multipart.ContentType.IsMimeType("multipart", "mixed"))
            return null;

        var control = multipart.OfType<MimePart>().FirstOrDefault(static part => part.ContentType.IsMimeType("application", "pgp-encrypted"));

        return control is null
            ? null
            : multipart.Skip(multipart.IndexOf(control) + 1).OfType<MimePart>().FirstOrDefault(static part => part.ContentType.IsMimeType("application", "octet-stream"));
    }

    private static IEnumerable<MimeEntity> BodyPartsInOrder(this Multipart multipart)
        => multipart.SelectMany(static part => part is Multipart nested ? nested.BodyPartsInOrder() : [part]);
}
