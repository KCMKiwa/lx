using System.Windows;
using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>translate [from] &lt;to&gt;</c>: translates the text typed in the mode as you type. One language
/// is the target and the source is detected; with two, text in the target goes the other way.
/// Without languages the query starts with them, like <c>en de Krankenhaus</c>. Enter pastes the
/// translation, Ctrl+Enter copies it. Windows has no on-device Apple Translation, so Google
/// Translate translates and tells the language (<see cref="GoogleTranslate"/>).
/// </summary>
public sealed class TranslateCommand : ModeCommand
{
    private readonly IReadOnlyList<string> supported = GoogleTranslate.Supported;
    private readonly HTTP http = HTTP.Live;
    private LanguagePair? pair;
    /// <summary>The last translation and the text it is of.</summary>
    private (string Text, string Translation)? result;

    public override string Id => "translate";
    public override string Name => "translate";

    public override string Prompt =>
        pair == null ? "translate ›" : $"translate {pair.Source ?? "auto"} → {pair.Target} ›";

    public override string Placeholder => pair == null ? "[from] <to>, like de en or fr" : "text";
    public override ImageSource? Icon => Lx.Icon.Symbol("translate");

    public override Action Run(string argument)
    {
        pair = null;
        if (Parse(argument) is not var (parsed, text)) return new Action.Enter(this, argument);
        pair = parsed;
        return new Action.Enter(this, text);
    }

    public override async Task<Output> OutputFor(string query, CancellationToken cancellation)
    {
        LanguagePair parsed;
        string text;
        try
        {
            (parsed, text) = ParseOrThrow(query);
        }
        catch (LanguageError error)
        {
            return SwiftText.Trim(query).Length == 0 ? new Output.None() : new Output.Text(error.Message);
        }
        if (text.Length == 0)
        {
            if (pair != null) return new Output.None();
            var from = parsed.Source is { } source ? Languages.Name(source) : "detected";
            return new Output.Text($"translates from {from} into {Languages.Name(parsed.Target)}");
        }
        return new Output.Text(await Translate(text, parsed, cancellation));
    }

    public override Action Submit(string query, int row)
    {
        if (Parse(query) is not var (parsed, text)) return new Action.Stay();
        if (text.Length == 0)
        {
            if (pair != null) return new Action.Stay();
            pair = parsed;
            return new Action.SetQuery("");
        }
        return Deliver(text, parsed, translation => new Action.Paste(new DataObject(DataFormats.UnicodeText, translation)));
    }

    public override IReadOnlyList<CommandAction> Actions(string query, int row)
    {
        if (Parse(query) is not var (parsed, text) || text.Length == 0) return [];
        return
        [
            new CommandAction("paste", CommandKey.Enter, () => Submit(query, row)),
            new CommandAction("copy", CommandKey.Command('↵'), () => Deliver(text, parsed, translation => new Action.Copy(translation))),
        ];
    }

    /// <summary>
    /// The languages and text of <paramref name="query"/>: the set pair and all of it, or the
    /// languages it starts with and the rest. Throws <see cref="LanguageError"/>.
    /// </summary>
    private (LanguagePair Pair, string Text) ParseOrThrow(string query) =>
        pair is { } set ? (set, SwiftText.TrimAll(query)) : LanguagePair.Parse(query, supported);

    private (LanguagePair Pair, string Text)? Parse(string query)
    {
        try
        {
            return ParseOrThrow(query);
        }
        catch (LanguageError)
        {
            return null;
        }
    }

    /// <summary><paramref name="action"/> with the translation of <paramref name="text"/>, translating it first if typing outran it.</summary>
    private Action Deliver(string text, LanguagePair languages, Func<string, Action> action)
    {
        if (result is { } done && done.Text == text) return action(done.Translation);
        return new Action.Wait(async () =>
        {
            var shown = await Translate(text, languages, CancellationToken.None);
            if (result is not { } translated || translated.Text != text) return new Action.Show(shown);
            return action(translated.Translation);
        });
    }

    /// <summary>
    /// The translation of <paramref name="text"/>, or why there is none. Google translates into the
    /// target while telling the text's language; a pair whose text turns out to be in the target is
    /// asked again the other way, as is a pair whose source Google did not see.
    /// </summary>
    private async Task<string> Translate(string text, LanguagePair languages, CancellationToken cancellation)
    {
        try
        {
            var (automatic, detected) = await GoogleTranslate.TranslateAsync(http, text, null, languages.Target, cancellation);
            string translation;
            switch (languages.DirectionFor(text, supported, new KnownLanguage(detected)))
            {
                case LanguagePair.Direction.Translate(var from, var to):
                    translation = to == languages.Target && detected != null && Languages.Same(detected, from)
                        ? automatic
                        : (await GoogleTranslate.TranslateAsync(http, text, from, to, cancellation)).Translation;
                    break;
                case LanguagePair.Direction.Already(var target):
                    return $"already {Languages.Name(target)}";
                default:
                    return $"can't tell the language, give it: translate <from> {languages.Target}";
            }
            if (!cancellation.IsCancellationRequested) result = (text, translation);
            return translation;
        }
        catch (TranslationError error)
        {
            return error.Message;
        }
    }
}
