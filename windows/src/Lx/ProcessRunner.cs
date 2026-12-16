using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Lx.Core;

namespace Lx;

/// <summary>Runs a script or tool off the UI thread with a time limit and collects its output.</summary>
internal static class ProcessRunner
{
    public sealed record Result(int Status, string Stdout, string Stderr, bool TimedOut = false);

    /// <summary>
    /// Runs <paramref name="arguments"/>, the program first, found on a PATH with
    /// <c>~/.local/bin</c> added; the Mac goes through <c>/usr/bin/env</c> for the same. Cancelling
    /// <paramref name="cancellation"/> ends the process.
    /// </summary>
    public static Task<Result> Run(
        IReadOnlyList<string> arguments, double timeout = 10, CancellationToken cancellation = default) =>
        Task.Run(() => Job(arguments, timeout, cancellation), CancellationToken.None);

    /// <summary>PATH for the processes lx starts: <c>~/.local/bin</c>, then the user's own.</summary>
    public static readonly string Path = string.Join(System.IO.Path.PathSeparator,
        new[] { System.IO.Path.Combine(AppPaths.Home, ".local", "bin"), Environment.GetEnvironmentVariable("PATH") ?? "" }
            .Where(p => p.Length > 0));

    /// <summary>The full path of <paramref name="program"/> on <see cref="Path"/>, or null.</summary>
    public static string? Find(string program) =>
        ScriptLauncher.FindOnPath(program, Path, Environment.GetEnvironmentVariable("PATHEXT"));

    private static Result Job(IReadOnlyList<string> arguments, double timeout, CancellationToken cancellation)
    {
        if (arguments.Count == 0) return new Result(-1, "", "nothing to run");
        if (cancellation.IsCancellationRequested) return new Result(-1, "", "cancelled");
        var program = arguments[0];
        if (!System.IO.Path.IsPathRooted(program)) program = Find(program) ?? program;
        var info = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = AppPaths.Home,
        };
        foreach (var argument in arguments.Skip(1)) info.ArgumentList.Add(argument);
        info.Environment["PATH"] = Path;

        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return new Result(-1, "", e.Message);
        }
        // No input: the script reads end of file, as from /dev/null.
        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }
        using var registration = cancellation.Register(() => Kill(process));

        // Both pipes are drained at once, so a chatty stderr cannot block the process.
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var output = Task.WhenAll(stdout, stderr);
        var timedOut = false;
        if (!output.Wait(TimeSpan.FromSeconds(timeout)))
        {
            timedOut = true;
            Kill(process);
            if (!output.Wait(TimeSpan.FromSeconds(1)))
            {
                // A child that outlives it may still hold the pipes open; give up on the output.
                return new Result(-1, "", "", TimedOut: true);
            }
        }
        process.WaitForExit();
        return new Result(process.ExitCode, stdout.Result, stderr.Result, timedOut);
    }

    /// <summary>Ends the process and everything it started.</summary>
    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        {
        }
    }
}
