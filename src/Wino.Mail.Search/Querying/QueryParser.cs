using System;
using System.Collections.Generic;
using System.Globalization;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Mail.Search.Text;

namespace Wino.Mail.Search.Querying;

public sealed record ResolvedPerson(string Label, IReadOnlyList<long> AddressIds);

public interface IPersonResolver
{
    ResolvedPerson? Resolve(IReadOnlyList<string> words);
}

public sealed class PersonCondition
{
    public required IReadOnlyList<string> Words { get; init; }
    public required IReadOnlyList<long> AddressIds { get; init; }
}

public sealed class ParsedQuery
{
    public string Text { get; init; } = "";
    public List<AdvancedSearchChip> Chips { get; } = new List<AdvancedSearchChip>();
    public List<string> TextTerms { get; } = new List<string>();
    public List<PersonCondition> People { get; } = new List<PersonCondition>();

    public bool IsEmpty => TextTerms.Count == 0 && People.Count == 0;
}

// The query is read without any word list: a run of words that names someone in the index's graph becomes a person,
// every other word is searched as text. That keeps it the same in every language.
public sealed class QueryParser
{
    private const int MaxNameWords = 3;

    private sealed record Token(string Raw, string Norm, int Start, int Length);

    public ParsedQuery Parse(string text, IPersonResolver? people)
    {
        var query = new ParsedQuery { Text = text ?? "" };
        var tokens = Tokenize(query.Text);
        var i = 0;
        while (i < tokens.Count)
        {
            var consumed = TryPerson(tokens, i, people, query) ?? AddText(tokens, i, query);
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
        query.Chips.Add(new AdvancedSearchChip(kind, label, value, start, last.Start + last.Length - start));
    }

    private static int? TryPerson(List<Token> tokens, int i, IPersonResolver? people, ParsedQuery query)
    {
        if (people is null)
        {
            return null;
        }

        for (var n = Math.Min(MaxNameWords, tokens.Count - i); n >= 1; n--)
        {
            var words = Words(tokens, i, n);
            if (words[0].Length < 2 || IsNumber(words[0]))
            {
                continue;
            }

            if (people.Resolve(words) is { } resolved)
            {
                var typed = Raw(tokens, i, n);
                var label = resolved.Label is { Length: > 0 } l ? l
                    : typed.Contains('@', StringComparison.Ordinal) ? typed
                    : CultureInfo.CurrentCulture.TextInfo.ToTitleCase(typed);
                query.People.Add(new PersonCondition { Words = words, AddressIds = resolved.AddressIds });
                Chip(query, AdvancedSearchChipKind.Person, label, string.Join(' ', words), tokens, i, n);
                return n;
            }
        }

        return null;
    }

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
