#nullable enable
using System;
using System.IO;
using System.Linq;

namespace Wino.Services;

/// <summary>The file name an attachment is written to disk with. Checks that decide on a file use this name too.</summary>
public static class AttachmentFileNames
{
    private static readonly string[] ReservedNames =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    ];

    public static string Sanitize(string? fileName)
    {
        var candidate = Path.GetFileName(fileName ?? string.Empty).Trim().TrimEnd('.', ' ');
        var invalidCharacters = Path.GetInvalidFileNameChars();
        candidate = new string(candidate.Select(character =>
            invalidCharacters.Contains(character) || character == ':' ? '_' : character).ToArray());

        if (string.IsNullOrWhiteSpace(candidate))
            candidate = "attachment.bin";

        var stem = Path.GetFileNameWithoutExtension(candidate);
        if (ReservedNames.Contains(stem, StringComparer.OrdinalIgnoreCase))
            candidate = $"_{candidate}";

        return candidate;
    }
}
