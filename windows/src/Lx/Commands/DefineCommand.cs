using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary>
/// <c>define [word]</c>: the word's definition, updating as you type. Windows has no Dictionary.app,
/// so it comes from the free English dictionary at dictionaryapi.dev (<see cref="FreeDictionaryLookup"/>).
/// </summary>
public sealed class DefineCommand : ModeCommand
{
    private readonly FreeDictionaryLookup dictionary = new();

    public override string Id => "define";
    public override string Name => "define";
    public override string Prompt => "define ›";
    public override string Placeholder => "word";
    public override bool Fallback => true;
    public override ImageSource? Icon => Lx.Icon.Symbol("character.book.closed");

    public override async Task<Output> OutputFor(string query, CancellationToken cancellation)
    {
        var word = SwiftText.Trim(query);
        if (word.Length == 0) return new Output.None();
        try
        {
            var runs = await dictionary.RunsAsync(word, cancellation);
            return runs == null ? new Output.Text($"no definition for “{word}”") : new Output.Styled(runs);
        }
        catch (DictionaryError error)
        {
            return new Output.Text(error.Message);
        }
    }
}
