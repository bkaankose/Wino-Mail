#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Xml;

namespace Wino.Services.BrandIndicators;

/// <summary>
/// The checks of the SVG Tiny Portable/Secure profile that BIMI logos must follow: an svg root declared as
/// tiny-ps, square, with no scripts, events, raster images, animation, foreign content or links outside the file.
/// A file that breaks the profile is refused, never repaired. The renderer's sanitizer still runs on what passes.
/// </summary>
internal static class BimiSvgProfile
{
    public const int MaxBytes = 32 * 1024;

    private const string SvgNamespace = "http://www.w3.org/2000/svg";

    public static bool IsValid(byte[] svg)
    {
        if (svg.Length == 0 || svg.Length > MaxBytes)
            return false;

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            MaxCharactersInDocument = MaxBytes * 2,
        };

        try
        {
            using var stream = new MemoryStream(svg, writable: false);
            using var reader = XmlReader.Create(stream, settings);

            var sawRoot = false;
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                    continue;

                if (!sawRoot)
                {
                    if (reader.LocalName != "svg" || reader.NamespaceURI != SvgNamespace)
                        return false;

                    if (!string.Equals(reader.GetAttribute("baseProfile"), "tiny-ps", StringComparison.OrdinalIgnoreCase))
                        return false;

                    if (!IsSquare(reader))
                        return false;

                    sawRoot = true;
                }

                if (IsForbiddenElement(reader.LocalName) || !HasSafeAttributes(reader))
                    return false;
            }

            return sawRoot;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static bool IsForbiddenElement(string name) => name switch
    {
        "script" or "image" or "foreignObject" or "video" or "audio" or "iframe" or "canvas" or "a" => true,
        "animate" or "animateMotion" or "animateTransform" or "animateColor" or "set" or "discard" => true,
        _ => false,
    };

    private static bool HasSafeAttributes(XmlReader reader)
    {
        if (!reader.MoveToFirstAttribute())
            return true;

        try
        {
            do
            {
                var name = reader.LocalName;
                if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                    return false;

                if (name == "href" && !reader.Value.TrimStart().StartsWith('#'))
                    return false;

                if (reader.Value.Contains("url(", StringComparison.OrdinalIgnoreCase) && !reader.Value.Contains("url(#", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            while (reader.MoveToNextAttribute());

            return true;
        }
        finally
        {
            reader.MoveToElement();
        }
    }

    private static bool IsSquare(XmlReader root)
    {
        if (root.GetAttribute("viewBox") is { } viewBox)
        {
            var parts = viewBox.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4
                || !float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var width)
                || !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var height))
            {
                return false;
            }

            return IsSquare(width, height);
        }

        return TryLength(root.GetAttribute("width"), out var w) && TryLength(root.GetAttribute("height"), out var h) && IsSquare(w, h);
    }

    private static bool IsSquare(float width, float height)
        => width > 0 && height > 0 && MathF.Abs(width - height) <= MathF.Max(width, height) * 0.01f;

    private static bool TryLength(string? value, out float length)
    {
        length = 0;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var trimmed = value.Trim().TrimEnd('x', 'p').Trim();
        return float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out length);
    }
}
