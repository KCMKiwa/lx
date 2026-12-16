namespace Lx.Core;

/// <summary>
/// How Windows runs a script, where there is no shebang and <c>/usr/bin/env</c>: programs and
/// batch files by themselves, PowerShell scripts through <c>powershell</c>, Python through
/// <c>py</c> or <c>python</c>, Windows Script Host files through <c>cscript</c>.
/// </summary>
public static class ScriptLauncher
{
    /// <summary>What Windows runs when <c>PATHEXT</c> is not set.</summary>
    public const string DefaultPathExt = ".COM;.EXE;.BAT;.CMD;.VBS;.VBE;.JS;.JSE;.WSF;.WSH;.MSC";

    private static readonly string[] Python = [".py", ".pyw"];
    private static readonly string[] ScriptHost = [".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh"];

    /// <summary>
    /// Whether the file at <paramref name="path"/> is a script lx can run: an extension in
    /// <paramref name="pathExt"/>, or <c>.ps1</c>, or <c>.py</c> when Python is installed
    /// (<paramref name="hasPython"/>).
    /// </summary>
    public static bool IsRunnable(string path, string? pathExt, bool hasPython)
    {
        var extension = System.IO.Path.GetExtension(path);
        if (extension.Length == 0) return false;
        if (Is(extension, ".ps1")) return true;
        if (Python.Any(p => Is(extension, p))) return hasPython;
        return Extensions(pathExt).Any(e => Is(extension, e)) && !Is(extension, ".msc");
    }

    /// <summary>
    /// The program and arguments that run <paramref name="path"/> with <paramref name="argument"/> as
    /// its one argument; null when it needs an interpreter that <paramref name="find"/> (a program
    /// name to its full path, or null) cannot find.
    /// </summary>
    public static (string FileName, List<string> Arguments)? Command(
        string path, string argument, Func<string, string?> find)
    {
        var extension = System.IO.Path.GetExtension(path);
        if (Is(extension, ".ps1"))
        {
            return (find("powershell.exe") ?? "powershell.exe",
                ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", path, argument]);
        }
        if (Python.Any(p => Is(extension, p)))
        {
            var python = find("py.exe") ?? find("python.exe") ?? find("python3.exe");
            return python == null ? null : (python, [path, argument]);
        }
        if (ScriptHost.Any(s => Is(extension, s)))
        {
            return (find("cscript.exe") ?? "cscript.exe", ["//nologo", path, argument]);
        }
        return (path, [argument]);
    }

    /// <summary>
    /// The first <paramref name="name"/> in a folder of <paramref name="pathVariable"/> (<c>PATH</c>),
    /// tried as given and with each of <paramref name="pathExt"/>'s extensions; null when none
    /// exists. <paramref name="exists"/> checks a file, for tests.
    /// </summary>
    public static string? FindOnPath(
        string name, string? pathVariable, string? pathExt, Func<string, bool>? exists = null)
    {
        var check = exists ?? File.Exists;
        var hasExtension = System.IO.Path.GetExtension(name).Length > 0;
        foreach (var dir in (pathVariable ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var folder = dir.Trim().Trim('"');
            if (folder.Length == 0) continue;
            var candidate = System.IO.Path.Combine(folder, name);
            if (hasExtension && check(candidate)) return candidate;
            if (hasExtension) continue;
            foreach (var extension in Extensions(pathExt))
            {
                if (check(candidate + extension)) return candidate + extension;
            }
        }
        return null;
    }

    private static IEnumerable<string> Extensions(string? pathExt) =>
        (string.IsNullOrEmpty(pathExt) ? DefaultPathExt : pathExt)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool Is(string extension, string other) =>
        string.Equals(extension, other, StringComparison.OrdinalIgnoreCase);
}
