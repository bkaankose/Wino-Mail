using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Migration;

namespace Wino.Mail.Search.Storage;

public sealed record MimeCandidate(Guid AccountId, Guid FileId, DateTimeOffset Date);

public sealed record MailCopyRef(Guid UniqueId, Guid AccountId, Guid FolderId);

/// <summary>
/// Reads the main mail database through its own read-only connection: mail identity, folders and accounts are taken
/// from it live at query time and never copied into the index. It never writes.
/// </summary>
public sealed class MainDatabaseReader(IApplicationConfiguration configuration)
{
    // Must follow DatabaseService.CurrentDatabaseName (Wino.Services), which this project cannot reference.
    public const string MainDatabaseFileName = "Wino210.db";

    private const int Batch = 400;

    private string DatabasePath => MainDatabasePaths.GetPath(configuration, MainDatabaseFileName);

    public bool Exists => File.Exists(DatabasePath);

    private SqliteDb Open() => SqliteDb.Open(DatabasePath, readOnly: true);

    /// <summary>Every message the main database knows, one row per account and MIME file id, newest first.</summary>
    public List<MimeCandidate> ListMessages()
    {
        var list = new List<MimeCandidate>();
        using var db = Open();
        using var s = db.PrepareOnce("""
            SELECT f.MailAccountId, c.FileId, MAX(c.CreationDate)
            FROM MailCopy c INNER JOIN MailItemFolder f ON f.Id = c.FolderId
            WHERE c.FileId IS NOT NULL
            GROUP BY f.MailAccountId, c.FileId
            ORDER BY 3 DESC
            """);
        while (s.Step())
        {
            var account = s.GuidValue(0);
            var file = s.GuidValue(1);
            if (account == Guid.Empty || file == Guid.Empty)
            {
                continue;
            }

            list.Add(new MimeCandidate(account, file, FromTicks(s.Long(2))));
        }

        return list;
    }

    public HashSet<Guid> AccountIds()
    {
        var set = new HashSet<Guid>();
        using var db = Open();
        using var s = db.PrepareOnce("SELECT Id FROM MailAccount");
        while (s.Step())
        {
            set.Add(s.GuidValue(0));
        }

        return set;
    }

    /// <summary>The mail copies of the given MIME files, limited to the folders when any are given.</summary>
    public Dictionary<(Guid Account, Guid File), List<MailCopyRef>> ResolveCopies(IReadOnlyList<(Guid Account, Guid File)> files, IReadOnlyCollection<Guid> folderIds)
    {
        var result = new Dictionary<(Guid, Guid), List<MailCopyRef>>();
        if (files.Count == 0)
        {
            return result;
        }

        var wanted = new HashSet<(Guid, Guid)>(files);
        var folderFilter = new StringBuilder();
        if (folderIds.Count > 0)
        {
            folderFilter.Append(" AND c.FolderId IN (");
            var first = true;
            foreach (var folder in folderIds)
            {
                folderFilter.Append(first ? "'" : ",'").Append(folder.ToString()).Append('\'');
                first = false;
            }

            folderFilter.Append(')');
        }

        using var db = Open();
        for (var offset = 0; offset < files.Count; offset += Batch)
        {
            var count = Math.Min(Batch, files.Count - offset);
            var sql = new StringBuilder("SELECT c.UniqueId, c.FileId, f.MailAccountId, c.FolderId FROM MailCopy c INNER JOIN MailItemFolder f ON f.Id = c.FolderId WHERE c.FileId IN (");
            var args = new object?[count];
            for (var k = 0; k < count; k++)
            {
                sql.Append(k == 0 ? "?" : ",?");
                args[k] = files[offset + k].File.ToString();
            }

            sql.Append(')').Append(folderFilter);
            using var s = db.PrepareOnce(sql.ToString());
            s.Bind(args);
            while (s.Step())
            {
                var key = (s.GuidValue(2), s.GuidValue(1));
                if (!wanted.Contains(key))
                {
                    continue;
                }

                if (!result.TryGetValue(key, out var copies))
                {
                    copies = [];
                    result[key] = copies;
                }

                copies.Add(new MailCopyRef(s.GuidValue(0), key.Item1, s.GuidValue(3)));
            }
        }

        return result;
    }

    // sqlite-net stores DateTime as ticks.
    private static DateTimeOffset FromTicks(long ticks)
    {
        if (ticks <= 0 || ticks > DateTime.MaxValue.Ticks)
        {
            return DateTimeOffset.UnixEpoch;
        }

        return new DateTimeOffset(DateTime.SpecifyKind(new DateTime(ticks), DateTimeKind.Utc));
    }
}
