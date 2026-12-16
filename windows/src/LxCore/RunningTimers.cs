using System.Security;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lx.Core;

/// <summary>
/// A running timer: <c>Timers.Running</c> in <c>Timers.swift</c>. The Mac reads them back from the
/// pending notifications; Windows keeps them in a file (<see cref="TimerFile"/>) next to the
/// scheduled toasts.
/// </summary>
/// <param name="Seconds">The length it was started with; for an alarm, the seconds until it.</param>
/// <param name="End">When it is up.</param>
public sealed record RunningTimer(string Id, string Label, long Seconds, DateTimeOffset End)
{
    /// <summary>The label, or the length when there is none, like <c>10m timer</c>.</summary>
    public string Title => Label.Length == 0 ? Countdown.Format(Seconds) + " timer" : Label;

    /// <summary>The time left as a clock, like <c>4:05</c>, rounded up to the second.</summary>
    public string Left(DateTimeOffset now) => Countdown.Clock(SecondsLeft(now));

    /// <summary>Whole seconds left, rounded up; negative once it is up.</summary>
    public long SecondsLeft(DateTimeOffset now) => (long)Math.Ceiling((End - now).TotalSeconds);
}

/// <summary>What a new timer's notification says and when it goes off: the start of <c>Timers.start</c>.</summary>
/// <param name="Seconds">From now until it is up: an alarm counts from now, not from when it was typed.</param>
/// <param name="Label">The label to keep; an alarm without one is named by its time.</param>
public sealed record TimerNotice(long Seconds, string Label, string Title, string Body)
{
    public static TimerNotice For(TimerSpec spec, DateTimeOffset now, TimeZoneInfo? timeZone = null)
    {
        var seconds = spec.Seconds;
        var label = spec.Label;
        string body;
        if (spec.Until is { } until)
        {
            seconds = Math.Max(1, (long)Math.Ceiling((until - now).TotalSeconds));
            var time = Countdown.Time(until, timeZone);
            if (label.Length == 0) label = time;
            body = $"it's {time}";
        }
        else
        {
            body = $"{Countdown.Format(seconds)} timer is up";
        }
        return new TimerNotice(seconds, label, label.Length == 0 ? "timer" : label, body);
    }

    /// <summary>The toast's XML: the title, then the body, with the default sound.</summary>
    public string ToastXml() =>
        "<toast><visual><binding template=\"ToastGeneric\">"
        + $"<text>{SecurityElement.Escape(Title)}</text><text>{SecurityElement.Escape(Body)}</text>"
        + "</binding></visual></toast>";
}

/// <summary>The running timers as lx keeps them on Windows: a JSON array in <c>timers.json</c>.</summary>
public static class TimerFile
{
    public static string Encode(IEnumerable<RunningTimer> timers)
    {
        var array = new JsonArray();
        foreach (var timer in timers)
        {
            array.Add(new JsonObject
            {
                ["id"] = timer.Id,
                ["label"] = timer.Label,
                ["seconds"] = timer.Seconds,
                ["end"] = timer.End.ToUnixTimeMilliseconds() / 1000.0,
            });
        }
        return array.ToJsonString();
    }

    /// <summary>
    /// The timers still running at <paramref name="now"/>, soonest first. Entries it cannot read are
    /// skipped; a broken file reads as none.
    /// </summary>
    public static List<RunningTimer> Decode(string json, DateTimeOffset now)
    {
        var timers = new List<RunningTimer>();
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return timers;
        }
        if (root is not JsonArray array) return timers;
        foreach (var node in array)
        {
            if (node is not JsonObject item) continue;
            try
            {
                var id = item["id"]?.GetValue<string>();
                var end = item["end"]?.GetValue<double>();
                if (id == null || end is not { } seconds || !double.IsFinite(seconds)) continue;
                if (seconds is < -62135596800 or > 253402300799) continue;
                var timer = new RunningTimer(
                    id, item["label"]?.GetValue<string>() ?? "", item["seconds"]?.GetValue<long>() ?? 0,
                    DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(seconds * 1000)));
                if (timer.End > now) timers.Add(timer);
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException)
            {
            }
        }
        return timers.OrderBy(t => t.End).ToList();
    }
}

/// <summary>
/// The countdown the Mac shows in the menu bar, for the Windows tray: the notification area shows
/// no text beside an icon, so the icon itself carries <see cref="Badge"/> and its tooltip
/// <see cref="Title"/>.
/// </summary>
public static class TimerTray
{
    /// <summary>
    /// The menu bar title of <c>TimerMenu.render</c> without its leading space: the soonest timer's
    /// label (cut at 16 characters), the time left and how many more run, like <c>tea 4:05 +1</c>.
    /// </summary>
    public static string Title(IReadOnlyList<RunningTimer> running, DateTimeOffset now)
    {
        if (running.Count == 0) return "";
        var soonest = running[0];
        var more = running.Count > 1 ? $" +{running.Count - 1}" : "";
        var label = SwiftText.Count(soonest.Label) > 16 ? SwiftText.Prefix(soonest.Label, 15) + "…" : soonest.Label;
        return (label.Length == 0 ? "" : $"{label} ") + soonest.Left(now) + more;
    }

    /// <summary>
    /// At most three characters for the tray icon: seconds under a minute (<c>59s</c>), else
    /// minutes up to 99 (<c>12m</c>), hours up to 99 (<c>5h</c>), then days (<c>3d</c>), each
    /// rounded up so it never reads 0 before the time is up.
    /// </summary>
    public static string Badge(long seconds)
    {
        var s = Math.Max(0, seconds);
        if (s < 60) return $"{s}s";
        var minutes = (s + 59) / 60;
        if (minutes <= 99) return $"{minutes}m";
        var hours = (s + 3599) / 3600;
        if (hours <= 99) return $"{hours}h";
        var days = (s + 86399) / 86400;
        return days <= 99 ? $"{days}d" : "99d";
    }

    /// <summary>The menu entry cancelling <paramref name="timer"/>: <c>cancel</c>, or with several, <c>cancel tea</c>.</summary>
    public static string CancelTitle(RunningTimer timer, bool several) => several ? $"cancel {timer.Title}" : "cancel";
}
