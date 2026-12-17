using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>ai [question]</c>: asks DeepSeek, which may only search and read the web, and shows its answer
/// as it comes in. Enter in the mode sends a follow-up in the same conversation; it lasts until
/// Ctrl+N or <c>ai question</c> from the launcher starts a new one. Ctrl+T cycles how hard it
/// thinks, low unless changed, back to low with each new conversation. Ctrl+V with an image on the
/// clipboard, or Enter on one in clipboard history opened over <c>ai</c>, attaches it to the next
/// question.
/// </summary>
public sealed class AICommand : ModeCommand
{
    private sealed class Turn
    {
        public Turn(string question, int images)
        {
            Question = question;
            Images = images;
        }

        public string Question { get; }
        public int Images { get; }
        public string Answer { get; set; } = "";
    }

    private static readonly string[] ImageExtensions =
        [".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".dib", ".tif", ".tiff", ".webp", ".heic", ".heif", ".ico"];

    private readonly IImageShrinker shrinker = new ImageShrinker();
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly List<Turn> turns = [];
    /// <summary>Pasted images waiting for the next question.</summary>
    private List<byte[]> images = [];
    /// <summary>What the model has seen so far, for a follow-up to continue.</summary>
    private List<ChatMessage> history = [];
    /// <summary>What the running answer is doing, like <c>searching swift 6</c>, until text arrives.</summary>
    private string? status;
    private Task? job;
    private CancellationTokenSource? stop;
    /// <summary>Counts the questions asked, so a stopped answer can't touch the next one.</summary>
    private int generation;
    /// <summary>The <c>reasoning_effort</c> for the next question.</summary>
    private string effort = "low";
    private AI? ai;
    /// <summary><see cref="CheckSoon"/> is looking for the key.</summary>
    private bool checking;

    public override string Id => "ai";
    public override string Name => "ai";

    public override string Prompt
    {
        get
        {
            var prompt = effort == "low" ? "ai" : $"ai {effort}";
            if (images.Count > 0) prompt += $" +{images.Count} image{(images.Count == 1 ? "" : "s")}";
            return prompt + " ›";
        }
    }

    public override string Placeholder => $"ask, {Shortcut.Enter()} sends";
    public override ImageSource? Icon => Lx.Icon.Symbol("sparkles");

    /// <summary>Called on the UI thread whenever the conversation changes, to refresh the panel.</summary>
    public System.Action? OnChange { get; set; }

    /// <summary>How many characters fit on a line of the answer.</summary>
    public Func<int> Columns { get; set; } = () => int.MaxValue;

    /// <summary>Called once the API key is found, so hotkeys and aliases naming <c>ai</c> check out.</summary>
    public System.Action? OnAvailable { get; set; }

    public override bool Busy => job != null;

    /// <summary>DEEPSEEK_API_KEY is set; until <see cref="Check"/> finds it, <c>ai</c> stays hidden.</summary>
    public override bool Available => ai != null;

    /// <summary>
    /// Looks for DEEPSEEK_API_KEY, unless it was found already: in lx's own environment, then the
    /// user's and the machine's variables, where a key set after lx started shows up (the Mac asks
    /// the login shell).
    /// </summary>
    public void Check()
    {
        if (ai != null || ApiKey() is not { } key) return;
        Found(key);
    }

    /// <summary>
    /// <see cref="Check"/> with the lookup on the thread pool, for the hotkey: the user's and the
    /// machine's variables are read from the registry, which can be slow after lx sat idle, and
    /// the panel opens without waiting for it. Call on the UI thread.
    /// </summary>
    public void CheckSoon()
    {
        if (ai != null || checking) return;
        checking = true;
        _ = Look();

        async Task Look()
        {
            string? key = null;
            try
            {
                key = await Task.Run(ApiKey);
            }
            catch (Exception e)
            {
                Log.Error($"ai: looking for DEEPSEEK_API_KEY failed: {e.Message}");
            }
            finally
            {
                checking = false;
            }
            if (ai == null && key != null) Found(key);
        }
    }

    private void Found(string key)
    {
        ai = new AI(key);
        // Later, as the Mac's check finishes in a task of its own: it may re-register the hotkeys.
        dispatcher.BeginInvoke(() => OnAvailable?.Invoke());
    }

    private static string? ApiKey()
    {
        foreach (var target in new[] { EnvironmentVariableTarget.Process, EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
        {
            try
            {
                var key = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY", target)?.Trim();
                if (!string.IsNullOrEmpty(key)) return key;
            }
            catch (System.Security.SecurityException)
            {
            }
        }
        return null;
    }

    /// <summary><c>ai question</c> from the launcher starts a new conversation; <c>ai</c> alone shows the last one.</summary>
    public override Action Run(string argument)
    {
        var question = SwiftText.TrimAll(argument);
        if (question.Length > 0)
        {
            Reset();
            Ask(question);
        }
        return new Action.Enter(this, "");
    }

    public override Task<Output> OutputFor(string query, CancellationToken cancellation) =>
        Task.FromResult<Output>(turns.Count == 0 ? new Output.None() : new Output.Styled(Transcript()));

    public override Action Submit(string query, int row)
    {
        var question = SwiftText.TrimAll(query);
        if ((question.Length == 0 && images.Count == 0) || job != null) return new Action.Stay();
        Ask(question);
        return new Action.SetQuery("");
    }

    public override IReadOnlyList<CommandAction> Actions(string query, int row)
    {
        var actions = new List<CommandAction>();
        var next = AI.Efforts[(Array.IndexOf(AI.Efforts, effort) + 1) % AI.Efforts.Length];
        actions.Add(new CommandAction($"think {next}", CommandKey.Command('t'), () =>
        {
            effort = next;
            return new Action.Refresh();
        }));
        if (ReadClipboard() is { } clipboard && HasImage(clipboard))
        {
            actions.Add(new CommandAction("paste image", CommandKey.Command('v'),
                () => ReadClipboard() is { } current ? Paste(current) ?? new Action.Stay() : new Action.Stay()));
        }
        if (images.Count > 0)
        {
            actions.Add(new CommandAction("drop images", CommandKey.ShiftCommand('⌫'), () =>
            {
                images = [];
                return new Action.Refresh();
            }));
        }
        if (turns.Count > 0 && turns[^1].Answer is { Length: > 0 } answer)
        {
            actions.Add(new CommandAction("copy answer", CommandKey.Command('↵'), () => new Action.Copy(answer)));
        }
        if (job != null)
        {
            actions.Add(new CommandAction("stop", CommandKey.Command('.'), () =>
            {
                stop?.Cancel();
                return new Action.Stay();
            }));
        }
        if (turns.Count > 0)
        {
            actions.Add(new CommandAction("new conversation", CommandKey.Command('n'), () =>
            {
                Reset();
                return new Action.SetQuery("");
            }));
        }
        return actions;
    }

    /// <summary>Each question, then its answer rendered from Markdown.</summary>
    private List<TextRun> Transcript()
    {
        var runs = new List<TextRun>();
        for (int n = 0; n < turns.Count; n++)
        {
            var turn = turns[n];
            runs.Add(new TextRun((n > 0 ? "\n\n" : "") + "› ", TextStyle.Dim));
            if (turn.Images > 0)
            {
                var label = $"[{turn.Images} image{(turn.Images == 1 ? "" : "s")}]";
                runs.Add(new TextRun(turn.Question.Length == 0 ? label : label + " ", TextStyle.Dim));
            }
            runs.Add(new TextRun(turn.Question + "\n\n", TextStyle.Bold));
            if (turn.Answer.Length == 0) runs.Add(new TextRun(status ?? "…", TextStyle.Dim));
            else runs.AddRange(Markdown.Render(turn.Answer, Columns()));
        }
        return runs;
    }

    private void Reset()
    {
        stop?.Cancel();
        stop = null;
        job = null;
        generation += 1;
        turns.Clear();
        history = [];
        images = [];
        status = null;
        effort = "low";
    }

    /// <summary>Takes the image in <paramref name="clipboard"/>, if it has one; else the text field pastes as usual.</summary>
    public override Action? Paste(IDataObject clipboard)
    {
        if (Image(clipboard) is not { } data) return null;
        if (AIImage.Prepare(data, shrinker) is not { } png) return new Action.Toast("can't read the image", new Action.Stay());
        images.Add(png);
        return new Action.Refresh();
    }

    /// <summary>The system clipboard's contents, or null while another app holds it.</summary>
    private static IDataObject? ReadClipboard()
    {
        try
        {
            return System.Windows.Clipboard.GetDataObject();
        }
        catch (Exception e) when (e is COMException or ExternalException)
        {
            return null;
        }
    }

    private static bool HasImage(IDataObject clipboard)
    {
        try
        {
            return clipboard.GetDataPresent("PNG", false) || clipboard.GetDataPresent(DataFormats.Dib)
                || clipboard.GetDataPresent(DataFormats.Bitmap) || ImageFile(clipboard) != null;
        }
        catch (Exception e) when (e is COMException or ExternalException)
        {
            return false;
        }
    }

    /// <summary>Image data (PNG, else a bitmap), or an image file copied in Explorer.</summary>
    private static byte[]? Image(IDataObject clipboard)
    {
        try
        {
            if (ClipboardWatcher.Bytes(clipboard, "PNG") is { } png) return png;
            if (ClipboardWatcher.Bytes(clipboard, DataFormats.Dib) is { } dib && Images.DibToPng(dib) is { } converted)
            {
                return converted;
            }
            if (clipboard.GetDataPresent(DataFormats.Bitmap) && clipboard.GetData(DataFormats.Bitmap) is System.Windows.Media.Imaging.BitmapSource bitmap)
            {
                return Images.EncodePng(bitmap);
            }
            if (ImageFile(clipboard) is { } file) return File.ReadAllBytes(file);
        }
        catch (Exception e) when (e is COMException or ExternalException or IOException or UnauthorizedAccessException
            || Images.IsDecodeError(e))
        {
            Log.Info($"ai: can't read the clipboard's image ({e.Message})");
        }
        return null;
    }

    private static string? ImageFile(IDataObject clipboard) =>
        clipboard.GetDataPresent(DataFormats.FileDrop) && clipboard.GetData(DataFormats.FileDrop) is string[] files
            ? files.FirstOrDefault(f => ImageExtensions.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant()) && File.Exists(f))
            : null;

    private void Ask(string question)
    {
        if (ai is not { } client) return;
        var index = turns.Count;
        var attached = images;
        images = [];
        turns.Add(new Turn(question, attached.Count));
        status = null;
        generation += 1;
        var current = generation;
        List<ChatMessage> asked = [.. history, new ChatMessage.User(question, attached)];
        var thinking = effort;
        var cancel = new CancellationTokenSource();
        stop = cancel;
        // lx's commands live as long as the app, so holding this costs nothing.
        job = Answer();

        async Task Answer()
        {
            // Started after this event, as a Swift task is, so job is set before it can finish.
            await Task.Yield();
            var note = "";
            List<ChatMessage> added = [];
            try
            {
                added = await client.AnswerAsync(asked, thinking, e => Show(e, index, current), cancellationToken: cancel.Token);
            }
            catch (OperationCanceledException)
            {
                note = "(stopped)";
            }
            catch (Exception error)
            {
                note = $"error: {(error is AIError ? error.ToString() : error.Message)}";
            }
            if (dispatcher.CheckAccess()) Finish(index, current, asked, added, note);
            else await dispatcher.InvokeAsync(() => Finish(index, current, asked, added, note));
        }
    }

    private void Show(AIEvent e, int index, int current)
    {
        if (!dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => Show(e, index, current));
            return;
        }
        if (current != generation) return;
        switch (e)
        {
            case AIEvent.Text text:
                turns[index].Answer += text.Chunk;
                break;
            case AIEvent.Tool tool:
                status = tool.Summary;
                break;
        }
        OnChange?.Invoke();
    }

    /// <summary>
    /// Keeps the turn for follow-ups: the whole exchange, or the question and whatever answer came
    /// before it stopped.
    /// </summary>
    private void Finish(int index, int current, List<ChatMessage> asked, List<ChatMessage> added, string note)
    {
        if (current != generation) return;
        job = null;
        stop = null;
        status = null;
        var answer = SwiftText.TrimAll(turns[index].Answer);
        if (added.Count > 0) history = [.. asked, .. added];
        else if (answer.Length > 0) history = [.. asked, new ChatMessage.Assistant(answer)];
        if (note.Length > 0) answer += answer.Length == 0 ? note : "\n\n" + note;
        turns[index].Answer = answer;
        OnChange?.Invoke();
    }
}
