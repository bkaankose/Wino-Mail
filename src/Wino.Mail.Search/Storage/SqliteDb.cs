using System;
using System.Collections.Generic;
using SQLitePCL;

namespace Wino.Mail.Search.Storage;

public sealed class SqliteException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;

    public bool IsCorruption => Code is raw.SQLITE_CORRUPT or raw.SQLITE_NOTADB;

    public bool IsInterrupt => Code == raw.SQLITE_INTERRUPT;
}

/// <summary>
/// A thin layer over the SQLite C API that sqlite-net-pcl ships (e_sqlite3, FTS5 compiled in): prepared statements
/// with positional parameters and no reflection. One instance is used by one thread at a time.
/// </summary>
public sealed class SqliteDb : IDisposable
{
    private readonly sqlite3 _db;
    private readonly Dictionary<string, Statement> _cache = new(StringComparer.Ordinal);
    private bool _disposed;

    // sqlite-net sets up the SQLite provider (e_sqlite3) in its static constructor; borrow that instead of
    // repeating the bundle's provider choice here.
    static SqliteDb()
    {
        using var probe = new SQLite.SQLiteConnection(":memory:");
    }

    private SqliteDb(sqlite3 db, string path)
    {
        _db = db;
        Path = path;
    }

    public string Path { get; }

    /// <param name="readOnly">Opens without write access. A WAL database needs its -shm file then; use <see cref="OpenQueryOnly"/> for one this process also writes.</param>
    public static SqliteDb Open(string path, bool readOnly) => Open(path, readOnly
        ? raw.SQLITE_OPEN_READONLY | raw.SQLITE_OPEN_NOMUTEX
        : raw.SQLITE_OPEN_READWRITE | raw.SQLITE_OPEN_CREATE | raw.SQLITE_OPEN_NOMUTEX);

    /// <summary>Opens an existing database that this connection only reads (writes are refused by query_only).</summary>
    public static SqliteDb OpenQueryOnly(string path)
    {
        var db = Open(path, raw.SQLITE_OPEN_READWRITE | raw.SQLITE_OPEN_NOMUTEX);
        db.Execute("PRAGMA query_only = 1");
        return db;
    }

    private static SqliteDb Open(string path, int flags)
    {
        var rc = raw.sqlite3_open_v2(path, out var db, flags, null);
        if (rc != raw.SQLITE_OK)
        {
            var message = db is null ? "open failed" : raw.sqlite3_errmsg(db).utf8_to_string();
            db?.Dispose();
            throw new SqliteException(rc, $"{message} ({path})");
        }

        raw.sqlite3_busy_timeout(db, 5000);
        return new SqliteDb(db, path);
    }

    public void Execute(string sql)
    {
        var rc = raw.sqlite3_exec(_db, sql);
        if (rc != raw.SQLITE_OK)
        {
            throw Error(rc);
        }
    }

    public int Execute(string sql, params object?[] args)
    {
        var s = Prepare(sql);
        try
        {
            s.Bind(args);
            s.StepDone();
            return raw.sqlite3_changes(_db);
        }
        finally
        {
            s.Reset();
        }
    }

    public long ScalarLong(string sql, params object?[] args)
    {
        var s = Prepare(sql);
        try
        {
            s.Bind(args);
            return s.Step() ? s.Long(0) : 0;
        }
        finally
        {
            s.Reset();
        }
    }

    public string? ScalarText(string sql, params object?[] args)
    {
        var s = Prepare(sql);
        try
        {
            s.Bind(args);
            return s.Step() ? s.Text(0) : null;
        }
        finally
        {
            s.Reset();
        }
    }

    public long LastInsertRowId => raw.sqlite3_last_insert_rowid(_db);

    /// <summary>A cached prepared statement; Reset it after use. Statements built from varying text should use <see cref="PrepareOnce"/>.</summary>
    public Statement Prepare(string sql)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_cache.TryGetValue(sql, out var cached))
        {
            return cached;
        }

        var statement = PrepareOnce(sql);
        if (_cache.Count < 256)
        {
            _cache[sql] = statement;
        }

        return statement;
    }

    /// <summary>A statement the caller disposes.</summary>
    public Statement PrepareOnce(string sql)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var rc = raw.sqlite3_prepare_v2(_db, sql, out var stmt);
        if (rc != raw.SQLITE_OK)
        {
            throw Error(rc);
        }

        return new Statement(this, stmt);
    }

    public void Interrupt() => raw.sqlite3_interrupt(_db);

    internal SqliteException Error(int rc) => new(rc, raw.sqlite3_errmsg(_db).utf8_to_string());

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var s in _cache.Values)
        {
            s.Close();
        }

        _cache.Clear();
        raw.sqlite3_close_v2(_db);
        _db.Dispose();
    }

    public sealed class Statement : IDisposable
    {
        private readonly SqliteDb _owner;
        private readonly sqlite3_stmt _stmt;

        internal Statement(SqliteDb owner, sqlite3_stmt stmt)
        {
            _owner = owner;
            _stmt = stmt;
        }

        public Statement Bind(params object?[] args)
        {
            for (var i = 0; i < args.Length; i++)
            {
                var index = i + 1;
                var rc = args[i] switch
                {
                    null => raw.sqlite3_bind_null(_stmt, index),
                    string s => raw.sqlite3_bind_text(_stmt, index, s),
                    long l => raw.sqlite3_bind_int64(_stmt, index, l),
                    int n => raw.sqlite3_bind_int64(_stmt, index, n),
                    bool b => raw.sqlite3_bind_int64(_stmt, index, b ? 1 : 0),
                    double d => raw.sqlite3_bind_double(_stmt, index, d),
                    Guid g => raw.sqlite3_bind_text(_stmt, index, g.ToString()),
                    byte[] bytes => raw.sqlite3_bind_blob(_stmt, index, bytes),
                    _ => raw.sqlite3_bind_text(_stmt, index, args[i]!.ToString()),
                };
                if (rc != raw.SQLITE_OK)
                {
                    throw _owner.Error(rc);
                }
            }

            return this;
        }

        public bool Step()
        {
            var rc = raw.sqlite3_step(_stmt);
            return rc switch
            {
                raw.SQLITE_ROW => true,
                raw.SQLITE_DONE => false,
                _ => throw _owner.Error(rc),
            };
        }

        public void StepDone()
        {
            while (Step())
            {
            }
        }

        public long Long(int column) => raw.sqlite3_column_int64(_stmt, column);

        public double Double(int column) => raw.sqlite3_column_double(_stmt, column);

        public bool IsNull(int column) => raw.sqlite3_column_type(_stmt, column) == raw.SQLITE_NULL;

        public string? Text(int column) => IsNull(column) ? null : raw.sqlite3_column_text(_stmt, column).utf8_to_string();

        public Guid GuidValue(int column) => Guid.TryParse(Text(column), out var g) ? g : Guid.Empty;

        public void Reset()
        {
            raw.sqlite3_reset(_stmt);
            raw.sqlite3_clear_bindings(_stmt);
        }

        internal void Close() => raw.sqlite3_finalize(_stmt);

        public void Dispose()
        {
            if (!_owner._cache.ContainsValue(this))
            {
                raw.sqlite3_finalize(_stmt);
            }
            else
            {
                Reset();
            }
        }
    }
}
