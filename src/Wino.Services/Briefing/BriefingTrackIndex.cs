#nullable enable
using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Wino.Services.Briefing;

/// <summary>
/// The shortlist of earlier subjects for a new mail, ported from the Wino Brain Lab's <c>TrackIndex</c> (commit 816551e):
/// BM25 over rare words (document frequency over the earlier mails only), subject words, the same person or company, and
/// a 7-day half-life from the subject's last mail. Words are kept as 32-bit hashes, so the stored state holds no text.
/// Add a mail only after it was ranked, so the document frequency never counts the mail itself.
/// </summary>
internal sealed partial class BriefingTrackIndex
{
    public const double HalfLifeDays = 7;
    public const double PersonWeight = 1;
    public const double SubjectWeight = 1;
    public const double CompanyWeight = 1;
    public const int MaxSamePerson = 3;
    private const int MaxBodyChars = 4000;

    private readonly Dictionary<string, MailTokens> _mails = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SubjectAggregate> _subjects = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, int> _documentFrequency = [];
    private int _seen;
    private long _totalLength;

    public sealed record MailTokens(HashSet<uint> Subject, Dictionary<uint, int> Body, HashSet<string> People, DateTime TimeUtc);

    /// <param name="others">The other people of the mail: the sender of incoming mail, the recipients of outgoing mail.</param>
    public static MailTokens TokensOf(string subject, string text, IReadOnlyCollection<(string Name, string Address)> others, DateTime timeUtc)
    {
        var body = text.Length > MaxBodyChars ? text[..MaxBodyChars] : text;
        var normalizedSubject = NormalizeSubject(subject);
        var frequency = new Dictionary<uint, int>();

        // Sender names and the subject line count as text too: a carrier mail often names only the shop, which is in the shop mail's header.
        var header = string.Join(" ", others.Select(static person => person.Name).Append(normalizedSubject));
        foreach (var token in Tokens(body).Concat(Tokens(header)))
        {
            var hash = Hash(token);
            frequency[hash] = frequency.GetValueOrDefault(hash) + 1;
        }

        return new MailTokens(
            Tokens(normalizedSubject).Select(Hash).ToHashSet(),
            frequency,
            others.Select(static person => person.Address.Trim().ToLowerInvariant()).Where(static address => address.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase),
            timeUtc);
    }

    public static string SerializeBody(MailTokens tokens)
        => string.Join(' ', tokens.Body.Select(static pair => string.Create(CultureInfo.InvariantCulture, $"{pair.Key:x8}:{pair.Value}")));

    public static string SerializeSubject(MailTokens tokens)
        => string.Join(' ', tokens.Subject.Select(static hash => hash.ToString("x8", CultureInfo.InvariantCulture)));

    public static MailTokens Parse(string bodyTerms, string subjectTerms, IEnumerable<string> people, DateTime timeUtc)
    {
        var body = new Dictionary<uint, int>();
        foreach (var entry in bodyTerms.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = entry.IndexOf(':');
            if (colon > 0
                && uint.TryParse(entry.AsSpan(0, colon), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hash)
                && int.TryParse(entry.AsSpan(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
            {
                body[hash] = count;
            }
        }

        var subject = new HashSet<uint>();
        foreach (var entry in subjectTerms.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (uint.TryParse(entry, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hash))
                subject.Add(hash);
        }

        return new MailTokens(subject, body, people.Select(static address => address.Trim().ToLowerInvariant())
            .Where(static address => address.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase), timeUtc);
    }

    public void AddMail(string mailKey, MailTokens tokens)
    {
        if (!_mails.TryAdd(mailKey, tokens))
            return;

        foreach (var term in tokens.Body.Keys.Concat(tokens.Subject).Distinct())
            _documentFrequency[term] = _documentFrequency.GetValueOrDefault(term) + 1;

        _seen++;
        _totalLength += tokens.Body.Values.Sum();
    }

    public void Attach(string subjectId, string mailKey)
    {
        if (!_mails.TryGetValue(mailKey, out var tokens))
            return;

        if (!_subjects.TryGetValue(subjectId, out var aggregate))
            _subjects[subjectId] = aggregate = new SubjectAggregate();

        if (!aggregate.Mails.Add(mailKey))
            return;

        foreach (var (term, count) in tokens.Body)
            aggregate.Body[term] = aggregate.Body.GetValueOrDefault(term) + count;

        aggregate.Subject.UnionWith(tokens.Subject);
        aggregate.People.UnionWith(tokens.People);
        aggregate.Length += tokens.Body.Values.Sum();
        if (tokens.TimeUtc > aggregate.Last)
            aggregate.Last = tokens.TimeUtc;
    }

    public void Clear()
    {
        _mails.Clear();
        _subjects.Clear();
        _documentFrequency.Clear();
        _seen = 0;
        _totalLength = 0;
    }

    /// <summary>Earlier subjects ranked for this mail, the best first; subjects in <paramref name="exclude"/> are skipped.</summary>
    public List<(string SubjectId, double Score)> Rank(MailTokens mail, IReadOnlySet<string> exclude, int max, double minScore)
    {
        var count = Math.Max(1, _seen);
        var averageLength = _seen == 0 ? 1 : Math.Max(1, (double)_totalLength / _seen);
        double Idf(uint term)
        {
            var frequency = _documentFrequency.GetValueOrDefault(term);
            return Math.Log(1 + (count - frequency + 0.5) / (frequency + 0.5));
        }

        var terms = mail.Body.Keys.Concat(mail.Subject).Distinct().Select(term => (Term: term, Idf: Idf(term))).ToList();
        var domains = mail.People.Select(Company).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<(string Id, double Score, bool Person, DateTime Last)>();
        foreach (var (id, aggregate) in _subjects)
        {
            if (exclude.Contains(id) || aggregate.Mails.Count == 0)
                continue;

            var length = aggregate.Length / (double)aggregate.Mails.Count;
            double bm25 = 0, subjectScore = 0;
            foreach (var (term, idf) in terms)
            {
                if (aggregate.Body.TryGetValue(term, out var frequency))
                {
                    var capped = Math.Min(frequency, 6);
                    bm25 += idf * capped * 2.2 / (capped + 1.2 * (0.25 + 0.75 * length / averageLength));
                }

                if (aggregate.Subject.Contains(term) && mail.Subject.Contains(term))
                    subjectScore += idf;
            }

            var person = mail.People.Overlaps(aggregate.People) ? 1 : 0;
            var company = person == 0 && domains.Count > 0 && aggregate.People.Select(Company).Any(domain => domain is not null && domains.Contains(domain)) ? 1 : 0;
            var age = Math.Max(0, (mail.TimeUtc - aggregate.Last).TotalDays);
            var score = (bm25 + SubjectWeight * subjectScore + PersonWeight * person + CompanyWeight * company) * Math.Pow(0.5, age / HalfLifeDays);
            list.Add((id, score, person == 1 || company == 1, aggregate.Last));
        }

        // The same person or company (not free mail) always gets a place (the latest MaxSamePerson subjects); BM25 fills the rest.
        var same = list.Where(static entry => entry.Person).OrderByDescending(static entry => entry.Last).Take(MaxSamePerson).ToList();
        var rest = list.Where(entry => entry.Score > minScore && !same.Contains(entry)).OrderByDescending(static entry => entry.Score).Take(Math.Max(0, max - same.Count));
        return same.Concat(rest).OrderByDescending(static entry => entry.Score).Select(static entry => (entry.Id, entry.Score)).ToList();
    }

    private sealed class SubjectAggregate
    {
        public HashSet<string> Mails { get; } = new(StringComparer.Ordinal);
        public Dictionary<uint, int> Body { get; } = [];
        public HashSet<uint> Subject { get; } = [];
        public HashSet<string> People { get; } = new(StringComparer.OrdinalIgnoreCase);
        public long Length { get; set; }
        public DateTime Last { get; set; }
    }

    private static readonly FrozenSet<string> Stop = FrozenSet.Create(StringComparer.Ordinal,
        "the", "and", "for", "you", "your", "with", "this", "that", "from", "are", "was", "have", "has", "not", "but", "our", "will",
        "can", "all", "any", "please", "thanks", "thank", "regards", "dear", "hello", "http", "https", "www", "com", "html");

    private static readonly FrozenSet<string> FreeMailDomains = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "gmail.com", "googlemail.com", "outlook.com", "hotmail.com", "live.com", "msn.com", "yahoo.com", "ymail.com", "icloud.com",
        "me.com", "mac.com", "aol.com", "proton.me", "protonmail.com", "pm.me", "gmx.com", "gmx.de", "gmx.net", "web.de", "t-online.de",
        "wp.pl", "o2.pl", "onet.pl", "interia.pl", "mail.ru", "yandex.ru", "yandex.com", "bk.ru", "list.ru", "inbox.ru", "zoho.com",
        "fastmail.com", "tutanota.com", "hey.com", "qq.com", "163.com", "126.com", "naver.com", "free.fr", "orange.fr", "laposte.net",
        "libero.it", "virgilio.it", "seznam.cz", "yahoo.co.uk", "hotmail.co.uk", "outlook.de", "hotmail.de", "yahoo.de", "example.com");

    // The reserved example domains (RFC 2606) say nothing about a company.
    private static readonly FrozenSet<string> PlaceholderDomains = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "example.test", "example.com", "example.org", "example.net");

    /// <summary>The registrable domain (last two labels; three for co.uk-style names); null for free mail domains.</summary>
    public static string? Company(string address)
    {
        var at = address.LastIndexOf('@');
        if (at < 0)
            return null;

        var host = address[(at + 1)..].Trim().TrimEnd('>').ToLowerInvariant();
        var labels = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length < 2)
            return null;

        var take = labels.Length >= 3 && labels[^2] is "co" or "com" or "org" or "net" or "ac" or "gov" && labels[^1].Length == 2 ? 3 : 2;
        var domain = string.Join('.', labels[^Math.Min(take, labels.Length)..]);
        return FreeMailDomains.Contains(domain) || FreeMailDomains.Contains(host) || PlaceholderDomains.Contains(domain) ? null : domain;
    }

    public static string NormalizeSubject(string subject)
    {
        var text = subject.Trim().ToLowerInvariant();
        while (SubjectPrefix().Match(text) is { Success: true } match)
            text = text[match.Length..].TrimStart();

        return Whitespace().Replace(text, " ").Trim();
    }

    public static IEnumerable<string> Tokens(string text)
    {
        var builder = new StringBuilder();
        foreach (var character in (text + " ").ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(character);
                continue;
            }

            if (builder.Length is >= 3 and <= 30 && !Stop.Contains(builder.ToString()))
                yield return builder.ToString();

            builder.Clear();
        }
    }

    // FNV-1a over the UTF-16 code units: stable across runs and platforms, unlike string.GetHashCode.
    private static uint Hash(string token)
    {
        var hash = 2166136261u;
        foreach (var character in token)
        {
            hash ^= character;
            hash *= 16777619u;
        }

        return hash;
    }

    [GeneratedRegex(@"^(re|fw|fwd|aw|sv|wg|ynt|odp)\s*(\[\d+\])?\s*:", RegexOptions.CultureInvariant)]
    private static partial Regex SubjectPrefix();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
