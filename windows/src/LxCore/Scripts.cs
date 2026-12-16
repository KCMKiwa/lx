namespace Lx.Core;

/// <summary>An executable in the scripts folder, offered as a launcher command.</summary>
public sealed record Script(string Path, string Name, ScriptMode Mode = ScriptMode.Run)
{
    /// <summary>The file name, which stays the same when the display name changes.</summary>
    public string File => SwiftText.LastPathComponent(Path);
}

public enum ScriptMode
{
    /// <summary>↵ runs it once with the typed text as $1.</summary>
    Run,
    /// <summary>It re-runs as you type, and each line of output is a row.</summary>
    List,
}

/// <summary>Finds scripts in <c>&lt;config dir&gt;/scripts</c> and reads their <c># lx.name:</c> and <c># lx.mode:</c> headers.</summary>
public static class ScriptIndex
{
    /// <summary>The scripts folder beside <paramref name="config"/>.</summary>
    public static string Directory(string? config = null) =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(config ?? Config.DefaultPath()) ?? "", "scripts");

    /// <summary>
    /// Every executable file directly in <paramref name="dir"/>, sorted by name. Hidden files are
    /// skipped. <paramref name="isExecutable"/> decides what runs; by default an execute bit on
    /// Unix, and on Windows an extension listed in <c>PATHEXT</c>.
    /// </summary>
    public static List<Script> Scan(string? dir = null, Func<string, bool>? isExecutable = null)
    {
        var folder = dir ?? Directory();
        var executable = isExecutable ?? IsExecutable;
        string[] children;
        try
        {
            children = System.IO.Directory.GetFileSystemEntries(folder).Select(SwiftText.LastPathComponent).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
        Array.Sort(children, SwiftText.CompareScalars);
        var scripts = new List<Script>();
        foreach (var file in children)
        {
            if (file.StartsWith('.')) continue;
            var path = System.IO.Path.Combine(folder, file);
            if (!System.IO.File.Exists(path) || !executable(path)) continue;
            var (name, mode) = ParseHeader(Head(path));
            var @base = SwiftText.DeletingPathExtension(file);
            scripts.Add(new Script(path, name ?? @base, mode));
        }
        return scripts;
    }

    /// <summary>Whether the file at <paramref name="path"/> can be run.</summary>
    public static bool IsExecutable(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var extensions = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD")
                .Split(';', StringSplitOptions.RemoveEmptyEntries);
            var extension = System.IO.Path.GetExtension(path);
            return extensions.Any(e => string.Equals(e, extension, StringComparison.OrdinalIgnoreCase));
        }
        const UnixFileMode anyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        return (System.IO.File.GetUnixFileMode(path) & anyExecute) != 0;
    }

    /// <summary>Reads <c>lx.name</c> and <c>lx.mode</c> from comments (<c>#</c>, <c>//</c> or <c>--</c>) in the first 10 lines.</summary>
    public static (string? Name, ScriptMode Mode) ParseHeader(string text)
    {
        string? name = null;
        var mode = ScriptMode.Run;
        foreach (var raw in text.Split('\n').Take(10))
        {
            // A script saved with \r\n line breaks keeps the \r, which is no blank to Trim.
            var line = SwiftText.Trim(raw.EndsWith('\r') ? raw[..^1] : raw);
            var leader = new[] { "#", "//", "--" }.FirstOrDefault(l => line.StartsWith(l, StringComparison.Ordinal));
            if (leader == null) continue;
            line = line[leader.Length..].TrimStart(' ', '\t');
            if (!line.StartsWith("lx.", StringComparison.Ordinal)) continue;
            int colon = line.IndexOf(':');
            if (colon < 0) continue;
            var key = line[3..colon];
            var value = SwiftText.Trim(line[(colon + 1)..]);
            switch (key)
            {
                case "name" when value.Length > 0: name = value; break;
                case "mode": mode = SwiftText.Lower(value) == "list" ? ScriptMode.List : ScriptMode.Run; break;
            }
        }
        return (name, mode);
    }

    /// <summary>The first 4 KB of the file, enough for the header without reading a large binary.</summary>
    private static string Head(string path)
    {
        try
        {
            using var stream = System.IO.File.OpenRead(path);
            var buffer = new byte[4096];
            int read = 0;
            while (read < buffer.Length)
            {
                int n = stream.Read(buffer, read, buffer.Length - read);
                if (n == 0) break;
                read += n;
            }
            return System.Text.Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
