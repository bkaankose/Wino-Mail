using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Wino.Mail.Search.Text;

namespace Wino.Mail.Search.Querying;

public sealed record ConceptRule(
    string Id,
    string Label,
    IReadOnlyList<string> Triggers,
    IReadOnlyList<string> Terms,
    IReadOnlyList<string> Entities,
    IReadOnlyList<string> Types,
    IReadOnlyList<string> AttachmentKinds,
    IReadOnlyList<string> Markers);

public sealed record AttachmentTypeRule(string Kind, string Label, IReadOnlyList<string> Words);

public enum DateUnit
{
    Day,
    Week,
    Month,
    Year,
}

public sealed record DatePhrase(IReadOnlyList<string> Words, DateUnit Unit, int Offset, bool Last, bool Ago, string Label);

/// <summary>The query words of every language, read from the embedded lexicon.json. All words are normalized with <see cref="SearchText.Normalize(string)"/>.</summary>
public sealed class QueryLexicon
{
    private QueryLexicon()
    {
    }

    public HashSet<string> StopWords { get; } = new(StringComparer.Ordinal);
    public List<IReadOnlyList<string>> FromWords { get; } = [];
    public List<IReadOnlyList<string>> ToWords { get; } = [];
    public List<IReadOnlyList<string>> CcWords { get; } = [];
    public List<string> FromSuffixes { get; } = [];
    public List<string> ToSuffixes { get; } = [];
    public List<AttachmentTypeRule> AttachmentTypes { get; } = [];
    public HashSet<string> HasAttachmentWords { get; } = new(StringComparer.Ordinal);
    public List<ConceptRule> Concepts { get; } = [];
    public List<DatePhrase> DatePhrases { get; } = [];
    public Dictionary<string, int> Months { get; } = new(StringComparer.Ordinal);
    public HashSet<string> AmbiguousMonths { get; } = new(StringComparer.Ordinal);
    public List<string> MonthSuffixes { get; } = [];

    private static readonly Lazy<QueryLexicon> s_default = new(() =>
    {
        using var stream = typeof(QueryLexicon).Assembly.GetManifestResourceStream("Wino.Mail.Search.lexicon.json")
            ?? throw new InvalidOperationException("The Advanced Search lexicon is missing from the assembly.");
        return Load(stream);
    });

    public static QueryLexicon Default => s_default.Value;

    public static QueryLexicon Load(Stream json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = document.RootElement;
        var lexicon = new QueryLexicon();

        foreach (var w in Strings(root, "stopWords"))
        {
            lexicon.StopWords.Add(w);
        }

        var roles = root.GetProperty("roles");
        foreach (var w in Strings(roles, "from"))
        {
            lexicon.FromWords.Add(SearchText.Words(w));
        }

        foreach (var w in Strings(roles, "to"))
        {
            lexicon.ToWords.Add(SearchText.Words(w));
        }

        foreach (var w in Strings(roles, "cc"))
        {
            lexicon.CcWords.Add(SearchText.Words(w));
        }

        var suffixes = root.GetProperty("nameSuffixes");
        lexicon.FromSuffixes.AddRange(Strings(suffixes, "from"));
        lexicon.ToSuffixes.AddRange(Strings(suffixes, "to"));
        lexicon.FromSuffixes.Sort((a, b) => b.Length.CompareTo(a.Length));
        lexicon.ToSuffixes.Sort((a, b) => b.Length.CompareTo(a.Length));

        foreach (var t in root.GetProperty("attachmentTypes").EnumerateArray())
        {
            lexicon.AttachmentTypes.Add(new AttachmentTypeRule(t.GetProperty("kind").GetString()!, t.GetProperty("label").GetString()!, Strings(t, "words")));
        }

        foreach (var w in Strings(root, "hasAttachment"))
        {
            lexicon.HasAttachmentWords.Add(w);
        }

        foreach (var c in root.GetProperty("concepts").EnumerateArray())
        {
            lexicon.Concepts.Add(new ConceptRule(
                c.GetProperty("id").GetString()!,
                c.GetProperty("label").GetString()!,
                Strings(c, "triggers"),
                Strings(c, "terms"),
                Strings(c, "entities"),
                Strings(c, "types"),
                Strings(c, "attachmentKinds"),
                Strings(c, "markers")));
        }

        var dates = root.GetProperty("dates");
        foreach (var p in dates.GetProperty("phrases").EnumerateArray())
        {
            lexicon.DatePhrases.Add(new DatePhrase(
                Strings(p, "words"),
                Enum.Parse<DateUnit>(p.GetProperty("unit").GetString()!, ignoreCase: true),
                p.TryGetProperty("offset", out var o) ? o.GetInt32() : 0,
                p.TryGetProperty("last", out var l) && l.GetBoolean(),
                p.TryGetProperty("ago", out var a) && a.GetBoolean(),
                p.GetProperty("label").GetString()!));
        }

        lexicon.DatePhrases.Sort((x, y) => y.Words.Count.CompareTo(x.Words.Count));

        var month = 1;
        foreach (var names in dates.GetProperty("months").EnumerateArray())
        {
            foreach (var n in names.EnumerateArray())
            {
                lexicon.Months[SearchText.Normalize(n.GetString())] = month;
            }

            month++;
        }

        foreach (var w in Strings(dates, "ambiguousMonths"))
        {
            lexicon.AmbiguousMonths.Add(w);
        }

        lexicon.MonthSuffixes.AddRange(Strings(dates, "monthSuffixes"));
        lexicon.MonthSuffixes.Sort((x, y) => y.Length.CompareTo(x.Length));
        return lexicon;
    }

    private static List<string> Strings(JsonElement element, string property)
    {
        var list = new List<string>();
        if (element.TryGetProperty(property, out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in array.EnumerateArray())
            {
                if (item.GetString() is { Length: > 0 } s)
                {
                    list.Add(SearchText.Normalize(s).Trim());
                }
            }
        }

        return list;
    }

    /// <summary>A pattern word ending in * matches words that start with it; otherwise the word must be equal.</summary>
    public static bool Matches(string pattern, string word)
        => pattern.EndsWith('*')
            ? word.Length >= pattern.Length - 1 && word.StartsWith(pattern.AsSpan(0, pattern.Length - 1), StringComparison.Ordinal)
            : string.Equals(pattern, word, StringComparison.Ordinal);
}
