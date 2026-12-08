using System.Text.RegularExpressions;

namespace Wino.Services.Extensions;

/// <summary>
/// Size rules for the HTML that the reader renders. Rendered HTML embeds inline (cid:) images as base64 data URLs,
/// which carry no text but can push a short message past the projector's input limit.
/// </summary>
public static partial class MailContentProjectorExtensions
{
    private const int MaxTextInputCharacters = 1_000_000;

    /// <summary>Whether <paramref name="html"/> fits the projector once embedded image data is excluded.</summary>
    public static bool CanProjectRenderedHtml(string html)
    {
        html ??= string.Empty;
        long embeddedImageCharacters = 0;
        foreach (var match in EmbeddedImageDataUrlRegex().EnumerateMatches(html))
            embeddedImageCharacters += match.Length;

        return html.Length - embeddedImageCharacters <= MaxTextInputCharacters;
    }

    /// <summary>
    /// Removes embedded image data URLs from <paramref name="html"/> before it leaves the device.
    /// Wino Intelligence works on text only; the API drops images, so their data is never needed.
    /// </summary>
    public static string RemoveEmbeddedImageData(string html)
        => string.IsNullOrEmpty(html) ? html ?? string.Empty : EmbeddedImageDataUrlRegex().Replace(html, string.Empty);

    [GeneratedRegex(@"data:image/[a-z0-9.+-]+;base64,[a-z0-9+/=]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EmbeddedImageDataUrlRegex();
}
