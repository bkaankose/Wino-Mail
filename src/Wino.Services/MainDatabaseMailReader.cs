#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SQLite;
using SQLitePCL;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.Migration;

namespace Wino.Services;

/// <summary>
/// Reads the main database through short-lived read-only connections and prepared statements, without sqlite-net's
/// reflection mapping, so a sweep over every message stays cheap and never holds the app's shared connection.
/// </summary>
public sealed class MainDatabaseMailReader(IApplicationConfiguration configuration) : IMainDatabaseMailReader
{
    private const int Batch = 400;

    public string DatabasePath => MainDatabasePaths.GetPath(configuration, DatabaseService.CurrentDatabaseName);

    public bool DatabaseExists => File.Exists(DatabasePath);

    public IReadOnlyList<StoredMailFile> ListMailFiles()
    {
        var list = new List<StoredMailFile>();
        using var connection = Open();
        using var statement = new Statement(connection, """
            SELECT f.MailAccountId, c.FileId, MAX(c.CreationDate)
            FROM MailCopy c INNER JOIN MailItemFolder f ON f.Id = c.FolderId
            WHERE c.FileId IS NOT NULL
            GROUP BY f.MailAccountId, c.FileId
            ORDER BY 3 DESC
            """);
        while (statement.Step())
        {
            var account = statement.GuidValue(0);
            var file = statement.GuidValue(1);
            if (account == Guid.Empty || file == Guid.Empty)
            {
                continue;
            }

            list.Add(new StoredMailFile(account, file, FromTicks(statement.Long(2))));
        }

        return list;
    }

    public IReadOnlySet<Guid> ListAccountIds()
    {
        var set = new HashSet<Guid>();
        using var connection = Open();
        using var statement = new Statement(connection, "SELECT Id FROM MailAccount");
        while (statement.Step())
        {
            set.Add(statement.GuidValue(0));
        }

        return set;
    }

    public IReadOnlyDictionary<(Guid AccountId, Guid FileId), IReadOnlyList<Guid>> ResolveCopies(IReadOnlyList<(Guid AccountId, Guid FileId)> files, IReadOnlyCollection<Guid> folderIds)
    {
        var result = new Dictionary<(Guid AccountId, Guid FileId), IReadOnlyList<Guid>>();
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

        using var connection = Open();
        for (var offset = 0; offset < files.Count; offset += Batch)
        {
            var count = Math.Min(Batch, files.Count - offset);
            var sql = new StringBuilder("SELECT c.UniqueId, c.FileId, f.MailAccountId FROM MailCopy c INNER JOIN MailItemFolder f ON f.Id = c.FolderId WHERE c.FileId IN (");
            for (var k = 0; k < count; k++)
            {
                sql.Append(k == 0 ? "?" : ",?");
            }

            sql.Append(')').Append(folderFilter);
            using var statement = new Statement(connection, sql.ToString());
            for (var k = 0; k < count; k++)
            {
                statement.BindText(k + 1, files[offset + k].FileId.ToString());
            }

            while (statement.Step())
            {
                var key = (statement.GuidValue(2), statement.GuidValue(1));
                if (!wanted.Contains(key))
                {
                    continue;
                }

                if (!result.TryGetValue(key, out var copies))
                {
                    copies = new List<Guid>();
                    result[key] = copies;
                }

                ((List<Guid>)copies).Add(statement.GuidValue(0));
            }
        }

        return result;
    }

    private SQLiteConnection Open()
    {
        var connection = new SQLiteConnection(new SQLiteConnectionString(DatabasePath, SQLiteOpenFlags.ReadOnly | SQLiteOpenFlags.NoMutex, storeDateTimeAsTicks: true));
        connection.BusyTimeout = TimeSpan.FromSeconds(5);
        return connection;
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

    private sealed class Statement : IDisposable
    {
        private readonly sqlite3 _db;
        private readonly sqlite3_stmt _statement;

        public Statement(SQLiteConnection connection, string sql)
        {
            _db = connection.Handle;
            var rc = raw.sqlite3_prepare_v2(_db, sql, out _statement);
            if (rc != raw.SQLITE_OK)
            {
                throw Error(rc);
            }
        }

        public void BindText(int index, string value)
        {
            var rc = raw.sqlite3_bind_text(_statement, index, value);
            if (rc != raw.SQLITE_OK)
            {
                throw Error(rc);
            }
        }

        public bool Step()
        {
            var rc = raw.sqlite3_step(_statement);
            return rc switch
            {
                raw.SQLITE_ROW => true,
                raw.SQLITE_DONE => false,
                _ => throw Error(rc),
            };
        }

        public long Long(int column) => raw.sqlite3_column_int64(_statement, column);

        public Guid GuidValue(int column)
            => raw.sqlite3_column_type(_statement, column) != raw.SQLITE_NULL && Guid.TryParse(raw.sqlite3_column_text(_statement, column).utf8_to_string(), out var value) ? value : Guid.Empty;

        public void Dispose() => _statement.Dispose();

        private SQLiteException Error(int rc) => SQLiteException.New((SQLite3.Result)rc, raw.sqlite3_errmsg(_db).utf8_to_string());
    }
}
