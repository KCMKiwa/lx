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
