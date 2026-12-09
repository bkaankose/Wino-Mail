using System;
using System.Collections.Generic;
using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Mail.Search.Indexing;
using Wino.Mail.Search.Text;

namespace Wino.Mail.Search.Querying;

public sealed record ResolvedPerson(string Label, IReadOnlyList<long> AddressIds);

public interface IPersonResolver
{
    /// <param name="includeAddressWords">Also match the words of an address's local part, as after <c>from:</c>; a bare name matches display names only.</param>
    ResolvedPerson? Resolve(IReadOnlyList<string> words, bool includeAddressWords);
}

public sealed class PersonCondition
{
    public required IReadOnlyList<string> Words { get; init; }
    public required IReadOnlyList<long> AddressIds { get; init; }
}

/// <summary>A <c>from:</c>, <c>to:</c>, <c>cc:</c> or <c>bcc:</c> operator. Without addresses it matches the words in the people column.</summary>
public sealed class PartyCondition
{
    public required IReadOnlyList<PartyRole> Roles { get; init; }
    public required IReadOnlyList<string> Words { get; init; }
    public required IReadOnlyList<long> AddressIds { get; init; }
}

public sealed class ParsedQuery
{
    public string Text { get; init; } = "";
    public List<AdvancedSearchChip> Chips { get; } = new List<AdvancedSearchChip>();
    public List<string> TextTerms { get; } = new List<string>();
    public List<PersonCondition> People { get; } = new List<PersonCondition>();
    public List<PartyCondition> Parties { get; } = new List<PartyCondition>();
    public List<string> FileNameTerms { get; } = new List<string>();
    public bool RequireAttachments { get; set; }

    public bool IsEmpty => TextTerms.Count == 0 && People.Count == 0 && Parties.Count == 0 && FileNameTerms.Count == 0 && !RequireAttachments;
}

public enum QueryOperator
{
    None,
    From,
    To,
    Cc,
    Bcc,
    HasAttachment,
    FileName,
}

// The query is read without any word list: a run of words that names someone in the index's graph becomes a person,
// every other word is searched as text. That keeps it the same in every language. The only fixed syntax is Gmail's
// operators (from:, to:, cc:, bcc:, has:attachment, filename:), whose keys are the same in every language.
public sealed class QueryParser
{
    private const int MaxNameWords = 3;

    private sealed record Token(string Raw, string Norm, int Start, int Length, QueryOperator Operator = QueryOperator.None, string Value = "");

    public ParsedQuery Parse(string text, IPersonResolver? people)
    {
        var query = new ParsedQuery { Text = text ?? "" };
        var tokens = Tokenize(query.Text);
        var i = 0;
        while (i < tokens.Count)
        {
            var consumed = tokens[i].Operator != QueryOperator.None
                ? AddOperator(tokens[i], people, query)
                : TryPerson(tokens, i, people, query) ?? AddText(tokens, i, query);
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

            if (TryOperator(text, i) is { } op)
            {
                tokens.Add(op);
                i = op.Start + op.Length;
                continue;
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

    // key:value, key: value or key:"quoted value". An unknown key, an empty value or has: with anything but attachment stays text.
    private static Token? TryOperator(string text, int start)
    {
        var colon = -1;
        for (var k = start; k < text.Length && !char.IsWhiteSpace(text[k]); k++)
        {
            if (text[k] == ':')
            {
                colon = k;
                break;
            }
        }

        if (colon <= start)
        {
            return null;
        }

        var key = text.AsSpan(start, colon - start);
        var op = key.Equals("from", StringComparison.OrdinalIgnoreCase) ? QueryOperator.From
            : key.Equals("to", StringComparison.OrdinalIgnoreCase) ? QueryOperator.To
            : key.Equals("cc", StringComparison.OrdinalIgnoreCase) ? QueryOperator.Cc
            : key.Equals("bcc", StringComparison.OrdinalIgnoreCase) ? QueryOperator.Bcc
            : key.Equals("has", StringComparison.OrdinalIgnoreCase) ? QueryOperator.HasAttachment
            : key.Equals("filename", StringComparison.OrdinalIgnoreCase) ? QueryOperator.FileName
            : QueryOperator.None;
        if (op == QueryOperator.None)
        {
            return null;
        }

        string value;
        int end;
        var valueStart = colon + 1;
        while (valueStart < text.Length && char.IsWhiteSpace(text[valueStart]))
        {
            valueStart++;
        }

        if (valueStart >= text.Length)
        {
            return null;
        }

        var close = text[valueStart] == '"' ? text.IndexOf('"', valueStart + 1) : -1;
        if (close > valueStart)
        {
            value = text[(valueStart + 1)..close].Trim();
            end = close + 1;
        }
        else
        {
            end = valueStart;
            while (end < text.Length && !char.IsWhiteSpace(text[end]))
            {
                end++;
            }

            var valueEnd = end;
            while (valueEnd > valueStart && IsEdgePunctuation(text[valueEnd - 1]))
            {
                valueEnd--;
            }

            var first = valueStart;
            while (first < valueEnd && text[first] == '"')
            {
                first++;
            }

            value = text[first..valueEnd];
        }

        if (value.Length == 0 || SearchText.Words(SearchText.Normalize(value)).Count == 0)
        {
            return null;
        }

        if (op == QueryOperator.HasAttachment && !value.Equals("attachment", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var raw = text[start..end];
        return new Token(raw, SearchText.Normalize(raw), start, end - start, op, value);
    }

    private static int AddOperator(Token token, IPersonResolver? people, ParsedQuery query)
    {
        var culture = CultureInfo.CurrentCulture;
        var norm = SearchText.Normalize(token.Value);
        switch (token.Operator)
        {
            case QueryOperator.HasAttachment:
                query.RequireAttachments = true;
                query.Chips.Add(new AdvancedSearchChip(AdvancedSearchChipKind.HasAttachment, Translator.AdvancedSearch_Chip_HasAttachment, token.Value, token.Start, token.Length));
                return 1;
            case QueryOperator.FileName:
                query.FileNameTerms.Add(norm);
                query.Chips.Add(new AdvancedSearchChip(AdvancedSearchChipKind.FileName,
                    string.Format(culture, Translator.AdvancedSearch_Chip_FileName, token.Value), token.Value, token.Start, token.Length));
                return 1;
        }

        var (kind, format, roles) = token.Operator switch
        {
            QueryOperator.From => (AdvancedSearchChipKind.From, Translator.AdvancedSearch_Chip_From, (PartyRole[])[PartyRole.From, PartyRole.Sender]),
            QueryOperator.To => (AdvancedSearchChipKind.To, Translator.AdvancedSearch_Chip_To, (PartyRole[])[PartyRole.To]),
            QueryOperator.Cc => (AdvancedSearchChipKind.Cc, Translator.AdvancedSearch_Chip_Cc, (PartyRole[])[PartyRole.Cc]),
            _ => (AdvancedSearchChipKind.Bcc, Translator.AdvancedSearch_Chip_Bcc, (PartyRole[])[PartyRole.Bcc]),
        };

        var words = SearchText.Words(norm);
        var lookup = norm.Contains('@', StringComparison.Ordinal) && !norm.Contains(' ', StringComparison.Ordinal) ? new List<string> { norm } : words;
        var resolved = people?.Resolve(lookup, includeAddressWords: true);
        query.Parties.Add(new PartyCondition { Roles = roles, Words = words, AddressIds = resolved?.AddressIds ?? Array.Empty<long>() });

        var display = resolved?.Label is { Length: > 0 } label ? label : token.Value;
        query.Chips.Add(new AdvancedSearchChip(kind, string.Format(culture, format, display), token.Value, token.Start, token.Length));
        return 1;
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

        var run = 0;
        while (run < MaxNameWords && i + run < tokens.Count && tokens[i + run].Operator == QueryOperator.None)
        {
            run++;
        }

        for (var n = run; n >= 1; n--)
        {
            var words = Words(tokens, i, n);
            if (words[0].Length < 2 || IsNumber(words[0]))
            {
                continue;
            }

            if (people.Resolve(words, includeAddressWords: false) is { } resolved)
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
