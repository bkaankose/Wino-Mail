#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace Wino.Services.BrandIndicators;

/// <summary>A DMARC record (RFC 7489 section 6.3), reduced to what BIMI asks of it.</summary>
internal sealed record DmarcPolicy(string Policy, string? SubdomainPolicy, int Percent, bool StrictDkimAlignment);

/// <summary>A BIMI assertion record: the logo address, or a declined record (empty l=).</summary>
internal sealed record BimiAssertion(Uri? LogoUri);

internal static class BimiDnsRecords
{
    // A TXT answer is one or more character strings. DNS over HTTPS returns them joined, or quoted and separated by
    // spaces; RFC 7208 section 3.3 joins them without a separator.
    public static string JoinTxt(string raw)
    {
        var value = raw.Trim();
        if (value.Length == 0 || value[0] != '"')
            return value;

        var sb = new StringBuilder(value.Length);
        var inQuotes = false;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (inQuotes)
            {
                if (c == '\\' && i + 1 < value.Length)
                {
                    i++;
                    c = value[i];
                }

                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    // Tag lists of DKIM, DMARC and BIMI: "k=v; k=v". Names are case-insensitive; a repeated name keeps the first.
    public static Dictionary<string, string> ReadTags(string record)
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in record.Split(';'))
        {
            var equals = part.IndexOf('=');
            if (equals <= 0)
                continue;

            var name = part[..equals].Trim();
            var value = part[(equals + 1)..].Trim();
            if (name.Length > 0)
                tags.TryAdd(name, value);
        }

        return tags;
    }

    // Exactly one record must start with the version tag; several make the answer invalid, like no answer.
    public static string? SelectSingle(IReadOnlyList<string> answers, string versionTag)
    {
        string? found = null;
        foreach (var answer in answers)
        {
            var record = JoinTxt(answer);
            if (!record.StartsWith(versionTag, StringComparison.OrdinalIgnoreCase))
                continue;

            var rest = record.AsSpan(versionTag.Length).TrimStart();
            if (rest.Length > 0 && rest[0] != ';')
                continue;

            if (found is not null)
                return null;

            found = record;
        }

        return found;
    }

    public static DmarcPolicy? ParseDmarc(string record)
    {
        var tags = ReadTags(record);
        if (!tags.TryGetValue("p", out var policy) || policy.Length == 0)
            return null;

        var percent = 100;
        if (tags.TryGetValue("pct", out var pct) && !int.TryParse(pct, out percent))
            percent = 100;

        tags.TryGetValue("sp", out var subdomainPolicy);
        var strict = tags.TryGetValue("adkim", out var adkim) && adkim.Equals("s", StringComparison.OrdinalIgnoreCase);

        return new DmarcPolicy(policy.ToLowerInvariant(), subdomainPolicy?.ToLowerInvariant(), percent, strict);
    }

    // BIMI asks for an enforced policy: quarantine or reject on all mail. A policy found at the organizational domain
    // applies to the subdomain through sp=, which must not relax it to none.
    public static bool IsEnforced(DmarcPolicy policy, bool foundAtOrganizationalDomain)
    {
        if (policy.Percent < 100)
            return false;

        var applied = foundAtOrganizationalDomain && !string.IsNullOrEmpty(policy.SubdomainPolicy)
            ? policy.SubdomainPolicy
            : policy.Policy;

        return applied is "quarantine" or "reject";
    }

    public static BimiAssertion? ParseBimi(string record)
    {
        var tags = ReadTags(record);
        if (!tags.TryGetValue("l", out var location))
            return null;

        // An empty l= is the domain's explicit "show no logo".
        if (location.Length == 0)
            return new BimiAssertion(null);

        // The draft allows a comma-separated list; the first https address is used.
        foreach (var candidate in location.Split(','))
        {
            if (Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                return new BimiAssertion(uri);
        }

        return null;
    }
}
