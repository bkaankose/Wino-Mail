#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// Matches sender addresses against an organization's sender warning list. Built once per state so a message list
/// can test every row without re-parsing the list.
/// </summary>
public sealed class FlaggedSenderMatcher
{
    public static readonly FlaggedSenderMatcher Empty = new(Array.Empty<string>());

    private readonly HashSet<string> _addresses = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _domains = new();

    public FlaggedSenderMatcher(IReadOnlyList<string> entries)
    {
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry))
                continue;

            var candidate = entry.Trim().ToLowerInvariant();
            if (candidate.StartsWith('@'))
                candidate = candidate[1..];

            if (candidate.Length == 0)
                continue;

            if (candidate.Contains('@'))
            {
                if (NormalizeAddress(candidate) is { } normalized)
                    _addresses.Add(normalized);
            }
            else if (OrganizationState.NormalizedDomainOf("@" + candidate) is { } domain)
            {
                _domains.Add(domain);
            }
        }
    }

    public bool IsEmpty => _addresses.Count == 0 && _domains.Count == 0;

    public bool Matches(string? address)
    {
        if (IsEmpty || string.IsNullOrWhiteSpace(address))
            return false;

        var trimmed = address.Trim();
        if (_addresses.Count > 0 && NormalizeAddress(trimmed) is { } normalized && _addresses.Contains(normalized))
            return true;

        if (_domains.Count == 0)
            return false;

        var domain = OrganizationState.NormalizedDomainOf(trimmed);
        if (domain is null)
            return false;

        foreach (var candidate in _domains)
        {
            if (OrganizationState.MatchesDomain(domain, candidate))
                return true;
        }

        return false;
    }

    // Lower-cased local part plus the punycode domain, so an internationalized sender matches the server's ASCII entry.
    private static string? NormalizeAddress(string address)
    {
        var at = address.LastIndexOf('@');
        if (at <= 0)
            return null;

        var domain = OrganizationState.NormalizedDomainOf(address);
        return domain is null ? null : $"{address[..at].Trim().ToLowerInvariant()}@{domain}";
    }
}
