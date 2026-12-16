using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// A script: Enter runs it with the typed text as its argument. Its output shows in the panel;
/// with none the panel closes, and a failure shows stderr.
/// </summary>
public sealed class ScriptCommand : Command
{
    private readonly string path;

    public ScriptCommand(Script script)
    {
        Id = $"script:{script.File}";
        Name = script.Name;
        path = script.Path;
    }

    public override string Id { get; }
    public override string Name { get; }
    public override string Hint => "script";
    public override bool TakesArgument => true;
    public override ImageSource? Icon => Lx.Icon.Symbol("terminal");

    /// <summary>The launcher commands for the scripts in <c>&lt;config dir&gt;/scripts</c>.</summary>
    public static List<Command> All(IEnumerable<Script> scripts) =>
        scripts.Select(s => s.Mode == ScriptMode.List ? new ScriptListCommand(s) : (Command)new ScriptCommand(s)).ToList();

    public override Action Run(string argument)
    {
        var path = this.path;
        return new Action.Wait(async () =>
        {
            // Not cancelled, so typing on or closing the panel drops the output but not the run.
            var result = await Run(path, argument, CancellationToken.None);
            if (result.TimedOut) return new Action.Show("timed out after 10 s");
            if (result.Status != 0)
            {
                var error = SwiftText.TrimAll(result.Stderr);
                return new Action.Show(error.Length == 0 ? $"exited with status {result.Status}" : error);
            }
            var output = TrimNewlines(result.Stdout);
            return output.Length == 0 ? new Action.Close() : new Action.Show(output);
        });
    }

    /// <summary><c>trimmingCharacters(in: .newlines)</c>.</summary>
    internal static string TrimNewlines(string text)
    {
        int start = 0, end = text.Length;
        while (start < end && SwiftText.IsNewlineSet(text[start])) start++;
        while (end > start && SwiftText.IsNewlineSet(text[end - 1])) end--;
        return text[start..end];
    }

    /// <summary>
    /// Runs the script at <paramref name="path"/> with <paramref name="argument"/>, through the
    /// interpreter its extension needs, where the Mac follows the shebang.
    /// </summary>
    internal static Task<ProcessRunner.Result> Run(string path, string argument, CancellationToken cancellation)
    {
        if (ScriptLauncher.Command(path, argument, ProcessRunner.Find) is not { } command)
        {
            return Task.FromResult(new ProcessRunner.Result(-1, "", "no Python to run it"));
        }
        return ProcessRunner.Run([command.FileName, .. command.Arguments], cancellation: cancellation);
    }
}

/// <summary>
/// A script with <c># lx.mode: list</c>: it re-runs as you type with the query as its argument,
/// each line of its output is a row, and Enter copies the selected line.
/// </summary>
public sealed class ScriptListCommand : ModeCommand
{
    private readonly string path;
    private List<string> lines = [];

    public ScriptListCommand(Script script)
    {
        Id = $"script:{script.File}";
        Name = script.Name;
        Prompt = $"{script.Name} ›";
        path = script.Path;
    }

    public override string Id { get; }
    public override string Name { get; }
    public override string Hint => "script";
    public override string Prompt { get; }
    public override string Placeholder => "";
    public override bool Fallback => true;
    public override ImageSource? Icon => Lx.Icon.Symbol("terminal");

    public override async Task<Output> OutputFor(string query, CancellationToken cancellation)
    {
        var result = await ScriptCommand.Run(path, query, cancellation);
        if (result.TimedOut) return new Output.Text("timed out after 10 s");
        if (result.Status != 0)
        {
            var error = SwiftText.TrimAll(result.Stderr);
            return new Output.Text(error.Length == 0 ? $"exited with status {result.Status}" : error);
        }
        if (cancellation.IsCancellationRequested) return new Output.None();
        lines = SwiftText.Lines(result.Stdout).Where(l => SwiftText.Trim(l).Length > 0).ToList();
        return new Output.Rows(lines.Select(l => new PanelRow(l, id: l)).ToList());
    }

    public override Action Submit(string query, int row) =>
        row >= 0 && row < lines.Count ? new Action.Copy(lines[row]) : new Action.Stay();

    public override IReadOnlyList<CommandAction> Actions(string query, int row)
    {
        if (row < 0 || row >= lines.Count) return [];
        return [new CommandAction("copy", CommandKey.Enter, () => Submit(query, row))];
    }
}
