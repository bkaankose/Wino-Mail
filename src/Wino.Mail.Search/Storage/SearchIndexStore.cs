using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.MailItem;
using Wino.Mail.Search.Indexing;
using Wino.Mail.Search.Text;
using Wino.Tuval.Extraction.Mime;

namespace Wino.Mail.Search.Storage;

/// <summary>
/// The index file. Writes go through one connection owned by the indexing worker; searches open their own
/// connections (WAL lets them read while a batch is written).
/// </summary>
public sealed class SearchIndexStore : IDisposable
{
    private readonly SqliteDb _db;

    private SearchIndexStore(SqliteDb db, bool isCurrent)
    {
        _db = db;
        IsCurrent = isCurrent;
    }

    public string Path => _db.Path;

    public static string Version => $"{IndexSchema.Version}.{MailExtractor.Version}";

    /// <summary>
    /// False when the entries were written with an older <see cref="Version"/>. The worker then indexes again, in
    /// place, every indexed message whose MIME is on disk and calls <see cref="MarkCurrent"/>. Entries of mail whose
    /// MIME is not on disk (deleted on the Storage page) are kept as they are, so a version change never removes mail
    /// from search.
    /// </summary>
    public bool IsCurrent { get; private set; }

    /// <summary>Records that every entry with its MIME on disk was written with the current <see cref="Version"/>.</summary>
    public void MarkCurrent()
    {
        _db.Execute("INSERT OR REPLACE INTO meta(key, value) VALUES ('version', ?)", Version);
        IsCurrent = true;
    }

    /// <summary>
    /// Opens the index for writing, creating it when it does not exist. An index of an older version is kept and
    /// refreshed in place (<see cref="IsCurrent"/>); only a damaged file is deleted and created again.
    /// </summary>
    public static SearchIndexStore OpenForWrite(string path)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        for (var attempt = 0; ; attempt++)
        {
            SqliteDb? db = null;
            try
            {
                db = SqliteDb.Open(path, readOnly: false);
                db.Execute(IndexSchema.Create);
                var stored = db.ScalarText("SELECT value FROM meta WHERE key = 'version'");
                if (stored is null && db.ScalarLong("SELECT COUNT(*) FROM doc") == 0)
                {
                    db.Execute("INSERT OR REPLACE INTO meta(key, value) VALUES ('version', ?)", Version);
                    stored = Version;
                }

                // A new version never deletes the index: mail whose MIME is not on disk could not be indexed again.
                // A change of the tables must be an additive migration here (ALTER TABLE ... ADD COLUMN), never a new file.
                return new SearchIndexStore(db, stored == Version);
            }
            catch (Exception ex) when (attempt == 0)
            {
                db?.Dispose();
                try
                {
                    DeleteFiles(path);
                }
                catch (Exception deleteFailure) when (deleteFailure is IOException or UnauthorizedAccessException)
                {
                    // Another connection of this process still holds the file; the caller sees why the index could
                    // not be opened (corruption among it) and can close that connection first.
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex);
                }
            }
            catch
            {
                db?.Dispose();
                throw;
            }
        }
    }

    public static SqliteDb OpenForRead(string path) => SqliteDb.OpenQueryOnly(path);

    /// <summary>A failure that only deleting and rebuilding the index repairs: a damaged file.</summary>
    public static bool IsUnusable(Exception ex) => ex is SqliteException { IsCorruption: true };

    /// <summary>The stored facts of the given MIME files of one account; files that are not indexed are left out.</summary>
    public static HashSet<Guid> ReadIndexed(SqliteDb db, Guid account, IReadOnlyList<Guid> files)
    {
        const int Batch = 400;
        var result = new HashSet<Guid>();
        var accountText = account.ToString();
        for (var offset = 0; offset < files.Count; offset += Batch)
        {
            var count = Math.Min(Batch, files.Count - offset);
            var sql = new StringBuilder("SELECT file_id FROM doc WHERE account_id = ? AND file_id IN (");
            var args = new object?[count + 1];
            args[0] = accountText;
            for (var k = 0; k < count; k++)
            {
                sql.Append(k == 0 ? "?" : ",?");
                args[k + 1] = files[offset + k].ToString();
            }

            sql.Append(')');
            using var s = db.PrepareOnce(sql.ToString());
            s.Bind(args);
            while (s.Step())
            {
                result.Add(s.GuidValue(0));
            }
        }

        return result;
    }

    public static List<MailFacts> ReadFacts(SqliteDb db, Guid account, IReadOnlyList<Guid> files)
    {
        const int Batch = 400;
        var result = new List<MailFacts>(files.Count);
        var accountText = account.ToString();
        for (var offset = 0; offset < files.Count; offset += Batch)
        {
            var count = Math.Min(Batch, files.Count - offset);
            var sql = new StringBuilder("""
                SELECT file_id, auth_spf, auth_dkim, auth_dmarc, auth_serv_id, spf_domain, dkim_domain, dmarc_domain,
                    auto_submitted, precedence, auto_response_suppress, feedback_id, return_path, raw_size
                FROM doc WHERE account_id = ? AND file_id IN (
                """);
            var args = new object?[count + 1];
            args[0] = accountText;
            for (var k = 0; k < count; k++)
            {
                sql.Append(k == 0 ? "?" : ",?");
                args[k + 1] = files[offset + k].ToString();
            }

            sql.Append(')');
            using var s = db.PrepareOnce(sql.ToString());
            s.Bind(args);
            while (s.Step())
            {
                result.Add(new MailFacts(
                    account,
                    s.GuidValue(0),
                    Verdict(s, 1),
                    Verdict(s, 2),
                    Verdict(s, 3),
                    s.Text(4),
                    s.Text(5),
                    s.Text(6),
                    s.Text(7),
                    s.Text(8),
                    s.Text(9),
                    s.Text(10),
                    s.Text(11),
                    s.Text(12),
                    s.Long(13)));
            }
        }

        return result;
    }

    /// <summary>The To line of each indexed file. The index keeps the parties per role, not in header order.</summary>
    public static Dictionary<Guid, string> ReadToDisplay(SqliteDb db, Guid account, IReadOnlyList<Guid> files)
    {
        const int Batch = 400;
        var parties = new Dictionary<Guid, List<(string? Name, string? Address)>>();
        var accountText = account.ToString();
        for (var offset = 0; offset < files.Count; offset += Batch)
        {
            var count = Math.Min(Batch, files.Count - offset);
            var sql = new StringBuilder(
                "SELECT d.file_id, a.name, a.address FROM doc d " +
                $"JOIN doc_party p ON p.doc_id = d.id AND p.role = {(int)PartyRole.To} " +
                "JOIN address a ON a.id = p.address_id " +
                "WHERE d.account_id = ? AND d.file_id IN (");
            var args = new object?[count + 1];
            args[0] = accountText;
            for (var k = 0; k < count; k++)
            {
                sql.Append(k == 0 ? "?" : ",?");
                args[k + 1] = files[offset + k].ToString();
            }

            sql.Append(')');
            using var s = db.PrepareOnce(sql.ToString());
            s.Bind(args);
            while (s.Step())
            {
                var file = s.GuidValue(0);
                if (!parties.TryGetValue(file, out var list))
                    parties[file] = list = [];
                list.Add((s.Text(1), s.Text(2)));
            }
        }

        var result = new Dictionary<Guid, string>(parties.Count);
        foreach (var (file, list) in parties)
        {
            if (MailRecipientDisplay.Format(list) is { } display)
                result[file] = display;
        }

        return result;
    }

    private static MailAuthenticationVerdict? Verdict(SqliteDb.Statement s, int column)
        => s.IsNull(column) ? null : (MailAuthenticationVerdict)(byte)s.Long(column);

    public static void DeleteFiles(string path)
    {
        foreach (var file in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
    }

    public static long DiskBytes(string path)
    {
        long total = 0;
        foreach (var file in new[] { path, path + "-wal", path + "-shm" })
        {
            try
            {
                if (File.Exists(file))
                {
                    total += new FileInfo(file).Length;
                }
            }
            catch (IOException)
            {
            }
        }

        return total;
    }

    public void Begin() => _db.Execute("BEGIN IMMEDIATE");

    public void Commit() => _db.Execute("COMMIT");

    public void Rollback()
    {
        try
        {
            _db.Execute("ROLLBACK");
        }
        catch (SqliteException)
        {
        }
    }

    public void Checkpoint() => _db.Execute("PRAGMA wal_checkpoint(TRUNCATE)");

    public void Optimize() => _db.Execute("INSERT INTO doc_fts(doc_fts) VALUES ('optimize')");

    public int DocumentCount() => (int)_db.ScalarLong("SELECT COUNT(*) FROM doc");

    public HashSet<(Guid Account, Guid File)> IndexedKeys()
    {
        var keys = new HashSet<(Guid, Guid)>();
        var s = _db.Prepare("SELECT account_id, file_id FROM doc");
        try
        {
            while (s.Step())
            {
                keys.Add((s.GuidValue(0), s.GuidValue(1)));
            }
        }
        finally
        {
            s.Reset();
        }

        return keys;
    }

    /// <summary>MIME files Tuval could not read with the current extraction version; they are not tried again until it changes.</summary>
    public HashSet<(Guid Account, Guid File)> FailedKeys()
    {
        var keys = new HashSet<(Guid, Guid)>();
        var s = _db.Prepare("SELECT account_id, file_id FROM failed WHERE extract_version = ?");
        try
        {
            s.Bind(MailExtractor.Version);
            while (s.Step())
            {
                keys.Add((s.GuidValue(0), s.GuidValue(1)));
            }
        }
        finally
        {
            s.Reset();
        }

        return keys;
    }

    /// <summary>Records a MIME file whose extraction failed. Call inside a transaction.</summary>
    public void MarkFailed(Guid account, Guid file)
        => _db.Execute("INSERT OR REPLACE INTO failed(account_id, file_id, extract_version) VALUES (?, ?, ?)",
            account.ToString(), file.ToString(), MailExtractor.Version);

    /// <summary>Removes failure records whose MIME file is no longer known. Call inside a transaction.</summary>
    public int PruneFailed(Func<Guid, Guid, bool> keep)
    {
        var gone = new List<(string Account, string File)>();
        var s = _db.Prepare("SELECT account_id, file_id FROM failed");
        try
        {
            while (s.Step())
            {
                if (!keep(s.GuidValue(0), s.GuidValue(1)))
                {
                    gone.Add((s.Text(0) ?? "", s.Text(1) ?? ""));
                }
            }
        }
        finally
        {
            s.Reset();
        }

        foreach (var (account, file) in gone)
        {
            _db.Execute("DELETE FROM failed WHERE account_id = ? AND file_id = ?", account, file);
        }

        return gone.Count;
    }

    public List<(long Id, Guid Account, Guid File)> AllDocuments()
    {
        var list = new List<(long, Guid, Guid)>();
        var s = _db.Prepare("SELECT id, account_id, file_id FROM doc");
        try
        {
            while (s.Step())
            {
                list.Add((s.Long(0), s.GuidValue(1), s.GuidValue(2)));
            }
        }
        finally
        {
            s.Reset();
        }

        return list;
    }

    /// <summary>Writes a document, replacing an earlier one of the same account and file. Call inside a transaction.</summary>
    public void Upsert(IndexDocument doc)
    {
        Delete(doc.AccountId, doc.FileId);
        var accountText = doc.AccountId.ToString();
        var threadId = ResolveThread(accountText, doc);

        _db.Execute("""
            INSERT INTO doc(account_id, file_id, date, thread_id, attachments, list_id, extract_version,
                auth_spf, auth_dkim, auth_dmarc, auth_serv_id, spf_domain, dkim_domain, dmarc_domain,
                auto_submitted, precedence, auto_response_suppress, feedback_id, return_path, raw_size)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            """,
            accountText, doc.FileId.ToString(), doc.Date, threadId, CountFiles(doc), doc.ListId, MailExtractor.Version,
            doc.AuthSpf, doc.AuthDkim, doc.AuthDmarc, doc.AuthServId, doc.SpfDomain, doc.DkimDomain, doc.DmarcDomain,
            doc.AutoSubmitted, doc.Precedence, doc.AutoResponseSuppress, doc.FeedbackId, doc.ReturnPath, doc.RawSize);
        var id = _db.LastInsertRowId;

        _db.Execute("INSERT INTO doc_fts(rowid, subject, people, body, attachments, entities) VALUES (?, ?, ?, ?, ?, ?)",
            id, doc.SubjectText, doc.PeopleText, doc.BodyText, doc.AttachmentText, doc.EntityText);

        foreach (var party in doc.Parties)
        {
            var addressId = UpsertAddress(party.Address, party.Name);
            _db.Execute("INSERT OR IGNORE INTO doc_party(doc_id, address_id, role) VALUES (?, ?, ?)", id, addressId, (int)party.Role);
        }

        foreach (var a in doc.Attachments)
        {
            _db.Execute("INSERT OR IGNORE INTO attachment(doc_id, part, name, kind, media_type, size, inline) VALUES (?, ?, ?, ?, ?, ?, ?)",
                id, a.Part, a.Name, a.Kind, a.MediaType, a.Size, a.Inline);
        }

        foreach (var e in doc.Entities)
        {
            _db.Execute("INSERT OR IGNORE INTO entity(doc_id, kind, value, norm_value, item_type) VALUES (?, ?, ?, ?, ?)",
                id, e.Kind, e.Value, DocumentBuilder.Compact(SearchText.Normalize(e.Value)), e.ItemType);
        }
    }

    private static int CountFiles(IndexDocument doc)
    {
        var count = 0;
        foreach (var a in doc.Attachments)
        {
            if (!a.Inline)
            {
                count++;
            }
        }

        return count;
    }

    // Message-Id, In-Reply-To and References join messages into one conversation per account. A message that links
    // two conversations merges them into the older one.
    private long ResolveThread(string account, IndexDocument doc)
    {
        var found = new SortedSet<long>();
        foreach (var key in doc.ThreadKeys)
        {
            var t = _db.ScalarLong("SELECT thread_id FROM message_id WHERE account_id = ? AND message_id = ?", account, key);
            if (t > 0)
            {
                found.Add(t);
            }
        }

        long thread;
        if (found.Count == 0)
        {
            _db.Execute("INSERT INTO thread(subject) VALUES (?)", doc.Subject);
            thread = _db.LastInsertRowId;
        }
        else
        {
            thread = found.Min;
            foreach (var other in found)
            {
                if (other == thread)
                {
                    continue;
                }

                _db.Execute("UPDATE doc SET thread_id = ? WHERE thread_id = ?", thread, other);
                _db.Execute("UPDATE message_id SET thread_id = ? WHERE thread_id = ?", thread, other);
                _db.Execute("DELETE FROM thread WHERE id = ?", other);
            }
        }

        foreach (var key in doc.ThreadKeys)
        {
            _db.Execute("INSERT OR REPLACE INTO message_id(message_id, account_id, thread_id) VALUES (?, ?, ?)", key, account, thread);
        }

        return thread;
    }

    private long UpsertAddress(string address, string name)
    {
        var normName = SearchText.Normalize(name).Trim();
        var id = _db.ScalarLong("SELECT id FROM address WHERE address = ?", address);
        if (id == 0)
        {
            _db.Execute("INSERT INTO address(address, name, norm_name, seen) VALUES (?, ?, ?, 1)", address, name, normName);
            id = _db.LastInsertRowId;
            AddTokens(id, address, "");
        }
        else
        {
            _db.Execute("UPDATE address SET seen = seen + 1, name = CASE WHEN name = '' THEN ? ELSE name END, norm_name = CASE WHEN norm_name = '' THEN ? ELSE norm_name END WHERE id = ?",
                name, normName, id);
        }

        if (normName.Length > 0)
        {
            var changes = _db.Execute("INSERT OR IGNORE INTO address_name(address_id, norm_name, seen) VALUES (?, ?, 1)", id, normName);
            if (changes == 0)
            {
                _db.Execute("UPDATE address_name SET seen = seen + 1 WHERE address_id = ? AND norm_name = ?", id, normName);
            }
            else
            {
                AddTokens(id, "", normName);
            }
        }

        return id;
    }

    // Name words (kind 0) find an address by a bare name; the words of its local part ("burak.kose" → burak, kose, and
    // burakkose whole; kind 1) only after from/to, so "report" does not turn into a person because of report@.
    private void AddTokens(long addressId, string address, string normName)
    {
        if (normName.Length > 0)
        {
            foreach (var w in SearchText.Words(normName))
            {
                AddToken(w, 0, addressId);
            }
        }

        if (address.Length > 0)
        {
            AddToken(address, 1, addressId);
            var at = address.IndexOf('@');
            var local = at > 0 ? address[..at] : address;
            foreach (var w in SearchText.Words(local))
            {
                AddToken(w, 1, addressId);
            }

            AddToken(DocumentBuilder.Compact(local), 1, addressId);
        }
    }

    private void AddToken(string token, int kind, long addressId)
    {
        if (token.Length >= 2)
        {
            _db.Execute("INSERT OR IGNORE INTO name_token(token, kind, address_id) VALUES (?, ?, ?)", token, kind, addressId);
        }
    }

    public bool Delete(Guid account, Guid file)
    {
        _db.Execute("DELETE FROM failed WHERE account_id = ? AND file_id = ?", account.ToString(), file.ToString());
        var id = _db.ScalarLong("SELECT id FROM doc WHERE account_id = ? AND file_id = ?", account.ToString(), file.ToString());
        if (id == 0)
        {
            return false;
        }

        DeleteById(id);
        return true;
    }

    public void DeleteById(long id)
    {
        _db.Execute("DELETE FROM doc_fts WHERE rowid = ?", id);
        _db.Execute("DELETE FROM doc_party WHERE doc_id = ?", id);
        _db.Execute("DELETE FROM attachment WHERE doc_id = ?", id);
        _db.Execute("DELETE FROM entity WHERE doc_id = ?", id);
        _db.Execute("DELETE FROM doc WHERE id = ?", id);
    }

    public int DeleteAccount(Guid account)
    {
        var ids = new List<long>();
        var s = _db.Prepare("SELECT id FROM doc WHERE account_id = ?");
        try
        {
            s.Bind(account.ToString());
            while (s.Step())
            {
                ids.Add(s.Long(0));
            }
        }
        finally
        {
            s.Reset();
        }

        foreach (var id in ids)
        {
            DeleteById(id);
        }

        _db.Execute("DELETE FROM message_id WHERE account_id = ?", account.ToString());
        _db.Execute("DELETE FROM failed WHERE account_id = ?", account.ToString());
        return ids.Count;
    }

    /// <summary>Removes addresses no document mentions any more, with their names and name words.</summary>
    public void PruneGraph()
    {
        _db.Execute("DELETE FROM address WHERE NOT EXISTS (SELECT 1 FROM doc_party p WHERE p.address_id = address.id)");
        _db.Execute("DELETE FROM address_name WHERE address_id NOT IN (SELECT id FROM address)");
        _db.Execute("DELETE FROM name_token WHERE address_id NOT IN (SELECT id FROM address)");
        _db.Execute("DELETE FROM thread WHERE NOT EXISTS (SELECT 1 FROM doc d WHERE d.thread_id = thread.id) AND NOT EXISTS (SELECT 1 FROM message_id m WHERE m.thread_id = thread.id)");
    }

    public void Dispose() => _db.Dispose();
}
