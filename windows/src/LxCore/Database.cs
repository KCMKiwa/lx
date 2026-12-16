using SQLitePCL;

namespace Lx.Core;

/// <summary>
/// A minimal SQLite wrapper. Not thread-safe: use it from one thread. Talks to SQLite through
/// SQLitePCLRaw (the engine Microsoft.Data.Sqlite ships), so statements bind <c>?</c> by position
/// and step exactly as the Swift wrapper does.
/// </summary>
public sealed class Database : IDisposable
{
    private sqlite3? handle;

    static Database()
    {
        Batteries_V2.Init();
    }

    public Database(string path)
    {
        if (raw.sqlite3_open(path, out var db) != raw.SQLITE_OK)
        {
            var message = db != null ? raw.sqlite3_errmsg(db).utf8_to_string() : "open failed";
            db?.Dispose();
            throw new DatabaseError(message ?? "open failed");
        }
        handle = db;
        Exec("PRAGMA journal_mode = WAL");
    }

    ~Database() => Dispose();

    public void Dispose()
    {
        handle?.Dispose();
        handle = null;
        GC.SuppressFinalize(this);
    }

    private sqlite3 Handle => handle ?? throw new ObjectDisposedException(nameof(Database));

    public void Exec(string sql)
    {
        if (raw.sqlite3_exec(Handle, sql) != raw.SQLITE_OK) throw Error();
    }

    /// <summary>Runs a statement with bound values, then calls <paramref name="row"/> for every result row.</summary>
    public void Run(string sql, IReadOnlyList<Value>? values = null, Action<Row>? row = null)
    {
        if (raw.sqlite3_prepare_v2(Handle, sql, out var stmt) != raw.SQLITE_OK) throw Error();
        using (stmt)
        {
            if (values != null)
            {
                for (int i = 0; i < values.Count; i++)
                {
                    int idx = i + 1;
                    switch (values[i])
                    {
                        case Value.Null: raw.sqlite3_bind_null(stmt, idx); break;
                        case Value.Int v: raw.sqlite3_bind_int64(stmt, idx, v.V); break;
                        case Value.Double v: raw.sqlite3_bind_double(stmt, idx, v.V); break;
                        case Value.Text v: raw.sqlite3_bind_text(stmt, idx, v.V); break;
                        case Value.Blob v: raw.sqlite3_bind_blob(stmt, idx, v.V); break;
                    }
                }
            }
            while (true)
            {
                switch (raw.sqlite3_step(stmt))
                {
                    case raw.SQLITE_ROW: row?.Invoke(new Row(stmt)); break;
                    case raw.SQLITE_DONE: return;
                    default: throw Error();
                }
            }
        }
    }

    public long LastInsertID => raw.sqlite3_last_insert_rowid(Handle);

    private DatabaseError Error() => new(raw.sqlite3_errmsg(Handle).utf8_to_string() ?? "unknown error");

    /// <summary>A value to bind to a statement's <c>?</c>.</summary>
    public abstract record Value
    {
        private Value() { }

        public sealed record Null : Value;

        public sealed record Int(long V) : Value;

        public sealed record Double(double V) : Value;

        public sealed record Text(string V) : Value;

        public sealed record Blob(byte[] V) : Value;

        public static Value Optional(string? s) => s == null ? new Null() : new Text(s);

        public static Value Optional(byte[]? d) => d == null ? new Null() : new Blob(d);

        public static implicit operator Value(long v) => new Int(v);

        public static implicit operator Value(double v) => new Double(v);

        public static implicit operator Value(string v) => new Text(v);
    }

    /// <summary>A result row, valid only inside the callback.</summary>
    public readonly struct Row
    {
        private readonly sqlite3_stmt stmt;

        internal Row(sqlite3_stmt stmt) => this.stmt = stmt;

        public long Int(int col) => raw.sqlite3_column_int64(stmt, col);

        public double Double(int col) => raw.sqlite3_column_double(stmt, col);

        public string? Text(int col) =>
            raw.sqlite3_column_type(stmt, col) == raw.SQLITE_NULL ? null : raw.sqlite3_column_text(stmt, col).utf8_to_string();

        public byte[]? Blob(int col)
        {
            // sqlite3_column_blob is NULL for an empty blob too, so that reads as nil, as in Swift.
            if (raw.sqlite3_column_type(stmt, col) == raw.SQLITE_NULL) return null;
            var bytes = raw.sqlite3_column_blob(stmt, col);
            return bytes.Length == 0 ? null : bytes.ToArray();
        }
    }
}

public sealed class DatabaseError : Exception
{
    public DatabaseError(string message) : base($"sqlite: {message}") { }

    public string Description => Message;

    public override string ToString() => Message;
}
