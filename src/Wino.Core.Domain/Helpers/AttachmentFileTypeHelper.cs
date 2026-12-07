#nullable enable
using System.IO;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Helpers;

public static class AttachmentFileTypeHelper
{
    private const int MaxExtensionLabelLength = 4;
    private const uint NeutralAccentColor = 0x6E6E73;

    public static MailAttachmentType GetAttachmentType(string? fileNameOrExtension)
    {
        var extension = GetExtension(fileNameOrExtension);
        if (extension.Length == 0)
            return MailAttachmentType.None;

        return extension switch
        {
            ".exe" or ".com" or ".msi" or ".msix" or ".appx" or ".bat" or ".cmd" or ".scr" or ".ps1" or ".vbs" or ".jar" or ".apk" or ".pkg" => MailAttachmentType.Executable,
            ".rar" => MailAttachmentType.RarArchive,
            ".zip" or ".7z" or ".tar" or ".gz" or ".tgz" or ".bz2" or ".xz" or ".cab" => MailAttachmentType.Archive,
            ".iso" or ".img" or ".dmg" or ".vhd" or ".vhdx" => MailAttachmentType.DiskImage,
            ".ogg" or ".oga" or ".opus" or ".mp3" or ".m4a" or ".wav" or ".wma" or ".aac" or ".alac" or ".flac" or ".aif" or ".aiff" or ".amr" or ".mid" or ".midi" or ".weba" => MailAttachmentType.Audio,
            ".mp4" or ".m4v" or ".mov" or ".wmv" or ".avi" or ".flv" or ".mkv" or ".webm" or ".mpg" or ".mpeg" or ".3gp" or ".3g2" or ".ogv" => MailAttachmentType.Video,
            ".pdf" => MailAttachmentType.PDF,
            ".htm" or ".html" or ".xhtml" or ".mht" or ".mhtml" => MailAttachmentType.HTML,
            ".png" or ".jpg" or ".jpeg" or ".jfif" or ".gif" or ".webp" or ".bmp" or ".tif" or ".tiff" or ".heic" or ".heif" or ".avif" or ".svg" or ".ico" => MailAttachmentType.Image,
            ".doc" or ".docx" or ".docm" or ".dot" or ".dotx" or ".odt" or ".rtf" or ".pages" => MailAttachmentType.Document,
            ".xls" or ".xlsx" or ".xlsm" or ".xlsb" or ".xlt" or ".xltx" or ".ods" or ".numbers" => MailAttachmentType.Spreadsheet,
            ".ppt" or ".pptx" or ".pptm" or ".pps" or ".ppsx" or ".pot" or ".potx" or ".odp" or ".key" => MailAttachmentType.Presentation,
            ".txt" or ".log" or ".text" => MailAttachmentType.Text,
            ".csv" or ".tsv" => MailAttachmentType.Csv,
            ".cs" or ".js" or ".ts" or ".jsx" or ".tsx" or ".py" or ".java" or ".kt" or ".swift" or ".c" or ".h" or ".cpp" or ".hpp" or ".go" or ".rs" or ".rb" or ".php" or ".sh" or ".css" or ".scss" or ".xaml" or ".sql" => MailAttachmentType.Code,
            ".json" or ".xml" or ".yaml" or ".yml" or ".toml" or ".ini" or ".cfg" or ".conf" => MailAttachmentType.Data,
            ".md" or ".markdown" => MailAttachmentType.Markdown,
            ".ics" or ".ical" or ".ifb" or ".vcs" => MailAttachmentType.Calendar,
            ".vcf" or ".vcard" => MailAttachmentType.Contact,
            ".eml" or ".msg" or ".mbox" => MailAttachmentType.Email,
            ".ttf" or ".otf" or ".woff" or ".woff2" or ".eot" => MailAttachmentType.Font,
            ".db" or ".sqlite" or ".sqlite3" or ".mdb" or ".accdb" or ".dbf" => MailAttachmentType.Database,
            ".epub" or ".mobi" or ".azw" or ".azw3" or ".fb2" => MailAttachmentType.Book,
            ".cer" or ".crt" or ".pem" or ".der" or ".pfx" or ".p12" or ".p7b" or ".p7c" or ".asc" or ".gpg" or ".pgp" or ".sig" => MailAttachmentType.Certificate,
            ".psd" or ".ai" or ".sketch" or ".fig" or ".xd" or ".indd" or ".eps" => MailAttachmentType.Design,
            _ => MailAttachmentType.Other
        };
    }

    /// <summary>The upper-case extension shown on type badges and in attachment details, at most four characters.</summary>
    public static string GetExtensionLabel(string? fileNameOrExtension)
    {
        var extension = GetExtension(fileNameOrExtension).TrimStart('.').ToUpperInvariant();
        return extension.Length > MaxExtensionLabelLength ? extension[..MaxExtensionLabelLength] : extension;
    }

    /// <summary>The badge color for a file as 0xRRGGBB, shared so every platform colors a type the same way.</summary>
    public static uint GetAccentColor(string? fileNameOrExtension)
    {
        var extension = GetExtension(fileNameOrExtension);

        return GetAttachmentType(extension) switch
        {
            MailAttachmentType.PDF => 0xD13438,
            MailAttachmentType.Audio => 0x8764B8,
            MailAttachmentType.Video => 0xC239B3,
            MailAttachmentType.Image => 0x0078D4,
            MailAttachmentType.Archive or MailAttachmentType.RarArchive => 0x795548,
            MailAttachmentType.HTML => 0xCA5010,
            MailAttachmentType.Executable => 0x4A5459,
            MailAttachmentType.Document => 0x2B579A,
            MailAttachmentType.Spreadsheet or MailAttachmentType.Csv => 0x217346,
            MailAttachmentType.Presentation => 0xB7472A,
            MailAttachmentType.Code => 0x5C2D91,
            MailAttachmentType.Data => 0x00838F,
            MailAttachmentType.Markdown => 0x37474F,
            MailAttachmentType.Calendar => 0x0063B1,
            MailAttachmentType.Contact => 0x00796B,
            MailAttachmentType.Email => 0x0072C6,
            MailAttachmentType.Font => 0x6B4E9B,
            MailAttachmentType.Database => 0x9C6500,
            MailAttachmentType.Book => 0x8E562E,
            MailAttachmentType.Certificate => 0xB8860B,
            MailAttachmentType.Design => 0x1F5FA8,
            MailAttachmentType.DiskImage => 0x546E7A,
            _ => NeutralAccentColor
        };
    }

    private static string GetExtension(string? fileNameOrExtension)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrExtension))
            return string.Empty;

        var extension = fileNameOrExtension.StartsWith('.')
            ? fileNameOrExtension
            : Path.GetExtension(fileNameOrExtension);

        return extension.ToLowerInvariant();
    }
}
