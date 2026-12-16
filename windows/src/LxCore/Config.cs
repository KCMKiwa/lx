namespace Lx.Core;

/// <summary>User settings read from <c>config.toml</c>.</summary>
public sealed class Config : IEquatable<Config>
{
    /// <summary>The launcher hotkey when the config sets none: ⌘␣ on a Mac, Alt+Space on Windows.</summary>
    public static string DefaultLauncherHotkey(Platform? platform = null) =>
        (platform ?? Platforms.Current) == Platform.Windows ? "alt+space" : "cmd+space";

    public string LauncherHotkey { get; set; }
    public bool ClipboardHistory { get; set; }
    public bool LaunchAtLogin { get; set; } = true;
    public bool Icons { get; set; } = true;
    /// <summary>Where "search the web" goes, with <c>{query}</c>; empty turns the row off.</summary>
    public string SearchURL { get; set; } = "https://duckduckgo.com/?q={query}";
    /// <summary>The <c>[quicklinks]</c> table, in file order.</summary>
    public List<Quicklink> Quicklinks { get; set; } = [];
    /// <summary>The <c>[hotkeys]</c> table, in file order: global, they work from anywhere.</summary>
    public List<HotkeyBinding> Hotkeys { get; set; } = [];
    /// <summary>The <c>[panel_hotkeys]</c> table, in file order: they only work while the panel has focus.</summary>
    public List<HotkeyBinding> PanelHotkeys { get; set; } = [];
    /// <summary>The <c>[aliases]</c> table, in file order.</summary>
    public List<Alias> Aliases { get; set; } = [];

    public Config(Platform? platform = null)
    {
        LauncherHotkey = DefaultLauncherHotkey(platform);
    }

    /// <summary>
    /// The config file: <c>$XDG_CONFIG_HOME/lx/config.toml</c>, else <c>~/.config/lx/config.toml</c>
    /// (<c>%USERPROFILE%\.config\lx\config.toml</c> on Windows).
    /// </summary>
    public static string DefaultPath(IReadOnlyDictionary<string, string>? environment = null)
    {
        string? xdg;
        if (environment != null)
        {
            environment.TryGetValue("XDG_CONFIG_HOME", out xdg);
        }
        else
        {
            xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        }
        var baseDir = !string.IsNullOrEmpty(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(baseDir, "lx", "config.toml");
    }

    /// <summary>Loads the file at <paramref name="path"/>. A missing file yields the defaults.</summary>
    public static Config Load(string path, Platform? platform = null)
    {
        string text;
        try
        {
            text = File.ReadAllText(path, new System.Text.UTF8Encoding(false, true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            return new Config(platform);
        }
        return Parse(text, platform);
    }

    private static readonly string[] Tables = ["quicklinks", "hotkeys", "panel_hotkeys", "aliases"];

    /// <summary>
    /// Parses the TOML subset lx uses: <c>key = "string" | bool</c>, <c>#</c> comments, a
    /// <c>[quicklinks]</c> table of <c>keyword = "url"</c>, <c>[hotkeys]</c> and <c>[panel_hotkeys]</c>
    /// tables of <c>"keys" = "target"</c> and an <c>[aliases]</c> table of <c>keyword = "target"</c>.
    /// </summary>
    public static Config Parse(string text, Platform? platform = null)
    {
        var config = new Config(platform);
        string? table = null;
        var seenTables = new HashSet<string>();
        var bound = new Dictionary<Hotkey, string>();
        // A \r\n is one line break, so line numbers stay right in a Windows file.
        var lines = SwiftText.SplitNewlineSet(text.Replace("\r\n", "\n"));
        for (int index = 0; index < lines.Length; index++)
        {
            var line = SwiftText.Trim(StripComment(lines[index]));
            if (line.Length == 0) continue;
            int lineNo = index + 1;
            if (line.StartsWith('['))
            {
                var name = line.Trim('[', ']', ' ');
                if (!line.EndsWith(']') || !Tables.Contains(name))
                {
                    throw new ConfigError(lineNo, $"unknown table {line}");
                }
                if (!seenTables.Add(name))
                {
                    throw new ConfigError(lineNo, $"duplicate table {line}");
                }
                table = name;
                continue;
            }
            int eq = Assignment(line);
            if (eq < 0) throw new ConfigError(lineNo, "expected key = value");
            var key = SwiftText.Trim(line[..eq]);
            var value = SwiftText.Trim(line[(eq + 1)..]);
            if (table is "hotkeys" or "panel_hotkeys")
            {
                var keys = Unquote(key);
                Hotkey hotkey;
                try
                {
                    hotkey = Hotkey.Parse(keys, platform);
                }
                catch (HotkeyError error)
                {
                    throw new ConfigError(lineNo, error.Description);
                }
                if (bound.TryGetValue(hotkey, out var other))
                {
                    throw new ConfigError(lineNo, $"{keys} is already bound as {other}");
                }
                bound[hotkey] = keys;
                var target = SwiftText.Trim(String(value, keys, lineNo));
                if (target.Length == 0)
                {
                    throw new ConfigError(lineNo, $"hotkey {keys} needs an app or command");
                }
                var binding = new HotkeyBinding(keys, target);
                if (table == "hotkeys")
                {
                    config.Hotkeys.Add(binding);
                }
                else
                {
                    config.PanelHotkeys.Add(binding);
                }
                continue;
            }
            if (table == "quicklinks")
            {
                var keyword = Unquote(key);
                if (keyword.Length == 0 || keyword.Contains(' '))
                {
                    throw new ConfigError(lineNo, "quicklink keyword must be one word");
                }
                if (config.Quicklinks.Any(q => q.Keyword == keyword))
                {
                    throw new ConfigError(lineNo, $"duplicate quicklink {keyword}");
                }
                if (config.Aliases.Any(a => SwiftText.Lower(a.Keyword) == SwiftText.Lower(keyword)))
                {
                    throw new ConfigError(lineNo, $"{keyword} is already an alias");
                }
                var link = new Quicklink(keyword, String(value, keyword, lineNo));
                if (link.UrlFor("") == null)
                {
                    throw new ConfigError(lineNo, $"quicklink {keyword} is not a url");
                }
                config.Quicklinks.Add(link);
                continue;
            }
            if (table == "aliases")
            {
                var keyword = Unquote(key);
                if (keyword.Length == 0 || keyword.Contains(' '))
                {
                    throw new ConfigError(lineNo, "alias must be one word");
                }
                var lower = SwiftText.Lower(keyword);
                if (config.Aliases.Any(a => SwiftText.Lower(a.Keyword) == lower))
                {
                    throw new ConfigError(lineNo, $"duplicate alias {keyword}");
                }
                if (config.Quicklinks.Any(q => SwiftText.Lower(q.Keyword) == lower))
                {
                    throw new ConfigError(lineNo, $"{keyword} is already a quicklink");
                }
                var target = SwiftText.Trim(String(value, keyword, lineNo));
                if (target.Length == 0)
                {
                    throw new ConfigError(lineNo, $"alias {keyword} needs an app or command");
                }
                config.Aliases.Add(new Alias(keyword, target));
                continue;
            }
            switch (key)
            {
                case "launcher_hotkey": config.LauncherHotkey = String(value, key, lineNo); break;
                case "clipboard_history": config.ClipboardHistory = Bool(value, key, lineNo); break;
                case "history_size":
                    // Accept old configs without treating a size as consent to record.
                    if (SwiftText.ParseInt(value) is not { } n || n <= 0)
                    {
                        throw new ConfigError(lineNo, "history_size must be a positive integer");
                    }
                    break;
                case "launch_at_login": config.LaunchAtLogin = Bool(value, key, lineNo); break;
                case "icons": config.Icons = Bool(value, key, lineNo); break;
                case "search_url":
                    var url = String(value, key, lineNo);
                    if (!(url.Length == 0 || Quicklink.Expand(url, "") != null))
                    {
                        throw new ConfigError(lineNo, "search_url is not a url");
                    }
                    config.SearchURL = url;
                    break;
                default:
                    throw new ConfigError(lineNo, $"unknown key {key}");
            }
        }
        return config;
    }

    private static string String(string value, string key, int line)
    {
        if (!(SwiftText.Count(value) >= 2 && value.StartsWith('"') && value.EndsWith('"')))
        {
            throw new ConfigError(line, $"{key} must be a quoted string");
        }
        return value[1..^1];
    }

    /// <summary>
    /// The index of the <c>=</c> of a <c>key = value</c> line, after the closing quote of a quoted
    /// key, so the <c>=</c> in <c>"cmd+=" = "x"</c> stays part of the key; -1 when there is none.
    /// </summary>
    internal static int Assignment(string line)
    {
        int start = 0;
        if (line.StartsWith('"'))
        {
            int close = line.IndexOf('"', 1);
            if (close >= 0) start = close;
        }
        return line.IndexOf('=', start);
    }

    /// <summary>A bare key, or a quoted one without its quotes.</summary>
    private static string Unquote(string key) =>
        SwiftText.Count(key) >= 2 && key.StartsWith('"') && key.EndsWith('"') ? key[1..^1] : key;

    private static bool Bool(string value, string key, int line) => value switch
    {
        "true" => true,
        "false" => false,
        _ => throw new ConfigError(line, $"{key} must be true or false"),
    };

    /// <summary>Drops a <c>#</c> comment that is not inside a quoted string.</summary>
    private static string StripComment(string line)
    {
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"') quoted = !quoted;
            if (ch == '#' && !quoted) return line[..i];
        }
        return line;
    }

    public bool Equals(Config? other) =>
        other != null && LauncherHotkey == other.LauncherHotkey && ClipboardHistory == other.ClipboardHistory
        && LaunchAtLogin == other.LaunchAtLogin && Icons == other.Icons && SearchURL == other.SearchURL
        && Quicklinks.SequenceEqual(other.Quicklinks) && Hotkeys.SequenceEqual(other.Hotkeys)
        && PanelHotkeys.SequenceEqual(other.PanelHotkeys) && Aliases.SequenceEqual(other.Aliases);

    public override bool Equals(object? obj) => Equals(obj as Config);

    public override int GetHashCode() => HashCode.Combine(LauncherHotkey, ClipboardHistory, LaunchAtLogin, Icons, SearchURL);

    /// <summary>A copy, as Swift's value semantics give.</summary>
    public Config Copy() => new()
    {
        LauncherHotkey = LauncherHotkey, ClipboardHistory = ClipboardHistory, LaunchAtLogin = LaunchAtLogin,
        Icons = Icons, SearchURL = SearchURL, Quicklinks = [.. Quicklinks], Hotkeys = [.. Hotkeys],
        PanelHotkeys = [.. PanelHotkeys], Aliases = [.. Aliases],
    };
}

/// <summary>
/// An <c>[aliases]</c> entry: typing <c>keyword</c> in the launcher means <c>target</c>, an app or
/// command as typed there, like <c>gh</c> for Ghostty; text after the keyword follows the target.
/// </summary>
public sealed record Alias(string Keyword, string Target)
{
    /// <summary>
    /// <paramref name="query"/> with a leading alias keyword replaced by its target: <c>gh</c> →
    /// <c>Ghostty</c>, <c>d word</c> → <c>define word</c>. null when the first word is no alias.
    /// </summary>
    public static string? Expand(string query, IEnumerable<Alias> aliases)
    {
        var text = SwiftText.Trim(query);
        int end = text.IndexOf(' ');
        var word = end < 0 ? text : text[..end];
        if (word.Length == 0) return null;
        var alias = aliases.FirstOrDefault(a => SwiftText.Lower(a.Keyword) == SwiftText.Lower(word));
        if (alias == null) return null;
        var rest = SwiftText.Trim(text[word.Length..]);
        return rest.Length == 0 ? alias.Target : $"{alias.Target} {rest}";
    }
}

public sealed class ConfigError : Exception, IEquatable<ConfigError>
{
    public int Line { get; }

    /// <summary>The message without the line number, for showing next to an edit.</summary>
    public string Detail { get; }

    public ConfigError(int line, string message) : base($"config line {line}: {message}")
    {
        Line = line;
        Detail = message;
    }

    public string Description => Message;

    public override string ToString() => Message;

    public bool Equals(ConfigError? other) => other != null && other.Line == Line && other.Detail == Detail;

    public override bool Equals(object? obj) => Equals(obj as ConfigError);

    public override int GetHashCode() => HashCode.Combine(Line, Detail);
}
