using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Mail.Search.Text;

namespace Wino.Mail.Search.Querying;

public enum PersonRole
{
    Any,
    From,
    To,
}

public sealed record ResolvedPerson(string Label, IReadOnlyList<long> AddressIds);

/// <summary>Finds the addresses a typed name or address stands for, from the index's graph.</summary>
public interface IPersonResolver
{
    /// <param name="words">Normalized words of the name, or one address.</param>
    /// <param name="includeAddressWords">Also match the words of an address's local part (only after from/to).</param>
    ResolvedPerson? Resolve(IReadOnlyList<string> words, bool includeAddressWords);
}

public sealed class PersonCondition
{
    public required PersonRole Role { get; init; }
    public required IReadOnlyList<string> Words { get; init; }
    public required IReadOnlyList<long> AddressIds { get; init; }
}

public sealed class ParsedQuery
{
    public string Text { get; init; } = "";
    public List<AdvancedSearchChip> Chips { get; } = [];
    public List<string> TextTerms { get; } = [];
    public List<ConceptRule> Concepts { get; } = [];
    public List<string> AttachmentKinds { get; } = [];
    public bool HasAttachment { get; set; }
    public long? DateFrom { get; set; }
    public long? DateTo { get; set; }
    public List<PersonCondition> People { get; } = [];

    /// <summary>The words that named a concept, as typed: mail that holds the very word ranks above its synonyms.</summary>
    public List<string> BoostWords { get; } = [];

    public bool IsEmpty => TextTerms.Count == 0 && Concepts.Count == 0 && AttachmentKinds.Count == 0 && !HasAttachment && DateFrom is null && DateTo is null && People.Count == 0;
}

/// <summary>
/// Reads a query into people, dates, attachment types, concepts and words. Every recognized part becomes a chip that
/// points at the text it came from. Nothing here touches the index except through <see cref="IPersonResolver"/>.
/// </summary>
public sealed class QueryParser(QueryLexicon lexicon)
{
    private const int MaxNameWords = 3;

    private sealed record Token(string Raw, string Norm, int Start, int Length);

    public ParsedQuery Parse(string text, IPersonResolver? people, DateTimeOffset now)
    {
        var query = new ParsedQuery { Text = text ?? "" };
        var tokens = Tokenize(query.Text);
        var i = 0;
        while (i < tokens.Count)
        {
            var consumed = TryDate(tokens, i, now, query)
                ?? TryRoleSyntax(tokens, i, people, query)
                ?? TryRole(tokens, i, people, query)
                ?? TrySuffixedName(tokens, i, people, query)
                ?? TryAttachment(tokens, i, query)
                ?? TryConcept(tokens, i, query)
                ?? TryStopWord(tokens, i)
                ?? TryBareName(tokens, i, people, query)
                ?? AddText(tokens, i, query);
            i += Math.Max(1, consumed);
        }

        return query;
    }

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && (char.IsWhiteSpace(text[i]) || IsEdgePunctuation(text[i])))
            {
                i++;
            }

            var start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            var end = i;
            while (end > start && IsEdgePunctuation(text[end - 1]))
            {
                end--;
            }

            if (end > start)
            {
                var raw = text[start..end];
                tokens.Add(new Token(raw, SearchText.Normalize(raw), start, end - start));
            }
        }

        return tokens;
    }

    private static bool IsEdgePunctuation(char c) => c is ',' or '.' or ';' or '!' or '?' or '"' or '(' or ')' or '[' or ']' or '“' or '”' or '‘' or '’' or '«' or '»';

    private static void Chip(ParsedQuery query, AdvancedSearchChipKind kind, string label, string value, List<Token> tokens, int first, int count)
    {
        var start = tokens[first].Start;
        var last = tokens[first + count - 1];
        var end = last.Start + last.Length;

        // "hotel booking", "package shipped": one chip for neighbouring words of the same meaning.
        if (query.Chips.Count > 0 && first > 0 && query.Chips[^1] is { } previous && previous.Kind == kind && previous.Value == value
            && previous.Start + previous.Length == tokens[first - 1].Start + tokens[first - 1].Length)
        {
            query.Chips[^1] = previous with { Length = end - previous.Start };
            return;
        }

        query.Chips.Add(new AdvancedSearchChip(kind, label, value, start, end - start));
    }

    // ---- dates -------------------------------------------------------------------------

    private int? TryDate(List<Token> tokens, int i, DateTimeOffset now, ParsedQuery query)
    {
        foreach (var phrase in lexicon.DatePhrases)
        {
            if (i + phrase.Words.Count > tokens.Count)
            {
                continue;
            }

            var number = 0;
            var match = true;
            for (var w = 0; w < phrase.Words.Count && match; w++)
            {
                var word = tokens[i + w].Norm;
                if (phrase.Words[w] == "#")
                {
                    match = int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number is > 0 and <= 3650;
                }
                else
                {
                    match = phrase.Words[w] == word;
                }
            }

            if (!match)
            {
                continue;
            }

            var (from, to) = PhraseRange(phrase, number, now);
            SetDate(query, from, to);
            var label = phrase.Label.Replace("#", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            Chip(query, AdvancedSearchChipKind.Date, label, $"{from:yyyy-MM-dd}..{to:yyyy-MM-dd}", tokens, i, phrase.Words.Count);
            return phrase.Words.Count;
        }

        // "in may 2025", "march", "martta", "ekim 2024", "2024".
        var lead = tokens[i].Norm == "in" && i + 1 < tokens.Count ? 1 : 0;
        var monthToken = tokens[i + lead].Norm;
        if (MonthOf(monthToken) is { } month)
        {
            var hasYear = i + lead + 1 < tokens.Count && Year(tokens[i + lead + 1].Norm) is not null;
            if (lexicon.AmbiguousMonths.Contains(monthToken) && lead == 0 && !hasYear)
            {
                return null;
            }

            int year;
            if (hasYear)
            {
                year = Year(tokens[i + lead + 1].Norm)!.Value;
            }
            else
            {
                year = now.Year;
                if (month > now.Month)
                {
                    year--;
                }
            }

            var from = new DateTimeOffset(year, month, 1, 0, 0, 0, now.Offset);
            var to = from.AddMonths(1);
            SetDate(query, from, to);
            var count = lead + 1 + (hasYear ? 1 : 0);
            Chip(query, AdvancedSearchChipKind.Date, from.ToString("MMMM yyyy", CultureInfo.InvariantCulture), $"{from:yyyy-MM-dd}..{to:yyyy-MM-dd}", tokens, i, count);
            return count;
        }

        if (lead == 0 && Year(tokens[i].Norm) is { } y)
        {
            var from = new DateTimeOffset(y, 1, 1, 0, 0, 0, now.Offset);
            var to = from.AddYears(1);
            SetDate(query, from, to);
            Chip(query, AdvancedSearchChipKind.Date, y.ToString(CultureInfo.InvariantCulture), $"{from:yyyy-MM-dd}..{to:yyyy-MM-dd}", tokens, i, 1);
            return 1;
        }

        return null;
    }

    private int? MonthOf(string word)
    {
        if (lexicon.Months.TryGetValue(word, out var month))
        {
            return month;
        }

        foreach (var suffix in lexicon.MonthSuffixes)
        {
            if (word.Length > suffix.Length + 2 && word.EndsWith(suffix, StringComparison.Ordinal)
                && lexicon.Months.TryGetValue(word[..^suffix.Length], out month) && word[..^suffix.Length].Length >= 3)
            {
                return month;
            }
        }

        return null;
    }

    private static int? Year(string word)
        => word.Length == 4 && int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y is >= 1990 and <= 2100 ? y : null;

    private static void SetDate(ParsedQuery query, DateTimeOffset from, DateTimeOffset to)
    {
        var f = from.ToUnixTimeSeconds();
        var t = to.ToUnixTimeSeconds();
        query.DateFrom = query.DateFrom is { } existingFrom ? Math.Max(existingFrom, f) : f;
        query.DateTo = query.DateTo is { } existingTo ? Math.Min(existingTo, t) : t;
    }

    private static (DateTimeOffset From, DateTimeOffset To) PhraseRange(DatePhrase phrase, int number, DateTimeOffset now)
    {
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
        if (phrase.Last)
        {
            var from = phrase.Unit switch
            {
                DateUnit.Day => today.AddDays(-(number - 1)),
                DateUnit.Week => today.AddDays(-7 * number),
                DateUnit.Month => today.AddMonths(-number),
                _ => today.AddYears(-number),
            };
            return (from, today.AddDays(1));
        }

        if (phrase.Ago)
        {
            var day = phrase.Unit switch
            {
                DateUnit.Week => today.AddDays(-7 * number),
                DateUnit.Month => today.AddMonths(-number),
                DateUnit.Year => today.AddYears(-number),
                _ => today.AddDays(-number),
            };
            return (day, day.AddDays(1));
        }

        switch (phrase.Unit)
        {
            case DateUnit.Day:
                {
                    var day = today.AddDays(phrase.Offset);
                    return (day, day.AddDays(1));
                }

            case DateUnit.Week:
                {
                    var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7)).AddDays(7 * phrase.Offset);
                    return (monday, monday.AddDays(7));
                }

            case DateUnit.Month:
                {
                    var first = new DateTimeOffset(today.Year, today.Month, 1, 0, 0, 0, today.Offset).AddMonths(phrase.Offset);
                    return (first, first.AddMonths(1));
                }

            default:
                {
                    var first = new DateTimeOffset(today.Year, 1, 1, 0, 0, 0, today.Offset).AddYears(phrase.Offset);
                    return (first, first.AddYears(1));
                }
        }
    }

    // ---- people ------------------------------------------------------------------------

    private int? TryRoleSyntax(List<Token> tokens, int i, IPersonResolver? people, ParsedQuery query)
    {
        var norm = tokens[i].Norm;
        var colon = norm.IndexOf(':');
        if (colon <= 0 || colon == norm.Length - 1)
        {
            return null;
        }

        var key = norm[..colon];
        PersonRole? role = key switch
        {
            "from" or "kimden" => PersonRole.From,
            "to" or "kime" or "cc" => PersonRole.To,
            _ => null,
        };
        if (role is null)
        {
            return null;
        }

        var value = norm[(colon + 1)..];
        AddPerson(query, role.Value, [value], people, includeAddressWords: true, tokens, i, 1, tokens[i].Raw[(colon + 1)..]);
        return 1;
    }

    private int? TryRole(List<Token> tokens, int i, IPersonResolver? people, ParsedQuery query)
    {
        var role = MatchRole(tokens, i, out var roleWords);
        if (role is null || i + roleWords >= tokens.Count)
        {
            return null;
        }

        var nameStart = i + roleWords;
        if (IsKeyword(tokens[nameStart].Norm))
        {
            return null;
        }

        for (var n = Math.Min(MaxNameWords, tokens.Count - nameStart); n >= 1; n--)
        {
            var words = Words(tokens, nameStart, n);
            if (n > 1 && HasKeyword(words))
            {
                continue;
            }

            // "flight to istanbul": a role word counts only before someone the index knows, or an address.
            var resolved = people?.Resolve(words, includeAddressWords: true);
            if (resolved is not null || (n == 1 && words[0].Contains('@', StringComparison.Ordinal)))
            {
                AddPerson(query, role.Value, words, people, true, tokens, i, roleWords + n, Raw(tokens, nameStart, n), resolved);
                return roleWords + n;
            }
        }

        return null;
    }

    private PersonRole? MatchRole(List<Token> tokens, int i, out int length)
    {
        foreach (var (list, role) in new[] { (lexicon.FromWords, PersonRole.From), (lexicon.ToWords, PersonRole.To), (lexicon.CcWords, PersonRole.To) })
        {
            foreach (var words in list)
            {
                if (i + words.Count > tokens.Count)
                {
                    continue;
                }

                var match = true;
                for (var w = 0; w < words.Count && match; w++)
                {
                    match = tokens[i + w].Norm == words[w];
                }

                if (match)
                {
                    length = words.Count;
                    return role;
                }
            }
        }

        length = 0;
        return null;
    }

    // Burak'tan (from Burak), Ayşe'ye (to Ayşe); without the apostrophe only for a name the index knows.
    private int? TrySuffixedName(List<Token> tokens, int i, IPersonResolver? people, ParsedQuery query)
    {
        var norm = tokens[i].Norm;
        var apostrophe = norm.IndexOfAny(['\'', '’', '`']);
        if (apostrophe > 0)
        {
            var stem = norm[..apostrophe];
            var suffix = norm[(apostrophe + 1)..];
            var role = lexicon.FromSuffixes.Contains(suffix) ? PersonRole.From : lexicon.ToSuffixes.Contains(suffix) ? PersonRole.To : (PersonRole?)null;
            if (role is not null && stem.Length >= 2)
            {
                AddPerson(query, role.Value, [stem], people, false, tokens, i, 1, tokens[i].Raw[..apostrophe]);
                return 1;
            }

            return null;
        }

        if (people is null || norm.Length < 5)
        {
            return null;
        }

        foreach (var (suffixes, role) in new[] { (lexicon.FromSuffixes, PersonRole.From), (lexicon.ToSuffixes, PersonRole.To) })
        {
            foreach (var suffix in suffixes)
            {
                if (suffix.Length < 2 || !norm.EndsWith(suffix, StringComparison.Ordinal) || norm.Length - suffix.Length < 3)
                {
                    continue;
                }

                var stem = norm[..^suffix.Length];
                if (IsKeyword(stem) || IsKeyword(norm))
                {
                    continue;
                }

                if (people.Resolve([stem], includeAddressWords: false) is { } resolved)
                {
                    AddPerson(query, role, [stem], people, false, tokens, i, 1, tokens[i].Raw[..stem.Length], resolved);
                    return 1;
                }
            }
        }

        return null;
    }

    private int? TryBareName(List<Token> tokens, int i, IPersonResolver? people, ParsedQuery query)
    {
        if (people is null)
        {
            return null;
        }

        if (tokens[i].Norm.Contains('@', StringComparison.Ordinal))
        {
            var resolved = people.Resolve([tokens[i].Norm], includeAddressWords: true);
            AddPerson(query, PersonRole.Any, [tokens[i].Norm], people, true, tokens, i, 1, tokens[i].Raw, resolved);
            return 1;
        }

        for (var n = Math.Min(MaxNameWords, tokens.Count - i); n >= 1; n--)
        {
            var words = Words(tokens, i, n);
            if (HasKeyword(words) || words[0].Length < 2 || IsNumber(words[0]))
            {
                continue;
            }

            if (people.Resolve(words, includeAddressWords: false) is { } resolved)
            {
                AddPerson(query, PersonRole.Any, words, people, false, tokens, i, n, Raw(tokens, i, n), resolved);
                return n;
            }
        }

        return null;
    }

    private static void AddPerson(ParsedQuery query, PersonRole role, IReadOnlyList<string> words, IPersonResolver? people, bool includeAddressWords,
        List<Token> tokens, int first, int count, string typed, ResolvedPerson? resolved = null)
    {
        resolved ??= people?.Resolve(words, includeAddressWords);
        var label = resolved?.Label is { Length: > 0 } l ? l
            : typed.Contains('@') ? typed
            : CultureInfo.CurrentCulture.TextInfo.ToTitleCase(typed);
        var kind = role switch
        {
            PersonRole.From => AdvancedSearchChipKind.From,
            PersonRole.To => AdvancedSearchChipKind.To,
            _ => AdvancedSearchChipKind.Person,
        };
        query.People.Add(new PersonCondition { Role = role, Words = words, AddressIds = resolved?.AddressIds ?? [] });
        Chip(query, kind, label, string.Join(' ', words), tokens, first, count);
    }

    // ---- attachments, concepts, words ----------------------------------------------------

    private int? TryAttachment(List<Token> tokens, int i, ParsedQuery query)
    {
        var norm = tokens[i].Norm;
        if (i + 1 < tokens.Count)
        {
            var two = norm + " " + tokens[i + 1].Norm;
            foreach (var rule in lexicon.AttachmentTypes)
            {
                if (rule.Words.Contains(two))
                {
                    AddAttachmentType(query, rule, tokens, i, 2);
                    return 2;
                }
            }
        }

        foreach (var rule in lexicon.AttachmentTypes)
        {
            if (rule.Words.Contains(norm))
            {
                AddAttachmentType(query, rule, tokens, i, 1);
                return 1;
            }
        }

        if (lexicon.HasAttachmentWords.Contains(norm))
        {
            if (!query.HasAttachment)
            {
                query.HasAttachment = true;
                Chip(query, AdvancedSearchChipKind.HasAttachment, "Has attachment", "attachment", tokens, i, 1);
            }
            else
            {
                Chip(query, AdvancedSearchChipKind.HasAttachment, "Has attachment", "attachment", tokens, i, 1);
            }

            return 1;
        }

        return null;
    }

    private static void AddAttachmentType(ParsedQuery query, AttachmentTypeRule rule, List<Token> tokens, int i, int count)
    {
        if (!query.AttachmentKinds.Contains(rule.Kind))
        {
            query.AttachmentKinds.Add(rule.Kind);
        }

        Chip(query, AdvancedSearchChipKind.AttachmentType, rule.Label, rule.Kind, tokens, i, count);
    }

    private int? TryConcept(List<Token> tokens, int i, ParsedQuery query)
    {
        var norm = tokens[i].Norm;
        foreach (var concept in lexicon.Concepts)
        {
            foreach (var trigger in concept.Triggers)
            {
                if (QueryLexicon.Matches(trigger, norm))
                {
                    if (!query.Concepts.Contains(concept))
                    {
                        query.Concepts.Add(concept);
                    }

                    query.BoostWords.Add(norm);

                    Chip(query, AdvancedSearchChipKind.Concept, concept.Label, concept.Id, tokens, i, 1);
                    return 1;
                }
            }
        }

        return null;
    }

    private int? TryStopWord(List<Token> tokens, int i) => lexicon.StopWords.Contains(tokens[i].Norm) ? 1 : null;

    private static int AddText(List<Token> tokens, int i, ParsedQuery query)
    {
        var norm = tokens[i].Norm;
        var hasWord = false;
        foreach (var c in norm)
        {
            hasWord |= SearchText.IsWordChar(c);
        }

        if (hasWord)
        {
            query.TextTerms.Add(norm);
            Chip(query, AdvancedSearchChipKind.Text, tokens[i].Raw, norm, tokens, i, 1);
        }

        return 1;
    }

    private bool IsKeyword(string word)
    {
        if (lexicon.StopWords.Contains(word) || lexicon.HasAttachmentWords.Contains(word) || lexicon.Months.ContainsKey(word))
        {
            return true;
        }

        foreach (var rule in lexicon.AttachmentTypes)
        {
            if (rule.Words.Contains(word))
            {
                return true;
            }
        }

        foreach (var concept in lexicon.Concepts)
        {
            foreach (var trigger in concept.Triggers)
            {
                if (QueryLexicon.Matches(trigger, word))
                {
                    return true;
                }
            }
        }

        foreach (var phrase in lexicon.DatePhrases)
        {
            if (phrase.Words[0] == word)
            {
                return true;
            }
        }

        return MatchRoleWord(word);
    }

    private bool MatchRoleWord(string word)
    {
        foreach (var list in new[] { lexicon.FromWords, lexicon.ToWords, lexicon.CcWords })
        {
            foreach (var words in list)
            {
                if (words.Count == 1 && words[0] == word)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool HasKeyword(IReadOnlyList<string> words)
    {
        foreach (var w in words)
        {
            if (IsKeyword(w) || Year(w) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNumber(string word)
    {
        foreach (var c in word)
        {
            if (!char.IsDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static List<string> Words(List<Token> tokens, int start, int count)
    {
        var words = new List<string>(count);
        for (var k = 0; k < count; k++)
        {
            words.Add(tokens[start + k].Norm);
        }

        return words;
    }

    private static string Raw(List<Token> tokens, int start, int count)
    {
        var parts = new string[count];
        for (var k = 0; k < count; k++)
        {
            parts[k] = tokens[start + k].Raw;
        }

        return string.Join(' ', parts);
    }
}
