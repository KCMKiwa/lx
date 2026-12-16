using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>lx settings</c>: every setting with its value and what it does. Enter toggles a switch or
/// opens an editor that checks the new value as you type; Ctrl+Backspace resets a setting.
/// Quicklinks, hotkeys, panel hotkeys and aliases each have their own page, where
/// Ctrl+Backspace removes one. Saving rewrites only that line of <c>config.toml</c>.
/// </summary>
public sealed class SettingsCommand : ModeCommand
{
    public enum Page { Main, Quicklinks, Hotkeys, PanelHotkeys, Aliases }

    private readonly string path;
    private readonly Page page;
    private List<Entry> shown = [];

    public SettingsCommand(string path, Page page = Page.Main)
    {
        this.path = path;
        this.page = page;
        (Id, Name, Heading) = page switch
        {
            Page.Main => ("settings", "lx settings", "settings"),
            Page.Quicklinks => ("settings-quicklinks", "quicklinks", "settings › quicklinks"),
            Page.Hotkeys => ("settings-hotkeys", "hotkeys", "settings › hotkeys"),
            Page.PanelHotkeys => ("settings-panel-hotkeys", "panel hotkeys", "settings › panel hotkeys"),
            _ => ("settings-aliases", "aliases", "settings › aliases"),
        };
    }

    public override string Id { get; }
    public override string Name { get; }
    public override string? Heading { get; }
    public override string Prompt => "";
    public override string Placeholder => "";
    public override ImageSource? Icon => Lx.Icon.Symbol("gearshape");

    /// <summary>After a save, to apply it at once instead of on the next file check.</summary>
    public System.Action OnSave { get; set; } = () => { };

    /// <summary>For the problems lx found and for naming what a hotkey runs.</summary>
    internal LauncherController? Launcher { get; set; }

    /// <summary>A page's name as the list shows it.</summary>
    private static string Title(Page page) => page == Page.PanelHotkeys ? "panel hotkeys" : RawName(page);

    /// <summary>The page as Swift prints its case, like <c>panelHotkeys</c>, for row ids.</summary>
    private static string RawName(Page page)
    {
        var name = page.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>The page for <paramref name="page"/>, saving and checking through the same launcher.</summary>
    private SettingsCommand Subpage(Page page) => new(path, page) { OnSave = OnSave, Launcher = Launcher };

    // MARK: - List

    private abstract record Entry
    {
        public sealed record Problem(string Text) : Entry;
        public sealed record SettingEntry(Setting Setting, Config Config) : Entry;
        public sealed record PageEntry(Page Page, int Count) : Entry;
        public sealed record QuicklinkEntry(Quicklink Link) : Entry;
        public sealed record AddQuicklink : Entry;
        public sealed record HotkeyEntry(HotkeyBinding Binding) : Entry;
        public sealed record AddHotkey : Entry;
        public sealed record AliasEntry(Alias Alias) : Entry;
        public sealed record AddAlias : Entry;
        public sealed record OpenFile : Entry;
    }

    public override Task<Output> OutputFor(string query, CancellationToken cancellation)
    {
        var entries = new List<Entry>();
        Config config;
        try
        {
            config = ConfigFile.Load(path).Parse();
            if (Launcher?.Notice is { } notice) entries.Add(new Entry.Problem(notice));
        }
        catch (ConfigError error)
        {
            entries.Add(new Entry.Problem($"{error}, fix it in the file to change settings here"));
            config = new Config();
        }
        switch (page)
        {
            case Page.Main:
                entries.AddRange(Setting.All.Select(s => new Entry.SettingEntry(s, config)));
                entries.Add(new Entry.PageEntry(Page.Quicklinks, config.Quicklinks.Count));
                entries.Add(new Entry.PageEntry(Page.Hotkeys, config.Hotkeys.Count));
                entries.Add(new Entry.PageEntry(Page.PanelHotkeys, config.PanelHotkeys.Count));
                entries.Add(new Entry.PageEntry(Page.Aliases, config.Aliases.Count));
                entries.Add(new Entry.OpenFile());
                break;
            case Page.Quicklinks:
                entries.Add(new Entry.AddQuicklink());
                entries.AddRange(config.Quicklinks.Select(l => new Entry.QuicklinkEntry(l)));
                break;
            case Page.Hotkeys:
                entries.Add(new Entry.AddHotkey());
                entries.AddRange(config.Hotkeys.Select(b => new Entry.HotkeyEntry(b)));
                break;
            case Page.PanelHotkeys:
                entries.Add(new Entry.AddHotkey());
                entries.AddRange(config.PanelHotkeys.Select(b => new Entry.HotkeyEntry(b)));
                break;
            case Page.Aliases:
                entries.Add(new Entry.AddAlias());
                entries.AddRange(config.Aliases.Select(a => new Entry.AliasEntry(a)));
                break;
        }

        var text = SwiftText.Trim(query);
        var matched = new List<(Entry Entry, PanelRow Row)>();
        foreach (var entry in entries)
        {
            var row = Row(entry);
            if (entry is Entry.Problem)
            {
                matched.Add((entry, row));
                continue;
            }
            // Hotkeys also match as typed in the config, like `alt+t` for Alt+T.
            var haystack = row.Title + " " + row.Hint;
            if (entry is Entry.HotkeyEntry hotkey) haystack += " " + hotkey.Binding.Keys;
            if (Fuzzy.Score(text, haystack) == null) continue;
            row.Matches = Fuzzy.Positions(text, row.Title);
            matched.Add((entry, row));
        }
        shown = matched.Select(m => m.Entry).ToList();
        if (shown.Count == 0) return Task.FromResult<Output>(new Output.Text($"nothing matches “{text}”"));
        return Task.FromResult<Output>(new Output.List(matched.Select(m => m.Row).ToList(), Detail));
    }

    private PanelRow Row(Entry entry) => entry switch
    {
        Entry.Problem p => new PanelRow($"! {p.Text}", dim: true, id: "problem"),
        Entry.SettingEntry s => new PanelRow(s.Setting.Title, hint: s.Setting.Shown(s.Config), id: s.Setting.Key),
        Entry.PageEntry p => new PanelRow(
            Title(p.Page), hint: p.Count == 0 ? "none" : $"{p.Count}", id: $"page:{RawName(p.Page)}"),
        Entry.QuicklinkEntry q => new PanelRow(
            q.Link.Keyword, hint: QuicklinkCommand.HostOf(q.Link.UrlFor("")) ?? "", id: $"quicklink:{q.Link.Keyword}"),
        Entry.AddQuicklink => new PanelRow("add quicklink", hint: "+", id: "add-quicklink"),
        Entry.HotkeyEntry h => new PanelRow(
            $"run {h.Binding.Target}", hint: Symbols(h.Binding.Keys), id: $"hotkey:{h.Binding.Keys}"),
        Entry.AddHotkey => new PanelRow("add hotkey", hint: "+", id: "add-hotkey"),
        Entry.AliasEntry a => new PanelRow(a.Alias.Keyword, hint: a.Alias.Target, id: $"alias:{a.Alias.Keyword}"),
        Entry.AddAlias => new PanelRow("add alias", hint: "+", id: "add-alias"),
        _ => new PanelRow("open config.toml", hint: "file", id: "open-file"),
    };

    private Detail Detail(int row)
    {
        if (row < 0 || row >= shown.Count) return new Detail.Text("");
        return shown[row] switch
        {
            Entry.Problem p => new Detail.Text(p.Text),
            Entry.SettingEntry s => new Detail.Text(s.Setting.About),
            Entry.PageEntry { Page: Page.Hotkeys } => new Detail.Text(
                "Shortcuts that open an app or run a command from anywhere, without the launcher."),
            Entry.PageEntry { Page: Page.PanelHotkeys } => new Detail.Text(PanelHotkeysAbout),
            Entry.PageEntry { Page: Page.Aliases } => new Detail.Text(AliasAbout),
            Entry.PageEntry => new Detail.Text(
                "Keywords that open a URL with the rest of the query in it, like “gh swift”."),
            Entry.QuicklinkEntry q => new Detail.Text(
                $"Typing “{q.Link.Keyword} something” opens\n\n{q.Link.Url}\n\nwith the query in place of {{query}}."),
            Entry.AddQuicklink => new Detail.Text(
                "A keyword that opens a URL with the rest of the query in it, like “gh swift”."),
            Entry.HotkeyEntry h => new Detail.Text(
                $"{Symbols(h.Binding.Keys)} runs “{h.Binding.Target}” {Scope}, as if typed in the launcher."),
            Entry.AddHotkey => new Detail.Text(page == Page.PanelHotkeys
                ? PanelHotkeysAbout
                : "A shortcut that opens an app or runs a command from anywhere, without the launcher."),
            Entry.AliasEntry a => new Detail.Text($"Typing “{a.Alias.Keyword}” in the launcher puts “{a.Alias.Target}” first."),
            Entry.AddAlias => new Detail.Text(AliasAbout),
            _ => new Detail.Text($"{path}\n\nChanges made in the file apply within two seconds of saving."),
        };
    }

    public override Action Submit(string query, int row) =>
        Actions(query, row) is [var first, ..] ? first.Run() : new Action.Stay();

    public override IReadOnlyList<CommandAction> Actions(string query, int row)
    {
        if (row < 0 || row >= shown.Count) return [];
        var list = new List<CommandAction>();
        switch (shown[row])
        {
            case Entry.Problem or Entry.OpenFile:
                break;
            case Entry.PageEntry p:
                list.Add(new CommandAction("open", CommandKey.Enter, () => new Action.Enter(Subpage(p.Page), "")));
                break;
            case Entry.SettingEntry { Setting: var setting, Config: var config }:
                if (setting.Kind == SettingKind.Toggle)
                {
                    var on = setting.Flag(config);
                    list.Add(new CommandAction(on ? "turn off" : "turn on", CommandKey.Enter,
                        () => Show(Commit(f => f.Set(setting.Key, new ConfigFile.Value.Bool(!on))))));
                }
                else
                {
                    list.Add(new CommandAction("change", CommandKey.Enter,
                        () => Editor(setting, config) is { } editor
                            ? new Action.Enter(editor, setting.Raw(config))
                            : new Action.Stay()));
                }
                var defaults = new Config();
                if (setting.Shown(config) != setting.Shown(defaults))
                {
                    list.Add(new CommandAction($"reset to {setting.Shown(defaults)}", CommandKey.Command('⌫'),
                        () => Show(Commit(f => f.Set(setting.Key, null)))));
                }
                break;
            case Entry.QuicklinkEntry { Link: var link }:
                list.Add(new CommandAction("edit", CommandKey.Enter,
                    () => new Action.Enter(KeywordEditor(link), link.Keyword)));
                list.Add(new CommandAction("remove", CommandKey.Command('⌫'),
                    () => Show(Commit(f => f.RemoveEntry("quicklinks", link.Keyword)))));
                break;
            case Entry.AddQuicklink:
                list.Add(new CommandAction("add", CommandKey.Enter, () => new Action.Enter(KeywordEditor(null), "")));
                break;
            case Entry.HotkeyEntry { Binding: var binding }:
                list.Add(new CommandAction("edit", CommandKey.Enter,
                    () => new Action.Enter(KeysEditor(binding), binding.Keys)));
                list.Add(new CommandAction("change what it runs",
                    () => new Action.Enter(HotkeyTargetEditor(binding.Keys, binding), binding.Target)));
                list.Add(new CommandAction("remove", CommandKey.Command('⌫'),
                    () => Show(Commit(f => f.RemoveEntry(HotkeyTable, binding.Keys)))));
                break;
            case Entry.AddHotkey:
                list.Add(new CommandAction("add", CommandKey.Enter, () => new Action.Enter(KeysEditor(null), "")));
                break;
            case Entry.AliasEntry { Alias: var alias }:
                list.Add(new CommandAction("edit", CommandKey.Enter,
                    () => new Action.Enter(AliasEditor(alias), alias.Keyword)));
                list.Add(new CommandAction("change what it stands for",
                    () => new Action.Enter(AliasTargetEditor(alias.Keyword, alias), alias.Target)));
                list.Add(new CommandAction("remove", CommandKey.Command('⌫'),
                    () => Show(Commit(f => f.RemoveEntry("aliases", alias.Keyword)))));
                break;
            case Entry.AddAlias:
                list.Add(new CommandAction("add", CommandKey.Enter, () => new Action.Enter(AliasEditor(null), "")));
                break;
        }
        list.Add(new CommandAction("open config.toml", CommandKey.Command('o'), OpenFile));
        return list;
    }

    /// <summary>The problem a save ran into, shown in the panel, or a refresh to show the change.</summary>
    private static Action Show(string? problem) => problem is { } text ? new Action.Show(text) : new Action.Refresh();

    // MARK: - Editors

    /// <summary>The editor for a top-level setting; none for switches, which toggle in place.</summary>
    private SettingEditor? Editor(Setting setting, Config config)
    {
        switch (setting.Kind)
        {
            case SettingKind.Hotkey:
                return new SettingEditor(
                    $"settings › {setting.Title} ›", "press the keys", records: true, about: setting.About,
                    check: text => HotkeyChoices(text, except: setting.Text(config), hotkey =>
                        SaveChoice($"set to {hotkey.Display()}", hotkey.PlatformText(),
                            f => f.Set(setting.Key, new ConfigFile.Value.String(hotkey.PlatformText())))));
            case SettingKind.Url:
                return new SettingEditor(
                    $"settings › {setting.Title} ›", "https://example.com/search?q={query}", about: setting.About,
                    check: text =>
                    {
                        var value = SwiftText.Trim(text);
                        if (value.Length == 0)
                        {
                            return [SaveChoice("turn web search off", "", f => f.Set(setting.Key, new ConfigFile.Value.String("")))];
                        }
                        var host = QuicklinkCommand.HostOf(Quicklink.Expand(value, "")) ?? value;
                        return
                        [
                            SaveChoice($"search with {host}", value.Contains("{query}") ? "" : "no {query} in it",
                                f => f.Set(setting.Key, new ConfigFile.Value.String(value))),
                        ];
                    });
            default:
                return null;
        }
    }

    /// <summary>Step one of a quicklink: its keyword. <paramref name="old"/> is the link being edited.</summary>
    private SettingEditor KeywordEditor(Quicklink? old) => new(
        "settings › quicklinks › keyword ›", "like gh",
        about: "The word you type before the query, like “gh” in “gh swift”. Next comes the URL.",
        check: text =>
        {
            var keyword = SwiftText.Trim(text);
            if (keyword.Length == 0) return [Note("type a keyword")];
            if (keyword.Contains(' ')) return [Note("a keyword is one word")];
            var config = TryLoad();
            if (keyword != old?.Keyword && config?.Quicklinks.Any(l => l.Keyword == keyword) == true)
            {
                return [Note($"{keyword} is already a quicklink")];
            }
            var next = UrlEditor(keyword, old);
            return
            [
                new SettingEditor.Choice(new PanelRow($"next: the URL for {keyword}", hint: Shortcut.Enter()),
                    () => new Action.Replace(next, old?.Url ?? "")),
            ];
        });

    /// <summary>Step two of a quicklink: its URL.</summary>
    private SettingEditor UrlEditor(string keyword, Quicklink? old) => new(
        $"settings › quicklinks › {keyword} ›", "https://example.com/search?q={query}",
        about: $"The URL “{keyword}” opens. {{query}} is replaced by what you type after it.",
        check: text =>
        {
            var value = SwiftText.Trim(text);
            if (value.Length == 0) return [Note("type a URL with {query} where the query goes")];
            return
            [
                SaveChoice($"{(old == null ? "add" : "save")} {keyword}", value.Contains("{query}") ? "" : "no {query} in it",
                    f => f.SetEntry("quicklinks", keyword, value, replacing: old?.Keyword)),
            ];
        });

    /// <summary>Step one of a hotkey: its keys. <paramref name="old"/> is the binding being edited.</summary>
    private SettingEditor KeysEditor(HotkeyBinding? old) => new(
        $"settings › {Title(page)} › keys ›", "press the keys", records: true,
        about: "Press the shortcut, with at least one of Ctrl Alt Win, or type it like ctrl+alt+t. "
            + "Next comes what it runs.",
        check: text => HotkeyChoices(text, except: old?.Keys, hotkey =>
        {
            var next = HotkeyTargetEditor(hotkey.PlatformText(), old);
            return new SettingEditor.Choice(
                new PanelRow($"next: what {hotkey.Display()} runs", hint: Shortcut.Enter()),
                () => new Action.Replace(next, old?.Target ?? ""));
        }));

    /// <summary>Step two of a hotkey: the app or command it runs, picked from the matches.</summary>
    private SettingEditor HotkeyTargetEditor(string keys, HotkeyBinding? old)
    {
        var table = HotkeyTable;
        return TargetEditor(
            $"settings › {Title(page)} › {Symbols(keys)} ›", "run",
            about: "What the hotkey runs, as typed in the launcher: an app or command by name, "
                + "or a command and its argument, like “gh swift”.",
            save: name => f => f.SetEntry(table, keys, name, replacing: old?.Keys));
    }

    /// <summary>The table this page's hotkeys live in.</summary>
    private string HotkeyTable => page == Page.PanelHotkeys ? "panel_hotkeys" : "hotkeys";

    /// <summary>Where this page's hotkeys work, for the descriptions.</summary>
    private string Scope => page == Page.PanelHotkeys ? "while the panel is open" : "from anywhere";

    private const string PanelHotkeysAbout =
        "Shortcuts that open an app or run a command only while the lx panel has focus, "
        + "like Ctrl+, for settings; other apps keep the keys.";

    private const string AliasAbout =
        "Short words for an app or command: typing one in the launcher puts what it stands for "
        + "first, like “wt” for Windows Terminal; with a command, the rest is its argument.";

    /// <summary>Step one of an alias: its keyword. <paramref name="old"/> is the alias being edited.</summary>
    private SettingEditor AliasEditor(Alias? old) => new(
        "settings › aliases › keyword ›", "like wt",
        about: "The word you type in the launcher, like “wt” for Windows Terminal. Next comes what it "
            + "stands for.",
        check: text =>
        {
            var keyword = SwiftText.Trim(text);
            if (keyword.Length == 0) return [Note("type a keyword")];
            if (keyword.Contains(' ')) return [Note("an alias is one word")];
            var config = TryLoad();
            var lower = keyword.ToLowerInvariant();
            if (lower != old?.Keyword.ToLowerInvariant()
                && config?.Aliases.Any(a => a.Keyword.ToLowerInvariant() == lower) == true)
            {
                return [Note($"{keyword} is already an alias")];
            }
            if (config?.Quicklinks.Any(l => l.Keyword.ToLowerInvariant() == lower) == true)
            {
                return [Note($"{keyword} is already a quicklink")];
            }
            var next = AliasTargetEditor(keyword, old);
            return
            [
                new SettingEditor.Choice(new PanelRow($"next: what {keyword} stands for", hint: Shortcut.Enter()),
                    () => new Action.Replace(next, old?.Target ?? "")),
            ];
        });

    /// <summary>Step two of an alias: the app or command it stands for, picked from the matches.</summary>
    private SettingEditor AliasTargetEditor(string keyword, Alias? old) => TargetEditor(
        $"settings › aliases › {keyword} ›", "stand for", aliased: false,
        about: $"What “{keyword}” stands for, as typed in the launcher: an app or command by "
            + "name, or a command and its argument, like “gh swift”.",
        save: name => f => f.SetEntry("aliases", keyword, name, replacing: old?.Keyword));

    /// <summary>An app or command, picked from the matches or kept as typed; <paramref name="save"/> writes the pick.</summary>
    private SettingEditor TargetEditor(
        string prompt, string verb, string about, Func<string, Action<ConfigFile>> save, bool aliased = true) => new(
        prompt, "app or command", about: about,
        check: text =>
        {
            var target = SwiftText.Trim(text);
            var choices = new List<SettingEditor.Choice>();
            var suggestions = target.Length == 0
                ? (IReadOnlyList<PanelRow>)[]
                : Launcher?.Suggestions(target) ?? [];
            if (target.Length > 0
                && !suggestions.Any(r => r.Title.ToLowerInvariant() == target.ToLowerInvariant()))
            {
                var known = Launcher?.CanRun(target, aliased) ?? true;
                choices.Add(SaveChoice($"{verb} “{target}”", known ? "as typed" : "nothing has this name yet", save(target)));
            }
            foreach (var row in suggestions)
            {
                var choice = SaveChoice(row.Title, row.Hint, save(row.Title));
                choice.Row.Icon = row.Icon;
                choice.Row.Matches = row.Matches;
                choices.Add(choice);
            }
            return choices.Count == 0 ? [Note("type an app or command, like Notepad or define")] : choices;
        });

    /// <summary>A row for valid hotkey text, or why it is not one.</summary>
    private IReadOnlyList<SettingEditor.Choice> HotkeyChoices(
        string text, string? except, Func<Hotkey, SettingEditor.Choice> valid)
    {
        var value = SwiftText.Trim(text);
        if (value.Length == 0) return [Note("press the keys, or type them like alt+space")];
        if (TryParse(value) is not { } hotkey) return [Note($"not a hotkey yet: {value}")];
        if (Owner(hotkey, except) is { } owner) return [Note($"{hotkey.Display()} is already {owner}")];
        return [valid(hotkey)];
    }

    /// <summary>What in lx already uses <paramref name="hotkey"/>, apart from the entry whose keys are <paramref name="except"/>.</summary>
    private string? Owner(Hotkey hotkey, string? except)
    {
        if (TryLoad() is not { } config) return null;
        var skip = except == null ? null : TryParse(except);
        var owners = new List<(string Keys, string Name)> { (config.LauncherHotkey, "the launcher hotkey") };
        owners.AddRange(config.Hotkeys.Select(b => (b.Keys, $"the hotkey for {b.Target}")));
        owners.AddRange(config.PanelHotkeys.Select(b => (b.Keys, $"the panel hotkey for {b.Target}")));
        foreach (var (keys, name) in owners)
        {
            var other = TryParse(keys);
            if (other == hotkey && other != skip) return name;
        }
        return null;
    }

    // MARK: - Saving

    public Action EnableClipboardHistory() =>
        Commit(f => f.Set("clipboard_history", new ConfigFile.Value.Bool(true))) is { } problem
            ? new Action.Show(problem)
            : new Action.Stay();

    /// <summary>A row whose Enter saves <paramref name="edit"/>, or says why the file would not take it.</summary>
    private SettingEditor.Choice SaveChoice(string title, string hint, Action<ConfigFile> edit)
    {
        var file = ConfigFile.Load(path);
        edit(file);
        try
        {
            _ = file.Parse();
        }
        catch (ConfigError error)
        {
            return Note(error.Detail);
        }
        return new SettingEditor.Choice(new PanelRow(title, hint: hint.Length == 0 ? Shortcut.Enter() : hint),
            () => Commit(edit) is { } problem ? new Action.Show(problem) : new Action.Back());
    }

    /// <summary>Applies <paramref name="edit"/> to the file and saves it; the problem, if it could not.</summary>
    private string? Commit(Action<ConfigFile> edit)
    {
        var file = ConfigFile.Load(path);
        edit(file);
        try
        {
            file.Save(path);
        }
        catch (ConfigError error)
        {
            return $"could not save: {error.Detail}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return $"could not save: {error.Message}";
        }
        OnSave();
        return null;
    }

    private Action OpenFile()
    {
        if (!File.Exists(path))
        {
            try
            {
                new ConfigFile("").Save(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return Open(path);
    }

    /// <summary>Opens the config file in the app for <c>.toml</c>, else Notepad (TextEdit on the Mac).</summary>
    public static Action Open(string path)
    {
        if (Workspace.DefaultApp(".toml") == null)
        {
            Workspace.Open("notepad.exe", $"\"{path}\"");
            return new Action.Close();
        }
        return new Action.Open(new Uri(path));
    }

    private Config? TryLoad()
    {
        try
        {
            return ConfigFile.Load(path).Parse();
        }
        catch (ConfigError)
        {
            return null;
        }
    }

    private static Hotkey? TryParse(string text)
    {
        try
        {
            return Hotkey.Parse(text);
        }
        catch (HotkeyError)
        {
            return null;
        }
    }

    private static SettingEditor.Choice Note(string text) => new(new PanelRow($"! {text}", dim: true), null);

    private static string Symbols(string keys) => TryParse(keys)?.Display() ?? keys;

    // MARK: - Settings

    private enum SettingKind { Hotkey, Toggle, Url }

    /// <summary>A top-level setting as the list shows it.</summary>
    private sealed record Setting(string Key, string Title, SettingKind Kind, string About)
    {
        /// <summary>The value of a hotkey or URL setting.</summary>
        public Func<Config, string> Text { get; init; } = _ => "";

        /// <summary>The value of a switch.</summary>
        public Func<Config, bool> Flag { get; init; } = _ => false;

        /// <summary>The value as the config file has it, to start an edit from.</summary>
        public string Raw(Config config) => Kind == SettingKind.Toggle ? (Flag(config) ? "true" : "false") : Text(config);

        /// <summary>The value as the list shows it, like Alt+Space or on.</summary>
        public string Shown(Config config)
        {
            switch (Kind)
            {
                case SettingKind.Hotkey:
                    return TryParse(Text(config))?.Display() ?? Text(config);
                case SettingKind.Toggle:
                    return Flag(config) ? "on" : "off";
                default:
                    var value = Text(config);
                    return value.Length == 0 ? "off" : QuicklinkCommand.HostOf(Quicklink.Expand(value, "")) ?? value;
            }
        }

        public static readonly Setting[] All =
        [
            new("launcher_hotkey", "launcher hotkey", SettingKind.Hotkey,
                "Opens and closes the launcher from anywhere.") { Text = c => c.LauncherHotkey },
            new("icons", "show icons", SettingKind.Toggle,
                "Shows app and command icons in front of each row.") { Flag = c => c.Icons },
            new("launch_at_login", "launch at login", SettingKind.Toggle,
                "Starts lx when you log in.") { Flag = c => c.LaunchAtLogin },
            new("clipboard_history", "clipboard history", SettingKind.Toggle,
                $"Saves the last {ClipboardStore.Limit} unpinned clips on this PC. "
                + "Turning it off stops recording without deleting saved clips.") { Flag = c => c.ClipboardHistory },
            new("search_url", "web search", SettingKind.Url,
                "Where “search the web for …” goes, with {query} where the query goes. "
                + "Empty turns the row off.") { Text = c => c.SearchURL },
        ];
    }
}

/// <summary>
/// One step of changing a setting: the query is the new value, checked as you type, and Enter
/// on a row saves it or goes on to the next step. Esc goes back to the settings.
/// </summary>
public sealed class SettingEditor : ModeCommand
{
    public sealed class Choice
    {
        public Choice(PanelRow row, Func<Action>? pick)
        {
            Row = row;
            Pick = pick;
        }

        /// <summary>A field, so callers can change the row in place.</summary>
        public PanelRow Row;

        /// <summary>What Enter does; null when the value cannot be saved and the row says why.</summary>
        public Func<Action>? Pick { get; }
    }

    private readonly string about;
    private readonly Func<string, IReadOnlyList<Choice>> check;
    private IReadOnlyList<Choice> shown = [];

    public SettingEditor(
        string prompt, string placeholder, string about, Func<string, IReadOnlyList<Choice>> check, bool records = false)
    {
        Name = prompt;
        Prompt = prompt;
        Placeholder = placeholder;
        RecordsHotkeys = records;
        this.about = about;
        this.check = check;
    }

    public override string Id => "settings-edit";
    public override string Name { get; }
    public override string Prompt { get; }
    public override string Placeholder { get; }
    public override bool RecordsHotkeys { get; }
    public override ImageSource? Icon => null;

    public override Task<Output> OutputFor(string query, CancellationToken cancellation)
    {
        shown = check(query);
        var about = this.about;
        return Task.FromResult<Output>(new Output.List(shown.Select(c => c.Row).ToList(), _ => new Detail.Text(about)));
    }

    public override Action Submit(string query, int row) =>
        row >= 0 && row < shown.Count && shown[row].Pick is { } pick ? pick() : new Action.Stay();
}
