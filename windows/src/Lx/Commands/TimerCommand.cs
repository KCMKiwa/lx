using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>timer [duration] [label]</c>, like <c>timer 10m tea</c>, or <c>timer [time] [label]</c>, like
/// <c>timer 14:30 tea</c>: a notification with a sound when the time is up. Inside the mode, running
/// timers tick down with the time left and Ctrl+Backspace cancels one.
/// </summary>
public sealed class TimerCommand : ModeCommand
{
    private readonly Timers timers;
    /// <summary>What the rows last returned by <see cref="OutputFor"/> stand for.</summary>
    private TimerSpec? spec;
    private List<RunningTimer> shown = [];

    internal TimerCommand(Timers timers)
    {
        this.timers = timers;
    }

    public override string Id => "timer";
    public override string Name => "timer";
    public override string Prompt => "timer ›";
    public override string Placeholder => "duration or time and label, like 10m tea or 14:30";
    public override ImageSource? Icon => Lx.Icon.Symbol("timer");

    /// <summary><c>timer 10m tea</c> Enter in the launcher starts it at once; without a duration it enters the mode.</summary>
    public override Action Run(string argument) =>
        Countdown.Parse(argument) is { } parsed ? Start(parsed) : new Action.Enter(this, argument);

    public override Task<Output> OutputFor(string query, CancellationToken cancellation)
    {
        spec = Countdown.Parse(query);
        timers.Reload();
        var text = SwiftText.Trim(query);
        shown = timers.Running.ToList();
        if (spec == null && text.Length > 0)
        {
            shown = shown.Where(t => t.Label.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToList();
        }
        var rows = new List<PanelRow>();
        if (spec != null) rows.Add(new PanelRow(Describe(spec), hint: "start", icon: Icon, id: "start"));
        var now = DateTimeOffset.Now;
        rows.AddRange(shown.Select(t => new PanelRow(t.Title, hint: $"{t.Left(now)} left", icon: Icon, id: t.Id)));
        if (rows.Count == 0)
        {
            return Task.FromResult<Output>(new Output.Text(
                text.Length == 0 ? "no timers running" : $"no duration in “{text}”, try 10m, 1h30 or 14:30"));
        }
        return Task.FromResult<Output>(new Output.Rows(rows));
    }

    public override Action Submit(string query, int row) =>
        row == 0 && spec is { } parsed ? Start(parsed) : new Action.Stay();

    public override IReadOnlyList<CommandAction> Actions(string query, int row)
    {
        if (row == 0 && spec != null)
        {
            return [new CommandAction("start", CommandKey.Enter, () => Submit(query, 0))];
        }
        var index = row - (spec == null ? 0 : 1);
        if (index < 0 || index >= shown.Count) return [];
        var id = shown[index].Id;
        return
        [
            new CommandAction("cancel", CommandKey.Command('⌫'), () =>
            {
                timers.Cancel(id);
                return new Action.Refresh();
            }),
        ];
    }

    private Action Start(TimerSpec parsed)
    {
        var running = timers;
        return new Action.Wait(() =>
        {
            if (running.Start(parsed) is { } problem) return Task.FromResult<Action>(new Action.Show(problem));
            return Task.FromResult<Action>(new Action.Toast("started " + Describe(parsed)));
        });
    }

    /// <summary>Like <c>tea · 10m</c>, <c>10m timer</c> or, for an alarm, <c>tea · 14:30 in 1h 5m</c>.</summary>
    private static string Describe(TimerSpec parsed)
    {
        if (parsed.Until is not { } until)
        {
            var length = Countdown.Format(parsed.Seconds);
            return parsed.Label.Length == 0 ? $"{length} timer" : $"{parsed.Label} · {length}";
        }
        // Whole minutes, rounded up, so 14:30 at 13:00:20 reads "in 1h 30m".
        var alarm = $"{Countdown.Time(until)} in {Countdown.Format((parsed.Seconds + 59) / 60 * 60)}";
        return parsed.Label.Length == 0 ? alarm : $"{parsed.Label} · {alarm}";
    }
}
