using System.Globalization;

namespace Lx.Core;

/// <summary>A timer typed in the launcher, like <c>10m tea</c>, or an alarm like <c>14:30 tea</c>.</summary>
/// <param name="Seconds">For an alarm, the seconds left as of parsing.</param>
/// <param name="Label">The text after the duration or time.</param>
/// <param name="Until">When an alarm goes off; null for a plain timer.</param>
public sealed record TimerSpec(long Seconds, string Label, DateTimeOffset? Until = null);

public static class Countdown
{
    private static readonly Dictionary<string, int> Units = new()
    {
        ["h"] = 3600, ["hr"] = 3600, ["hrs"] = 3600, ["hour"] = 3600, ["hours"] = 3600,
        ["m"] = 60, ["min"] = 60, ["mins"] = 60, ["minute"] = 60, ["minutes"] = 60,
        ["s"] = 1, ["sec"] = 1, ["secs"] = 1, ["second"] = 1, ["seconds"] = 1,
    };

    /// <summary>
    /// Reads a duration from the start of <paramref name="text"/> and takes the rest as the label:
    /// <c>10m tea</c>, <c>1h30m</c>, <c>1h 30m</c>, <c>10 min</c>, <c>1.5h</c>. A bare number means
    /// minutes, or the next smaller unit after one, so <c>1h30</c> and <c>1m 30</c> work too. null
    /// without a duration of at least 1s, or with one of 1e15 s (31 million years) or more. A time of day instead, like <c>14:30</c>, <c>2pm</c>,
    /// <c>2:30 pm</c> or <c>at 7am</c>, makes an alarm for its next occurrence after
    /// <paramref name="now"/> in <paramref name="timeZone"/> (the local one by default).
    /// </summary>
    public static TimerSpec? Parse(string text, DateTimeOffset? now = null, TimeZoneInfo? timeZone = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var zone = timeZone ?? TimeZoneInfo.Local;
        var words = SwiftText.Words(text);
        if (Alarm(words, text, at, zone) is { } alarm) return alarm;
        double total = 0;
        int bare = 60;
        int index = 0;
        while (index < words.Count)
        {
            var word = words[index].Text;
            int used = 1;
            if (index + 1 < words.Count && word.All(IsNumeric)
                && Units.ContainsKey(SwiftText.Lower(words[index + 1].Text)))
            {
                word += words[index + 1].Text;
                used = 2;
            }
            if (Seconds(word, ref bare) is not { } seconds) break;
            total += seconds;
            index += used;
        }
        // Past 2^53 a double no longer counts whole seconds (and Swift's Int(_:) would trap).
        if (!(total < 1e15)) return null;
        long rounded = (long)Math.Round(total, MidpointRounding.AwayFromZero);
        if (index == 0 || rounded < 1) return null;
        var label = index < words.Count ? SwiftText.Trim(text[words[index].Start..]) : "";
        return new TimerSpec(rounded, label);
    }

    /// <summary>A duration as typed, like <c>1h 30m</c> or <c>45s</c>.</summary>
    public static string Format(long seconds)
    {
        var parts = new[] { (seconds / 3600, "h"), (seconds % 3600 / 60, "m"), (seconds % 60, "s") }
            .Where(p => p.Item1 > 0).Select(p => $"{p.Item1}{p.Item2}").ToList();
        return parts.Count == 0 ? "0s" : string.Join(" ", parts);
    }

    /// <summary>A time of day in 24-hour form, like <c>14:30</c>.</summary>
    public static string Time(DateTimeOffset date, TimeZoneInfo? timeZone = null)
    {
        var local = TimeZoneInfo.ConvertTime(date, timeZone ?? TimeZoneInfo.Local);
        return local.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>Time left on a clock, like <c>4:05</c> or <c>1:02:03</c>; never negative.</summary>
    public static string Clock(long seconds)
    {
        long s = Math.Max(0, seconds);
        var (h, m, rest) = (s / 3600, s % 3600 / 60, s % 60);
        return h > 0 ? $"{h}:{m:00}:{rest:00}" : $"{m}:{rest:00}";
    }

    /// <summary>An alarm if <paramref name="words"/> start with a time of day, optionally after <c>at</c>.</summary>
    private static TimerSpec? Alarm(List<(string Text, int Start)> words, string text, DateTimeOffset now, TimeZoneInfo zone)
    {
        int index = words.Count > 0 && SwiftText.Lower(words[0].Text) == "at" ? 1 : 0;
        if (index >= words.Count) return null;
        var word = SwiftText.Lower(words[index].Text);
        index += 1;
        if (index < words.Count && SwiftText.Lower(words[index].Text) is "am" or "pm")
        {
            word += SwiftText.Lower(words[index].Text);
            index += 1;
        }
        if (TimeOfDay(word) is not var (hour, minute)) return null;
        var until = NextDate(now, hour, minute, zone);
        var label = index < words.Count ? SwiftText.Trim(text[words[index].Start..]) : "";
        var seconds = (long)Math.Ceiling((until - now).TotalSeconds);
        return new TimerSpec(seconds, label, until);
    }

    /// <summary>
    /// <c>Calendar.nextDate(after:matching:matchingPolicy: .nextTime)</c> for an hour and minute:
    /// the first such time strictly after <paramref name="now"/>; a time skipped by a clock change
    /// moves to the end of the gap, a repeated one is its first occurrence.
    /// </summary>
    internal static DateTimeOffset NextDate(DateTimeOffset now, int hour, int minute, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        for (var day = local.Date; ; day = day.AddDays(1))
        {
            var candidate = DateTime.SpecifyKind(day.AddHours(hour).AddMinutes(minute), DateTimeKind.Unspecified);
            DateTimeOffset instant;
            if (zone.IsInvalidTime(candidate))
            {
                var later = candidate;
                while (zone.IsInvalidTime(later)) later = later.AddMinutes(1);
                later = new DateTime(later.Year, later.Month, later.Day, later.Hour, later.Minute, 0);
                instant = new DateTimeOffset(later, zone.GetUtcOffset(later));
            }
            else if (zone.IsAmbiguousTime(candidate))
            {
                var offsets = zone.GetAmbiguousTimeOffsets(candidate);
                var first = offsets.Max();
                instant = new DateTimeOffset(candidate, first);
            }
            else
            {
                instant = new DateTimeOffset(candidate, zone.GetUtcOffset(candidate));
            }
            if (instant > now) return instant.ToUniversalTime();
        }
    }

    /// <summary>Hour and minute in <c>14:30</c>, <c>2pm</c> or <c>2:30pm</c>.</summary>
    private static (int, int)? TimeOfDay(string word)
    {
        var rest = word;
        string? meridiem = null;
        foreach (var suffix in new[] { "am", "pm" })
        {
            if (!rest.EndsWith(suffix, StringComparison.Ordinal)) continue;
            meridiem = suffix;
            rest = rest[..^2];
            break;
        }
        var parts = rest.Split(':');
        if (parts.Length is < 1 or > 2) return null;
        if (!(parts.Length == 2 || meridiem != null)) return null;
        if (!parts.All(p => p.Length > 0 && p.Length <= 2 && p.All(char.IsAsciiDigit))) return null;
        if (!(parts.Length == 1 || parts[1].Length == 2)) return null;
        int hour = int.Parse(parts[0], CultureInfo.InvariantCulture);
        int minute = parts.Length == 2 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
        if (minute is < 0 or >= 60) return null;
        if (meridiem != null)
        {
            if (hour is < 1 or > 12) return null;
            hour = hour % 12 + (meridiem == "pm" ? 12 : 0);
        }
        if (hour is < 0 or >= 24) return null;
        return (hour, minute);
    }

    private static bool IsNumeric(char c) => char.IsAsciiDigit(c) || c == '.';

    /// <summary>
    /// Seconds in one word like <c>10m</c>, <c>1h30m</c>, <c>1h30</c> or <c>5</c>. <paramref name="bare"/>
    /// is the unit a number without one means; it steps down after each unit.
    /// </summary>
    private static double? Seconds(string word, ref int bare)
    {
        var rest = word;
        double total = 0;
        while (rest.Length > 0)
        {
            int n = 0;
            while (n < rest.Length && IsNumeric(rest[n])) n++;
            var number = rest[..n];
            if (number.Length == 0 || SwiftText.ParseDouble(number) is not { } value) return null;
            rest = rest[n..];
            var letters = SwiftText.Characters(rest).TakeWhile(SwiftText.IsLetter).ToList();
            var name = string.Concat(letters);
            rest = rest[name.Length..];
            int unit;
            if (name.Length == 0)
            {
                if (rest.Length > 0) return null;
                unit = bare;
            }
            else
            {
                if (!Units.TryGetValue(SwiftText.Lower(name), out var known)) return null;
                unit = known;
            }
            total += value * unit;
            bare = Math.Max(1, unit / 60);
        }
        return total;
    }
}
