#nullable enable
using System;
using System.Collections.Generic;
using System.Net;

namespace Wino.Core.Domain.Models.Organizations;

public enum LinkSafetyWarningKind
{
    None,
    Mismatch,
    Lookalike,
    Unusual
}

/// <summary>Why a link asks before opening. <see cref="Shown"/> is the site the text names or the imitated domain.</summary>
public sealed record LinkSafetyWarning(LinkSafetyWarningKind Kind, string? Shown, string? Actual)
{
    public static readonly LinkSafetyWarning None = new(LinkSafetyWarningKind.None, null, null);
}

/// <summary>
/// Checks a clicked link on the device: text that names one site but opens another, a host that imitates a company
/// domain, or an unusual address (a bare IP or <c>user@host</c>). Pure; the reader decides when it applies.
/// </summary>
public static class LinkSafetyCheck
{
    public static LinkSafetyWarning Evaluate(string? linkText, Uri? destination, IEnumerable<string> companyDomains)
    {
        if (destination is null || !destination.IsAbsoluteUri || (destination.Scheme != Uri.UriSchemeHttp && destination.Scheme != Uri.UriSchemeHttps))
            return LinkSafetyWarning.None;

        var host = destination.IdnHost.TrimEnd('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(host))
            return LinkSafetyWarning.None;

        if (!string.IsNullOrEmpty(destination.UserInfo) || IPAddress.TryParse(host.Trim('[', ']'), out _))
            return new LinkSafetyWarning(LinkSafetyWarningKind.Unusual, null, destination.Host);

        var textHost = HostNamedBy(linkText);
        if (textHost is not null && !SameSite(textHost, host))
            return new LinkSafetyWarning(LinkSafetyWarningKind.Mismatch, textHost, host);

        var imitated = LookalikeDomains.FindImitated(host, companyDomains);
        if (imitated is not null)
            return new LinkSafetyWarning(LinkSafetyWarningKind.Lookalike, imitated, host);

        return LinkSafetyWarning.None;
    }

    /// <summary>
    /// The renderer's rule: hosts match when they are equal, or one is a subdomain of the other, once a leading
    /// <c>www.</c> is dropped. No registrable-domain guess, so <c>dhl.de</c> matches <c>www.dhl.de</c> and
    /// <c>a.github.io</c> does not match <c>b.github.io</c>.
    /// </summary>
    internal static bool SameSite(string textHost, string host)
    {
        var shown = StripWww(textHost);
        var actual = StripWww(host);

        return string.Equals(shown, actual, StringComparison.Ordinal)
            || actual.EndsWith("." + shown, StringComparison.Ordinal)
            || shown.EndsWith("." + actual, StringComparison.Ordinal);
    }

    private static string StripWww(string host)
        => host.StartsWith("www.", StringComparison.Ordinal) && host.Length > 4 ? host[4..] : host;

    /// <summary>The host the visible text names when the text is itself a web address or a domain; null otherwise.</summary>
    internal static string? HostNamedBy(string? linkText)
    {
        if (string.IsNullOrWhiteSpace(linkText))
            return null;

        var text = linkText.Trim().TrimEnd('/', '.', ',', ')');
        if (text.Contains(' ') || text.Contains('@') || !text.Contains('.'))
            return null;

        var candidate = text.Contains("://", StringComparison.Ordinal) ? LinkWrappers.Unwrap(text) : "https://" + text;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;

        var host = LookalikeDomains.Normalize(uri.Host);
        if (host is null || !host.Contains('.'))
            return null;

        // "v2.0" is not a site: the last label must be letters. A bare "report.pdf" is a file name, not a site, unless the
        // text spells out a scheme or "www.".
        var tld = host[(host.LastIndexOf('.') + 1)..];
        foreach (var character in tld)
        {
            if (!char.IsLetter(character))
                return null;
        }

        var spelledAsSite = text.Contains("://", StringComparison.Ordinal) || text.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
        if (!spelledAsSite && Array.IndexOf(FileExtensions, tld) >= 0)
            return null;

        return tld.Length >= 2 ? host : null;
    }

    private static readonly string[] FileExtensions =
    [
        "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "csv", "zip", "rar", "png", "jpg", "jpeg", "gif",
        "html", "htm", "eml", "msg", "exe", "ics", "vcf", "json", "xml", "mp3", "mp4", "mov"
    ];
}
