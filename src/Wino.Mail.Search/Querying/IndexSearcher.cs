using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Mail.Search.Indexing;
using Wino.Mail.Search.Storage;
using Wino.Mail.Search.Text;

namespace Wino.Mail.Search.Querying;

public sealed record SearchCandidate(long DocId, Guid AccountId, Guid FileId, long Date, long ThreadId, double Score);

/// <summary>
/// Runs a parsed query against one read connection of the index and ranks the matches. The token is checked between
/// statements; a statement that is running when it fires is stopped by the caller through <see cref="SqliteDb.Interrupt"/>.
/// </summary>
public sealed class IndexSearcher(SqliteDb db, CancellationToken cancellationToken = default) : IPersonResolver
{
    public const int MaxCandidates = 5000;

    // The schema name the main database is attached under on a search connection (see AdvancedSearchService.ReadConnection).
    public const string MainDatabaseSchema = "wino";
    private const int MaxAddressesPerPerson = 400;

    // bm25 column weights: subject, people, body, attachments, entities.
    private const string Bm25 = "bm25(doc_fts, 10.0, 4.0, 1.0, 6.0, 6.0)";

    // Smart Search looks for the words of an answer, so the body counts more against the subject than in a typed search.
    private const string AnyWordBm25 = "bm25(doc_fts, 4.0, 4.0, 1.0, 2.0, 2.0)";
    private const int MaxAnyWordTerms = 40;
    private const int MaxAnyWordCandidates = 400;

    private static readonly TimeSpan RecencyHalfLife = TimeSpan.FromDays(180);

    /// <param name="folderIds">
    /// Only documents with a mail copy in these folders, read from the main database attached as
    /// <see cref="MainDatabaseSchema"/>. The scope is applied before <see cref="MaxCandidates"/>, so the cap never drops a
    /// match of the scope for one outside it. Empty, or without the attached database, means every document.
    /// </param>
    public List<SearchCandidate> Search(ParsedQuery query, DateTimeOffset now, IReadOnlyCollection<Guid>? folderIds = null)
    {
        var scope = folderIds is { Count: > 0 } ? FolderScope(folderIds) : null;
        var result = Run(query, query.TextTerms, now, scope);
        if (result.Count == 0 && query.TextTerms.Exists(t => t.Length >= 6))
        {
            // A long word that matched nothing is tried again without its last letters, so an inflected form still finds its stem.
            var stems = query.TextTerms.Select(t => t.Length >= 6 ? t[..Math.Max(4, t.Length - 3)] : t).ToList();
            result = Run(query, stems, now, scope);
        }

        return result;
    }

    /// <summary>Documents with any of the words, by bm25 alone: a question asks for the mail that fits best, not for the newest one.</summary>
    public List<SearchCandidate> SearchAnyWord(IReadOnlyList<string> words, long? afterInclusive, long? beforeExclusive, IReadOnlyCollection<Guid>? folderIds, IReadOnlyCollection<string>? senders = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var terms = words
            .SelectMany(word => SearchText.Words(SearchText.Normalize(word)))
            .Distinct(StringComparer.Ordinal)
            .Take(MaxAnyWordTerms)
            .Select(word => (Word: word, Terms: SearchText.QueryTerms(word)))
            .Where(item => item.Terms.Count > 0)
            .Select(item => SearchText.Quote(string.Join(' ', item.Terms)) + (item.Terms.Count > 1 || item.Word.Length >= 4 ? "*" : ""))
            .ToList();
        var senderIds = senders is null ? null : AddressIds(senders);
        if (senderIds is null ? terms.Count == 0 : senderIds.Count == 0)
        {
            return [];
        }

        // bm25 is negative, so mail of the sender without any of the words (0) sorts after mail with one.
        var sql = new StringBuilder("SELECT d.id, d.account_id, d.file_id, d.date, d.thread_id, ").Append(terms.Count == 0 ? "0.0" : "COALESCE(f.r, 0.0)").Append(" AS rank FROM doc d");
        var args = new List<object?>();
        if (terms.Count > 0)
        {
            sql.Append(senderIds is null ? " INNER" : " LEFT").Append(" JOIN (SELECT rowid AS rid, ").Append(AnyWordBm25).Append(" AS r FROM doc_fts WHERE doc_fts MATCH ?) f ON f.rid = d.id");
            args.Add(string.Join(" OR ", terms));
        }

        sql.Append(" WHERE 1 = 1");
        if (senderIds is not null)
        {
            sql.Append(" AND d.id IN (SELECT p.doc_id FROM doc_party p WHERE p.address_id IN (").Append(IdList([.. senderIds])).Append(") AND p.role = 0)");
        }

        AppendPeriodAndFolders(sql, args, afterInclusive, beforeExclusive, folderIds);
        sql.Append(" ORDER BY rank, d.date DESC LIMIT ").Append(MaxAnyWordCandidates.ToString(CultureInfo.InvariantCulture));
        var found = new List<SearchCandidate>();
        using var s = db.PrepareOnce(sql.ToString());
        s.Bind([.. args]);
        while (s.Step())
        {
            found.Add(new SearchCandidate(s.Long(0), s.GuidValue(1), s.GuidValue(2), s.Long(3), s.Long(4), -s.Double(5)));
        }

        return found;
    }

    /// <summary>The From addresses whose name has every word of <paramref name="name"/>, with how much mail each sent.</summary>
    public List<AdvancedSearchSender> FindSenders(string name, long? afterInclusive, long? beforeExclusive, IReadOnlyCollection<Guid>? folderIds)
    {
        var words = SearchText.Words(SearchText.Normalize(name)).ToList();
        if (words.Count == 0)
        {
            return [];
        }

        var ids = AddressesForWords(words, includeAddressWords: false);
        if (ids.Count == 0)
        {
            ids = AddressesForWords(words, includeAddressWords: true);
        }

        if (ids.Count == 0)
        {
            return [];
        }

        var sql = new StringBuilder("SELECT a.address, a.name, COUNT(*) FROM doc_party p INNER JOIN doc d ON d.id = p.doc_id INNER JOIN address a ON a.id = p.address_id WHERE p.role = 0 AND p.address_id IN (")
            .Append(IdList([.. ids])).Append(')');
        var args = new List<object?>();
        AppendPeriodAndFolders(sql, args, afterInclusive, beforeExclusive, folderIds);
        sql.Append(" GROUP BY a.id ORDER BY 3 DESC");
        var found = new List<AdvancedSearchSender>();
        using var s = db.PrepareOnce(sql.ToString());
        s.Bind([.. args]);
        while (s.Step())
        {
            found.Add(new AdvancedSearchSender(s.Text(0) ?? "", s.Text(1) ?? "", (int)s.Long(2)));
        }

        return found;
    }

    private HashSet<long> AddressesForWords(IReadOnlyList<string> words, bool includeAddressWords)
    {
        var ids = AddressesForWord(words[0], includeAddressWords);
        foreach (var word in words.Skip(1))
        {
            ids.IntersectWith(AddressesForWord(word, includeAddressWords));
        }

        return ids;
    }

    private HashSet<long> AddressIds(IReadOnlyCollection<string> addresses)
        => [.. addresses.Select(address => db.ScalarLong("SELECT id FROM address WHERE address = ?", address.Trim().ToLowerInvariant())).Where(static id => id > 0)];

    private static void AppendPeriodAndFolders(StringBuilder sql, List<object?> args, long? afterInclusive, long? beforeExclusive, IReadOnlyCollection<Guid>? folderIds)
    {
        if (afterInclusive is { } after)
        {
            sql.Append(" AND d.date >= ?");
            args.Add(after);
        }

        if (beforeExclusive is { } before)
        {
            sql.Append(" AND d.date < ?");
            args.Add(before);
        }

        if (folderIds is { Count: > 0 })
        {
            sql.Append(FolderScope(folderIds));
        }
    }

    // Folder ids are Guids formatted here, so they are written into the statement as literals. The unary + keeps SQLite on
    // the FileId index: with the FolderId index each match would scan every mail of a large folder.
    private static string FolderScope(IReadOnlyCollection<Guid> folderIds)
        => " AND EXISTS (SELECT 1 FROM " + MainDatabaseSchema + ".MailCopy c WHERE c.FileId = d.file_id AND +c.FolderId IN ("
           + string.Join(',', folderIds.Select(id => "'" + id.ToString() + "'")) + "))";

    private List<SearchCandidate> Run(ParsedQuery query, IReadOnlyList<string> textTerms, DateTimeOffset now, string? scope)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var match = BuildMatch(textTerms, query);
        var args = new List<object?>();
        var sql = new StringBuilder("SELECT d.id, d.account_id, d.file_id, d.date, d.thread_id, ");
        sql.Append(match is null ? "0.0" : "f.r");

        var anyPeople = query.People.Where(p => p.AddressIds.Count > 0).ToList();
        foreach (var person in anyPeople)
        {
            sql.Append(", (SELECT MIN(p.role) FROM doc_party p WHERE p.doc_id = d.id AND p.address_id IN (").Append(IdList(person.AddressIds)).Append("))");
        }

        sql.Append(" FROM doc d");
        if (match is not null)
        {
            sql.Append(" INNER JOIN (SELECT rowid AS rid, ").Append(Bm25).Append(" AS r FROM doc_fts WHERE doc_fts MATCH ?) f ON f.rid = d.id");
            args.Add(match);
        }

        sql.Append(" WHERE 1 = 1");
        foreach (var person in query.People)
        {
            AppendPerson(sql, args, person);
        }

        foreach (var party in query.Parties)
        {
            if (party.AddressIds.Count > 0)
            {
                sql.Append(" AND EXISTS (SELECT 1 FROM doc_party p WHERE p.doc_id = d.id AND p.role IN (")
                   .Append(string.Join(',', party.Roles.Select(r => ((int)r).ToString(CultureInfo.InvariantCulture))))
                   .Append(") AND p.address_id IN (").Append(IdList(party.AddressIds)).Append("))");
            }
        }

        if (query.RequireAttachments)
        {
            sql.Append(" AND d.attachments > 0");
        }

        sql.Append(scope);

        sql.Append(match is null ? " ORDER BY d.date DESC" : " ORDER BY f.r");
        sql.Append(" LIMIT ").Append(MaxCandidates.ToString(CultureInfo.InvariantCulture));

        var rows = new List<(long Id, Guid Account, Guid File, long Date, long Thread, double Bm25, int Tier)>();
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

                rows.Add((s.Long(0), s.GuidValue(1), s.GuidValue(2), s.Long(3), s.Long(4), s.Double(5), tier));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (rows.Count == 0)
        {
            return [];
        }

        // bm25 is negative, best most negative. A row without a usable value (NaN, infinite, or no text match at all) gets no
        // text score, so it never poisons the others; with none usable the order is person tier, then date.
        var best = 0.0;
        foreach (var r in rows)
        {
            if (double.IsFinite(r.Bm25) && r.Bm25 < best)
            {
                best = r.Bm25;
            }
        }

        var nowSeconds = now.ToUnixTimeSeconds();
        var ranked = new List<SearchCandidate>(rows.Count);
        foreach (var r in rows)
        {
            var text = best < 0 && double.IsFinite(r.Bm25) ? Math.Clamp(r.Bm25 / best, 0, 1) : 0;
            var ageDays = Math.Max(0, nowSeconds - r.Date) / 86400.0;
            var recency = Math.Pow(0.5, ageDays / RecencyHalfLife.TotalDays);
            var score = 3.0 * r.Tier + 2.0 * text + 0.5 * recency;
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
        // A name the index knows also finds mail that only mentions it.
        sql.Append(" AND (EXISTS (SELECT 1 FROM doc_party p WHERE p.doc_id = d.id AND p.address_id IN (")
           .Append(IdList(person.AddressIds)).Append(")) OR d.id IN (SELECT rowid FROM doc_fts WHERE doc_fts MATCH ?))");
        args.Add(AllWords(person.Words));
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
                parts.Add(Phrase([word]));
            }
        }

        return parts.Count == 0 ? "\"\"" : string.Join(" AND ", parts);
    }

    // One letter of a segmented script is a prefix of the pairs it starts; see SearchText.Segment.
    private static string Term(string term)
        => SearchText.Quote(term) + (term.Length >= 3 || (term.Length > 0 && SearchText.IsSegmentedScript(term[0])) ? "*" : "");

    private static string Phrase(IReadOnlyList<string> words)
    {
        var terms = words.SelectMany(SearchText.QueryTerms).ToList();
        return terms.Count == 1 ? Term(terms[0]) : SearchText.Quote(string.Join(' ', terms)) + "*";
    }

    /// <summary>
    /// The FTS5 expression: every text term in any column, an unresolved <c>from:</c> or <c>to:</c> value in the people
    /// column, and a <c>filename:</c> value in the attachments column (a file kind such as pdf also matches its kind marker).
    /// </summary>
    public static string? BuildMatch(IReadOnlyList<string> textTerms, ParsedQuery? query = null)
    {
        var parts = new List<string>();
        foreach (var term in textTerms)
        {
            var words = SearchText.Words(term);
            if (words.Count == 0)
            {
                continue;
            }

            parts.Add(Phrase(words));
        }

        if (query is not null)
        {
            foreach (var party in query.Parties)
            {
                if (party.AddressIds.Count == 0 && party.Words.Count > 0)
                {
                    parts.Add("people : (" + Phrase(party.Words) + ")");
                }
            }

            foreach (var name in query.FileNameTerms)
            {
                var words = SearchText.Words(name);
                if (words.Count == 0)
                {
                    continue;
                }

                var expression = Phrase(words);
                if (words.Count == 1 && AttachmentKinds.IsKind(words[0]))
                {
                    expression += " OR " + SearchText.Quote(AttachmentKinds.Token(words[0]));
                }

                parts.Add("attachments : (" + expression + ")");
            }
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
                cancellationToken.ThrowIfCancellationRequested();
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

    // Kind 0 is a display-name word, kind 1 a word of the address's local part (see SearchIndexStore.AddTokens).
    private HashSet<long> AddressesForWord(string word, bool includeAddressWords)
    {
        var ids = new HashSet<long>();
        var kinds = includeAddressWords ? "kind IN (0, 1)" : "kind = 0";
        using (var s = db.PrepareOnce($"SELECT address_id FROM name_token WHERE token = ? AND {kinds}"))
        {
            s.Bind(word);
            while (s.Step())
            {
                ids.Add(s.Long(0));
            }
        }

        if (ids.Count == 0 && word.Length >= 4)
        {
            using var s = db.PrepareOnce($"SELECT address_id FROM name_token WHERE token >= ? AND token < ? AND {kinds} LIMIT {MaxAddressesPerPerson}");
            s.Bind(word, word + "￿");
            while (s.Step())
            {
                ids.Add(s.Long(0));
            }
        }

        return ids;
    }
}
