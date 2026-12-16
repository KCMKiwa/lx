namespace Lx.Core;

/// <summary>
/// Looks a word up in the system dictionary: Dictionary Services on the Mac. The Windows app
/// plugs in its own source; <see cref="Definition.Format"/> lays out what it returns.
/// </summary>
public interface IDictionaryLookup
{
    /// <summary>The definition of <paramref name="word"/> as one line of text; null when there is none.</summary>
    Task<string?> DefineAsync(string word, CancellationToken cancellationToken = default);
}

/// <summary>Lays out the single-line text from Dictionary Services for reading in the panel.</summary>
public static class Definition
{
    internal static readonly HashSet<string> Sections =
    [
        "ANTONYMS", "DERIVATIVES", "ORIGIN", "PHRASES", "PHRASAL", "USAGE", "WORD", "SYNONYMS",
    ];

    /// <summary>Puts numbered senses and all-caps section labels (ORIGIN, PHRASES …) on their own lines.</summary>
    public static string Format(string raw)
    {
        var output = new System.Text.StringBuilder();
        long next = 1;
        foreach (var word in raw.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (SwiftText.ParseInt(word) is { } n && (n == next || (n == 1 && next > 1)))
            {
                output.Append($"\n\n{n}. ");
                next = n + 1;
                continue;
            }
            if (Sections.Contains(word))
            {
                output.Append($"\n\n{word} ");
                continue;
            }
            if (output.Length > 0 && output[^1] != ' ' && output[^1] != '\n') output.Append(' ');
            output.Append(word);
        }
        return output.ToString();
    }
}
