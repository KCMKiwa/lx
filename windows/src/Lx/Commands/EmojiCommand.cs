using System.Windows;
using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>emoji [name]</c>: emoji and symbols by name, recently picked first. Enter pastes the selection
/// into the frontmost app, Ctrl+Enter only copies it, Ctrl+L copies its code point.
/// </summary>
public sealed class EmojiCommand : ModeCommand
{
    private readonly QueryHistory history;
    private readonly Lazy<List<Symbol>> all = new(() => Symbols.All());
    /// <summary>The symbols behind the rows last returned by <see cref="OutputFor"/>.</summary>
    private List<Symbol> shown = [];

    public EmojiCommand(QueryHistory history)
    {
        this.history = history;
    }

    public override string Id => "emoji";
    public override string Name => "emoji";
    public override string Prompt => "emoji ›";
    public override string Placeholder => "name, like heart, arrow or euro";
    public override ImageSource? Icon => Lx.Icon.Symbol("face.smiling");

    public override Task<Output> OutputFor(string query, CancellationToken cancellation)
    {
        List<string> recent;
        try
        {
            recent = history.Recent();
        }
        catch (DatabaseError)
        {
            recent = [];
        }
        var found = Symbols.Search(query, all.Value, recent);
        shown = found.Select(f => f.Symbol).ToList();
        if (found.Count == 0) return Task.FromResult<Output>(new Output.Text("no match"));
        return Task.FromResult<Output>(new Output.Rows(found.Select(f =>
        {
            // The symbol and two spaces come before the name.
            var offset = SwiftText.Count(f.Symbol.Value) + 2;
            return new PanelRow(
                f.Symbol.Value + "  " + f.Symbol.Name, hint: f.Symbol.IsEmoji ? "emoji" : f.Symbol.CodePoint,
                matches: f.Matches.Select(m => m + offset).ToArray(), id: f.Symbol.Value);
        }).ToList()));
    }

    public override Action Submit(string query, int row)
    {
        if (Pick(row) is not { } symbol) return new Action.Stay();
        return new Action.Paste(new DataObject(DataFormats.UnicodeText, symbol.Value));
    }

    public override IReadOnlyList<CommandAction> Actions(string query, int row)
    {
        if (row < 0 || row >= shown.Count) return [];
        var symbol = shown[row];
        var actions = new List<CommandAction>
        {
            new("paste", CommandKey.Enter, () => Submit(query, row)),
            new("copy", CommandKey.Command('↵'), () => Pick(row) is { } picked ? new Action.Copy(picked.Value) : new Action.Stay()),
        };
        if (symbol.CodePoint.Length > 0)
        {
            actions.Add(new CommandAction("copy code point", CommandKey.Command('l'), () => new Action.Copy(symbol.CodePoint)));
        }
        return actions;
    }

    /// <summary>The symbol on <paramref name="row"/>, recorded as recently picked.</summary>
    private Symbol? Pick(int row)
    {
        if (row < 0 || row >= shown.Count) return null;
        try
        {
            history.Record(shown[row].Value);
        }
        catch (DatabaseError)
        {
        }
        return shown[row];
    }
}
