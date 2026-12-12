#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// Spots a domain made to look like a known one: one or two letters changed, look-alike characters swapped
/// (<c>rn</c> for <c>m</c>, <c>0</c> for <c>o</c>), or an internationalized name that reads like it. A heuristic for a
/// warning, never for blocking.
/// </summary>
public static class LookalikeDomains
{
    /// <summary>
    /// The known domain that <paramref name="domain"/> imitates, or null. A domain that equals a known domain, or is a
    /// subdomain of one, is never a look-alike.
    /// </summary>
    public static string? FindImitated(string? domain, IEnumerable<string> knownDomains)
        => FindImitated(domain, knownDomains, Array.Empty<string>());

    /// <summary>
    /// Like <see cref="FindImitated(string?, IEnumerable{string})"/>, with two kinds of known domains. Company domains are
    /// matched by look-alike characters and by one or two changed letters. Saved contacts' domains only exempt a sender
    /// and are matched by look-alike characters alone, never by changed letters or another suffix, so a contact at
    /// <c>yahoo.co.uk</c> doesn't make <c>yahoo.com</c> suspicious. Public mail providers never count as imitated.
    /// </summary>
    public static string? FindImitated(string? domain, IEnumerable<string> companyDomains, IEnumerable<string> contactDomains)
    {
        var candidate = Normalize(domain);
        if (candidate is null)
            return null;

        var companies = new List<string>();
        foreach (var companyDomain in companyDomains)
        {
            if (Normalize(companyDomain) is { } known)
                companies.Add(known);
        }

        var contacts = new List<string>();
        foreach (var contactDomain in contactDomains)
        {
            if (Normalize(contactDomain) is { } known && !IsPublicProvider(known))
                contacts.Add(known);
        }

        foreach (var known in companies)
        {
            if (OrganizationState.MatchesDomain(candidate, known) || OrganizationState.MatchesDomain(known, candidate))
                return null;
        }

        foreach (var known in contacts)
        {
            if (OrganizationState.MatchesDomain(candidate, known) || OrganizationState.MatchesDomain(known, candidate))
                return null;
        }

        var imitatedCompany = FindByLetters(candidate, companies, allowEdits: true);
        if (imitatedCompany is not null)
            return imitatedCompany;

        return IsPublicProvider(candidate) ? null : FindByLetters(candidate, contacts, allowEdits: false);
    }

    private static string? FindByLetters(string candidate, IEnumerable<string> knownDomains, bool allowEdits)
    {
        var candidateBase = BaseOf(candidate);
        var candidateSkeleton = Skeleton(Unicode(candidateBase));

        foreach (var known in knownDomains)
        {
            var knownBase = BaseOf(known);
            if (knownBase == candidateBase)
                continue;

            if (Skeleton(Unicode(knownBase)) == candidateSkeleton)
                return known;

            if (!allowEdits)
                continue;

            var candidateLabel = FirstLabel(candidateBase);
            var knownLabel = FirstLabel(knownBase);
            var length = Math.Min(candidateLabel.Length, knownLabel.Length);
            var allowed = length >= 8 ? 2 : length >= 5 ? 1 : 0;

            if (allowed > 0 && BoundedDistance(candidateLabel, knownLabel, allowed) <= allowed)
                return known;
        }

        return null;
    }

    /// <summary>Free mail services: a name close to one of them says nothing about who sent the message.</summary>
    internal static bool IsPublicProvider(string domain)
    {
        var baseDomain = BaseOf(domain);
        if (Array.IndexOf(PublicProviderDomains, baseDomain) >= 0)
            return true;

        return Array.IndexOf(PublicProviderBrands, FirstLabel(baseDomain)) >= 0;
    }

    private static readonly string[] PublicProviderDomains =
    [
        "gmail.com", "googlemail.com", "icloud.com", "me.com", "mac.com", "proton.me", "protonmail.com", "pm.me",
        "web.de", "mail.com", "mail.ru", "zoho.com", "fastmail.com", "hey.com", "tutanota.com", "tuta.com", "qq.com",
        "163.com", "126.com", "naver.com", "seznam.cz", "libero.it", "orange.fr", "free.fr", "wp.pl", "o2.pl"
    ];

    // Brands that run free mail under many country suffixes (yahoo.co.uk, hotmail.fr, gmx.de).
    private static readonly string[] PublicProviderBrands =
    [
        "yahoo", "ymail", "hotmail", "outlook", "live", "msn", "aol", "gmx", "yandex", "rocketmail"
    ];

    /// <summary>Lower-case ASCII (punycode) form without a trailing dot; null for an empty or invalid name.</summary>
    internal static string? Normalize(string? domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
            return null;

        var trimmed = domain.Trim().TrimEnd('.').ToLowerInvariant();
        try
        {
            return new IdnMapping().GetAscii(trimmed);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The registrable part: the last two labels, or the last three under a two-letter country code with a short second
    /// level (<c>co.uk</c>, <c>com.tr</c>). An approximation; there is no public suffix list on the device.
    /// </summary>
    internal static string BaseOf(string domain)
    {
        var labels = domain.Split('.');
        if (labels.Length <= 2)
            return domain;

        var take = labels[^1].Length == 2 && labels[^2].Length <= 3 ? 3 : 2;
        take = Math.Min(take, labels.Length);
        return string.Join('.', labels[^take..]);
    }

    private static string FirstLabel(string domain)
    {
        var dot = domain.IndexOf('.');
        return dot < 0 ? domain : domain[..dot];
    }

    private static string Unicode(string asciiDomain)
    {
        try
        {
            return new IdnMapping().GetUnicode(asciiDomain);
        }
        catch (ArgumentException)
        {
            return asciiDomain;
        }
    }

    /// <summary>Folds characters that look alike into one form, so <c>rn</c>, <c>m</c> and a Cyrillic <c>м</c> compare equal.</summary>
    internal static string Skeleton(string value)
    {
        var decomposed = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
                continue;

            builder.Append(character switch
            {
                'а' => 'a',
                'е' => 'e',
                'о' => 'o',
                'р' => 'p',
                'с' => 'c',
                'х' => 'x',
                'у' => 'y',
                'і' => 'l',
                'ј' => 'j',
                'ԁ' => 'd',
                'ѕ' => 's',
                'һ' => 'h',
                'ο' => 'o',
                'ν' => 'v',
                'ι' => 'l',
                '0' => 'o',
                '1' => 'l',
                'i' => 'l',
                '|' => 'l',
                _ => character
            });
        }

        return builder.ToString()
            .Replace("rn", "m", StringComparison.Ordinal)
            .Replace("vv", "w", StringComparison.Ordinal)
            .Replace("cl", "d", StringComparison.Ordinal);
    }

    /// <summary>Levenshtein distance, giving up once it exceeds <paramref name="limit"/>.</summary>
    internal static int BoundedDistance(string left, string right, int limit)
    {
        if (Math.Abs(left.Length - right.Length) > limit)
            return limit + 1;

        var previous = new int[right.Length + 1];
        var current = new int[right.Length + 1];

        for (var j = 0; j <= right.Length; j++)
            previous[j] = j;

        for (var i = 1; i <= left.Length; i++)
        {
            current[0] = i;
            var rowMinimum = current[0];

            for (var j = 1; j <= right.Length; j++)
            {
                var cost = left[i - 1] == right[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
                rowMinimum = Math.Min(rowMinimum, current[j]);
            }

            if (rowMinimum > limit)
                return limit + 1;

            (previous, current) = (current, previous);
        }

        return previous[right.Length];
    }
}
