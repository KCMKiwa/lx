using System.Diagnostics;

namespace Lx;

/// <summary>
/// lx's log, <c>Logger(subsystem: "com.github.xrzks.lx")</c> on the Mac: lines appended to
/// <c>%LOCALAPPDATA%\lx\lx.log</c>, which starts over past 1 MB, and the debugger's output.
/// </summary>
internal static class Log
{
    private static readonly object Lock = new();
    private static readonly string File = Path.Combine(AppPaths.Support, "lx.log");

    public static void Error(string message) => Write("error", message);

    public static void Info(string message) => Write("info", message);

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}";
        Debug.WriteLine(line);
        lock (Lock)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Support);
                var info = new FileInfo(File);
                if (info.Exists && info.Length > 1_000_000) info.Delete();
                System.IO.File.AppendAllText(File, line + Environment.NewLine);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}

/// <summary>Where lx keeps its data on Windows: <c>~/Library/Application Support/lx</c> on the Mac.</summary>
internal static class AppPaths
{
    /// <summary><c>%LOCALAPPDATA%\lx</c>: the database, clipboard images, currency rates and the log.</summary>
    public static string Support { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "lx");

    /// <summary>The user's home folder, where scripts run.</summary>
    public static string Home { get; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
