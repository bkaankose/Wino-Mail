#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>Kinds of reader safety tips, strongest first.</summary>
public enum SenderSafetyTipKind
{
    None,
    Impersonation,
    Lookalike,
    Unverified,
    FirstContact
}

/// <summary>Signal keys sent with a report so admins see which tips fired; matches the API's signal pattern.</summary>
public static class SenderSafetySignals
{
    public const string Impersonation = "impersonation";
    public const string Lookalike = "lookalike";
    public const string Unverified = "unverified";
    public const string FirstContact = "first_contact";
    public const string External = "external";
    public const string Flagged = "flagged";
}

/// <summary>What the reader knows about an opened message when it decides on a safety tip.</summary>
public sealed record SenderSafetyInput(
    string? FromName,
    string? FromAddress,
    IReadOnlyCollection<string> OwnAddresses,
    IReadOnlyCollection<string> ColleagueNames,
    IReadOnlyCollection<string> KnownDomains,
    SenderAuthenticationResults Authentication,
    bool IsFirstContact);

/// <summary>The strongest tip, its text arguments, and every signal that fired.</summary>
public sealed record SenderSafetyResult(SenderSafetyTipKind Kind, string? Domain, string? ImitatedDomain, string? MatchedName, IReadOnlyList<string> Signals)
{
    public static readonly SenderSafetyResult Empty = new(SenderSafetyTipKind.None, null, null, null, Array.Empty<string>());
}

/// <summary>
/// Decides which safety tip the reader shows, on the device only. Pure: the caller gathers the inputs. Nothing here
/// moves, hides or blocks mail.
/// </summary>
public static class SenderSafetyCheck
{
    public static SenderSafetyResult Evaluate(OrganizationState state, SenderSafetyInput input)
    {
        if (!state.SafetyTips || string.IsNullOrWhiteSpace(input.FromAddress))
            return SenderSafetyResult.Empty;

        var address = input.FromAddress.Trim();
        if (input.OwnAddresses.Any(own => string.Equals(own?.Trim(), address, StringComparison.OrdinalIgnoreCase)))
            return SenderSafetyResult.Empty;

        var domain = OrganizationState.NormalizedDomainOf(address);
        var hasCompanyDomains = state.InternalDomains.Count > 0;
        var isExternal = hasCompanyDomains && state.IsExternalAddress(address, input.OwnAddresses);
        var signals = new List<string>(4);
        var kind = SenderSafetyTipKind.None;
        string? imitated = null;
        string? matchedName = null;

        if (isExternal)
            signals.Add(SenderSafetySignals.External);

        if (isExternal && !string.IsNullOrWhiteSpace(input.FromName))
        {
            matchedName = FindImpersonatedName(input.FromName, address, input.ColleagueNames.Concat(state.ProtectedNames), state);
            if (matchedName is not null)
            {
                signals.Add(SenderSafetySignals.Impersonation);
                kind = SenderSafetyTipKind.Impersonation;
            }
        }

        if (isExternal && domain is not null)
        {
            imitated = LookalikeDomains.FindImitated(domain, state.InternalDomains, input.KnownDomains);
            if (imitated is not null)
            {
                signals.Add(SenderSafetySignals.Lookalike);
                if (kind == SenderSafetyTipKind.None)
                    kind = SenderSafetyTipKind.Lookalike;
            }
        }

        if (input.Authentication.IsUnverified)
        {
            signals.Add(SenderSafetySignals.Unverified);
            if (kind == SenderSafetyTipKind.None)
                kind = SenderSafetyTipKind.Unverified;
        }

        if (isExternal && input.IsFirstContact)
        {
            signals.Add(SenderSafetySignals.FirstContact);
            if (kind == SenderSafetyTipKind.None)
                kind = SenderSafetyTipKind.FirstContact;
        }

        return new SenderSafetyResult(kind, domain ?? OrganizationState.DomainOf(address), imitated, matchedName, signals);
    }

    /// <summary>
    /// The colleague or protected name the display name claims, or an address on a company domain written into the
    /// display name ("Maya Patel &lt;maya@contoso.com&gt;" on an outside address). A name matches when all of its words
    /// appear in the display name, with look-alike letters folded, so "Dr. Maya Patel", "Maya Patel (CEO)" and a Cyrillic
    /// "Mаya" all match "Maya Patel".
    /// </summary>
    internal static string? FindImpersonatedName(string fromName, string fromAddress, IEnumerable<string> names, OrganizationState state)
    {
        foreach (var word in fromName.Split([' ', '<', '>', '"', '\'', '(', ')', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Contains('@')
                && !string.Equals(word.Trim('.'), fromAddress, StringComparison.OrdinalIgnoreCase)
                && OrganizationState.NormalizedDomainOf(word.Trim('.')) is { } claimedDomain
                && state.InternalDomains.Any(company => OrganizationState.MatchesDomain(claimedDomain, company)))
            {
                return word.Trim('.');
            }
        }

        var fromWords = new HashSet<string>(NameWords(fromName), StringComparer.Ordinal);
        if (fromWords.Count < 2)
            return null;

        foreach (var name in names)
        {
            var words = NameWords(name);
            if (words.Length >= 2 && words.All(fromWords.Contains))
                return name.Trim();
        }

        return null;
    }

    /// <summary>The words of a name in lower case, without accents or punctuation, with look-alike letters folded.</summary>
    private static string[] NameWords(string? name)
    {
        var key = NameKey(name);
        return key.Length == 0
            ? Array.Empty<string>()
            : key.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(LookalikeDomains.Skeleton).ToArray();
    }

    /// <summary>A name with case, accents and punctuation removed and its words sorted, so "Patel, Maya" equals "maya patel".</summary>
    public static string NameKey(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var decomposed = name.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category == UnicodeCategory.NonSpacingMark)
                continue;

            builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        }

        var words = builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2)
            return string.Empty;

        Array.Sort(words, StringComparer.Ordinal);
        return string.Join(' ', words);
    }
}
