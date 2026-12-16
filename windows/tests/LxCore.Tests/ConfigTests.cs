namespace Lx.Core.Tests;

// Ported from Tests/LxCoreTests/LxCoreTests.swift: ConfigTests, HotkeyTests, ConfigFileTests,
// HotkeyTextTests. Hotkeys parse as on the Mac unless a test says otherwise.
public class ConfigTests
{
    private static Config Parse(string text) => Config.Parse(text, Platform.Mac);

    [Fact]
    public void DefaultsWhenEmpty()
    {
        Assert.Equal(new Config(Platform.Mac), Parse(""));
    }

    [Fact]
    public void ClipboardHistoryRequiresOptIn()
    {
        Assert.False(Parse("").ClipboardHistory);
        var legacy = Parse("history_size = 50\nicons = false");
        Assert.False(legacy.ClipboardHistory);
        Assert.False(legacy.Icons);
        Assert.Throws<ConfigError>(() => Parse("clipboard_history = 500"));
    }

    [Fact]
    public void ParsesAllKeys()
    {
        var config = Parse(
            """
            # lx
            launcher_hotkey = "opt+space"  # trailing comment
            clipboard_history = true
            launch_at_login = false
            icons = false
            """);
        Assert.Equal("opt+space", config.LauncherHotkey);
        Assert.True(config.ClipboardHistory);
        Assert.False(config.LaunchAtLogin);
        Assert.False(config.Icons);
    }

    [Fact]
    public void RejectsBadInput()
    {
        Assert.Equal(new ConfigError(1, "unknown key nope"), Assert.Throws<ConfigError>(() => Parse("nope = 1")));
        Assert.Throws<ConfigError>(() => Parse("history_size = 0"));
        Assert.Throws<ConfigError>(() => Parse("launcher_hotkey = cmd+space"));
        Assert.Throws<ConfigError>(() => Parse("just words"));
    }

    [Fact]
    public void ParsesQuicklinksAndSearchURL()
    {
        var config = Parse(
            """
            search_url = "https://www.google.com/search?q={query}"

            [quicklinks]
            gh = "https://github.com/search?q={query}"  # code
            "wiki" = "https://en.wikipedia.org/wiki/Special:Search?search={query}#top"
            """);
        Assert.Equal("https://www.google.com/search?q={query}", config.SearchURL);
        Assert.Equal(
            [
                new Quicklink("gh", "https://github.com/search?q={query}"),
                new Quicklink("wiki", "https://en.wikipedia.org/wiki/Special:Search?search={query}#top"),
            ],
            config.Quicklinks);
        Assert.Equal("https://duckduckgo.com/?q={query}", new Config().SearchURL);
        Assert.Equal("", Parse("search_url = \"\"").SearchURL);
    }

    [Fact]
    public void RejectsBadQuicklinks()
    {
        Assert.Equal(new ConfigError(1, "unknown table [nope]"), Assert.Throws<ConfigError>(() => Parse("[nope]")));
        Assert.Equal(new ConfigError(3, "duplicate quicklink a"),
            Assert.Throws<ConfigError>(() => Parse("[quicklinks]\na = \"https://a/{query}\"\na = \"https://b\"")));
        Assert.Throws<ConfigError>(() => Parse("[quicklinks]\na = 1"));
        Assert.Throws<ConfigError>(() => Parse("[quicklinks]\na = \"not a url\""));
        Assert.Throws<ConfigError>(() => Parse("[quicklinks]\n[quicklinks]"));
        Assert.Throws<ConfigError>(() => Parse("search_url = \"nope\""));
    }

    [Fact]
    public void ParsesHotkeys()
    {
        var config = Parse(
            """
            [hotkeys]
            "opt+t" = "Ghostty"
            ctrl+opt+d = "define"  # mode
            "opt+g" = " gh swift "
            """);
        Assert.Equal(
            [
                new HotkeyBinding("opt+t", "Ghostty"),
                new HotkeyBinding("ctrl+opt+d", "define"),
                new HotkeyBinding("opt+g", "gh swift"),
            ],
            config.Hotkeys);
    }

    [Fact]
    public void ParsesPanelHotkeys()
    {
        var config = Parse(
            """
            [hotkeys]
            "shift+cmd+v" = "clipboard history"

            [panel_hotkeys]
            "cmd+," = "lx settings"
            """);
        Assert.Equal([new HotkeyBinding("shift+cmd+v", "clipboard history")], config.Hotkeys);
        Assert.Equal([new HotkeyBinding("cmd+,", "lx settings")], config.PanelHotkeys);
        Assert.Equal(new ConfigError(4, "opt+t is already bound as opt+t"),
            Assert.Throws<ConfigError>(() => Parse("[hotkeys]\n\"opt+t\" = \"a\"\n[panel_hotkeys]\n\"opt+t\" = \"b\"")));
    }

    [Fact]
    public void RejectsBadHotkeys()
    {
        Assert.Equal(new ConfigError(2, "invalid hotkey \"t\""),
            Assert.Throws<ConfigError>(() => Parse("[hotkeys]\nt = \"Ghostty\"")));
        Assert.Equal(new ConfigError(3, "alt+t is already bound as opt+t"),
            Assert.Throws<ConfigError>(() => Parse("[hotkeys]\n\"opt+t\" = \"a\"\n\"alt+t\" = \"b\"")));
        Assert.Throws<ConfigError>(() => Parse("[hotkeys]\n\"opt+t\" = \" \""));
        Assert.Throws<ConfigError>(() => Parse("[hotkeys]\n\"opt+t\" = 1"));
        Assert.Throws<ConfigError>(() => Parse("[hotkeys]\n[hotkeys]"));
    }

    [Fact]
    public void ParsesAQuotedKeyWithAnEqualsSign()
    {
        var config = Parse("[hotkeys]\n\"cmd+=\" = \"Calculator\"  # zoom");
        Assert.Equal([new HotkeyBinding("cmd+=", "Calculator")], config.Hotkeys);
    }

    // Windows only: config files saved with \r\n.

    [Fact]
    public void CountsCRLFLinesOnce()
    {
        var config = Parse("icons = false\r\n\r\n[hotkeys]\r\n\"opt+t\" = \"Ghostty\"\r\n");
        Assert.False(config.Icons);
        Assert.Equal([new HotkeyBinding("opt+t", "Ghostty")], config.Hotkeys);
        Assert.Equal(new ConfigError(3, "unknown key nope"),
            Assert.Throws<ConfigError>(() => Parse("icons = false\r\n\r\nnope = 1\r\n")));
    }

    [Fact]
    public void ParsesAliases()
    {
        var config = Parse(
            """
            [aliases]
            gh = "Ghostty"
            "d" = " define "
            """);
        Assert.Equal([new Alias("gh", "Ghostty"), new Alias("d", "define")], config.Aliases);
    }

    [Fact]
    public void RejectsBadAliases()
    {
        Assert.Equal(new ConfigError(3, "duplicate alias GH"),
            Assert.Throws<ConfigError>(() => Parse("[aliases]\ngh = \"a\"\nGH = \"b\"")));
        Assert.Equal(new ConfigError(4, "gh is already an alias"),
            Assert.Throws<ConfigError>(() => Parse("[aliases]\ngh = \"a\"\n[quicklinks]\ngh = \"https://a\"")));
        Assert.Equal(new ConfigError(4, "gh is already a quicklink"),
            Assert.Throws<ConfigError>(() => Parse("[quicklinks]\ngh = \"https://a\"\n[aliases]\ngh = \"a\"")));
        Assert.Throws<ConfigError>(() => Parse("[aliases]\n\"a b\" = \"x\""));
        Assert.Throws<ConfigError>(() => Parse("[aliases]\ngh = \" \""));
        Assert.Throws<ConfigError>(() => Parse("[aliases]\ngh = 1"));
    }

    [Fact]
    public void ExpandsAliases()
    {
        Alias[] aliases = [new Alias("gh", "Ghostty"), new Alias("d", "define")];
        Assert.Equal("Ghostty", Alias.Expand("gh", aliases));
        Assert.Equal("Ghostty", Alias.Expand(" GH ", aliases));
        Assert.Equal("define some word", Alias.Expand("d  some word", aliases));
        Assert.Null(Alias.Expand("ghost", aliases));
        Assert.Null(Alias.Expand("", aliases));
    }

    [Fact]
    public void QuicklinksEncodeTheQuery()
    {
        var link = new Quicklink("gh", "https://github.com/search?q={query}&type=code");
        Assert.Equal("https://github.com/search?q=a%20b%26c%2Bd%23%C3%A9%2F%3F&type=code", link.UrlFor("a b&c+d#é/?")?.AbsoluteUri);
        Assert.Equal("/1/1", Quicklink.Expand("https://x.org/{query}/{query}", "1")?.AbsolutePath);
        Assert.Equal("https://x.org/", Quicklink.Expand("https://x.org/", "ignored")?.AbsoluteUri);
        Assert.Null(Quicklink.Expand("no scheme {query}", ""));
    }

    [Fact]
    public void MissingFileGivesDefaults()
    {
        Assert.Equal(new Config(Platform.Mac), Config.Load("/nonexistent/lx/config.toml", Platform.Mac));
    }

    [Fact]
    public void HonoursXDG()
    {
        var path = Config.DefaultPath(new Dictionary<string, string> { ["XDG_CONFIG_HOME"] = "/tmp/xdg" });
        Assert.Equal(Path.Combine("/tmp/xdg", "lx", "config.toml"), path);
    }

    // Windows only: the default launcher hotkey and the config dir without XDG.

    [Fact]
    public void DefaultsToAltSpaceOnWindows()
    {
        Assert.Equal("alt+space", new Config(Platform.Windows).LauncherHotkey);
        Assert.Equal("cmd+space", new Config(Platform.Mac).LauncherHotkey);
        Assert.Contains("# launcher_hotkey = \"alt+space\"", ConfigFile.StarterFor(Platform.Windows));
    }

    [Fact]
    public void FallsBackToTheHomeConfigFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal(Path.Combine(home, ".config", "lx", "config.toml"), Config.DefaultPath(new Dictionary<string, string>()));
        Assert.Equal(Path.Combine(home, ".config", "lx", "config.toml"),
            Config.DefaultPath(new Dictionary<string, string> { ["XDG_CONFIG_HOME"] = "" }));
    }
}

public class HotkeyTests
{
    [Fact]
    public void ParsesModifiersAndKeys()
    {
        Assert.Equal(new Hotkey(0x31, Hotkey.Command), Hotkey.Parse("cmd+space", Platform.Mac));
        Assert.Equal(new Hotkey(0x09, Hotkey.Command | Hotkey.Shift), Hotkey.Parse("Shift+Cmd+V", Platform.Mac));
        Assert.Equal(0x6Fu, Hotkey.Parse("ctrl+opt+f12", Platform.Mac).KeyCode);
    }

    [Fact]
    public void RejectsInvalid()
    {
        Assert.Throws<HotkeyError>(() => Hotkey.Parse("space", Platform.Mac));
        Assert.Throws<HotkeyError>(() => Hotkey.Parse("hyper+v", Platform.Mac));
        Assert.Throws<HotkeyError>(() => Hotkey.Parse("cmd+nope", Platform.Mac));
    }

    // Windows only: cmd is ctrl, and win is the Windows key.

    [Fact]
    public void ReadsCmdAsCtrlAndWinOnWindows()
    {
        Assert.Equal(Hotkey.Parse("ctrl+shift+v", Platform.Windows), Hotkey.Parse("cmd+shift+v", Platform.Windows));
        Assert.Equal("ctrl+shift+v", Hotkey.Parse("shift+cmd+v", Platform.Windows).Text);
        Assert.Equal(new Hotkey(0x31, Hotkey.Win), Hotkey.Parse("win+space", Platform.Windows));
        Assert.Throws<HotkeyError>(() => Hotkey.Parse("win+space", Platform.Mac));
        Assert.Equal(
            new ConfigError(3, "ctrl+v is already bound as cmd+v"),
            Assert.Throws<ConfigError>(() => Config.Parse("[hotkeys]\n\"cmd+v\" = \"a\"\n\"ctrl+v\" = \"b\"", Platform.Windows)));
    }

    [Fact]
    public void TranslatesForRegisterHotKey()
    {
        var alt = Hotkey.Parse("alt+space", Platform.Windows);
        Assert.Equal(0x1u, alt.Win32Modifiers);
        Assert.Equal(0x20u, alt.Win32VirtualKey);
        var paste = Hotkey.Parse("ctrl+shift+v", Platform.Windows);
        Assert.Equal(0x2u | 0x4u, paste.Win32Modifiers);
        Assert.Equal((uint)'V', paste.Win32VirtualKey);
        Assert.Equal(0x7Bu, Hotkey.Parse("win+f12", Platform.Windows).Win32VirtualKey);
        Assert.Equal(0x8u, Hotkey.Parse("win+f12", Platform.Windows).Win32Modifiers);
        Assert.Equal(0xBCu, Hotkey.Parse("cmd+,", Platform.Windows).Win32VirtualKey);
        Assert.Equal((uint)'7', Hotkey.Parse("alt+7", Platform.Windows).Win32VirtualKey);
    }
}

public class ConfigFileTests
{
    [Fact]
    public void StarterParsesToDefaultsPlusItsHotkeys()
    {
        var expected = new Config(Platform.Mac)
        {
            Hotkeys = [new HotkeyBinding("shift+cmd+v", "clipboard history")],
            PanelHotkeys = [new HotkeyBinding("cmd+,", "lx settings")],
        };
        var starter = ConfigFile.StarterFor(Platform.Mac);
        Assert.Equal(expected, new ConfigFile(starter, Platform.Mac).Parse());
        Assert.Equal(starter, new ConfigFile(starter, Platform.Mac).Text);
    }

    private const string Sample =
        """
        # my lx
        launcher_hotkey = "opt+space"  # mine

        [quicklinks]
        gh = "https://github.com/search?q={query}"

        [hotkeys]
        "opt+t" = "Ghostty"
        """;

    [Fact]
    public void ReplacesAKeyAndKeepsComments()
    {
        var file = new ConfigFile(Sample, Platform.Mac);
        file.Set("launcher_hotkey", new ConfigFile.Value.String("cmd+space"));
        file.Set("icons", new ConfigFile.Value.Bool(false));
        Assert.Equal(["# my lx", "launcher_hotkey = \"cmd+space\"", "icons = false", ""], file.Lines.Take(4));
        Assert.False(file.Parse().Icons);
        file.Set("launcher_hotkey", null);
        Assert.Equal(new Config(Platform.Mac).LauncherHotkey, file.Parse().LauncherHotkey);
    }

    [Fact]
    public void AddsKeysBeforeTheFirstTable()
    {
        var file = new ConfigFile("[quicklinks]\ngh = \"https://github.com\"\n", Platform.Mac);
        file.Set("clipboard_history", new ConfigFile.Value.Bool(true));
        Assert.Equal("clipboard_history = true\n\n[quicklinks]\ngh = \"https://github.com\"\n", file.Text);
        Assert.True(file.Parse().ClipboardHistory);
        file.Set("clipboard_history", null);
        Assert.False(file.Parse().ClipboardHistory);
        var empty = new ConfigFile("", Platform.Mac);
        empty.Set("icons", new ConfigFile.Value.Bool(true));
        Assert.Equal("icons = true\n", empty.Text);
    }

    [Fact]
    public void EditsTableEntries()
    {
        var file = new ConfigFile(Sample, Platform.Mac);
        file.SetEntry("quicklinks", "wiki", "https://en.wikipedia.org/?search={query}");
        file.SetEntry("hotkeys", "ctrl+opt+t", "Safari", replacing: "opt+t");
        file.SetEntry("hotkeys", "opt+d", "define");
        var config = file.Parse();
        Assert.Equal(["gh", "wiki"], config.Quicklinks.Select(q => q.Keyword));
        Assert.Equal([new HotkeyBinding("ctrl+opt+t", "Safari"), new HotkeyBinding("opt+d", "define")], config.Hotkeys);
        file.RemoveEntry("quicklinks", "gh");
        Assert.Equal(["wiki"], file.Parse().Quicklinks.Select(q => q.Keyword));
    }

    [Fact]
    public void AddsAMissingTable()
    {
        var file = new ConfigFile("icons = false\n", Platform.Mac);
        file.SetEntry("quicklinks", "gh", "https://github.com/search?q={query}");
        Assert.Equal("icons = false\n\n[quicklinks]\ngh = \"https://github.com/search?q={query}\"\n", file.Text);
    }

    [Fact]
    public void EditsAHotkeyOnTheEqualsKey()
    {
        var file = new ConfigFile("[hotkeys]\n", Platform.Mac);
        file.SetEntry("hotkeys", "cmd+=", "Calculator");
        file.SetEntry("hotkeys", "cmd+=", "define");
        Assert.Equal("[hotkeys]\n\"cmd+=\" = \"define\"\n", file.Text);
        Assert.Equal([new HotkeyBinding("cmd+=", "define")], file.Parse().Hotkeys);
        file.RemoveEntry("hotkeys", "cmd+=");
        Assert.Empty(file.Parse().Hotkeys);
    }

    [Fact]
    public void RenamingOntoALaterEntryReplacesIt()
    {
        var file = new ConfigFile("[aliases]\ngt = \"Ghostty\"\nsf = \"Safari\"\n", Platform.Mac);
        file.SetEntry("aliases", "sf", "Ghostty", replacing: "gt");
        Assert.Equal("[aliases]\nsf = \"Ghostty\"\n", file.Text);
        Assert.Equal([new Alias("sf", "Ghostty")], file.Parse().Aliases);
    }

    // Windows only: a \r\n file is read without \r in keys or values and written back with \r\n.

    [Fact]
    public void KeepsCRLFLineEndings()
    {
        var file = new ConfigFile("# mine\r\nicons = false\r\n\r\n[quicklinks]\r\ngh = \"https://github.com\"\r\n", Platform.Mac);
        Assert.Equal("\r\n", file.LineEnding);
        Assert.DoesNotContain(file.Lines, l => l.Contains('\r'));
        Assert.Equal([new Quicklink("gh", "https://github.com")], file.Parse().Quicklinks);
        file.Set("icons", new ConfigFile.Value.Bool(true));
        file.SetEntry("quicklinks", "gh", "https://github.com/search?q={query}");
        Assert.Equal(
            "# mine\r\nicons = true\r\n\r\n[quicklinks]\r\ngh = \"https://github.com/search?q={query}\"\r\n",
            file.Text);
        Assert.True(file.Parse().Icons);

        var path = Path.Combine(Path.GetTempPath(), $"lx-{Guid.NewGuid()}", "config.toml");
        try
        {
            file.Save(path);
            Assert.Equal(file.Text, File.ReadAllText(path));
            Assert.Equal(file, ConfigFile.Load(path, Platform.Mac));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public void KeepsLFLineEndings()
    {
        var file = new ConfigFile("icons = false\n", Platform.Mac);
        Assert.Equal("\n", file.LineEnding);
        file.Set("clipboard_history", new ConfigFile.Value.Bool(true));
        Assert.Equal("icons = false\nclipboard_history = true\n", file.Text);
        Assert.Equal("\n", new ConfigFile("", Platform.Mac).LineEnding);
    }

    [Fact]
    public void RefusesToSaveWhatDoesNotParse()
    {
        var file = new ConfigFile("", Platform.Mac);
        file.Set("search_url", new ConfigFile.Value.String("not a url"));
        var path = Path.Combine(Path.GetTempPath(), $"lx-{Guid.NewGuid()}", "config.toml");
        Assert.Throws<ConfigError>(() => file.Save(path));
        Assert.False(File.Exists(path));
    }
}

public class HotkeyTextTests
{
    [Fact]
    public void FormatsCanonicallyAndAsSymbols()
    {
        var hotkey = Hotkey.Parse("cmd+shift+v", Platform.Mac);
        Assert.Equal("shift+cmd+v", hotkey.Text);
        Assert.Equal("⇧⌘V", hotkey.Symbols);
        Assert.Equal("⌥Space", Hotkey.Parse("opt+space", Platform.Mac).Symbols);
        Assert.Equal("ctrl+return", Hotkey.Parse("ctrl+enter", Platform.Mac).Text);
        Assert.Equal(Hotkey.Parse("ctrl+opt+f12", Platform.Mac),
            Hotkey.Parse(Hotkey.Parse("ctrl+opt+f12", Platform.Mac).Text, Platform.Mac));
    }

    // Windows only: modifiers as words in Windows order, not the Mac's glyphs.

    [Fact]
    public void DisplaysAsWindowsDoes()
    {
        Assert.Equal("Alt+Space", Hotkey.Parse("alt+space", Platform.Windows).Display(Platform.Windows));
        Assert.Equal("Ctrl+Shift+V", Hotkey.Parse("shift+cmd+v", Platform.Windows).Display(Platform.Windows));
        Assert.Equal("Ctrl+Alt+Shift+Win+K", Hotkey.Parse("win+shift+opt+ctrl+k", Platform.Windows).Display(Platform.Windows));
        Assert.Equal("Ctrl+Enter", Hotkey.Parse("ctrl+return", Platform.Windows).Display(Platform.Windows));
        Assert.Equal("Win+F12", Hotkey.Parse("win+f12", Platform.Windows).Display(Platform.Windows));
        Assert.Equal("⇧⌘V", Hotkey.Parse("shift+cmd+v", Platform.Mac).Display(Platform.Mac));
        Assert.Equal("⊞Space", Hotkey.Parse("win+space", Platform.Windows).Symbols);
    }
}
