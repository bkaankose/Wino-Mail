#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Wino.Mail.Contracts.Content;
using Wino.Services.Extensions;
using Wino.Tuval.Extraction;
using Wino.Tuval.Primitives;

namespace Wino.Services.ContentProcessing;

/// <summary>
/// Inference and Preview carry the current message only, as the text Wino Intelligence reads (quotes, signatures and
/// hidden preheaders removed). Translation, Reader and Accessibility carry every block of the mail as Tuval text parts,
/// so translations can be written back into the same blocks.
/// </summary>
public sealed partial class MailContentProjector : IMailContentProjector
{
    public const string ProjectionVersion = "mail-content-v3";

    private const int PreviewLength = 500;
    private const int MaxCurrentMessageSegmentLength = 4_000;

    private readonly MailTextTools _textTools = new();

    public MailContentProjectionResult Project(string html, MailContentProjectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(html);
        if (!MailContentProjectorExtensions.CanProjectRenderedHtml(html))
            throw new ArgumentOutOfRangeException(nameof(html), "HTML input exceeds the configured limit.");

        return profile is MailContentProjectionProfile.Inference or MailContentProjectionProfile.Preview
            ? ProjectCurrentMessage(html, profile)
            : ProjectTextParts(html, profile);
    }

    private MailContentProjectionResult ProjectCurrentMessage(string html, MailContentProjectionProfile profile)
    {
        var text = MailTextNormalizer.Normalize(_textTools.GetCurrentMessageText(HtmlMailContent.FromHtml(html)));
        if (profile == MailContentProjectionProfile.Preview && text.Length > PreviewLength)
            text = text[..PreviewLength].TrimEnd();

        var segments = new List<MailContentSegment>();
        var current = new StringBuilder();
        foreach (var line in text.Split('\n'))
        {
            if (current.Length > 0 && current.Length + 1 + line.Length > MaxCurrentMessageSegmentLength)
                AddCurrentMessageSegment(segments, current);

            if (current.Length > 0)
                current.Append('\n');
            current.Append(line);
        }

        AddCurrentMessageSegment(segments, current);
        return new MailContentProjectionResult(CreateProjection(profile, segments, text), null, null);
    }

    private static void AddCurrentMessageSegment(List<MailContentSegment> segments, StringBuilder text)
    {
        var value = text.ToString().Trim();
        text.Clear();
        if (value.Length > 0)
            segments.Add(new MailContentSegment(SegmentId(segments.Count), MailContentSection.CurrentMessage, MailContentSegmentKind.Paragraph, value));
    }

    private MailContentProjectionResult ProjectTextParts(string html, MailContentProjectionProfile profile)
    {
        var document = _textTools.OpenTextParts(html, new TextPartOptions
        {
            Sections = ContentSections.All,
            Skip = profile == MailContentProjectionProfile.Translation ? TextPartSkip.Default : TextPartSkip.None,
        });

        var segments = new List<MailContentSegment>();
        var partIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in document.Parts.Parts)
        {
            if (string.IsNullOrWhiteSpace(ToPlainText(part.Text)))
                continue;

            var id = SegmentId(segments.Count);
            partIds[id] = part.Id;
            var section = MapSection(part.Section);
            segments.Add(new MailContentSegment(id, section, MapKind(part.Kind, section), part.Text));
        }

        var text = MailTextNormalizer.Normalize(string.Join('\n', segments.Select(static segment => ToPlainText(segment.Text))));
        return new MailContentProjectionResult(CreateProjection(profile, segments, text), document, partIds);
    }

    private static MailContentProjection CreateProjection(MailContentProjectionProfile profile, List<MailContentSegment> segments, string text)
    {
        var contentHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{ProjectionVersion}\n{profile}\n{text}")));
        return new MailContentProjection(ProjectionVersion, profile, segments, text, contentHash);
    }

    // The API accepts only ids of this shape; Tuval's own part ids stay inside the result.
    private static string SegmentId(int index) => $"s{index + 1:000000}";

    private static MailContentSection MapSection(ContentSection section) => section switch
    {
        ContentSection.Signature => MailContentSection.Signature,
        ContentSection.QuotedHistory => MailContentSection.QuotedHistory,
        _ => MailContentSection.CurrentMessage,
    };

    private static MailContentSegmentKind MapKind(TextPartKind kind, MailContentSection section) => section switch
    {
        MailContentSection.Signature => MailContentSegmentKind.Signature,
        MailContentSection.QuotedHistory => MailContentSegmentKind.Quote,
        _ => kind switch
        {
            TextPartKind.Heading => MailContentSegmentKind.Heading,
            TextPartKind.ListItem => MailContentSegmentKind.ListItem,
            TextPartKind.TableCell => MailContentSegmentKind.TableCell,
            TextPartKind.Quote => MailContentSegmentKind.Quote,
            TextPartKind.Preformatted => MailContentSegmentKind.Code,
            _ => MailContentSegmentKind.Paragraph,
        },
    };

    // A part's atoms (line breaks, images) become line ends; inline pairs go.
    private static string ToPlainText(string partText)
        => InlineMarker().Replace(AtomMarker().Replace(partText, "\n"), string.Empty);

    [GeneratedRegex("⟦p\\d+⟧", RegexOptions.CultureInvariant)]
    private static partial Regex AtomMarker();

    [GeneratedRegex("⟦/?i\\d+⟧", RegexOptions.CultureInvariant)]
    private static partial Regex InlineMarker();
}
