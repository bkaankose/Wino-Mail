#nullable enable
using System;
using System.Web;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// Undoes the link rewriting mail gateways do in stored messages (Microsoft Defender Safe Links, Proofpoint URL Defense,
/// Google redirects), so report details and practice-email detection see the real address. Mimecast keeps the target on
/// its own servers, so its links stay as they are.
/// </summary>
public static class LinkWrappers
{
    /// <summary>The wrapped address, or <paramref name="link"/> itself when it is not a known wrapper.</summary>
    public static string Unwrap(string link)
    {
        var current = link;

        // Gateways can wrap an already wrapped link; a few rounds are enough.
        for (var round = 0; round < 3; round++)
        {
            var inner = UnwrapOnce(current);
            if (inner is null || string.Equals(inner, current, StringComparison.Ordinal))
                break;

            current = inner;
        }

        return current;
    }

    private static string? UnwrapOnce(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;

        var host = uri.Host.ToLowerInvariant();

        if (host.EndsWith(".safelinks.protection.outlook.com", StringComparison.Ordinal))
            return Absolute(HttpUtility.ParseQueryString(uri.Query)["url"]);

        if (host is "urldefense.proofpoint.com" && uri.AbsolutePath.StartsWith("/v2/", StringComparison.Ordinal))
        {
            var encoded = HttpUtility.ParseQueryString(uri.Query)["u"];
            return encoded is null ? null : Absolute(Uri.UnescapeDataString(encoded.Replace('-', '%').Replace('_', '/')));
        }

        if (host is "urldefense.com" or "urldefense.proofpoint.com" && uri.AbsolutePath.StartsWith("/v3/__", StringComparison.Ordinal))
        {
            var path = link[(link.IndexOf("/v3/__", StringComparison.Ordinal) + 6)..];
            var end = path.IndexOf("__;", StringComparison.Ordinal);
            return Absolute(end < 0 ? null : path[..end]);
        }

        if ((host is "www.google.com" or "google.com") && uri.AbsolutePath == "/url")
        {
            var query = HttpUtility.ParseQueryString(uri.Query);
            return Absolute(query["q"] ?? query["url"]);
        }

        return null;
    }

    private static string? Absolute(string? candidate)
        => !string.IsNullOrWhiteSpace(candidate)
            && Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out var inner)
            && (inner.Scheme == Uri.UriSchemeHttp || inner.Scheme == Uri.UriSchemeHttps)
                ? inner.OriginalString
                : null;
}
