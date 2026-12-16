namespace Lx.Core;

/// <summary>
/// Edits <c>config.toml</c> line by line, keeping comments, order and everything it does not touch.
/// Every edit is checked with <see cref="Config.Parse"/>, so a save never leaves a broken file.
/// </summary>
public sealed class ConfigFile : IEquatable<ConfigFile>
{
    private readonly List<string> lines;
    private readonly Platform? platform;

    public IReadOnlyList<string> Lines => lines;

    /// <summary>
    /// The file's line break, kept when it is written back: <c>\r\n</c> when its first line ends
    /// that way, as Windows editors write it, else <c>\n</c>.
    /// </summary>
    public string LineEnding { get; }

    public ConfigFile(string text, Platform? platform = null)
    {
        this.platform = platform;
        int firstBreak = text.IndexOf('\n');
        LineEnding = firstBreak > 0 && text[firstBreak - 1] == '\r' ? "\r\n" : "\n";
        // Split on \n and drop the \r of each \r\n, so no \r ends up in a key or value.
        lines = text.Length == 0 ? [] : [.. text.Split('\n').Select(l => l.EndsWith('\r') ? l[..^1] : l)];
        if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
    }

    /// <summary>The file at <paramref name="path"/>, or an empty one when it does not exist yet.</summary>
    public static ConfigFile Load(string path, Platform? platform = null)
    {
        try
        {
            return new ConfigFile(File.ReadAllText(path, new System.Text.UTF8Encoding(false, true)), platform);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            return new ConfigFile("", platform);
        }
    }

    /// <summary>The file's text, with its own line breaks.</summary>
    public string Text => lines.Count == 0 ? "" : string.Join(LineEnding, lines) + LineEnding;

    /// <summary>
    /// What <c>init config</c> writes: the clipboard and settings hotkeys, and every other option
    /// commented out at its default.
    /// </summary>
    public static string Starter => StarterFor(Platforms.Current);

    /// <summary><see cref="Starter"/> with the platform's default launcher hotkey.</summary>
    public static string StarterFor(Platform platform) => $$"""
        # lx settings. Changes apply within two seconds of saving.

        # launcher_hotkey = "{{Config.DefaultLauncherHotkey(platform)}}"
        # clipboard_history = false
        # launch_at_login = true
        # icons = true
        # search_url = "https://duckduckgo.com/?q={query}"

        [quicklinks]
        # gh = "https://github.com/search?q={query}"

        [hotkeys]
        "shift+cmd+v" = "clipboard history"

        [panel_hotkeys]
        "cmd+," = "lx settings"

        [aliases]
        # gt = "Ghostty"

        """.Replace("\r\n", "\n");

    /// <summary>The config this text describes.</summary>
    public Config Parse() => Config.Parse(Text, platform);

    /// <summary>Writes the file, creating its folder. Throws without writing when it does not parse.</summary>
    public void Save(string path)
    {
        _ = Parse();
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // Atomically, as Foundation's write(to:atomically:) does.
        var temp = path + ".lx-" + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temp, Text, new System.Text.UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    // MARK: - Edits

    /// <summary>
    /// Sets a top-level <paramref name="key"/>, replacing its line or adding one after the other
    /// top-level keys; null removes it, so the default applies.
    /// </summary>
    public void Set(string key, Value? value)
    {
        int end = FirstTable ?? lines.Count;
        int? found = null;
        for (int i = 0; i < end; i++)
        {
            if (KeyOf(lines[i]) == key) { found = i; break; }
        }
        var line = value == null ? null : $"{key} = {value.Toml}";
        switch (found, line)
        {
            case ({ } i, { } l): lines[i] = l; break;
            case ({ } i, null): lines.RemoveAt(i); break;
            case (null, { } l):
                int? last = null;
                for (int i = end - 1; i >= 0; i--)
                {
                    if (KeyOf(lines[i]) != null) { last = i; break; }
                }
                if (last is { } after)
                {
                    lines.Insert(after + 1, l);
                }
                else if (FirstTable is { } table)
                {
                    lines.InsertRange(table, [l, ""]);
                }
                else
                {
                    lines.Add(l);
                }
                break;
            case (null, null): break;
        }
    }

    /// <summary>
    /// Sets <paramref name="key"/> in <c>[table]</c>, adding the table at the end when missing. With
    /// <paramref name="replacing"/>, that entry is rewritten in place, so renaming keeps its position.
    /// </summary>
    public void SetEntry(string table, string key, string value, string? replacing = null)
    {
        var line = $"{TomlKey(key)} = {new Value.String(value).Toml}";
        var (lower, upper) = EnsureTable(table);
        int? target = null;
        if (replacing != null)
        {
            for (int i = lower; i < upper; i++)
            {
                if (KeyOf(lines[i]) == replacing) { target = i; break; }
            }
        }
        if (target == null)
        {
            for (int i = lower; i < upper; i++)
            {
                if (KeyOf(lines[i]) == key) { target = i; break; }
            }
        }
        if (target is { } t)
        {
            lines[t] = line;
            if (replacing != null && replacing != key && Body(table) is { } body)
            {
                for (int i = body.Lower; i < body.Upper; i++)
                {
                    if (i == t || KeyOf(lines[i]) != key) continue;
                    lines.RemoveAt(i);
                    break;
                }
            }
            return;
        }
        int last = lower - 1;
        for (int i = upper - 1; i >= lower; i--)
        {
            if (KeyOf(lines[i]) != null) { last = i; break; }
        }
        lines.Insert(last + 1, line);
    }

    /// <summary>Removes <paramref name="key"/> from <c>[table]</c>; the table header stays.</summary>
    public void RemoveEntry(string table, string key)
    {
        if (EntryIndex(table, key) is { } i) lines.RemoveAt(i);
    }

    /// <summary>A TOML value lx writes: a string or a bool.</summary>
    public abstract record Value
    {
        private Value() { }

        public sealed record String(string Text) : Value;

        public sealed record Bool(bool Flag) : Value;

        internal string Toml => this switch
        {
            String s => $"\"{s.Text}\"",
            Bool b => b.Flag ? "true" : "false",
            _ => throw new InvalidOperationException(),
        };
    }

    // MARK: - Lines

    private int? FirstTable
    {
        get
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (TableName(lines[i]) != null) return i;
            }
            return null;
        }
    }

    /// <summary>The lines inside <c>[table]</c>, after its header up to the next table.</summary>
    private (int Lower, int Upper)? Body(string table)
    {
        int header = lines.FindIndex(l => TableName(l) == table);
        if (header < 0) return null;
        int end = lines.Count;
        for (int i = header + 1; i < lines.Count; i++)
        {
            if (TableName(lines[i]) != null) { end = i; break; }
        }
        return (header + 1, end);
    }

    private (int Lower, int Upper) EnsureTable(string table)
    {
        if (Body(table) is { } range) return range;
        while (lines.Count > 0 && SwiftText.Trim(lines[^1]).Length == 0) lines.RemoveAt(lines.Count - 1);
        if (lines.Count > 0) lines.Add("");
        lines.Add($"[{table}]");
        return (lines.Count, lines.Count);
    }

    private int? EntryIndex(string table, string key)
    {
        if (Body(table) is not { } range) return null;
        for (int i = range.Lower; i < range.Upper; i++)
        {
            if (KeyOf(lines[i]) == key) return i;
        }
        return null;
    }

    /// <summary>The unquoted key of a <c>key = value</c> line; null for comments, blanks and headers.</summary>
    internal static string? KeyOf(string line)
    {
        var trimmed = SwiftText.Trim(line);
        if (trimmed.StartsWith('#') || trimmed.StartsWith('[')) return null;
        int eq = Config.Assignment(trimmed);
        if (eq < 0) return null;
        var key = SwiftText.Trim(trimmed[..eq]);
        return SwiftText.Count(key) >= 2 && key.StartsWith('"') && key.EndsWith('"') ? key[1..^1] : key;
    }

    internal static string? TableName(string line)
    {
        var trimmed = SwiftText.Trim(line);
        if (!trimmed.StartsWith('[')) return null;
        int close = trimmed.IndexOf(']');
        if (close < 0) return null;
        return SwiftText.Trim(trimmed[1..close]);
    }

    /// <summary>Bare when it is letters, digits, <c>_</c> and <c>-</c>, quoted otherwise, like <c>"opt+t"</c>.</summary>
    internal static string TomlKey(string key) =>
        key.Length > 0 && key.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-')
            ? key : $"\"{key}\"";

    public bool Equals(ConfigFile? other) =>
        other != null && LineEnding == other.LineEnding && lines.SequenceEqual(other.lines);

    public override bool Equals(object? obj) => Equals(obj as ConfigFile);

    public override int GetHashCode() => lines.Count;
}
