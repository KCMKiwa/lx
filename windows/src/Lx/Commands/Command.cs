using System.Windows;
using System.Windows.Media;
using Lx.Core;

namespace Lx;

// Extensions never touch the panel: they return an `Action` or `Output` and the launcher
// renders it, so every command looks and behaves alike. Need something new? Add a case.

/// <summary>What the launcher does after a command runs. Not <see cref="System.Action"/>.</summary>
public abstract record Action
{
    private Action()
    {
    }

    /// <summary>Close the panel.</summary>
    public sealed record Close : Action;

    /// <summary>Keep the panel open as it is.</summary>
    public sealed record Stay : Action;

    /// <summary>Put the text on the clipboard and close.</summary>
    public sealed record Copy(string Text) : Action;

    /// <summary>Put these formats (rich text, images, files) on the clipboard and close.</summary>
    public sealed record CopyObjects(IDataObject Objects) : Action;

    /// <summary>
    /// Put these formats on the clipboard, close, and paste them into the frontmost app, or back
    /// into the mode this one was opened over when that one <see cref="ModeCommand.TakesPastes"/>.
    /// </summary>
    public sealed record Paste(IDataObject Objects) : Action;

    /// <summary>Open a file, app or URL and close.</summary>
    public sealed record Open(Uri Url) : Action;

    /// <summary>Show the file in Explorer and close.</summary>
    public sealed record Reveal(Uri Url) : Action;

    /// <summary>
    /// Hand the panel to a mode command, starting from <c>Query</c>. From inside a mode, Esc in
    /// the new one comes back to it.
    /// </summary>
    public sealed record Enter(ModeCommand Command, string Query) : Action;

    /// <summary>Swap the current mode for another, so Esc skips it, e.g. the second step of a form.</summary>
    public sealed record Replace(ModeCommand Command, string Query) : Action;

    /// <summary>Leave the mode, like Esc: back to the mode that entered it, refreshed, or to search.</summary>
    public sealed record Back : Action;

    /// <summary>Ask the mode for its output again, keeping the selection on the same row.</summary>
    public sealed record Refresh : Action;

    /// <summary>Set the query and ask the mode for its output again, keeping the selection.</summary>
    public sealed record SetQuery(string Query) : Action;

    /// <summary>Show the text in the panel; typing goes back to the results.</summary>
    public sealed record Show(string Text) : Action;

    /// <summary>
    /// Do <see cref="After"/>, then confirm with the text in a toast outside the panel, which takes
    /// no focus; e.g. <c>new Action.Toast("copied", new Action.Copy(text))</c>.
    /// </summary>
    public sealed record Toast : Action
    {
        public Toast(string text, Action? after = null)
        {
            Text = text;
            After = after ?? new Close();
        }

        public string Text { get; }

        public Action After { get; }
    }

    /// <summary>
    /// Keep the panel while slow work runs, then do what it returns. Closing the panel or typing
    /// drops the result.
    /// </summary>
    public sealed record Wait(Func<Task<Action>> Work) : Action;

    /// <summary>
    /// Close the panel and run slow work without it, like a screen capture; the panel opens again
    /// only to show what it returns.
    /// </summary>
    public sealed record Background(Func<Task<Action>> Work) : Action;
}

/// <summary>What a mode command shows for its query. The layout follows from the case.</summary>
public abstract record Output
{
    private Output()
    {
    }

    /// <summary>Nothing yet: the panel collapses to the query line.</summary>
    public sealed record None : Output;

    /// <summary>Scrollable text filling the panel.</summary>
    public sealed record Text(string Content) : Output;

    /// <summary>Scrollable styled text, like Markdown from <see cref="Markdown.Render"/>.</summary>
    public sealed record Styled(IReadOnlyList<TextRun> Runs) : Output;

    /// <summary>A list; Enter passes the selected index to <see cref="ModeCommand.Submit"/>.</summary>
    public sealed record Rows(IReadOnlyList<PanelRow> Items) : Output;

    /// <summary>A list with a preview of the selected row beside it, asked for on every move.</summary>
    public sealed record List(IReadOnlyList<PanelRow> Items, Func<int, Detail> Detail) : Output;
}

/// <summary>The preview beside a <see cref="Output.List"/>, with a dim line of facts below it.</summary>
public abstract record Detail
{
    private Detail()
    {
    }

    public sealed record Text(string Content, string Meta = "") : Detail;

    public sealed record Image(ImageSource? Content, string Meta = "") : Detail;
}

/// <summary>
/// The shortcut of a ⌘K menu entry: <c>CommandAction.Key</c> on the Mac. ⌘ is Ctrl on Windows,
/// and the hints name keys the Windows way.
/// </summary>
public abstract record CommandKey
{
    private CommandKey()
    {
    }

    /// <summary>Shown as Enter; the list's Enter goes to <c>Submit</c>, so list it first when it does the same.</summary>
    public static CommandKey Enter { get; } = new EnterKey();

    /// <summary>Ctrl plus this key, which also runs it straight from the list, e.g. 'p', '⌫' or '↵'.</summary>
    public static CommandKey Command(char key) => new Chord(key, false);

    /// <summary>Ctrl+Shift plus this key, like <see cref="Command"/>.</summary>
    public static CommandKey ShiftCommand(char key) => new Chord(key, true);

    /// <summary>The hint, like <c>Enter</c>, <c>Ctrl+P</c> or <c>Ctrl+Shift+Backspace</c>.</summary>
    public string Label => this switch
    {
        Chord { Shift: true } chord => Shortcut.ShiftCommand(chord.Key),
        Chord chord => Shortcut.Command(chord.Key),
        _ => Shortcut.Enter(),
    };

    public bool Matches(KeyStroke stroke) => this is Chord chord && Shortcut.Matches(chord.Key, chord.Shift, stroke);

    private sealed record EnterKey : CommandKey;

    private sealed record Chord(char Key, bool Shift) : CommandKey;
}

/// <summary>One entry of a mode's ⌘K menu.</summary>
public sealed class CommandAction
{
    public CommandAction(string title, CommandKey? key, Func<Action> run)
    {
        Title = title;
        Key = key;
        Run = run;
    }

    public CommandAction(string title, Func<Action> run) : this(title, null, run)
    {
    }

    public string Title { get; }

    public CommandKey? Key { get; }

    public Func<Action> Run { get; }
}

/// <summary>
/// A launcher entry that is not an app. Write a class deriving from <see cref="Command"/> (or
/// <see cref="ModeCommand"/>) in this folder and list it in <see cref="BuiltIns.BuiltInCommands"/>.
/// Everything runs on the UI thread, as the Mac's commands run on the main actor.
/// </summary>
public abstract class Command
{
    /// <summary>Stable and unique: launch history is keyed on it.</summary>
    public abstract string Id { get; }

    /// <summary>Whether the launcher offers it now; a command that needs a missing tool hides.</summary>
    public virtual bool Available => true;

    /// <summary>Shown in the list and fuzzy-matched against the query.</summary>
    public abstract string Name { get; }

    public abstract ImageSource? Icon { get; }

    /// <summary>The dim hint beside the name, "command" unless set.</summary>
    public virtual string Hint => "command";

    /// <summary>
    /// Whether typing the name, a space and more offers it alone with the rest as
    /// <c>argument</c>. Mode commands always do.
    /// </summary>
    public virtual bool TakesArgument => false;

    /// <summary>Runs on Enter. <paramref name="argument"/> is the text typed after the name, if any.</summary>
    public abstract Action Run(string argument);
}

/// <summary>
/// A command with its own prompt, like <c>define</c>. Enter or Tab on it enters it, typing its
/// name and a space offers it with the rest as the query, Esc leaves.
/// </summary>
public abstract class ModeCommand : Command
{
    public abstract string Prompt { get; }

    public abstract string Placeholder { get; }

    /// <summary>
    /// Keys pressed with Ctrl, Alt or Win become the query as hotkey text, like <c>opt+space</c>, and
    /// lx's own hotkeys pause so they can be recorded too.
    /// </summary>
    public virtual bool RecordsHotkeys => false;

    /// <summary>
    /// Shown instead of the prompt and query line, for a list you browse rather than a prompt you
    /// answer, like "settings". <c>/</c> brings the query line back to filter, Esc hides it.
    /// </summary>
    public virtual string? Heading => null;

    /// <summary>
    /// Pastes like an app would: clipboard history or emoji opened over it paste back into it
    /// instead of into the app behind the panel. A heading's keys only filter, and a recorder's are
    /// hotkeys, so neither has a query to paste into.
    /// </summary>
    public virtual bool TakesPastes => Heading == null && !RecordsHotkeys;

    /// <summary>Takes what is on <paramref name="clipboard"/>, or returns null to let the query field paste it.</summary>
    public virtual Action? Paste(IDataObject clipboard) => null;

    /// <summary>Whether it gets a row running the query when nothing else matches, like <c>define …</c>.</summary>
    public virtual bool Fallback => false;

    /// <summary>
    /// Work of its own is running, like an answer coming in: the spinner stays on. Call
    /// <see cref="LauncherController.Refresh"/> when it changes.
    /// </summary>
    public virtual bool Busy => false;

    public override bool TakesArgument => true;

    public override Action Run(string argument) => new Action.Enter(this, argument);

    /// <summary>
    /// <c>output(for:)</c>: called after typing pauses; superseded calls are cancelled through
    /// <paramref name="cancellation"/>, as Swift cancels the task. Runs on the UI thread; move slow
    /// work off it with <see cref="Task.Run(Func{Task})"/>.
    /// </summary>
    public abstract Task<Output> OutputFor(string query, CancellationToken cancellation);

    /// <summary>Enter inside the mode; <paramref name="row"/> is the selected row.</summary>
    public virtual Action Submit(string query, int row) => new Action.Stay();

    /// <summary>The ⌘K menu for <paramref name="row"/>; their Ctrl shortcuts work from the list too.</summary>
    public virtual IReadOnlyList<CommandAction> Actions(string query, int row) => [];
}

/// <summary>Looks at every launcher query and may offer one result above the apps, like <c>2+2</c>.</summary>
public interface Inline
{
    /// <summary>null when the query is not for this inline.</summary>
    InlineResult? Match(string query);
}

public record struct InlineResult(PanelRow Row, Action Action);

/// <summary>The commands and inlines lx ships; <c>builtInCommands</c> and <c>builtInInlines</c> on the Mac.</summary>
public static class BuiltIns
{
    /// <summary>
    /// Every command the launcher offers, in addition to apps. Commands that need app state (like
    /// clipboard history, which keeps a store) are built by the app and passed in.
    /// </summary>
    // The Mac's list, in order: Define, Find, ai, clipboard, emoji, settings, initConfig, Kill,
    // Translate, timer, keepAwake, OCR, Quit. The commands not ported yet go where their
    // comments are, taking the same parameters as on the Mac.
    public static List<Command> BuiltInCommands(SettingsCommand settings, InitConfigCommand initConfig) =>
    [
        // new DefineCommand(), new FindCommand(), ai, clipboard, emoji,
        settings, initConfig,
        // new KillCommand(), new TranslateCommand(), timer, keepAwake, new OCRCommand(),
        new QuitCommand(),
    ];

    /// <summary>Every inline the launcher asks, in order; the first match wins.</summary>
    public static IReadOnlyList<Inline> BuiltInInlines() =>
    [
        new CalculatorInline(), new UnitInline(), new CurrencyInline(),
    ];
}
