using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MimeKit;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Search.Text;
using Wino.Tuval.Extraction;
using Wino.Tuval.Extraction.Mime;

namespace Wino.Mail.Search.Indexing;

public enum PartyRole
{
    From = 0,
    Sender = 1,
    ReplyTo = 2,
    To = 3,
    Cc = 4,
    Bcc = 5,
}

public sealed record IndexParty(PartyRole Role, string Name, string Address);

public sealed record IndexAttachment(int Part, string Name, string Kind, string MediaType, long Size, bool Inline);

public sealed record IndexEntity(string Kind, string Value, string ItemType);

/// <summary>What one MIME file contributes to the index: the FTS text columns, already normalized, and the graph rows.</summary>
public sealed class IndexDocument
{
    public required Guid AccountId { get; init; }
    public required Guid FileId { get; init; }
    public required long Date { get; init; }
    public string Subject { get; init; } = "";
    public string? MessageId { get; init; }
    public IReadOnlyList<string> ThreadKeys { get; init; } = [];
    public string? ListId { get; init; }
    public IReadOnlyList<IndexParty> Parties { get; init; } = [];
    public IReadOnlyList<IndexAttachment> Attachments { get; init; } = [];
    public IReadOnlyList<IndexEntity> Entities { get; init; } = [];

    public int? AuthSpf { get; init; }
    public int? AuthDkim { get; init; }
    public int? AuthDmarc { get; init; }
    public string? AuthServId { get; init; }
    public string? SpfDomain { get; init; }
    public string? DkimDomain { get; init; }
    public string? DmarcDomain { get; init; }
    public string? AutoSubmitted { get; init; }
    public string? Precedence { get; init; }
    public string? AutoResponseSuppress { get; init; }
    public string? FeedbackId { get; init; }
    public string? ReturnPath { get; init; }
    public long RawSize { get; init; } = -1;

    public string SubjectText { get; init; } = "";
    public string PeopleText { get; init; } = "";
    public string BodyText { get; init; } = "";
    public string AttachmentText { get; init; } = "";
    public string EntityText { get; init; } = "";
}

/// <summary>Turns a MIME file into an <see cref="IndexDocument"/> through Tuval's extraction; parses nothing itself.</summary>
public static class DocumentBuilder
{
    public const int MaxBodyCharacters = 60_000;

    private static readonly string[] DateLanguages = ["en-US", "tr-TR"];

    public static IndexDocument Build(Guid accountId, Guid fileId, string emlPath, DateTimeOffset? fallbackDate, MailProviderTraits traits, System.Threading.CancellationToken cancellationToken)
    {
        // Persistent: attachment content stays in the file instead of memory, so a 30 MB attachment costs nothing.
        // MailExtractor's path overload would load the whole file into memory, so the file length is passed as the raw size.
        using var stream = new FileStream(emlPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024);
        var message = MimeMessage.Load(ParserOptions.Default, stream, persistent: true, cancellationToken);
        var extract = MailExtractor.Extract(message, new MailExtractOptions
        {
            DateLanguages = DateLanguages,
            MaxBodyCharacters = MaxBodyCharacters,
            CancellationToken = cancellationToken,
        });

        return FromExtract(accountId, fileId, extract, fallbackDate, traits, stream.Length);
    }

    public static IndexDocument FromExtract(Guid accountId, Guid fileId, MailExtract extract, DateTimeOffset? fallbackDate, MailProviderTraits traits, long? rawSize = null)
    {
        var date = extract.Date ?? fallbackDate ?? DateTimeOffset.UnixEpoch;

        var parties = new List<IndexParty>(extract.Parties.Count);
        var people = new StringBuilder();
        foreach (var p in extract.Parties)
        {
            parties.Add(new IndexParty((PartyRole)(int)p.Role, p.Name, p.Address));
            people.Append(SearchText.Normalize(p.Name)).Append(' ').Append(SearchText.Normalize(p.Address)).Append('\n');
        }

        var attachments = new List<IndexAttachment>(extract.Attachments.Count);
        var attachmentText = new StringBuilder();
        foreach (var a in extract.Attachments)
        {
            var kind = AttachmentKinds.Classify(a.FileName, a.MediaType);
            attachments.Add(new IndexAttachment(a.PartIndex, a.FileName, kind, a.MediaType, a.Size, a.IsInline));
            if (a.IsInline)
            {
                continue;
            }

            attachmentText.Append(SearchText.Normalize(a.FileName)).Append(' ').Append(AttachmentKinds.Token(kind)).Append('\n');
        }

        var entities = new List<IndexEntity>();
        var entityText = new StringBuilder();
        foreach (var k in extract.Keys)
        {
            var kind = k.Kind.ToString().ToLowerInvariant();
            entities.Add(new IndexEntity(kind, k.Value, k.ItemType));
            var normalized = SearchText.Normalize(k.Value);
            entityText.Append(EntityToken(kind)).Append(' ').Append(normalized).Append(' ').Append(Compact(normalized)).Append('\n');
        }

        var types = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in extract.StructuredItems)
        {
            if (item.Type.Length > 0 && types.Add(item.Type))
            {
                entityText.Append(TypeToken(item.Type)).Append('\n');
            }
        }

        if (extract.ListId is { Length: > 0 } || extract.Unsubscribe is not null)
        {
            entityText.Append("xlist ").Append(SearchText.Normalize(extract.ListId)).Append('\n');
        }

        var threadKeys = new List<string>();
        if (extract.MessageId is { } id)
        {
            threadKeys.Add(id);
        }

        if (extract.InReplyTo is { } reply)
        {
            threadKeys.Add(reply);
        }

        threadKeys.AddRange(extract.References);

        var trusted = TrustedResults(extract.AuthenticationResults, traits);

        return new IndexDocument
        {
            AuthSpf = trusted is null ? null : (int)trusted.Spf,
            AuthDkim = trusted is null ? null : (int)trusted.Dkim,
            AuthDmarc = trusted is null ? null : (int)trusted.Dmarc,
            AuthServId = trusted?.AuthServId,
            SpfDomain = trusted?.SpfDomain,
            DkimDomain = trusted is null ? null : DkimDomain(trusted),
            DmarcDomain = trusted?.DmarcDomain,
            AutoSubmitted = extract.AutoSubmitted,
            Precedence = extract.Precedence,
            AutoResponseSuppress = extract.AutoResponseSuppress,
            FeedbackId = extract.FeedbackId,
            ReturnPath = extract.ReturnPath,
            RawSize = rawSize ?? extract.RawSize,
            AccountId = accountId,
            FileId = fileId,
            Date = date.ToUnixTimeSeconds(),
            Subject = extract.Subject,
            MessageId = extract.MessageId,
            ThreadKeys = threadKeys,
            ListId = extract.ListId,
            Parties = parties,
            Attachments = attachments,
            Entities = entities,
            SubjectText = SearchText.Normalize(extract.Subject),
            PeopleText = people.ToString(),
            BodyText = SearchText.Normalize(extract.BodyText),
            AttachmentText = attachmentText.ToString(),
            EntityText = entityText.ToString(),
        };
    }

    // Only the field the account's receiving server wrote is believed; any other may have been written by the sender.
    public static MailAuthenticationResults? TrustedResults(IReadOnlyList<MailAuthenticationResults> fields, MailProviderTraits traits)
    {
        switch (traits.AuthenticationResultsTrust)
        {
            case AuthenticationResultsTrust.TopMost:
                return fields.Count > 0 ? fields[0] : null;
            case AuthenticationResultsTrust.AuthServId when traits.TrustedAuthServId is { Length: > 0 } trustedId:
                foreach (var field in fields)
                {
                    if (string.Equals(field.AuthServId, trustedId, StringComparison.OrdinalIgnoreCase))
                    {
                        return field;
                    }
                }

                return null;
            default:
                return null;
        }
    }

    private static string? DkimDomain(MailAuthenticationResults results)
    {
        foreach (var dkim in results.DkimDomains)
        {
            if (dkim.Verdict == MailAuthVerdict.Pass)
            {
                return dkim.Domain;
            }
        }

        return results.DkimDomains.Count > 0 ? results.DkimDomains[0].Domain : null;
    }

    // Marker words in the entities column. They hold no letters a person types in a query on their own ("kinvoice"),
    // so only the query parser's concept rules reach them.
    public static string EntityToken(string kind) => "k" + kind;

    public static string TypeToken(string schemaType) => "s" + SearchText.Normalize(schemaType);

    // "2024-118" is indexed as "2024", "118" and "2024118", so a number typed with or without its separators matches.
    public static string Compact(string normalized)
    {
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (SearchText.IsWordChar(c))
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}

public static class AttachmentKinds
{
    public const string Pdf = "pdf";
    public const string Word = "word";
    public const string Excel = "excel";
    public const string PowerPoint = "powerpoint";
    public const string Image = "image";
    public const string Archive = "archive";
    public const string Calendar = "calendar";
    public const string Audio = "audio";
    public const string Video = "video";
    public const string TextFile = "text";
    public const string Message = "message";
    public const string Other = "other";

    public static string Token(string kind) => "t" + kind;

    public static bool IsKind(string word) => word is Pdf or Word or Excel or PowerPoint or Image or Archive or Calendar or Audio or Video or TextFile or Message;

    public static string Classify(string fileName, string mediaType)
    {
        var extension = Path.GetExtension(fileName ?? "").TrimStart('.').ToLowerInvariant();
        var byExtension = extension switch
        {
            "pdf" => Pdf,
            "doc" or "docx" or "docm" or "odt" or "rtf" or "pages" => Word,
            "xls" or "xlsx" or "xlsm" or "ods" or "csv" or "numbers" => Excel,
            "ppt" or "pptx" or "pps" or "ppsx" or "odp" or "key" => PowerPoint,
            "jpg" or "jpeg" or "png" or "gif" or "bmp" or "webp" or "heic" or "heif" or "tif" or "tiff" or "svg" => Image,
            "zip" or "rar" or "7z" or "tar" or "gz" or "tgz" or "bz2" or "xz" => Archive,
            "ics" or "vcs" => Calendar,
            "mp3" or "wav" or "m4a" or "aac" or "ogg" or "flac" or "wma" => Audio,
            "mp4" or "mov" or "avi" or "mkv" or "wmv" or "webm" or "m4v" => Video,
            "txt" or "md" or "log" => TextFile,
            "eml" or "msg" => Message,
            _ => null,
        };
        if (byExtension is not null)
        {
            return byExtension;
        }

        var type = mediaType ?? "";
        return type switch
        {
            "application/pdf" => Pdf,
            "text/calendar" or "application/ics" => Calendar,
            "message/rfc822" => Message,
            "application/msword" or "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => Word,
            "application/vnd.ms-excel" or "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" => Excel,
            "application/vnd.ms-powerpoint" or "application/vnd.openxmlformats-officedocument.presentationml.presentation" => PowerPoint,
            "application/zip" or "application/x-zip-compressed" or "application/x-7z-compressed" or "application/x-rar-compressed" => Archive,
            _ when type.StartsWith("image/", StringComparison.Ordinal) => Image,
            _ when type.StartsWith("audio/", StringComparison.Ordinal) => Audio,
            _ when type.StartsWith("video/", StringComparison.Ordinal) => Video,
            _ when type.StartsWith("text/", StringComparison.Ordinal) => TextFile,
            _ => Other,
        };
    }
}
