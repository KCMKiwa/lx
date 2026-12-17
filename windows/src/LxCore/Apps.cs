namespace Lx.Core;

public sealed record AppItem(string Name, string Path);

/// <summary>
/// Lists the installed apps. The Mac finds <c>.app</c> bundles (<see cref="AppIndex.Scan"/>); the
/// Windows app plugs in its own source, like Start menu shortcuts and packaged apps.
/// </summary>
public interface IAppSource
{
    IReadOnlyList<AppItem> Scan();

    /// <summary>The folders <see cref="Scan"/> reads, watched so that a change brings a new scan.</summary>
    IReadOnlyList<string> Folders => [];
}

/// <summary>Finds <c>.app</c> bundles in the standard application folders.</summary>
public static class AppIndex
{
    public static readonly string[] DefaultDirs =
    [
        "/Applications", "/System/Applications",
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications"),
    ];

    /// <summary>Single bundles outside those folders, like Finder among CoreServices' helper apps.</summary>
    public static readonly string[] DefaultBundles = ["/System/Library/CoreServices/Finder.app"];

    /// <summary>
    /// Scans <paramref name="dirs"/> and their subfolders (not inside bundles) up to
    /// <paramref name="depth"/> levels, plus each of <paramref name="bundles"/> that exists.
    /// </summary>
    public static List<AppItem> Scan(IEnumerable<string>? dirs = null, IEnumerable<string>? bundles = null, int depth = 3)
    {
        var seen = new HashSet<string>();
        var apps = new List<AppItem>();
        void Add(string url)
        {
            var path = ResolvingSymlinks(url);
            if (!seen.Add(path)) return;
            var name = SwiftText.LastPathComponent(url);
            apps.Add(new AppItem(name.EndsWith(".app", StringComparison.Ordinal) ? name[..^4] : name, path));
        }
        void Walk(string dir, int level)
        {
            string[] children;
            try
            {
                children = Directory.GetFileSystemEntries(dir);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return;
            }
            // Hidden files count: /Applications/Safari.app is a symlink flagged hidden.
            foreach (var url in children)
            {
                if (SwiftText.LastPathComponent(url).StartsWith('.')) continue;
                if (System.IO.Path.GetExtension(url) == ".app")
                {
                    Add(url);
                }
                else if (level < depth && Directory.Exists(url))
                {
                    Walk(url, level + 1);
                }
            }
        }
        foreach (var dir in dirs ?? DefaultDirs) Walk(dir, 1);
        foreach (var bundle in bundles ?? DefaultBundles)
        {
            if (File.Exists(bundle) || Directory.Exists(bundle)) Add(bundle);
        }
        return apps;
    }

    /// <summary><c>URL.resolvingSymlinksInPath()</c>: the path with its final symlink followed.</summary>
    private static string ResolvingSymlinks(string path)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return System.IO.Path.GetFullPath(target?.FullName ?? info.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return System.IO.Path.GetFullPath(path);
        }
    }
}

/// <summary>
/// Launch counts weighted by recency, stored in SQLite. Counts age as zoxide's do: once they add
/// up to more than <c>maxAge</c>, all are scaled down and those below 1 are dropped.
/// </summary>
public sealed class Frecency
{
    private readonly Database db;
    private readonly double maxAge;

    public Frecency(Database db, double maxAge = 1000)
    {
        this.db = db;
        this.maxAge = maxAge;
        db.Exec("CREATE TABLE IF NOT EXISTS launches (key TEXT PRIMARY KEY, count REAL NOT NULL, ts REAL NOT NULL)");
    }

    public void Record(string key, DateTimeOffset? at = null)
    {
        var date = at ?? DateTimeOffset.Now;
        db.Run(
            """
            INSERT INTO launches (key, count, ts) VALUES (?, 1, ?)
            ON CONFLICT(key) DO UPDATE SET count = count + 1, ts = excluded.ts
            """, [key, SwiftText.Seconds(date)]);
        Age();
    }

    /// <summary>
    /// Scales all counts so they total 90% of <c>maxAge</c> once they exceed it, then drops those
    /// below 1, so old favourites fade instead of staying on top forever.
    /// </summary>
    private void Age()
    {
        double total = 0;
        db.Run("SELECT COALESCE(SUM(count), 0) FROM launches", null, row => total = row.Double(0));
        if (!(total > maxAge)) return;
        db.Run("UPDATE launches SET count = count * ?", [0.9 * maxAge / total]);
        db.Exec("DELETE FROM launches WHERE count < 1");
    }

    /// <summary>Forgets every key <paramref name="keep"/> rejects, e.g. apps that were uninstalled.</summary>
    public void Prune(Func<string, bool> keep)
    {
        var keys = new List<string>();
        db.Run("SELECT key FROM launches", null, row =>
        {
            if (row.Text(0) is { } key) keys.Add(key);
        });
        foreach (var key in keys.Where(k => !keep(k)))
        {
            db.Run("DELETE FROM launches WHERE key = ?", [key]);
        }
    }

    /// <summary>Scores for every launched key, as of <paramref name="now"/>.</summary>
    public Dictionary<string, double> Scores(DateTimeOffset? now = null) => Scores(Launches(), now);

    /// <summary>Every launched key's count and last launch, to score later without the database.</summary>
    public Dictionary<string, (double Count, double Time)> Launches()
    {
        var output = new Dictionary<string, (double Count, double Time)>();
        db.Run("SELECT key, count, ts FROM launches", null, row =>
        {
            if (row.Text(0) is not { } key) return;
            output[key] = (row.Double(1), row.Double(2));
        });
        return output;
    }

    /// <summary>Scores for <paramref name="launches"/>, as read by <see cref="Launches"/>, as of <paramref name="now"/>.</summary>
    public static Dictionary<string, double> Scores(
        IReadOnlyDictionary<string, (double Count, double Time)> launches, DateTimeOffset? now = null)
    {
        var at = SwiftText.Seconds(now ?? DateTimeOffset.Now);
        var output = new Dictionary<string, double>(launches.Count);
        foreach (var (key, (count, time)) in launches) output[key] = Score(count, at - time);
        return output;
    }

    /// <summary>Count times a weight that falls off by hour, day and week, as zoxide does.</summary>
    public static double Score(double count, double age)
    {
        double weight = age switch
        {
            < 3600 => 4,
            < 86400 => 2,
            < 604_800 => 0.5,
            _ => 0.25,
        };
        return count * weight;
    }
}

/// <summary>Orders items for a query: fuzzy match first, nudged by frecency.</summary>
public static class Ranker
{
    public static List<T> Rank<T>(IEnumerable<T> items, string query, Func<T, string> name, Func<T, double> frecency)
    {
        var scored = new List<(T Item, double Score, string Name)>();
        foreach (var item in items)
        {
            var n = name(item);
            if (Fuzzy.Score(query, n) is not { } s) continue;
            var bonus = 10 * Math.Log2(1 + frecency(item));
            scored.Add((item, s + bonus, n));
        }
        var order = Comparer<(T Item, double Score, string Name)>.Create((a, b) => a.Score != b.Score
            ? b.Score.CompareTo(a.Score)
            : SwiftText.LocalizedStandardCompare(a.Name, b.Name));
        return scored.OrderBy(s => s, order).Select(s => s.Item).ToList();
    }
}
