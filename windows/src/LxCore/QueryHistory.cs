namespace Lx.Core;

/// <summary>
/// Launcher queries the user acted on, newest first, stored in SQLite. Another <c>table</c> keeps
/// another history the same way, like the emoji picked.
/// </summary>
public sealed class QueryHistory
{
    private readonly Database db;
    private readonly int limit;
    private readonly string table;

    public QueryHistory(Database db, string table = "queries", int limit = 100)
    {
        this.db = db;
        this.limit = limit;
        this.table = table;
        db.Exec($"CREATE TABLE IF NOT EXISTS {table} (query TEXT PRIMARY KEY, ts REAL NOT NULL)");
    }

    /// <summary>Adds <paramref name="query"/>, or moves it to the top when it is already there. Blank queries are skipped.</summary>
    public void Record(string query, DateTimeOffset? at = null)
    {
        var trimmed = SwiftText.Trim(query);
        if (trimmed.Length == 0) return;
        db.Run(
            $"INSERT INTO {table} (query, ts) VALUES (?, ?) ON CONFLICT(query) DO UPDATE SET ts = excluded.ts",
            [trimmed, SwiftText.Seconds(at ?? DateTimeOffset.Now)]);
        db.Run(
            $"DELETE FROM {table} WHERE query NOT IN (SELECT query FROM {table} ORDER BY ts DESC LIMIT ?)",
            [(long)limit]);
    }

    public List<string> Recent()
    {
        var output = new List<string>();
        db.Run($"SELECT query FROM {table} ORDER BY ts DESC", null, row =>
        {
            if (row.Text(0) is { } query) output.Add(query);
        });
        return output;
    }

    /// <summary>The entries that are calculations, each with a leading <c>=</c>, deduped, order kept.</summary>
    public static List<string> Calculations(IEnumerable<string> entries)
    {
        var seen = new HashSet<string>();
        var output = new List<string>();
        foreach (var entry in entries)
        {
            if (Calculator.Evaluate(entry) == null) continue;
            var forced = entry.StartsWith('=') ? entry : "=" + entry;
            if (seen.Add(SwiftText.Canonical(forced))) output.Add(forced);
        }
        return output;
    }
}

/// <summary>Walks a history with ↑ and ↓, as a shell does.</summary>
public sealed class HistoryCursor
{
    /// <summary>Newest first.</summary>
    public IReadOnlyList<string> Entries { get; }

    /// <summary>What ↓ past the newest entry returns to.</summary>
    public string Home { get; }

    private int? index;

    public HistoryCursor(IReadOnlyList<string>? entries = null, string home = "")
    {
        Entries = entries ?? [];
        Home = home;
    }

    /// <summary>True between the first ↑ and the next edit.</summary>
    public bool IsBrowsing => index != null;

    /// <summary>↑: the next older entry, or null when there is none.</summary>
    public string? Older()
    {
        int next = (index ?? -1) + 1;
        if (next < 0 || next >= Entries.Count) return null;
        index = next;
        return Entries[next];
    }

    /// <summary>↓: the next newer entry, <see cref="Home"/> past the newest, null when not browsing.</summary>
    public string? Newer()
    {
        if (index is not { } i) return null;
        if (i == 0)
        {
            index = null;
            return Home;
        }
        index = i - 1;
        return Entries[i - 1];
    }

    /// <summary>Stops browsing, e.g. after the query was edited.</summary>
    public void Reset() => index = null;
}
