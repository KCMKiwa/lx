using System.Windows;
using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// The Alt+Space panel (Cmd+Space on the Mac): search apps and commands, or hand the panel to a
/// <see cref="ModeCommand"/>. Commands only return values; this is the one place that renders
/// them and acts. Everything here runs on the UI thread.
/// </summary>
internal sealed class LauncherController
{
    private abstract record Item
    {
        public sealed record App(AppItem Value) : Item;
        public sealed record CommandItem(Command Command, string Argument) : Item;
        public sealed record InlineItem(InlineResult Result) : Item;

        public string Name => this switch
        {
            App app => app.Value.Name,
            CommandItem c => c.Argument.Length == 0 ? c.Command.Name : $"{c.Command.Name} {c.Argument}",
            InlineItem i => i.Result.Row.Title,
            _ => "",
        };

        public string Key => this switch
        {
            App app => app.Value.Path,
            CommandItem c => $"cmd:{c.Command.Id}",
            _ => "",
        };
    }

    private readonly record struct Parent(ModeCommand Mode, string Query, int Row, string Id);

    public Panel Panel { get; } = new();
    private readonly Toast toast = new();
    private readonly IAppSource appSource;
    private readonly Frecency frecency;
    private readonly QueryHistory queryHistory;
    private HistoryCursor historyCursor = new();
    private readonly IReadOnlyList<Command> commands;
    private List<Script> scripts = [];
    private List<Command> scriptCommands = [];
    private List<Command> AllCommands => EveryCommand.Where(c => c.Available).ToList();

    /// <summary>Hidden ones too, whose launch counts are kept for when they come back.</summary>
    private IEnumerable<Command> EveryCommand =>
        commands.Concat(scriptCommands).Concat(Quicklinks).Concat(webCommand is { } web ? [web] : []);

    private readonly IReadOnlyList<Inline> inlines;
    private IReadOnlyList<AppItem> apps = [];
    private Dictionary<string, double> scores = [];
    private List<Item> items = [];
    private ModeCommand? mode;

    /// <summary>The command that owns the panel, or null while searching.</summary>
    private ModeCommand? Mode
    {
        get => mode;
        set
        {
            mode = value;
            Recording = mode?.RecordsHotkeys ?? false;
        }
    }

    /// <summary>The modes that entered the current one, innermost last, to go back to on Esc.</summary>
    private List<Parent> parents = [];
    private bool recording;

    /// <summary>A mode that records hotkeys is showing: lx's own hotkeys are paused.</summary>
    private bool Recording
    {
        get => recording;
        set
        {
            if (recording == value) return;
            recording = value;
            Panel.OnRecord = recording ? Record : null;
            OnRecording?.Invoke(recording);
        }
    }

    /// <summary>Told when hotkey recording starts and stops, to pause the global hotkeys.</summary>
    public Action<bool>? OnRecording { get; set; }

    /// <summary>The mode was opened by its own hotkey, so Esc closes instead of going back to search.</summary>
    private bool direct;
    /// <summary>The mode's current rows and the preview for each.</summary>
    private List<PanelRow> modeRows = [];
    private Func<int, Detail>? detail;
    /// <summary>The mode's pending output, cancelled by the next edit.</summary>
    private CancellationTokenSource? pending;
    /// <summary>A <see cref="Action.Wait"/> is running; a refresh would cancel it.</summary>
    private bool waiting;
    /// <summary>A <see cref="Action.Show"/> text is up; a refresh would replace it before it was read.</summary>
    private bool message;
    /// <summary>Bumped for each new pending task, so only the latest one clears the spinner.</summary>
    private int pendingID;

    private readonly Dictionary<string, ImageSource?> iconCache = [];

    /// <summary>A problem to show above the results, e.g. a broken config.</summary>
    public string? Notice { get; set; }
    /// <summary>From the config's <c>[quicklinks]</c>.</summary>
    public List<Command> Quicklinks { get; set; } = [];
    /// <summary>From the config's <c>[aliases]</c>.</summary>
    public List<Alias> Aliases { get; set; } = [];
    /// <summary>From the config's <c>[panel_hotkeys]</c>: what each runs while the panel has focus.</summary>
    public Dictionary<Hotkey, string> PanelHotkeys { get; set; } = [];

    private string searchURL = "";
    private WebSearchCommand? webCommand;

    /// <summary>The config's <c>search_url</c>; empty means no "search the web" row or command.</summary>
    public string SearchURL
    {
        get => searchURL;
        set
        {
            searchURL = value;
            webCommand = value.Length == 0 ? null : new WebSearchCommand(value);
        }
    }

    public bool Icons
    {
        get => Panel.ShowIcons;
        set => Panel.ShowIcons = value;
    }

    public LauncherController(IAppSource appSource, Frecency frecency, QueryHistory history, IReadOnlyList<Command> commands)
    {
        this.appSource = appSource;
        this.frecency = frecency;
        queryHistory = history;
        this.commands = commands;
        inlines = BuiltIns.BuiltInInlines();
        Panel.OnQuery = query =>
        {
            historyCursor.Reset();
            QueryChanged(query);
        };
        Panel.OnHistory = History;
        Panel.OnSubmit = Submit;
        Panel.OnTab = Tab;
        Panel.OnCancel = Cancel;
        Panel.OnActions = Actions;
        Panel.OnSelect = Select;
        Panel.OnLink = url => Perform(new Action.Open(url));
        Panel.OnKey = Key;
        Panel.OnHotkey = PanelHotkey;
        // A hidden recorder would keep the hotkeys paused, so closing leaves it.
        Panel.OnDismiss = () =>
        {
            if (!Recording) return;
            parents = [];
            Mode = null;
        };
        apps = appSource.Scan();
        SetScripts(ScanScripts());
    }

    /// <summary>
    /// The scripts in the scripts folder that Windows can run: an extension in <c>PATHEXT</c>,
    /// PowerShell, or Python when it is installed (the Mac runs anything with an execute bit).
    /// </summary>
    private static List<Script> ScanScripts()
    {
        var pathExt = Environment.GetEnvironmentVariable("PATHEXT");
        var hasPython = new Lazy<bool>(() =>
            ProcessRunner.Find("py.exe") != null || ProcessRunner.Find("python.exe") != null
            || ProcessRunner.Find("python3.exe") != null);
        return ScriptIndex.Scan(isExecutable: path =>
            ScriptLauncher.IsRunnable(path, pathExt, hasPython: !IsPython(path) || hasPython.Value));
    }

    private static bool IsPython(string path) =>
        System.IO.Path.GetExtension(path).ToLowerInvariant() is ".py" or ".pyw";

    /// <summary>
    /// Drops launch counts of apps that were uninstalled and commands that are gone. Call it once
    /// quicklinks are set, or their counts go too.
    /// </summary>
    public void ForgetMissing()
    {
        var ids = EveryCommand.Select(c => $"cmd:{c.Id}").ToHashSet();
        Quietly(() => frecency.Prune(key => key.StartsWith("cmd:", StringComparison.Ordinal) ? ids.Contains(key) : File.Exists(key)));
    }

    public void Toggle()
    {
        if (Panel.IsShown)
        {
            Dismiss();
            return;
        }
        scores = LoadScores();
        EnterSearch();
        Panel.Present();
        _ = Rescan();
    }

    /// <summary>Looks for new apps and scripts off the UI thread and shows them if any changed.</summary>
    private async Task Rescan()
    {
        IReadOnlyList<AppItem> fresh;
        List<Script> freshScripts;
        try
        {
            (fresh, freshScripts) = await Task.Run(() => (appSource.Scan(), ScanScripts()));
        }
        catch (Exception e)
        {
            Log.Error($"rescan failed: {e.Message}");
            return;
        }
        if (fresh.SequenceEqual(apps) && freshScripts.SequenceEqual(scripts)) return;
        apps = fresh;
        SetScripts(freshScripts);
        ForgetMissing();
        scores = LoadScores();
        if (Mode == null) QueryChanged(Panel.Query);
    }

    private Dictionary<string, double> LoadScores()
    {
        try
        {
            return frecency.Scores();
        }
        catch (DatabaseError)
        {
            return [];
        }
    }

    private void SetScripts(List<Script> fresh)
    {
        if (fresh.SequenceEqual(scripts)) return;
        scripts = fresh;
        scriptCommands = ScriptCommand.All(fresh);
    }

    /// <summary>
    /// Hides the panel. <paramref name="restoreFocus"/> false, after opening something that takes
    /// the focus itself, leaves the window that had it before alone.
    /// </summary>
    public void Dismiss(bool restoreFocus = true) => Panel.Dismiss(restoreFocus);

    /// <summary>
    /// Opens the panel straight into <paramref name="command"/>, e.g. clipboard history on its
    /// hotkey; closes it when that command is already showing. Over a showing mode that
    /// <see cref="ModeCommand.TakesPastes"/>, it opens on top of it, so Esc and pastes go back
    /// there as they would to an app.
    /// </summary>
    public void Open(ModeCommand command, string query = "")
    {
        if (Panel.IsShown && Mode == command)
        {
            Dismiss();
            return;
        }
        if (Panel.IsShown && !message && Mode is { TakesPastes: true } target)
        {
            var row = Panel.SelectedIndex;
            var id = row >= 0 && row < modeRows.Count ? modeRows[row].Id : "";
            parents = [new Parent(target, Panel.Query, row, id)];
            Enter(command, query);
            return;
        }
        direct = true;
        parents = [];
        Enter(command, query, present: !Panel.IsShown);
    }

    /// <summary>The apps and commands named like <paramref name="query"/>, best first, as a hotkey could run them.</summary>
    public IReadOnlyList<PanelRow> Suggestions(string query, int limit = 8) =>
        Rank(AllItems, query).Take(limit).Select(item => item switch
        {
            Item.App app => new PanelRow(app.Value.Name, hint: "app", icon: Icon(app.Value.Path),
                matches: Fuzzy.Positions(query, app.Value.Name)),
            Item.CommandItem c => new PanelRow(c.Command.Name, hint: c.Command.Hint,
                icon: Icons ? c.Command.Icon : null, matches: Fuzzy.Positions(query, c.Command.Name)),
            Item.InlineItem i => i.Result.Row,
            _ => default,
        }).ToList();

    // MARK: - Hotkeys

    /// <summary>
    /// Whether <paramref name="target"/>, as typed in the launcher, names an app or command;
    /// <paramref name="aliased"/> false leaves aliases out, as an alias's own target does.
    /// </summary>
    public bool CanRun(string target, bool aliased = true) => Resolve(target, aliased) != null;

    /// <summary>
    /// Runs <paramref name="target"/> from a <c>[hotkeys]</c> entry: opens an app, enters a mode
    /// like <see cref="Open"/> does, or runs a command, showing the panel only for output. False
    /// when nothing has the name. <paramref name="inPanel"/>, for <c>[panel_hotkeys]</c>, enters a
    /// mode on top of the current one, so Esc goes back.
    /// </summary>
    public bool Run(string target, bool inPanel = false)
    {
        if (Resolve(target) is not { } item) return false;
        switch (item)
        {
            case Item.App app:
                Perform(new Action.Open(new Uri(app.Value.Path)));
                break;
            case Item.CommandItem { Command: ModeCommand command, Argument: var argument }:
                // Through Run, which may take its own arguments, like `translate`'s languages.
                if (!inPanel)
                {
                    PerformHidden(command.Run(argument));
                }
                else if (Mode != command)
                {
                    Perform(command.Run(argument));
                }
                break;
            case Item.CommandItem c:
                PerformHidden(c.Command.Run(c.Argument));
                break;
        }
        return true;
    }

    /// <summary>A <c>[panel_hotkeys]</c> key while the panel has focus; a held key runs it once.</summary>
    private bool PanelHotkey(KeyStroke stroke)
    {
        if (stroke.Hotkey is not { } hotkey || !PanelHotkeys.TryGetValue(hotkey, out var target)) return false;
        if (!stroke.IsRepeat && !Run(target, inPanel: true))
        {
            Log.Error($"panel hotkey: no app or command named {target}");
        }
        return true;
    }

    /// <summary>
    /// What an alias starting <paramref name="target"/> stands for, else an app or command named
    /// exactly <paramref name="target"/> (commands first), else a command that takes the rest as
    /// its argument, like <c>gh swift</c>.
    /// </summary>
    private Item? Resolve(string target, bool aliased = true)
    {
        if (aliased && Alias.Expand(target, Aliases) is { } expanded && Resolve(expanded, aliased: false) is { } item)
        {
            return item;
        }
        var lower = SwiftText.Lower(SwiftText.Trim(target));
        if (AllCommands.FirstOrDefault(c => SwiftText.Lower(c.Name) == lower) is { } command)
        {
            return new Item.CommandItem(command, "");
        }
        if (apps.FirstOrDefault(a => SwiftText.Lower(a.Name) == lower) is { } app) return new Item.App(app);
        return CommandWithArgument(target) is { } found ? new Item.CommandItem(found.Command, found.Argument) : null;
    }

    /// <summary><see cref="Perform"/>, but slow work runs without the panel, which opens only to show output.</summary>
    private void PerformHidden(Action action)
    {
        if (Panel.IsShown)
        {
            Perform(action);
            return;
        }
        switch (action)
        {
            case Action.Wait { Work: var work }:
                _ = RunHidden(work);
                break;
            case Action.Background { Work: var work }:
                _ = RunHidden(work);
                break;
            case Action.Toast toast:
                PerformHidden(toast.After);
                this.toast.Show(toast.Text);
                break;
            case Action.Show:
                EnterSearch();
                Perform(action);
                Panel.Present();
                break;
            case Action.Enter enter:
                Open(enter.Command, enter.Query);
                break;
            case Action.Replace replace:
                Open(replace.Command, replace.Query);
                break;
            case Action.Stay or Action.Refresh or Action.SetQuery or Action.Back:
                break;
            default:
                Perform(action);
                break;
        }
    }

    /// <summary>Slow work without the panel, started once the current event is done, like a Swift task.</summary>
    private async Task RunHidden(Func<Task<Action>> work)
    {
        await Task.Yield();
        Action next;
        try
        {
            next = await work();
        }
        catch (Exception e)
        {
            Log.Error($"background work failed: {e}");
            return;
        }
        PerformHidden(next);
    }

    /// <summary>Asks <paramref name="command"/> for its output again if it is showing, e.g. after a new clip.</summary>
    public void Refresh(ModeCommand command)
    {
        if (!Panel.IsShown || Mode != command || waiting || message) return;
        Request(Panel.Query, command, delay: 0, keep: true);
    }

    // MARK: - Modes

    /// <summary>
    /// Hands the panel to <paramref name="command"/>, starting from <paramref name="query"/>. With
    /// <paramref name="present"/>, the panel shows once the first output is in, so it opens at the
    /// right size.
    /// </summary>
    private void Enter(ModeCommand command, string query, bool present = false)
    {
        Mode = command;
        Panel.SetPrompt(command.Prompt, command.Placeholder);
        Panel.Heading = command.Heading;
        Panel.Query = query;
        if (!present) Show(new Output.None());
        Request(query, command, delay: 0, present: present);
    }

    /// <summary>Back to the mode that entered this one, its query and selection as they were.</summary>
    private void Back()
    {
        if (parents.Count == 0)
        {
            if (direct) Dismiss();
            else EnterSearch();
            return;
        }
        var parent = parents[^1];
        parents.RemoveAt(parents.Count - 1);
        Mode = parent.Mode;
        Panel.SetPrompt(parent.Mode.Prompt, parent.Mode.Placeholder);
        Panel.Heading = parent.Mode.Heading;
        Panel.Query = parent.Query;
        Request(parent.Query, parent.Mode, delay: 0, restore: (parent.Row, parent.Id));
    }

    /// <summary>A key with Ctrl, Alt or Win in a recording mode: its hotkey text becomes the query.</summary>
    private bool Record(KeyStroke stroke)
    {
        if (Mode is not { RecordsHotkeys: true } mode || stroke.Hotkey?.PlatformText() is not { } text) return false;
        Panel.Query = text;
        Request(text, mode, delay: 0);
        return true;
    }

    /// <summary>
    /// Asks <paramref name="command"/> for the output of <paramref name="query"/> once typing
    /// pauses for <paramref name="delay"/> seconds. <paramref name="keep"/> leaves the selection on
    /// the same row, for refreshes; <paramref name="restore"/> puts it on the row with that id,
    /// else that index.
    /// </summary>
    private void Request(
        string query, ModeCommand command, double delay = 0.12, bool keep = false, bool present = false,
        (int Row, string Id)? restore = null)
    {
        StartPending(async cancellation =>
        {
            if (delay > 0)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(delay), cancellation);
                }
                catch (TaskCanceledException)
                {
                }
            }
            if (cancellation.IsCancellationRequested) return;
            var output = await command.OutputFor(query, cancellation);
            if (cancellation.IsCancellationRequested || Mode != command) return;
            Show(output, keep, restore);
            if (present) Panel.Present();
        });
    }

    /// <summary>Runs <paramref name="work"/> as the one pending task, with the spinner on until it ends.</summary>
    private void StartPending(Func<CancellationToken, Task> work)
    {
        pending?.Cancel();
        pendingID++;
        var id = pendingID;
        Panel.Busy = true;
        var source = new CancellationTokenSource();
        pending = source;
        _ = Run();

        async Task Run()
        {
            // Started after the current event, as a Swift task on the main actor is.
            await Task.Yield();
            try
            {
                await work(source.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Log.Error($"command failed: {e}");
            }
            if (pendingID != id) return;
            Panel.Busy = Mode?.Busy ?? false;
        }
    }

    private void CancelPending()
    {
        pending?.Cancel();
        pendingID++;
        Panel.Busy = false;
    }

    private void Show(Output output, bool keep = false, (int Row, string Id)? restore = null)
    {
        var previous = restore?.Row ?? (keep ? Panel.SelectedIndex : 0);
        var previousID = restore?.Id ?? (previous >= 0 && previous < modeRows.Count ? modeRows[previous].Id : "");
        message = false;
        detail = null;
        modeRows = [];
        switch (output)
        {
            case Output.None:
                Panel.SetRows([]);
                Panel.Collapsed = true;
                break;
            case Output.Text or Output.Styled:
                Panel.SetRows([]);
                Panel.SetLayout(PanelLayout.Detail);
                Panel.DetailMeta = "";
                if (output is Output.Styled styled) Panel.ShowDetail(runs: styled.Runs, follow: keep);
                else if (output is Output.Text text) Panel.ShowDetail(text: text.Content, follow: keep);
                Panel.Collapsed = false;
                break;
            case Output.Rows or Output.List:
                var rows = output is Output.Rows r ? r.Items : ((Output.List)output).Items;
                if (output is Output.List list && rows.Count > 0)
                {
                    detail = list.Detail;
                    Panel.SetLayout(PanelLayout.ListAndDetail);
                }
                else
                {
                    Panel.SetLayout(PanelLayout.List);
                }
                modeRows = rows.ToList();
                int? index = null;
                if (previousID.Length > 0)
                {
                    var found = modeRows.FindIndex(row => row.Id == previousID);
                    if (found >= 0) index = found;
                }
                var visible = modeRows.ToList();
                if (!Icons)
                {
                    for (int i = 0; i < visible.Count; i++)
                    {
                        var row = visible[i];
                        row.Icon = null;
                        visible[i] = row;
                    }
                }
                Panel.SetRows(visible, select: index ?? previous);
                Panel.Collapsed = false;
                break;
        }
    }

    /// <summary>Shows the preview of the selected row, for <see cref="Output.List"/> output.</summary>
    private void Select(int row)
    {
        if (detail == null || row < 0 || row >= modeRows.Count) return;
        switch (detail(row))
        {
            case Detail.Text text:
                Panel.ShowDetail(text: text.Content);
                Panel.DetailMeta = text.Meta;
                break;
            case Detail.Image image:
                Panel.ShowDetail(image: image.Content);
                Panel.DetailMeta = image.Meta;
                break;
        }
    }

    /// <summary>A mode's Ctrl shortcuts act on the selected row.</summary>
    private bool Key(KeyStroke stroke, int row)
    {
        if (Mode is not { } mode || message) return false;
        var action = mode.Actions(Panel.Query, row).FirstOrDefault(a => a.Key?.Matches(stroke) == true);
        if (action == null) return false;
        Perform(action.Run());
        return true;
    }

    private void Perform(Action action)
    {
        switch (action)
        {
            case Action.Close:
                Dismiss();
                break;
            case Action.Stay:
                break;
            case Action.Copy copy:
                Pasteboard.SetString(copy.Text);
                Dismiss();
                break;
            case Action.CopyObjects copy:
                if (copy.Objects.GetFormats().Length > 0) Pasteboard.SetObjects(copy.Objects);
                Dismiss();
                break;
            case Action.Paste paste:
                if (paste.Objects.GetFormats().Length == 0)
                {
                    Dismiss();
                    return;
                }
                Pasteboard.SetObjects(paste.Objects);
                if (parents.Count > 0 && parents[^1].Mode is { TakesPastes: true } target)
                {
                    Back();
                    if (target.Paste(paste.Objects) is { } next) Perform(next);
                    else Panel.PasteIntoQuery();
                    return;
                }
                Dismiss();
                Paster.Paste();
                break;
            case Action.Open open:
                // What opens takes the focus itself.
                Dismiss(restoreFocus: !Workspace.Open(open.Url));
                break;
            case Action.Reveal reveal:
                Workspace.Reveal(reveal.Url);
                Dismiss(restoreFocus: false);
                break;
            case Action.Enter enter:
                if (Mode is { } current)
                {
                    var row = Panel.SelectedIndex;
                    var id = row >= 0 && row < modeRows.Count ? modeRows[row].Id : "";
                    parents.Add(new Parent(current, Panel.Query, row, id));
                }
                Enter(enter.Command, enter.Query);
                break;
            case Action.Replace replace:
                Enter(replace.Command, replace.Query);
                break;
            case Action.Back:
                Back();
                break;
            case Action.Refresh:
                if (Mode is not { } refreshed) break;
                // The prompt may show state the action just changed, like `ai`'s thinking level.
                Panel.SetPrompt(refreshed.Prompt, refreshed.Placeholder);
                Request(Panel.Query, refreshed, delay: 0, keep: true);
                break;
            case Action.SetQuery set:
                Panel.Query = set.Query;
                if (Mode is { } queried)
                {
                    Panel.SetPrompt(queried.Prompt, queried.Placeholder);
                    Request(set.Query, queried, delay: 0, keep: true);
                }
                break;
            case Action.Show show:
                items = [];
                Show(new Output.Text(show.Text));
                message = true;
                break;
            case Action.Wait wait:
                items = [];
                modeRows = [];
                detail = null;
                Panel.SetLayout(PanelLayout.List);
                Panel.SetRows([]);
                Panel.Collapsed = true;
                waiting = true;
                StartPending(async cancellation =>
                {
                    Action next;
                    try
                    {
                        next = await wait.Work();
                    }
                    finally
                    {
                        waiting = false;
                    }
                    if (cancellation.IsCancellationRequested || !Panel.IsShown) return;
                    Perform(next);
                });
                break;
            case Action.Toast toast:
                Perform(toast.After);
                this.toast.Show(toast.Text);
                break;
            case Action.Background background:
                Dismiss();
                PerformHidden(background);
                break;
        }
    }

    // MARK: - Search

    private void EnterSearch()
    {
        // A query typed in a mode is remembered as `define word`, which offers the mode again.
        if (Mode is { } mode && parents.Count == 0 && SwiftText.Trim(Panel.Query).Length > 0)
        {
            var query = Panel.Query;
            Quietly(() => queryHistory.Record($"{mode.Name} {query}"));
        }
        CancelPending();
        parents = [];
        Mode = null;
        direct = false;
        message = false;
        detail = null;
        modeRows = [];
        Panel.SetPrompt("", "search apps and commands");
        Panel.Heading = null;
        Panel.SetLayout(PanelLayout.List);
        Panel.Query = "";
        QueryChanged("");
    }

    private void QueryChanged(string query)
    {
        message = false;
        if (Mode is { } mode)
        {
            Request(query, mode);
            return;
        }
        // Typing drops a pending Wait result and any text it showed.
        CancelPending();
        Panel.SetLayout(PanelLayout.List);
        var lower = SwiftText.Lower(SwiftText.Trim(query));
        if (lower.Length == 0)
        {
            items = [];
        }
        else if (Alias.Expand(query, Aliases) is { } expanded && Resolve(expanded, aliased: false) is { } alias)
        {
            // An alias puts what it stands for first, like Windows Terminal for `wt`.
            items = [alias, .. Rank(AllItems, query).Where(i => i.Key != alias.Key)];
        }
        else if (CommandWithArgument(query) is { } found)
        {
            // Apps and commands named like the whole query, like Find My for `find my`, go first.
            var whole = SwiftText.Lower(query);
            var named = AllItems.Where(i => SwiftText.Lower(i.Name).StartsWith(whole, StringComparison.Ordinal));
            items = [.. Rank(named, query), new Item.CommandItem(found.Command, found.Argument)];
        }
        else
        {
            items = Rank(AllItems, query);
            var inline = inlines.Select(i => i.Match(query)).FirstOrDefault(m => m != null);
            // Other modes and the web only when nothing is named like the query: fuzzy hits
            // like Contacts for `cats` don't count. A leading `=` is always a calculation, so a
            // half-typed one like `=(1+2)*` gets no fallbacks either.
            if (inline is { } result)
            {
                items.Insert(0, new Item.InlineItem(result));
            }
            else if (!lower.StartsWith('=')
                && !items.Any(i => SwiftText.Lower(i.Name).StartsWith(lower, StringComparison.Ordinal)))
            {
                items.AddRange(Fallbacks(query, items));
                if (WebSearch(query) is { } web) items.Add(new Item.InlineItem(web));
            }
        }
        var rows = items.Select(item => item switch
        {
            Item.App app => new PanelRow(item.Name, hint: "app", icon: Icon(app.Value.Path),
                matches: Fuzzy.Positions(query, item.Name)),
            Item.CommandItem c => new PanelRow(item.Name, hint: c.Command.Hint, icon: Icons ? c.Command.Icon : null,
                matches: c.Argument.Length == 0 ? Fuzzy.Positions(query, item.Name) : []),
            Item.InlineItem i => WithoutIcon(i.Result.Row),
            _ => default,
        }).ToList();
        if (Notice is { } notice) rows.Insert(0, new PanelRow($"! {notice}", dim: true));
        Panel.SetRows(rows, select: Notice == null ? 0 : 1);
        Panel.Collapsed = rows.Count == 0;
    }

    private PanelRow WithoutIcon(PanelRow row)
    {
        if (!Icons) row.Icon = null;
        return row;
    }

    private IEnumerable<Item> AllItems =>
        // The web search shows only as the last-row fallback, never as a search hit.
        apps.Select(a => (Item)new Item.App(a))
            .Concat(AllCommands.Where(c => c is not WebSearchCommand).Select(c => new Item.CommandItem(c, "")));

    private List<Item> Rank(IEnumerable<Item> items, string query)
    {
        var scores = this.scores;
        return Ranker.Rank(items, query, i => i.Name, i => scores.GetValueOrDefault(i.Key));
    }

    /// <summary>
    /// Up on an empty query starts walking past queries, on <c>=</c> past calculations only; Up
    /// and Down keep walking until an edit.
    /// </summary>
    private bool History(int delta)
    {
        if (Mode != null) return false;
        if (!historyCursor.IsBrowsing)
        {
            if (delta >= 0) return false;
            List<string> recent;
            try
            {
                recent = queryHistory.Recent();
            }
            catch (DatabaseError)
            {
                recent = [];
            }
            switch (SwiftText.Trim(Panel.Query))
            {
                case "":
                    historyCursor = new HistoryCursor(recent);
                    break;
                case "=":
                    historyCursor = new HistoryCursor(QueryHistory.Calculations(recent), home: "=");
                    break;
                default:
                    return false;
            }
        }
        if ((delta < 0 ? historyCursor.Older() : historyCursor.Newer()) is { } query)
        {
            Panel.Query = query;
            QueryChanged(query);
        }
        return true;
    }

    /// <summary><c>define word</c> → the define command and "word". The longest matching name wins.</summary>
    private (Command Command, string Argument)? CommandWithArgument(string query)
    {
        var lower = SwiftText.Lower(query);
        var command = AllCommands
            .Where(c => c.TakesArgument && lower.StartsWith(SwiftText.Lower(c.Name) + " ", StringComparison.Ordinal))
            .MaxBy(c => SwiftText.Count(c.Name));
        if (command == null) return null;
        var argument = string.Concat(SwiftText.Characters(query).Skip(SwiftText.Count(command.Name) + 1));
        return (command, SwiftText.Trim(argument));
    }

    /// <summary><c>define query</c>, <c>find query</c> …: every fallback mode not already listed, run on the query.</summary>
    private IEnumerable<Item> Fallbacks(string query, List<Item> listed)
    {
        var text = SwiftText.Trim(query);
        var shown = listed.Select(i => i.Key).ToHashSet();
        return AllCommands.OfType<ModeCommand>()
            .Where(c => c.Fallback && !shown.Contains($"cmd:{c.Id}"))
            .Select(c => new Item.CommandItem(c, text))
            .ToList();
    }

    /// <summary>The last row, "search the web for …", unless <c>search_url</c> is empty.</summary>
    private InlineResult? WebSearch(string query)
    {
        var text = SwiftText.Trim(query);
        if (text.Length == 0 || webCommand == null || webCommand.Url(text) is not { } url) return null;
        return new InlineResult(
            new PanelRow($"{webCommand.Name} “{text}”", hint: webCommand.Hint, icon: webCommand.Icon), new Action.Open(url));
    }

    private ImageSource? Icon(string path)
    {
        if (!Icons) return null;
        if (iconCache.TryGetValue(path, out var cached)) return cached;
        var image = Lx.Icon.App(path);
        iconCache[path] = image;
        return image;
    }

    private Item? ItemAt(int row)
    {
        var index = row - (Notice == null ? 0 : 1);
        return index >= 0 && index < items.Count ? items[index] : null;
    }

    private void Submit(int row)
    {
        // A message's rows aren't the mode's, so Enter would act on what it already did.
        if (message) return;
        if (Mode is { } mode)
        {
            Perform(mode.Submit(Panel.Query, row));
            return;
        }
        if (ItemAt(row) is not { } item) return;
        var query = Panel.Query;
        Quietly(() => queryHistory.Record(query));
        switch (item)
        {
            case Item.App app:
                Quietly(() => frecency.Record(item.Key));
                Perform(new Action.Open(new Uri(app.Value.Path)));
                break;
            case Item.CommandItem c:
                Quietly(() => frecency.Record(item.Key));
                Perform(c.Command.Run(c.Argument));
                break;
            case Item.InlineItem i:
                Perform(i.Result.Action);
                break;
        }
    }

    private bool Tab(int row)
    {
        if (Mode != null || ItemAt(row) is not Item.CommandItem { Command: ModeCommand command } item) return false;
        var query = Panel.Query;
        Quietly(() => frecency.Record(item.Key));
        Quietly(() => queryHistory.Record(query));
        Perform(command.Run(item.Argument));
        return true;
    }

    /// <summary>The Ctrl+K menu: Enter first, then what else the item offers.</summary>
    private IReadOnlyList<PanelAction> Actions(int row)
    {
        if (Mode is { } mode)
        {
            return mode.Actions(Panel.Query, row)
                .Select(action => new PanelAction(action.Title, action.Key?.Label ?? "", () => Perform(action.Run())))
                .ToList();
        }
        if (ItemAt(row) is not { } item) return [];
        System.Action submit = () => Submit(row);
        switch (item)
        {
            case Item.App app:
                var url = new Uri(app.Value.Path);
                return
                [
                    new PanelAction("open", Shortcut.Enter(), submit),
                    new PanelAction("show in explorer", () => Perform(new Action.Reveal(url))),
                    new PanelAction("copy path", () => Perform(new Action.Copy(app.Value.Path))),
                ];
            case Item.CommandItem:
                return [new PanelAction("run", Shortcut.Enter(), submit)];
            case Item.InlineItem i:
                return [new PanelAction(i.Result.Row.Hint.Length == 0 ? "run" : i.Result.Row.Hint, Shortcut.Enter(), submit)];
            default:
                return [];
        }
    }

    private void Cancel()
    {
        if (Mode == null) Dismiss();
        else Back();
    }

    /// <summary>Swift's <c>try?</c> on a database write: a failure only loses history.</summary>
    private static void Quietly(System.Action write)
    {
        try
        {
            write();
        }
        catch (DatabaseError)
        {
        }
    }
}
