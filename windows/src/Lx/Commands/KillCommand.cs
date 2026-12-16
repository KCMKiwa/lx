using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>kill [name]</c>: running apps by name, as Task Manager's Apps list shows them. Enter quits the
/// selection (closing its windows), Ctrl+Enter force quits it; either way its row goes at once and
/// the list stays for the next one. <c>kill :port</c> (or a bare number) lists the processes
/// listening on that TCP port instead; Enter asks them to end (<c>taskkill</c>), Ctrl+Enter ends
/// them at once.
/// </summary>
public sealed class KillCommand : ModeCommand
{
    private readonly IPortListenerSource ports = new WindowsPorts();
    /// <summary>The apps behind the rows last returned by <see cref="OutputFor"/>, with their names.</summary>
    private List<(Processes.App App, string Name)> shown = [];
    /// <summary>The listeners behind the rows instead, when the query was a port.</summary>
    private List<Listener>? listeners;
    /// <summary>
    /// Apps asked to quit and when, hidden while they shut down. One that refuses, say with a dialog
    /// for unsaved changes, comes back after a few seconds.
    /// </summary>
    private Dictionary<int, DateTimeOffset> quitting = [];
    private Dictionary<int, ImageSource?> icons = [];
    private Dictionary<int, string> names = [];

    public override string Id => "kill";
    public override string Name => "kill";
    public override string Prompt => "kill ›";
    public override string Placeholder => "running app or :port";
    public override ImageSource? Icon => Lx.Icon.Symbol("xmark.octagon");

    public override async Task<Output> OutputFor(string query, CancellationToken cancellation)
    {
        var now = DateTimeOffset.Now;
        quitting = quitting.Where(q => (now - q.Value).TotalSeconds < 5).ToDictionary(q => q.Key, q => q.Value);
        if (Ports.Port(query) is { } port) return await Listening(port, cancellation);
        listeners = null;
        var running = Processes.Running().Where(a => !quitting.ContainsKey(a.Pid)).Select(a => (App: a, Name: AppName(a.Pid))).ToList();
        shown = Ranker.Rank(running, query, r => r.Name, _ => 0);
        var pids = running.Select(r => r.App.Pid).ToHashSet();
        icons = icons.Where(i => pids.Contains(i.Key)).ToDictionary(i => i.Key, i => i.Value);
        names = names.Where(n => pids.Contains(n.Key)).ToDictionary(n => n.Key, n => n.Value);
        if (shown.Count == 0) return new Output.Text(running.Count == 0 ? "no apps running" : "no match");
        return new Output.Rows(shown.Select(r => new PanelRow(
            r.Name, hint: r.App.Hidden ? "hidden" : "", icon: IconFor(r.App.Pid), matches: Fuzzy.Positions(query, r.Name),
            id: r.App.Pid.ToString(CultureInfo.InvariantCulture))).ToList());
    }

    public override Action Submit(string query, int row) => Stop(row, force: false);

    public override IReadOnlyList<CommandAction> Actions(string query, int row)
    {
        if (listeners != null)
        {
            if (row < 0 || row >= listeners.Count) return [];
            return
            [
                new CommandAction("terminate", CommandKey.Enter, () => Stop(row, force: false)),
                new CommandAction("kill", CommandKey.Command('↵'), () => Stop(row, force: true)),
            ];
        }
        if (row < 0 || row >= shown.Count) return [];
        return
        [
            new CommandAction("quit", CommandKey.Enter, () => Stop(row, force: false)),
            new CommandAction("force quit", CommandKey.Command('↵'), () => Stop(row, force: true)),
        ];
    }

    private async Task<Output> Listening(int port, CancellationToken cancellation)
    {
        var found = (await ports.ListenersAsync(port, cancellation)).Where(l => !quitting.ContainsKey(l.Pid)).ToList();
        listeners = found;
        shown = [];
        if (found.Count == 0) return new Output.Text($"nothing listening on :{port}");
        var apps = Processes.Running().Select(a => a.Pid).ToHashSet();
        return new Output.Rows(found.Select(listener =>
        {
            var app = apps.Contains(listener.Pid);
            return new PanelRow(
                app ? AppName(listener.Pid) : listener.Command,
                hint: $"{listener.Pid} · {string.Join(" ", listener.Addresses)}",
                icon: (app ? IconFor(listener.Pid) : null) ?? Lx.Icon.Symbol("terminal"), id: $"pid {listener.Pid}");
        }).ToList());
    }

    private Action Stop(int row, bool force)
    {
        if (listeners != null)
        {
            if (row < 0 || row >= listeners.Count) return new Action.Stay();
            var listener = listeners[row];
            if ((force ? Processes.ForceQuit(listener.Pid) : Terminate(listener.Pid)) is { } problem)
            {
                return new Action.Show($"can't kill {listener.Command}: {problem}");
            }
            quitting[listener.Pid] = DateTimeOffset.Now;
            return new Action.Refresh();
        }
        if (row < 0 || row >= shown.Count) return new Action.Stay();
        var (app, name) = shown[row];
        if (!(force ? Processes.ForceQuit(app.Pid) == null : Processes.Quit(app)))
        {
            return new Action.Show($"{name} can't be {(force ? "force quit" : "quit")}");
        }
        quitting[app.Pid] = DateTimeOffset.Now;
        return new Action.Refresh();
    }

    /// <summary>
    /// Asks the process to end with <c>taskkill</c> without <c>/F</c>, the nearest thing to SIGTERM:
    /// it closes the process's windows, so a console program refuses. The reason when it failed.
    /// </summary>
    private static string? Terminate(int pid)
    {
        var taskkill = System.IO.Path.Combine(Environment.SystemDirectory, "taskkill.exe");
        var result = ProcessRunner.Run([taskkill, "/PID", pid.ToString(CultureInfo.InvariantCulture)], timeout: 5)
            .GetAwaiter().GetResult();
        if (result.Status == 0) return null;
        var error = string.Join(" ", SwiftText.Lines(result.Stderr + "\n" + result.Stdout).Select(SwiftText.Trim)
            .Where(l => l.Length > 0));
        return error.Length > 0 ? error : $"taskkill exited with status {result.Status}";
    }

    private string AppName(int pid)
    {
        if (names.TryGetValue(pid, out var cached)) return cached;
        var name = Processes.Name(pid) ?? "?";
        names[pid] = name;
        return name;
    }

    private ImageSource? IconFor(int pid)
    {
        if (icons.TryGetValue(pid, out var cached)) return cached;
        var image = Processes.ImagePath(pid) is { } path ? Lx.Icon.App(path) : null;
        icons[pid] = image;
        return image;
    }
}

/// <summary>
/// The processes listening on a TCP port, from Windows' TCP tables (<c>GetExtendedTcpTable</c>, IPv4
/// and IPv6), where the Mac asks <c>lsof</c>.
/// </summary>
internal sealed class WindowsPorts : IPortListenerSource
{
    public Task<IReadOnlyList<Listener>> ListenersAsync(int port, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<Listener>>(() =>
        {
            var rows = Table(ipv6: false).Concat(Table(ipv6: true)).ToList();
            return Ports.Listeners(rows, port, pid => Processes.ProcessName(pid) ?? "?");
        }, CancellationToken.None);

    private static List<(int Pid, string Address, int Port)> Table(bool ipv6)
    {
        var family = (uint)(ipv6 ? Win32.AF_INET6 : Win32.AF_INET);
        uint size = 0;
        try
        {
            var status = Win32.GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, Win32.TCP_TABLE_OWNER_PID_LISTENER, 0);
            // The table may grow between asking its size and reading it.
            for (int attempt = 0; attempt < 3 && status == Win32.ERROR_INSUFFICIENT_BUFFER; attempt++)
            {
                var buffer = Marshal.AllocHGlobal((int)size);
                try
                {
                    status = Win32.GetExtendedTcpTable(buffer, ref size, false, family, Win32.TCP_TABLE_OWNER_PID_LISTENER, 0);
                    if (status == Win32.NO_ERROR)
                    {
                        var bytes = new byte[size];
                        Marshal.Copy(buffer, bytes, 0, (int)size);
                        return Ports.ParseTcpTable(bytes, ipv6);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            if (status != Win32.NO_ERROR) Log.Error($"kill: GetExtendedTcpTable failed ({status})");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Error($"kill: {e.Message}");
        }
        return [];
    }
}
