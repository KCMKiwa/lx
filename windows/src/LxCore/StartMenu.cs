namespace Lx.Core;

/// <summary>
/// The apps on Windows: the shortcuts (<c>.lnk</c>) in the Start menu's Programs folders, for all
/// users and for this one, named after the file. Uninstallers are left out. The Windows
/// counterpart of <see cref="AppIndex"/>.
/// </summary>
public sealed class StartMenuApps : IAppSource
{
    private readonly IReadOnlyList<string> dirs;

    public StartMenuApps(IReadOnlyList<string>? dirs = null)
    {
        this.dirs = dirs ?? DefaultDirs();
    }

    public IReadOnlyList<AppItem> Scan() => Scan(dirs);

    public IReadOnlyList<string> Folders => dirs;

    /// <summary>
    /// <c>%ProgramData%\Microsoft\Windows\Start Menu\Programs</c> and
    /// <c>%AppData%\Microsoft\Windows\Start Menu\Programs</c>; none off Windows.
    /// </summary>
    public static IReadOnlyList<string> DefaultDirs() =>
        new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        }.Where(d => d.Length > 0).ToList();

    /// <summary>
    /// Every <c>.lnk</c> in <paramref name="dirs"/> and their subfolders, up to
    /// <paramref name="depth"/> levels, in name order. A name seen before, like an app listed for
    /// all users and for this one, counts once.
    /// </summary>
    public static List<AppItem> Scan(IEnumerable<string> dirs, int depth = 4)
    {
        var apps = new List<AppItem>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
            Array.Sort(children, StringComparer.OrdinalIgnoreCase);
            foreach (var path in children)
            {
                var file = SwiftText.LastPathComponent(path);
                if (file.StartsWith('.')) continue;
                if (Directory.Exists(path))
                {
                    if (level < depth) Walk(path, level + 1);
                    continue;
                }
                if (!string.Equals(System.IO.Path.GetExtension(file), ".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var name = file[..^4];
                if (IsUninstaller(name) || !names.Add(name)) continue;
                apps.Add(new AppItem(name, path));
            }
        }
        foreach (var dir in dirs) Walk(dir, 1);
        return apps;
    }

    /// <summary>Shortcuts like "Uninstall Foo" or "Foo Uninstaller", which no one launches by name.</summary>
    public static bool IsUninstaller(string name) =>
        name.Contains("uninstall", StringComparison.OrdinalIgnoreCase);
}
