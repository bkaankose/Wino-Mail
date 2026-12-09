using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Wino.Mail.Search.Indexing;
using Wino.Mail.Search.Storage;
using Wino.Mail.Search.Text;

namespace Wino.Mail.Search.Querying;

public sealed record SearchCandidate(long DocId, Guid AccountId, Guid FileId, long Date, long ThreadId, double Score);

/// <summary>Runs a parsed query against one read connection of the index and ranks the matches.</summary>
public sealed class IndexSearcher(SqliteDb db) : IPersonResolver
{
    public const int MaxCandidates = 5000;
    private const int MaxAddressesPerPerson = 400;

    // bm25 column weights: subject, people, body, attachments, entities.
    private const string Bm25 = "bm25(doc_fts, 10.0, 4.0, 1.0, 6.0, 6.0)";

    private static readonly TimeSpan RecencyHalfLife = TimeSpan.FromDays(180);

    public List<SearchCandidate> Search(ParsedQuery query, DateTimeOffset now)
    {
        var result = Run(query, query.TextTerms, now);
        if (result.Count == 0 && query.TextTerms.Exists(t => t.Length >= 6))
        {
            // Turkish and English endings: "faturalarım", "invoices" find "fatura", "invoice" when nothing matched as typed.
            var stems = query.TextTerms.Select(t => t.Length >= 6 ? t[..Math.Max(4, t.Length - 3)] : t).ToList();
            result = Run(query, stems, now);
        }

        return result;
    }

    private List<SearchCandidate> Run(ParsedQuery query, IReadOnlyList<string> textTerms, DateTimeOffset now)
    {
        var match = BuildMatch(query, textTerms);
        var args = new List<object?>();
        var sql = new StringBuilder("SELECT d.id, d.account_id, d.file_id, d.date, d.thread_id, ");
        sql.Append(match is null ? "0.0" : "f.r");

        var anyPeople = query.People.Where(p => p.Role == PersonRole.Any && p.AddressIds.Count > 0).ToList();
        foreach (var person in anyPeople)
        {
            sql.Append(", (SELECT MIN(p.role) FROM doc_party p WHERE p.doc_id = d.id AND p.address_id IN (").Append(IdList(person.AddressIds)).Append("))");
        }

        var boost = query.BoostWords.Count > 0 ? string.Join(" OR ", query.BoostWords.SelectMany(SearchText.Words).Select(Term)) : null;
        if (boost is not null)
        {
            sql.Append(", d.id IN (SELECT rowid FROM doc_fts WHERE doc_fts MATCH ?)");
            args.Add(boost);
        }

        sql.Append(" FROM doc d");
        if (match is not null)
        {
            sql.Append(" INNER JOIN (SELECT rowid AS rid, ").Append(Bm25).Append(" AS r FROM doc_fts WHERE doc_fts MATCH ?) f ON f.rid = d.id");
            args.Add(match);
        }

        sql.Append(" WHERE 1 = 1");
        if (query.DateFrom is { } from)
        {
            sql.Append(" AND d.date >= ?");
            args.Add(from);
        }

        if (query.DateTo is { } to)
        {
            sql.Append(" AND d.date < ?");
            args.Add(to);
        }

        if (query.HasAttachment)
        {
            sql.Append(" AND d.attachments > 0");
        }

        foreach (var person in query.People)
        {
            AppendPerson(sql, args, person);
        }

        sql.Append(match is null ? " ORDER BY d.date DESC" : " ORDER BY f.r");
        sql.Append(" LIMIT ").Append(MaxCandidates.ToString(CultureInfo.InvariantCulture));

        var rows = new List<(long Id, Guid Account, Guid File, long Date, long Thread, double Bm25, int Tier, bool Boosted)>();
        using (var s = db.PrepareOnce(sql.ToString()))
        {
            s.Bind([.. args]);
            while (s.Step())
            {
                var tier = 0;
                for (var k = 0; k < anyPeople.Count; k++)
                {
                    var column = 6 + k;
                    if (s.IsNull(column))
                    {
                        continue;
                    }

                    var role = (PartyRole)s.Long(column);
                    tier += role is PartyRole.From or PartyRole.Sender ? 2 : 1;
                }

                var boosted = boost is not null && s.Long(6 + anyPeople.Count) != 0;
                rows.Add((s.Long(0), s.GuidValue(1), s.GuidValue(2), s.Long(3), s.Long(4), s.Double(5), tier, boosted));
            }
        }

        if (rows.Count == 0)
        {
            return [];
        }

        var best = rows.Min(r => r.Bm25);
        var nowSeconds = now.ToUnixTimeSeconds();
        var ranked = new List<SearchCandidate>(rows.Count);
        foreach (var r in rows)
        {
            var text = best < 0 ? r.Bm25 / best : 0;
            var ageDays = Math.Max(0, nowSeconds - r.Date) / 86400.0;
            var recency = Math.Pow(0.5, ageDays / RecencyHalfLife.TotalDays);
            var score = 3.0 * r.Tier + 2.0 * text + 0.5 * recency + (r.Boosted ? 1.0 : 0.0);
            ranked.Add(new SearchCandidate(r.Id, r.Account, r.File, r.Date, r.Thread, score));
        }

        ranked.Sort((a, b) =>
        {
            var c = b.Score.CompareTo(a.Score);
            return c != 0 ? c : b.Date.CompareTo(a.Date);
        });
        return ranked;
    }

    private static void AppendPerson(StringBuilder sql, List<object?> args, PersonCondition person)
    {
        var roles = person.Role switch
        {
            PersonRole.From => "0, 1",
            PersonRole.To => "3, 4, 5",
            _ => "0, 1, 2, 3, 4, 5",
        };

        if (person.AddressIds.Count > 0)
        {
            sql.Append(" AND (EXISTS (SELECT 1 FROM doc_party p WHERE p.doc_id = d.id AND p.role IN (").Append(roles)
               .Append(") AND p.address_id IN (").Append(IdList(person.AddressIds)).Append("))");
            if (person.Role == PersonRole.Any)
            {
                // A name the index knows also finds mail that only mentions it.
                sql.Append(" OR d.id IN (SELECT rowid FROM doc_fts WHERE doc_fts MATCH ?)");
                args.Add(AllWords(person.Words));
            }

            sql.Append(')');
            return;
        }

        // Nobody by that name is in the graph: fall back to the words, in the people column for from/to.
        sql.Append(" AND d.id IN (SELECT rowid FROM doc_fts WHERE doc_fts MATCH ?)");
        args.Add(person.Role == PersonRole.Any ? AllWords(person.Words) : "people : (" + AllWords(person.Words) + ")");
    }

    private static string IdList(IReadOnlyList<long> ids)
        => string.Join(',', ids.Take(MaxAddressesPerPerson).Select(i => i.ToString(CultureInfo.InvariantCulture)));

    private static string AllWords(IReadOnlyList<string> words)
    {
        var parts = new List<string>();
        foreach (var w in words)
        {
            foreach (var word in SearchText.Words(w))
            {
                parts.Add(Term(word));
            }
        }

        return parts.Count == 0 ? "\"\"" : string.Join(" AND ", parts);
    }

    private static string Term(string word) => SearchText.Quote(word) + (word.Length >= 3 ? "*" : "");

    // Text, concepts and attachment types become one FTS5 expression: every part must match (AND); a concept matches
    // any of its words in subject, body and file names, or its marker words for reference numbers and schema.org types.
    public static string? BuildMatch(ParsedQuery query, IReadOnlyList<string> textTerms)
    {
        var parts = new List<string>();
        foreach (var term in textTerms)
        {
            var words = SearchText.Words(term);
            if (words.Count == 0)
            {
                continue;
            }

            parts.Add(words.Count == 1 ? Term(words[0]) : SearchText.Quote(string.Join(' ', words)) + "*");
        }

        foreach (var concept in query.Concepts)
        {
            var alternatives = new List<string>();
            var terms = new List<string>();
            foreach (var t in concept.Terms)
            {
                var prefix = t.EndsWith('*');
                var words = SearchText.Words(prefix ? t[..^1] : t);
                if (words.Count == 0)
                {
                    continue;
                }

                terms.Add(SearchText.Quote(string.Join(' ', words)) + (prefix ? "*" : ""));
            }

            if (terms.Count > 0)
            {
                alternatives.Add("{subject body attachments} : (" + string.Join(" OR ", terms) + ")");
            }

            var markers = new List<string>();
            markers.AddRange(concept.Entities.Select(e => SearchText.Quote(DocumentBuilder.EntityToken(e))));
            markers.AddRange(concept.Types.Select(t => SearchText.Quote(DocumentBuilder.TypeToken(t))));
            markers.AddRange(concept.Markers.Select(SearchText.Quote));
            if (markers.Count > 0)
            {
                alternatives.Add("entities : (" + string.Join(" OR ", markers) + ")");
            }

            if (concept.AttachmentKinds.Count > 0)
            {
                alternatives.Add("attachments : (" + string.Join(" OR ", concept.AttachmentKinds.Select(k => SearchText.Quote(AttachmentKinds.Token(k)))) + ")");
            }

            if (alternatives.Count > 0)
            {
                parts.Add("(" + string.Join(" OR ", alternatives) + ")");
            }
        }

        foreach (var kind in query.AttachmentKinds)
        {
            parts.Add("attachments : " + SearchText.Quote(AttachmentKinds.Token(kind)));
        }

        return parts.Count == 0 ? null : string.Join(" AND ", parts);
    }

    // ---- people ------------------------------------------------------------------------

    public ResolvedPerson? Resolve(IReadOnlyList<string> words, bool includeAddressWords)
    {
        if (words.Count == 0)
        {
            return null;
        }

        HashSet<long>? matched = null;
        if (words.Count == 1 && words[0].Contains('@', StringComparison.Ordinal))
        {
            var id = db.ScalarLong("SELECT id FROM address WHERE address = ?", words[0]);
            if (id == 0)
            {
                return null;
            }

            matched = [id];
        }
        else
        {
            foreach (var word in words)
            {
                var ids = AddressesForWord(word, includeAddressWords);
                if (ids.Count == 0)
                {
                    return null;
                }

                if (matched is null)
                {
                    matched = ids;
                }
                else
                {
                    matched.IntersectWith(ids);
                }

                if (matched.Count == 0)
                {
                    return null;
                }
            }
        }

        if (matched is null || matched.Count == 0)
        {
            return null;
        }

        // One person, every address: addresses that were ever shown with the same full name (two words or more)
        // belong to the same person ("Burak Kaan Köse" at outlook.com and at gmail.com).
        var expanded = new HashSet<long>(matched);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in matched.Take(MaxAddressesPerPerson))
        {
            using var s = db.PrepareOnce("SELECT norm_name FROM address_name WHERE address_id = ?");
            s.Bind(id);
            while (s.Step())
            {
                if (s.Text(0) is { } n && n.Contains(' ', StringComparison.Ordinal))
                {
                    names.Add(n);
                }
            }
        }

        foreach (var name in names.Take(50))
        {
            using var s = db.PrepareOnce("SELECT address_id FROM address_name WHERE norm_name = ?");
            s.Bind(name);
            while (s.Step())
            {
                expanded.Add(s.Long(0));
            }
        }

        string label = "";
        var bestSeen = -1L;
        var distinctNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in matched.Take(MaxAddressesPerPerson))
        {
            using var s = db.PrepareOnce("SELECT name, address, seen, norm_name FROM address WHERE id = ?");
            s.Bind(id);
            if (!s.Step())
            {
                continue;
            }

            distinctNames.Add(s.Text(3) is { Length: > 0 } nn ? nn : s.Text(1) ?? "");
            if (s.Long(2) > bestSeen)
            {
                bestSeen = s.Long(2);
                label = s.Text(0) is { Length: > 0 } n ? n : s.Text(1) ?? "";
            }
        }

        // Several people answer to the name ("Burak" is Burak Kaan Köse and Burak Yılmaz): the chip shows what was typed.
        if (distinctNames.Count > 1)
        {
            label = "";
        }

        return new ResolvedPerson(label, [.. expanded.Take(MaxAddressesPerPerson)]);
    }

    private HashSet<long> AddressesForWord(string word, bool includeAddressWords)
    {
        var ids = new HashSet<long>();
        var kinds = includeAddressWords ? "0, 1" : "0";
        using (var s = db.PrepareOnce($"SELECT address_id FROM name_token WHERE token = ? AND kind IN ({kinds})"))
        {
            s.Bind(word);
            while (s.Step())
            {
                ids.Add(s.Long(0));
            }
        }

        if (ids.Count == 0 && word.Length >= 4)
        {
            using var s = db.PrepareOnce($"SELECT address_id FROM name_token WHERE token >= ? AND token < ? AND kind IN ({kinds}) LIMIT {MaxAddressesPerPerson}");
            s.Bind(word, word + "￿");
            while (s.Step())
            {
                ids.Add(s.Long(0));
            }
        }

        return ids;
    }
}
