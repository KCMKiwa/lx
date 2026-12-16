using System.Data.OleDb;
using System.Runtime.InteropServices;
using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>find [name]</c>: files and folders whose name contains the query, from Windows Search, home
/// folder first. Enter opens one, Ctrl+R shows it in Explorer, Ctrl+L copies its path.
/// </summary>
public sealed class FindCommand : ModeCommand
{
    private readonly IFileSearchProvider search = new WindowsFileSearch();
    private readonly string home = AppPaths.Home;
    private List<string> paths = [];
    private Dictionary<string, ImageSource?> icons = [];

    public override string Id => "find";
    public override string Name => "find";
    public override string Prompt => "find ›";
    public override string Placeholder => "file or folder name";
    public override bool Fallback => true;
    public override ImageSource? Icon => Lx.Icon.Symbol("doc.text.magnifyingglass");

    public override async Task<Output> OutputFor(string query, CancellationToken cancellation)
    {
        if (SwiftText.Words(query).Count == 0)
        {
            paths = [];
            return new Output.None();
        }
        // Home first, so its matches are not crowded out by the rest of the disk.
        var inHome = search.FindAsync(query, home, cancellation);
        var everywhere = search.FindAsync(query, null, cancellation);
        await Task.WhenAll(inHome, everywhere);
        var found = FileSearch.Rank([.. inHome.Result, .. everywhere.Result], query, home);
        if (cancellation.IsCancellationRequested) return new Output.None();
        paths = found;
        if (found.Count == 0) return new Output.Text("no match");
        var rows = found.Select(path => new PanelRow(
            SwiftText.LastPathComponent(path), hint: FileSearch.Folder(path, home), icon: IconFor(path), id: path)).ToList();
        icons = icons.Where(i => found.Contains(i.Key)).ToDictionary(i => i.Key, i => i.Value);
        return new Output.Rows(rows);
    }

    public override Action Submit(string query, int row) =>
        Url(row) is { } url ? new Action.Open(url) : new Action.Stay();

    public override IReadOnlyList<CommandAction> Actions(string query, int row)
    {
        if (Url(row) is not { } url) return [];
        var path = paths[row];
        return
        [
            new CommandAction("open", CommandKey.Enter, () => new Action.Open(url)),
            new CommandAction("show in explorer", CommandKey.Command('r'), () => new Action.Reveal(url)),
            new CommandAction("copy path", CommandKey.Command('l'), () => new Action.Copy(path)),
        ];
    }

    private Uri? Url(int row)
    {
        if (row < 0 || row >= paths.Count) return null;
        return Uri.TryCreate(paths[row], UriKind.Absolute, out var url) ? url : null;
    }

    private ImageSource? IconFor(string path)
    {
        if (icons.TryGetValue(path, out var cached)) return cached;
        var image = Lx.Icon.App(path);
        icons[path] = image;
        return image;
    }
}

/// <summary>
/// Finds files with Windows Search, Spotlight's counterpart, through its OLE DB provider; where the
/// indexer is off or broken, a bounded walk of the folder instead (<see cref="FileSearch.Walk"/>).
/// </summary>
internal sealed class WindowsFileSearch : IFileSearchProvider
{
    private const string Connection = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";
    /// <summary>Up to this many items per query, as Spotlight's <c>MDQuerySetMaxCount</c>.</summary>
    private const int Limit = 200;

    public Task<IReadOnlyList<string>> FindAsync(string query, string? scope, CancellationToken cancellationToken = default) =>
        Task.Run(() => Find(query, scope, cancellationToken), CancellationToken.None);

    private static IReadOnlyList<string> Find(string query, string? scope, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> scopes = scope != null ? [scope] : Drives();
        if (FileSearch.WindowsSearchSql(query, scopes, Limit) is not { } sql) return [];
        try
        {
            return Index(sql, cancellationToken);
        }
        catch (Exception e) when (e is OleDbException or InvalidOperationException or COMException
            or PlatformNotSupportedException or InvalidCastException)
        {
            if (cancellationToken.IsCancellationRequested) return [];
            Log.Info($"find: Windows Search failed ({e.Message}), walking {scope ?? "nothing"} instead");
            return scope == null ? [] : FileSearch.Walk(scope, query, Limit, cancellationToken: cancellationToken);
        }
    }

    private static List<string> Index(string sql, CancellationToken cancellationToken)
    {
        var paths = new List<string>();
        using var connection = new OleDbConnection(Connection);
        connection.Open();
        using var command = new OleDbCommand(sql, connection);
        using var cancel = cancellationToken.Register(() =>
        {
            try
            {
                command.Cancel();
            }
            catch (Exception e) when (e is OleDbException or InvalidOperationException or COMException)
            {
            }
        });
        using var reader = command.ExecuteReader();
        while (!cancellationToken.IsCancellationRequested && reader.Read())
        {
            if (!reader.IsDBNull(0) && reader.GetValue(0) is string { Length: > 0 } path) paths.Add(path);
        }
        return paths;
    }

    /// <summary>The roots of the local disks, everywhere Windows Search may have indexed.</summary>
    private static List<string> Drives()
    {
        try
        {
            return DriveInfo.GetDrives()
                .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
                .Select(d => d.RootDirectory.FullName).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
