namespace Lx.Core;

/// <summary>
/// Finds files and folders by name: Spotlight (<c>mdfind</c> with <see cref="FileSearch.Predicate"/>)
/// on the Mac. The Windows app plugs in its own index; <see cref="FileSearch.Rank"/> orders what it finds.
/// </summary>
public interface IFileSearchProvider
{
    /// <summary>
    /// Paths of files and folders whose name contains every word of <paramref name="query"/>,
    /// ignoring case and diacritics, searching <paramref name="scope"/> (a folder) or everywhere
    /// when it is null.
    /// </summary>
    Task<IReadOnlyList<string>> FindAsync(string query, string? scope, CancellationToken cancellationToken = default);
}

/// <summary>The pure half of <c>find</c>: the Spotlight query and the order of its results.</summary>
public static class FileSearch
{
    /// <summary>
    /// A Spotlight query for files and folders whose name contains every word of
    /// <paramref name="text"/>, ignoring case and diacritics; null when <paramref name="text"/> is blank.
    /// </summary>
    public static string? Predicate(string text)
    {
        var words = SwiftText.Words(text);
        if (words.Count == 0) return null;
        return string.Join(" && ", words.Select(w =>
        {
            var escaped = string.Concat(w.Text.Select(ch => ch is '\\' or '"' or '*' ? $"\\{ch}" : ch.ToString()));
            return $"kMDItemFSName == \"*{escaped}*\"cd";
        }));
    }

    /// <summary>
    /// Drops duplicates and <c>/System/Volumes</c> mirrors, then orders paths under
    /// <paramref name="home"/> first, then names equal to or starting with <paramref name="query"/>,
    /// then shorter paths; keeps the first <paramref name="limit"/>.
    /// </summary>
    public static List<string> Rank(IEnumerable<string> paths, string query, string home, int limit = 50)
    {
        var q = SwiftText.Lower(SwiftText.Trim(query));
        var seen = new HashSet<string>();
        var unique = paths.Where(p => !p.StartsWith("/System/Volumes/", StringComparison.Ordinal)
            && seen.Add(SwiftText.Canonical(p))).ToList();
        (int, int, int) Key(string path)
        {
            var name = SwiftText.Lower(SwiftText.LastPathComponent(path));
            var inHome = UnderHome(path, home) != null;
            int match = name == q ? 0 : name.StartsWith(q, StringComparison.Ordinal) ? 1 : 2;
            return (inHome ? 0 : 1, match, SwiftText.Count(path));
        }
        var order = Comparer<(string Path, (int, int, int) Key)>.Create((a, b) =>
            a.Key != b.Key ? a.Key.CompareTo(b.Key) : SwiftText.CompareScalars(a.Path, b.Path));
        return unique.Select(p => (p, Key(p))).OrderBy(x => x, order).Take(limit).Select(x => x.p).ToList();
    }

    /// <summary>The parent folder of <paramref name="path"/>, with the home folder as <c>~</c>.</summary>
    public static string Folder(string path, string home)
    {
        var parent = SwiftText.DeletingLastPathComponent(path);
        if (parent == home) return "~";
        return UnderHome(parent, home) is var (separator, rest) ? "~" + separator + rest : parent;
    }

    /// <summary>
    /// The Windows Search query (<c>Search.CollatorDSO</c>'s SQL) standing in for
    /// <see cref="Predicate"/>: up to <paramref name="limit"/> items under any of
    /// <paramref name="scopes"/> (folders, like the home folder or <c>C:\</c>) whose name contains
    /// every word of <paramref name="text"/>; null when <paramref name="text"/> is blank. Windows
    /// Search compares without case.
    /// </summary>
    public static string? WindowsSearchSql(string text, IReadOnlyList<string> scopes, int limit = 200)
    {
        var words = SwiftText.Words(text);
        if (words.Count == 0 || scopes.Count == 0) return null;
        var scope = string.Join(" OR ", scopes.Select(s => $"SCOPE='{Quote("file:" + s.Replace('\\', '/'))}'"));
        var names = string.Join(" AND ", words.Select(w => $"System.FileName LIKE '%{Quote(EscapeLike(w.Text))}%'"));
        return $"SELECT TOP {limit} System.ItemPathDisplay FROM SystemIndex WHERE ({scope}) AND {names}";
    }

    /// <summary>LIKE's wildcards (<c>%</c>, <c>_</c>) and brackets as literal characters.</summary>
    internal static string EscapeLike(string text) =>
        string.Concat(text.Select(c => c is '[' or '%' or '_' ? $"[{c}]" : c.ToString()));

    private static string Quote(string text) => text.Replace("'", "''");

    /// <summary>
    /// Whether the name <paramref name="name"/> contains every word of <paramref name="text"/>,
    /// ignoring case and diacritics, as the Spotlight predicate asks.
    /// </summary>
    public static bool NameMatches(string name, string text)
    {
        var folded = SwiftText.Fold(name);
        var words = SwiftText.Words(text);
        return words.Count > 0 && words.All(w => folded.Contains(SwiftText.Fold(w.Text), StringComparison.Ordinal));
    }

    /// <summary>
    /// Finds files and folders under <paramref name="root"/> named like <paramref name="text"/>
    /// (<see cref="NameMatches"/>) without an index: breadth first, so shallow matches come first,
    /// skipping hidden and system items and names starting with a dot (which Spotlight does not
    /// index), not following links or junctions. Stops at <paramref name="limit"/> matches, after
    /// looking at <paramref name="maxEntries"/> items or once <paramref name="budget"/> is spent.
    /// </summary>
    public static List<string> Walk(
        string root, string text, int limit = 200, int maxEntries = 100_000, TimeSpan? budget = null,
        CancellationToken cancellationToken = default)
    {
        var found = new List<string>();
        if (SwiftText.Words(text).Count == 0) return found;
        var deadline = DateTime.UtcNow + (budget ?? TimeSpan.FromSeconds(3));
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            ReturnSpecialDirectories = false,
        };
        var folders = new Queue<string>();
        folders.Enqueue(root);
        int seen = 0;
        while (folders.Count > 0)
        {
            var folder = folders.Dequeue();
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                continue;
            }
            try
            {
                foreach (var entry in entries)
                {
                    if (cancellationToken.IsCancellationRequested || ++seen > maxEntries || DateTime.UtcNow > deadline)
                    {
                        return found;
                    }
                    if (entry.Name.StartsWith('.')) continue;
                    if (NameMatches(entry.Name, text))
                    {
                        found.Add(entry.FullName);
                        if (found.Count >= limit) return found;
                    }
                    if (entry is DirectoryInfo && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        folders.Enqueue(entry.FullName);
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
            }
        }
        return found;
    }

    /// <summary>
    /// The separator after <paramref name="home"/> and the rest of <paramref name="path"/> when it is
    /// inside it; <c>/</c> as on the Mac, or <c>\</c> for Windows paths.
    /// </summary>
    private static (char, string)? UnderHome(string path, string home)
    {
        foreach (var separator in new[] { '/', '\\' })
        {
            var prefix = home.EndsWith(separator) ? home : home + separator;
            if (path.StartsWith(prefix, StringComparison.Ordinal)) return (separator, path[prefix.Length..]);
        }
        return null;
    }
}
