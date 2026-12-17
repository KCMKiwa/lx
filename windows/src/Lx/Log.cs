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

/// <summary>
/// Times the phases of one piece of UI work, like opening the panel, and logs them when the whole
/// took longer than <see cref="SlowMs"/>, so a slow report can be told apart from the log.
/// </summary>
internal sealed class PhaseTimer
{
    public const long SlowMs = 200;

    private readonly string what;
    private readonly long start = Stopwatch.GetTimestamp();
    private readonly long queued;
    private readonly List<string> phases = [];
    private long last;

    /// <param name="what">What is timed, like <c>open</c>.</param>
    /// <param name="queued">Milliseconds spent before it started, waiting in the message queue; null leaves it out.</param>
    public PhaseTimer(string what, long? queued = null)
    {
        this.what = what;
        last = start;
        if (queued is { } wait)
        {
            this.queued = wait;
            phases.Add($"queued {wait}");
        }
    }

    /// <summary>Ends the phase named <paramref name="phase"/>, which ran since the last mark.</summary>
    public void Mark(string phase)
    {
        var now = Stopwatch.GetTimestamp();
        phases.Add($"{phase} {Milliseconds(last, now)}");
        last = now;
    }

    /// <summary>Logs the phases, with <paramref name="note"/>, if the whole was slow.</summary>
    public void Finish(string? note = null)
    {
        var total = queued + Milliseconds(start, Stopwatch.GetTimestamp());
        if (total <= SlowMs) return;
        var details = string.Join(", ", phases);
        if (note != null) details = details.Length == 0 ? note : $"{details}; {note}";
        Log.Info(details.Length == 0 ? $"slow {what}: {total} ms" : $"slow {what}: {total} ms ({details})");
    }

    /// <summary>
    /// Marks <c>render</c> and finishes once <paramref name="dispatcher"/> has laid out, drawn and
    /// handled the input waiting, when the panel takes keys.
    /// </summary>
    public void FinishWhenDrawn(System.Windows.Threading.Dispatcher dispatcher) =>
        dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () =>
        {
            Mark("render");
            Finish();
        });

    private static long Milliseconds(long from, long to) => (long)Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;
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
