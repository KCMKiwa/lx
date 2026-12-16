using System.Text.Json;

namespace Lx.Core;

/// <summary>
/// <c>define</c> on Windows, which has no Dictionary.app: the free dictionary at
/// <c>api.dictionaryapi.dev</c> (English, from Wiktionary), laid out like the Mac's
/// <see cref="Definition.Format"/>: the word, its pronunciation and part of speech, then numbered
/// senses on their own lines, each with its example after a colon.
/// </summary>
public static class FreeDictionary
{
    public static Uri Url(string word) =>
        new($"https://api.dictionaryapi.dev/api/v2/entries/en/{Uri.EscapeDataString(word)}");

    /// <summary>The request for <paramref name="word"/>, through <see cref="HTTP"/>.</summary>
    public static HttpRequest Request(string word)
    {
        var request = new HttpRequest { Url = Url(word), Method = "GET", Timeout = TimeSpan.FromSeconds(15) };
        request.Headers["Accept"] = "application/json";
        return request;
    }

    /// <summary>
    /// The definition text of every entry in the API's answer, the headword bold; null when it
    /// holds none.
    /// </summary>
    public static List<TextRun>? Runs(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            var runs = new List<TextRun>();
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || Text(entry, "word") is not { } word) continue;
                if (runs.Count > 0) runs.Add(new TextRun("\n\n"));
                AddEntry(runs, entry, word);
            }
            return runs.Count == 0 ? null : runs;
        }
    }

    /// <summary>
    /// One entry: <c>hello | həˈləʊ | noun</c>, its senses as <c>1. definition: example</c>, then
    /// each further part of speech on a line of its own with its senses, and the origin if given.
    /// </summary>
    private static void AddEntry(List<TextRun> runs, JsonElement entry, string word)
    {
        runs.Add(new TextRun(word, TextStyle.Bold));
        var line = "";
        if (Phonetic(entry) is { } phonetic) line += $" | {phonetic} |";
        var meanings = Array(entry, "meanings").Where(m => m.ValueKind == JsonValueKind.Object).ToList();
        var first = true;
        foreach (var meaning in meanings)
        {
            var partOfSpeech = Text(meaning, "partOfSpeech");
            var senses = Array(meaning, "definitions")
                .Select(d => (Definition: Text(d, "definition"), Example: Text(d, "example")))
                .Where(d => d.Definition != null).ToList();
            if (partOfSpeech == null && senses.Count == 0) continue;
            if (first)
            {
                if (partOfSpeech != null) line += $" {partOfSpeech}";
                runs.Add(new TextRun(line));
                first = false;
            }
            else if (partOfSpeech != null)
            {
                runs.Add(new TextRun($"\n\n{partOfSpeech}"));
            }
            for (int i = 0; i < senses.Count; i++)
            {
                runs.Add(new TextRun($"\n\n{i + 1}. {Sense(senses[i].Definition!, senses[i].Example)}"));
            }
        }
        if (first && line.Length > 0) runs.Add(new TextRun(line));
        if (Text(entry, "origin") is { } origin) runs.Add(new TextRun($"\n\nORIGIN {origin}"));
    }

    /// <summary>The definition, and its example after a colon in place of the definition's full stop.</summary>
    internal static string Sense(string definition, string? example)
    {
        if (example == null) return definition;
        var trimmed = definition.EndsWith('.') && !definition.EndsWith("..", StringComparison.Ordinal)
            ? definition[..^1] : definition;
        return $"{trimmed}: {example}";
    }

    /// <summary>The entry's pronunciation without the slashes Wiktionary puts around it.</summary>
    private static string? Phonetic(JsonElement entry)
    {
        var text = Text(entry, "phonetic")
            ?? Array(entry, "phonetics").Select(p => Text(p, "text")).FirstOrDefault(t => t != null);
        if (text == null) return null;
        if (text.Length > 1 && text[0] == '/' && text[^1] == '/') text = SwiftText.TrimAll(text[1..^1]);
        return text.Length == 0 ? null : text;
    }

    /// <summary>A non-blank string property, trimmed; null otherwise.</summary>
    private static string? Text(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }
        var text = SwiftText.TrimAll(value.GetString() ?? "");
        return text.Length == 0 ? null : text;
    }

    private static IEnumerable<JsonElement> Array(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToList()
            : [];
}

/// <summary>Why the dictionary could not be asked.</summary>
public sealed class DictionaryError : Exception
{
    public DictionaryError(string message) : base(message)
    {
    }

    public override string ToString() => Message;
}

/// <summary>The Windows <see cref="IDictionaryLookup"/>: <see cref="FreeDictionary"/> over <see cref="HTTP"/>.</summary>
public sealed class FreeDictionaryLookup : IDictionaryLookup
{
    private readonly HTTP http;

    public FreeDictionaryLookup(HTTP? http = null)
    {
        this.http = http ?? HTTP.Live;
    }

    /// <summary>
    /// The definition of <paramref name="word"/> laid out for the panel; null when the dictionary has
    /// none. Throws <see cref="DictionaryError"/> when it can't be asked.
    /// </summary>
    public async Task<List<TextRun>?> RunsAsync(string word, CancellationToken cancellationToken = default)
    {
        int status;
        byte[] body;
        try
        {
            (status, body) = await http.Data(FreeDictionary.Request(word), cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TimeoutException)
        {
            throw new DictionaryError($"can't reach the dictionary: {e.Message}");
        }
        if (status == 404) return null;
        if (status != 200) throw new DictionaryError($"the dictionary answered {status}");
        return FreeDictionary.Runs(System.Text.Encoding.UTF8.GetString(body));
    }

    /// <summary>The definition as plain text, its senses on lines of their own.</summary>
    public async Task<string?> DefineAsync(string word, CancellationToken cancellationToken = default) =>
        await RunsAsync(word, cancellationToken) is { } runs ? string.Concat(runs.Select(r => r.Text)) : null;
}
