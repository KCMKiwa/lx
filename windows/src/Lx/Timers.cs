using System.Windows.Threading;
using Lx.Core;

namespace Lx;

/// <summary>
/// Running timers. Each is a toast Windows holds until its time, so it goes off even if lx quit,
/// and an entry in <c>timers.json</c>, so lx lists and counts it down again after a restart (the
/// Mac reads both back from its pending notifications). Shared by the <c>timer</c> command and the
/// tray countdown.
/// </summary>
internal sealed class Timers
{
    private static readonly string File = System.IO.Path.Combine(AppPaths.Support, "timers.json");

    /// <summary>Soonest first, as of the last <see cref="Reload"/>, <see cref="Start"/> or <see cref="Cancel"/>.</summary>
    public IReadOnlyList<RunningTimer> Running { get; private set; } = [];

    /// <summary>Called whenever <see cref="Running"/> may have changed.</summary>
    public System.Action? OnChange { get; set; }

    public void Reload()
    {
        Running = Read();
        OnChange?.Invoke();
    }

    /// <summary>Schedules the toast and keeps the timer. Returns why it failed, or null.</summary>
    public string? Start(TimerSpec spec)
    {
        // An alarm counts from now, not from when it was typed, and is named by its time.
        var now = DateTimeOffset.Now;
        var notice = TimerNotice.For(spec, now);
        var end = now.AddSeconds(notice.Seconds);
        // Short, for the toast's tag.
        var id = "lx" + Guid.NewGuid().ToString("N")[..12];
        if (Notifications.Schedule(id, notice.ToastXml(), end) is { } problem) return problem;
        if (Write([.. Read(), new RunningTimer(id, notice.Label, notice.Seconds, end)]) is { } error)
        {
            Notifications.Unschedule(id);
            return $"can't start the timer: {error}";
        }
        Reload();
        return null;
    }

    public void Cancel(string id)
    {
        Notifications.Unschedule(id);
        Write(Read().Where(t => t.Id != id));
        Running = Running.Where(t => t.Id != id).ToList();
        OnChange?.Invoke();
    }

    private static List<RunningTimer> Read()
    {
        try
        {
            return TimerFile.Decode(System.IO.File.ReadAllText(File), DateTimeOffset.Now);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Saves the timers; why it could not, or null.</summary>
    private static string? Write(IEnumerable<RunningTimer> timers)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Support);
            var temporary = File + ".tmp";
            System.IO.File.WriteAllText(temporary, TimerFile.Encode(timers));
            System.IO.File.Move(temporary, File, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"timers: {e.Message}");
            return e.Message;
        }
    }
}

/// <summary>
/// The tray countdown to the soonest timer, there only while one runs: the time left drawn into the
/// icon, the Mac's menu bar title as its tooltip. Its menu cancels timers.
/// </summary>
internal sealed class TimerMenu
{
    private readonly Timers timers;
    private StatusItem? item;
    private DispatcherTimer? ticker;

    public TimerMenu(Timers timers)
    {
        this.timers = timers;
        timers.OnChange = Update;
    }

    /// <summary>Every second while a timer runs, e.g. to tick the <c>timer</c> list.</summary>
    public System.Action? OnTick { get; set; }

    private void Update()
    {
        if (timers.Running.Count == 0)
        {
            ticker?.Stop();
            ticker = null;
            item?.Dispose();
            item = null;
            return;
        }
        if (item == null)
        {
            item = new StatusItem("timer", "") { Menu = Menu };
        }
        if (ticker == null)
        {
            ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            ticker.Tick += (_, _) => Tick();
            ticker.Start();
        }
        Render();
    }

    private void Tick()
    {
        // A timer that is up has gone off and leaves the list.
        if (timers.Running.Any(t => t.End <= DateTimeOffset.Now)) timers.Reload();
        Render();
        OnTick?.Invoke();
    }

    private void Render()
    {
        if (item == null || timers.Running.Count == 0) return;
        var now = DateTimeOffset.Now;
        item.Title = TimerTray.Title(timers.Running, now);
        item.Badge = TimerTray.Badge(timers.Running[0].SecondsLeft(now));
    }

    private IReadOnlyList<(string Title, System.Action Run)> Menu()
    {
        var several = timers.Running.Count > 1;
        return timers.Running.Select(timer =>
            (TimerTray.CancelTitle(timer, several), (System.Action)(() => timers.Cancel(timer.Id)))).ToList();
    }
}
