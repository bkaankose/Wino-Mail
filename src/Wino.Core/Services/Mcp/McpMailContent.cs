#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using Wino.Services.Extensions;
using Wino.Tuval.Dom;
using Wino.Tuval.Html;
using Wino.Tuval.Mime;
using Wino.Tuval.Policy;
using Wino.Tuval.Primitives;

namespace Wino.Core.Services.Mcp;

/// <summary>A local file read once, so what the user approves is what goes out.</summary>
internal sealed record McpFile(string Path, byte[] Content)
{
    public string Name => System.IO.Path.GetFileName(Path);

    public string Folder => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)) is { Length: > 0 } name ? name : System.IO.Path.GetPathRoot(Path) ?? string.Empty;

    public MimePart ToAttachment()
    {
        var type = MimeTypes.GetMimeType(Name);
        // A message or multipart type cannot be a plain part.
        if (type.StartsWith("message/", StringComparison.OrdinalIgnoreCase) || type.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase))
            type = "application/octet-stream";

        return new MimePart(ContentType.Parse(type))
        {
            Content = new MimeKit.MimeContent(new MemoryStream(Content, writable: false)),
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
            ContentTransferEncoding = ContentEncoding.Base64,
            FileName = Name
        };
    }
}

/// <summary>The body an AI app gave. <see cref="Html"/> has its pictures inside and no scripts or forms.</summary>
internal sealed record McpBody(string Html, bool IsPlainText)
{
    public bool IsEmpty => string.IsNullOrWhiteSpace(MailHtmlText.ToReadableText(Html)) && !Html.Contains("<img", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Turns the text, HTML and files of a tool call into mail content, and rebuilds a message around it.</summary>
internal static partial class McpMailContent
{
    private const int MaximumHtmlBytes = 5 * 1024 * 1024;

    /// <summary>Marks the text of the AI app in a draft, so a later change replaces it and keeps the signature and the quote.</summary>
    private const string TextClass = "wino-draft-text";

    /// <summary>The body of the call, or null when it has none.</summary>
    public static McpBody? ReadBody(McpToolArgs args, string font, int fontSize)
    {
        var text = args.Text("body");
        var html = args.Text("html");
        var path = args.String("html_file");
        if (new[] { text, html, path }.Count(static value => value is not null) > 1)
            throw new McpInputException("Give the body once: as 'body', 'html' or 'html_file'.");

        if (path is not null)
        {
            var file = ReadFile(path, "html_file");
            if (Path.GetExtension(file.Path).ToLowerInvariant() is not (".html" or ".htm"))
                throw new McpInputException("'html_file' must be an .html file. Send other files as attachments.");
            if (file.Content.Length > MaximumHtmlBytes)
                throw new McpInputException("This HTML file is larger than 5 MB. Ask the user for a smaller file.");
            return new McpBody(CleanHtml(DecodeHtml(file.Content), Path.GetDirectoryName(file.Path)), false);
        }

        if (html is not null)
            return new McpBody(CleanHtml(html, null), false);

        if (text is null)
            return null;

        var encoded = WebUtility.HtmlEncode(text.Trim()).ReplaceLineEndings("<br>");
        var direction = MailHtmlText.StartsRightToLeft(encoded) ? " dir=\"rtl\"" : string.Empty;
        return new McpBody(encoded.Length == 0 ? string.Empty : $"<div style=\"font-family: '{font}', Arial, sans-serif; font-size: {fontSize}px\"{direction}>{encoded}</div>", true);
    }

    public static string MarkText(string html) => $"<div class=\"{TextClass}\">{html}</div>";

    /// <summary>The draft's HTML with the marked text replaced, or null when the draft has no marked text.</summary>
    public static string? ReplaceText(string draftHtml, string html)
    {
        var document = HtmlParser.ParseDocument(draftHtml, new HtmlParseOptions { StandardsMode = true });
        foreach (var element in TreeOrder.Descendants(document))
        {
            if (element.GetAttribute(KnownAtoms.Class) != TextClass)
                continue;

            // The new text is put in as a string: a unique mark takes its place while the document is written.
            var mark = $"wino{Guid.NewGuid():N}";
            while (element.FirstChild is { } child)
                child.Remove();
            element.SetAttribute(KnownAtoms.Title, mark);
            return HtmlSerializer.Serialize(document).Replace($" title=\"{mark}\">", ">" + html, StringComparison.Ordinal);
        }

        return null;
    }

    /// <summary>The marked text of a draft as HTML, or the whole draft when nothing is marked.</summary>
    public static string TextOf(string draftHtml)
    {
        foreach (var element in TreeOrder.Descendants(HtmlParser.ParseDocument(draftHtml, new HtmlParseOptions { StandardsMode = true })))
        {
            if (element.GetAttribute(KnownAtoms.Class) == TextClass)
                return HtmlSerializer.Serialize(element);
        }

        return draftHtml;
    }

    public static bool IsTextEmpty(string draftHtml) => new McpBody(TextOf(draftHtml), false).IsEmpty;

    public static List<McpFile> ReadAttachments(IEnumerable<string> paths)
        => paths.Distinct(StringComparer.OrdinalIgnoreCase).Select(static path => ReadFile(path, "attachments")).ToList();

    public static McpFile ReadFile(string path, string input)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            throw new McpInputException($"'{path}' in '{input}' is not the full path of a file on this computer.");
        if (!File.Exists(path))
            throw new McpInputException(AiAppConnector.IsSandboxed ? SandboxText(path, input) : $"This file does not exist: {path}. Check the path with the user.");

        try
        {
            return new McpFile(Path.GetFullPath(path), File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new McpInputException(AiAppConnector.IsSandboxed ? SandboxText(path, input) : $"Wino cannot read this file: {path}. Another program may use it.");
        }
    }

    private static string SandboxText(string path, string input) => input == "html_file"
        ? $"macOS does not let Wino read this file: {path}. Read the file yourself and give its content unchanged as 'html', with its local pictures as data: addresses."
        : $"macOS does not let Wino read this file: {path}. Make a draft without it, show the draft with open_in_wino, and ask the user to attach the file there.";

    /// <summary>
    /// Builds the body of <paramref name="message"/> from <paramref name="html"/>. The pictures the HTML still names stay,
    /// and so do the attachments unless <paramref name="attachments"/> replaces them.
    /// </summary>
    public static void SetBody(MimeMessage message, string html, IReadOnlyList<McpFile>? attachments, bool keepsAttachments)
    {
        var pictures = InlinePictures(message).Where(part => html.Contains("cid:" + part.ContentId, StringComparison.OrdinalIgnoreCase)).ToList();
        var kept = new List<MimeEntity>();
        if (keepsAttachments)
        {
            kept.AddRange(message.GetMailAttachments().Where(part => !pictures.Contains(part)));
            kept.AddRange(message.Attachments.OfType<MessagePart>());
        }

        var builder = new BodyBuilder();
        OutgoingMimeBuilder.ApplyHtml(builder, html);
        foreach (var picture in pictures)
            builder.LinkedResources.Add(picture);
        foreach (var part in kept)
            builder.Attachments.Add(part);
        foreach (var file in attachments ?? [])
            builder.Attachments.Add(file.ToAttachment());
        message.Body = builder.ToMessageBody();
    }

    /// <summary>The HTML with its attached pictures inside, for a window that has only the HTML.</summary>
    public static string SelfContainedHtml(MimeMessage message)
    {
        var html = message.HtmlBody ?? $"<pre style=\"white-space: pre-wrap\">{WebUtility.HtmlEncode(message.TextBody ?? string.Empty)}</pre>";
        foreach (var part in InlinePictures(message))
        {
            if (!html.Contains("cid:" + part.ContentId, StringComparison.OrdinalIgnoreCase) || part.Content is null)
                continue;

            using var stream = new MemoryStream();
            part.Content.DecodeTo(stream);
            html = html.Replace("cid:" + part.ContentId, DataUri(part.ContentType.MimeType, stream.ToArray()), StringComparison.OrdinalIgnoreCase);
        }

        return html;
    }

    /// <summary>The first "{{ name }}" a template tool should have filled in, or null.</summary>
    public static string? FindPlaceholder(string? subject, string html)
        => (Placeholder().Match(subject ?? string.Empty) is { Success: true } inSubject ? inSubject : Placeholder().Match(MailHtmlText.ToReadableText(html))) is { Success: true } match
            ? match.Value
            : null;

    [GeneratedRegex(@"\{\{[^{}\r\n]{1,60}\}\}")]
    private static partial Regex Placeholder();

    private static IEnumerable<MimePart> InlinePictures(MimeMessage message)
        => message.BodyParts.OfType<MimePart>().Where(static part => !string.IsNullOrEmpty(part.ContentId) && part.ContentType.IsMimeType("image", "*"));

    private static string DataUri(string type, byte[] content) => $"data:{type};base64,{Convert.ToBase64String(content)}";

    private static string DecodeHtml(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content), new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true);
        try
        {
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(content);
        }
    }

    /// <summary>
    /// Removes scripts and forms as the reader does and puts the pictures that lie next to the file into the HTML. Only
    /// pictures in the file's own folder are read, so an HTML file cannot pull in other files of the user.
    /// </summary>
    private static string CleanHtml(string html, string? folder)
    {
        var document = HtmlParser.ParseDocument(html, new HtmlParseOptions { StandardsMode = true });
        foreach (var element in TreeOrder.Descendants(document))
        {
            if (!element.IsHtml(KnownAtoms.Img) || element.GetAttribute(KnownAtoms.Src)?.Trim() is not { Length: > 0 } source)
                continue;
            if (source.StartsWith("//", StringComparison.Ordinal) || Regex.IsMatch(source, "^(https?|data):", RegexOptions.IgnoreCase))
                continue;

            if (folder is null)
                throw new McpInputException($"The mail names a picture that is not in it: {source}. Use a web address, or save the mail as a file with its pictures and use html_file.");

            element.SetAttribute(KnownAtoms.Src, ReadPicture(source, folder));
        }

        Sanitizer.Sanitize(document, MailPolicy.Default.Sanitizer, ContentContext.Reader);
        return HtmlSerializer.Serialize(document);
    }

    private static string ReadPicture(string source, string folder)
    {
        string path;
        try
        {
            path = Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.IsFile ? uri.LocalPath : Path.GetFullPath(Uri.UnescapeDataString(source.Split('?', '#')[0]), folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new McpInputException($"The HTML file names a picture that Wino cannot read: {source}. Tell the user.");
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new McpInputException($"The HTML file names a picture outside its own folder: {source}. Ask the user to put it next to the file.");
        if (!File.Exists(path))
            throw new McpInputException($"The HTML file names a picture that does not exist: {source}. Tell the user.");

        var type = MimeTypes.GetMimeType(path);
        if (!type.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            throw new McpInputException($"The HTML file names a file that is not a picture: {source}. Tell the user.");
        return DataUri(type, ReadFile(path, "html_file").Content);
    }
}
