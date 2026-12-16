using System.Globalization;
using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>clipboard history</c>: search past clips with a preview beside them. Enter pastes the entry
/// into the frontmost app, Ctrl+Enter only copies it, Ctrl+P pins or unpins it, Ctrl+Backspace
/// deletes it, Ctrl+Shift+Backspace asks before deleting every unpinned entry.
/// </summary>
public sealed class ClipboardCommand : ModeCommand
{
    private readonly ClipboardStore store;
    private readonly ClipboardWatcher watcher;
    private readonly Func<Action> enable;
    private bool offeringEnable;
    /// <summary>The entries behind the rows last returned by <see cref="OutputFor"/>.</summary>
    private List<ClipEntry> shown = [];

    internal ClipboardCommand(ClipboardStore store, ClipboardWatcher watcher, Func<Action> enable)
    {
        this.store = store;
        this.watcher = watcher;
        this.enable = enable;
    }

    public override string Id => "clipboard";
    public override string Name => "clipboard history";
    public override string? Heading => "clipboard";
    public override string Prompt => "";
    public override string Placeholder => "";
    public override ImageSource? Icon => Lx.Icon.Symbol("doc.on.clipboard");

    public override Task<Output> OutputFor(string query, CancellationToken cancellation)
    {
        offeringEnable = false;
        try
        {
            shown = store.Search(query);
            if (shown.Count == 0)
            {
                if (store.List().Count > 0) return Task.FromResult<Output>(new Output.Text("no match"));
                if (watcher.IsEnabled) return Task.FromResult<Output>(new Output.Text("nothing copied yet"));
                offeringEnable = true;
                return Task.FromResult<Output>(new Output.Rows(
                    [new PanelRow($"Press {Shortcut.Enter()} to enable clipboard history")]));
            }
        }
        catch (DatabaseError error)
        {
            shown = [];
            return Task.FromResult<Output>(new Output.Text($"could not read clipboard history: {error}"));
        }
        var now = DateTimeOffset.Now;
        var rows = shown.Select(entry => new PanelRow(
            (entry.Pinned ? "* " : "") + entry.Title, hint: Age(entry.Date, now),
            id: entry.Id.ToString(CultureInfo.InvariantCulture))).ToList();
        return Task.FromResult<Output>(new Output.List(rows, Detail));
    }

    public override Action Submit(string query, int row) =>
        Actions(query, row).FirstOrDefault()?.Run() ?? new Action.Stay();

    public override IReadOnlyList<CommandAction> Actions(string query, int row)
    {
        if (offeringEnable && row == 0 && !watcher.IsEnabled)
        {
            return [new CommandAction("enable clipboard history", CommandKey.Enter, enable)];
        }
        if (Entry(row) is not { } entry) return [];
        return
        [
            new CommandAction("paste", CommandKey.Enter, () => new Action.Paste(ClipboardWatcher.Objects(entry, store))),
            new CommandAction("copy", CommandKey.Command('↵'),
                () => new Action.CopyObjects(ClipboardWatcher.Objects(entry, store))),
            new CommandAction(entry.Pinned ? "unpin" : "pin", CommandKey.Command('p'), () =>
            {
                Quietly(() => store.SetPinned(entry.Id, !entry.Pinned));
                return new Action.Refresh();
            }),
            new CommandAction("delete", CommandKey.Command('⌫'), () =>
            {
                Quietly(() => store.Delete(entry.Id));
                return new Action.Refresh();
            }),
            new CommandAction("clear unpinned", CommandKey.ShiftCommand('⌫'),
                () => new Action.Enter(new ClearUnpinned(store), "")),
        ];
    }

    /// <summary>Swift's <c>try?</c>: a failed write leaves the list as it was.</summary>
    private static void Quietly(System.Action write)
    {
        try
        {
            write();
        }
        catch (DatabaseError e)
        {
            Log.Error($"clipboard history: {e.Message}");
        }
    }

    private sealed class ClearUnpinned : ModeCommand
    {
        private readonly ClipboardStore store;

        public ClearUnpinned(ClipboardStore store)
        {
            this.store = store;
        }

        public override string Id => "clipboard-clear";
        public override string Name => "clear unpinned";
        public override string? Heading => "clipboard › clear all unpinned clips?";
        public override string Prompt => "";
        public override string Placeholder => "";
        public override ImageSource? Icon => null;

        public override Task<Output> OutputFor(string query, CancellationToken cancellation) =>
            Task.FromResult<Output>(new Output.Rows(
            [
                new PanelRow("cancel", hint: Shortcut.Escape()),
                new PanelRow("clear all unpinned clips", hint: "cannot be undone"),
            ]));

        public override Action Submit(string query, int row)
        {
            if (row != 1) return new Action.Back();
            try
            {
                store.Clear();
                return new Action.Back();
            }
            catch (DatabaseError error)
            {
                return new Action.Show($"could not clear clipboard history: {error}");
            }
        }
    }

    private ClipEntry? Entry(int row) => row >= 0 && row < shown.Count ? shown[row] : null;

    private Detail Detail(int row)
    {
        if (Entry(row) is not { } entry) return new Detail.Text("");
        var meta = new List<string>();
        if (entry.App != null) meta.Add(entry.App);
        meta.Add(entry.Date.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture));
        if (entry.Kind is ClipKind.Text or ClipKind.Rich) meta.Add($"{entry.Length} chars");
        if (entry.Kind == ClipKind.Rich) meta.Add("rich");
        if (entry.Pinned) meta.Add("pinned");
        var line = string.Join(" · ", meta);
        if (entry.Kind == ClipKind.Image)
        {
            return new Detail.Image(store.ImagePath(entry) is { } path ? Images.Load(path) : null, line);
        }
        string text;
        try
        {
            text = entry.Kind == ClipKind.Files ? entry.Text : store.Text(entry.Id, maxLength: 20000);
        }
        catch (DatabaseError)
        {
            text = "";
        }
        return new Detail.Text(text, line);
    }

    internal static string Age(DateTimeOffset date, DateTimeOffset now)
    {
        var s = (long)(now - date).TotalSeconds;
        return s switch
        {
            < 60 => "now",
            < 3600 => $"{s / 60}m",
            < 86400 => $"{s / 3600}h",
            _ => $"{s / 86400}d",
        };
    }
}
