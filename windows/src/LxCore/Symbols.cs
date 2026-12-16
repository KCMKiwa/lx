using System.Globalization;
using System.Text;

namespace Lx.Core;

/// <summary>An emoji or symbol the picker offers.</summary>
public sealed class Symbol : IEquatable<Symbol>
{
    /// <summary>What gets pasted, e.g. "😀" or "→".</summary>
    public string Value { get; }

    /// <summary>Lowercase, e.g. "grinning face" or "rightwards arrow".</summary>
    public string Name { get; }

    public bool IsEmoji { get; }

    /// <summary>
    /// The words of <see cref="Name"/> and then of the keywords, for matching. <c>Start</c> is the
    /// word's character offset in <see cref="Name"/>, null for a keyword.
    /// </summary>
    internal IReadOnlyList<(string Text, int? Start)> Words { get; }

    public Symbol(string value, string name, bool isEmoji, string keywords = "")
    {
        Value = value;
        Name = SwiftText.Lower(name);
        IsEmoji = isEmoji;
        Words = [.. Split(Name), .. Split(SwiftText.Lower(keywords)).Select(w => (w.Text, (int?)null))];
    }

    /// <summary>"U+2192" for a single code point, "" for a sequence like a flag.</summary>
    public string CodePoint
    {
        get
        {
            var scalars = Value.EnumerateRunes().Where(r => r.Value != 0xFE0F).ToList();
            return scalars.Count == 1 ? $"U+{scalars[0].Value:X4}" : "";
        }
    }

    /// <summary>Runs of letters, digits and apostrophes, with their character offsets.</summary>
    internal static List<(string Text, int? Start)> Split(string text)
    {
        var output = new List<(string, int?)>();
        var word = new StringBuilder();
        int start = 0;
        var chars = SwiftText.Characters(text);
        for (int i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (SwiftText.IsLetter(c) || SwiftText.IsNumber(c) || c == "'" || c == "’")
            {
                if (word.Length == 0) start = i;
                word.Append(c);
            }
            else if (word.Length > 0)
            {
                output.Add((word.ToString(), start));
                word.Clear();
            }
        }
        if (word.Length > 0) output.Add((word.ToString(), start));
        return output;
    }

    public bool Equals(Symbol? other) =>
        other != null && SwiftText.Canonical(Value) == SwiftText.Canonical(other.Value) && Name == other.Name
        && IsEmoji == other.IsEmoji;

    public override bool Equals(object? obj) => Equals(obj as Symbol);

    public override int GetHashCode() => HashCode.Combine(SwiftText.Canonical(Value), Name, IsEmoji);

    public override string ToString() => $"{Value} {Name}";
}

public static class Symbols
{
    /// <summary>
    /// Emoji names macOS ships for its own emoji picker. Mac only; elsewhere pass no names and
    /// <see cref="All"/> falls back to Unicode names.
    /// </summary>
    public const string AppleNamesPath =
        "/System/Library/PrivateFrameworks/CoreEmoji.framework/Resources/en.lproj/AppleName.strings";

    /// <summary>
    /// Every emoji, then every symbol that is not also an emoji, each in code point order.
    /// <paramref name="names"/> maps emoji to names, like macOS's <c>{"😀": "grinning face", …}</c>
    /// (including sequences like flags); without it, single code point emoji get their Unicode names.
    /// </summary>
    public static List<Symbol> All(IReadOnlyDictionary<string, string>? names = null)
    {
        var emoji = names == null || names.Count == 0 ? UnicodeEmoji() : Emoji(names);
        // Strings compare canonically, so this also drops Ω OHM SIGN after Ω OMEGA.
        var taken = new HashSet<string>(emoji.Select(e => SwiftText.Canonical(e.Value.Replace("\uFE0F", ""))));
        return [.. emoji, .. SymbolList().Where(s => taken.Add(SwiftText.Canonical(s.Value)))];
    }

    /// <summary>Emoji from a value → name table, in code point order.</summary>
    public static List<Symbol> Emoji(IReadOnlyDictionary<string, string> names) =>
        names.Select(kv => new Symbol(kv.Key, SwiftText.Lower(kv.Value), true))
            .OrderBy(s => s.Value, Comparer<string>.Create(CompareScalarSequences)).ToList();

    /// <summary>Unicode scalars compared one by one, as <c>unicodeScalars.lexicographicallyPrecedes</c>.</summary>
    private static int CompareScalarSequences(string a, string b)
    {
        var ea = a.EnumerateRunes();
        var eb = b.EnumerateRunes();
        while (true)
        {
            bool ha = ea.MoveNext(), hb = eb.MoveNext();
            if (!ha || !hb) return ha == hb ? 0 : ha ? 1 : -1;
            int d = ea.Current.Value.CompareTo(eb.Current.Value);
            if (d != 0) return d;
        }
    }

    /// <summary>
    /// The Unicode names lx needs, generated from the Unicode Character Database (see
    /// <c>windows/tools/unicode_symbols.py</c>): Swift reads them from <c>Unicode.Scalar.Properties</c>.
    /// </summary>
    private static readonly Lazy<(List<(int Code, string Name)> Emoji, List<(int Code, string Name)> Symbols)> Table =
        new(LoadTable);

    private static (List<(int, string)>, List<(int, string)>) LoadTable()
    {
        var emoji = new List<(int, string)>();
        var symbols = new List<(int, string)>();
        using var stream = typeof(Symbols).Assembly.GetManifestResourceStream("Lx.Core.UnicodeSymbols.txt")
            ?? throw new InvalidOperationException("UnicodeSymbols.txt is not embedded");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length < 3 || line[0] == '#') continue;
            int space = line.IndexOf(' ', 2);
            var code = int.Parse(line[2..space], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var name = line[(space + 1)..];
            (line[0] == 'E' ? emoji : symbols).Add((code, name));
        }
        return (emoji, symbols);
    }

    /// <summary>Single code point emoji named by Unicode, for when macOS's names are missing.</summary>
    internal static List<Symbol> UnicodeEmoji() =>
        Table.Value.Emoji.Select(e => new Symbol(char.ConvertFromUtf32(e.Code), SwiftText.Lower(e.Name), true)).ToList();

    /// <summary>Arrows, math, currency, punctuation, Greek, shapes and the like, named by Unicode.</summary>
    internal static List<Symbol> SymbolList() =>
        Table.Value.Symbols.Select(s =>
        {
            var lower = SwiftText.Lower(s.Name);
            var value = char.ConvertFromUtf32(s.Code);
            if (!Keys.TryGetValue(s.Code, out var key)) return new Symbol(value, lower, false);
            return new Symbol(value, $"{key.Name} ({lower})", false, key.Keywords);
        }).ToList();

    /// <summary>
    /// The code point ranges <see cref="SymbolList"/> covers, as in Symbols.swift; the generator
    /// script reads the same list.
    /// </summary>
    internal static readonly (int, int)[] Blocks =
    [
        (0xA1, 0xBF), (0xD7, 0xD7), (0xF7, 0xF7), // Latin-1 punctuation and signs
        (0x391, 0x3C9), // Greek
        (0x2010, 0x205E), // general punctuation
        (0x2070, 0x209C), // superscripts and subscripts
        (0x20A0, 0x20C0), // currency
        (0x2100, 0x218B), // letterlike, number forms
        (0x2190, 0x23FF), // arrows, math operators, technical (⌘ ⌥ ⎋)
        (0x2460, 0x27FF), // enclosed, box drawing, shapes, misc symbols, dingbats
        (0x2900, 0x2BFF), // more arrows, math and symbols
    ];

    /// <summary>Mac key symbols, whose Unicode names don't say so.</summary>
    private static readonly Dictionary<int, (string Name, string Keywords)> Keys = new()
    {
        [0x2318] = ("command key", "cmd"), [0x2325] = ("option key", "opt alt"), [0x21E7] = ("shift key", ""),
        [0x2303] = ("control key", "ctrl"), [0x238B] = ("escape key", "esc"),
        [0x21A9] = ("return key", "enter"), [0x23CE] = ("return key", "enter"),
        [0x232B] = ("delete key", "backspace"), [0x2326] = ("forward delete key", ""),
        [0x21E5] = ("tab key", ""), [0x21EA] = ("caps lock key", ""), [0x23CF] = ("eject key", ""),
        [0x2423] = ("space key", ""),
    };

    /// <summary>
    /// The entries whose name has a word starting with each word of <paramref name="query"/>, best
    /// first: whole words before prefixes, a match on the first word, then <paramref name="recent"/>
    /// ones, then shorter names. Each comes with the offsets of matched characters in its name. A
    /// query that is the symbol itself or its code point, like <c>u+2192</c>, finds it too.
    /// </summary>
    public static List<(Symbol Symbol, int[] Matches)> Search(string query, IReadOnlyList<Symbol> symbols, IReadOnlyList<string>? recent = null)
    {
        var rank = new Dictionary<string, int>();
        var recents = recent ?? [];
        for (int i = 0; i < recents.Count; i++) rank.TryAdd(SwiftText.Canonical(recents[i]), i);
        int? Rank(Symbol s) => rank.TryGetValue(SwiftText.Canonical(s.Value), out var r) ? r : null;
        var text = SwiftText.Trim(query);
        if (text.Length == 0)
        {
            var first = symbols.Where(s => Rank(s) != null).OrderBy(s => Rank(s)!.Value);
            return first.Concat(symbols.Where(s => Rank(s) == null)).Select(s => (s, Array.Empty<int>())).ToList();
        }
        var canonical = SwiftText.Canonical(text);
        var exact = symbols.Where(s =>
            SwiftText.Canonical(s.Value) == canonical || SwiftText.Canonical(s.Value) == SwiftText.Canonical(text + "\uFE0F")
            || SwiftText.Lower(s.CodePoint) == SwiftText.Lower(text)).ToList();
        var terms = Symbol.Split(SwiftText.Lower(text));
        var scored = new List<(Symbol Symbol, int Score, int[] Matches)>();
        foreach (var symbol in symbols)
        {
            if (terms.Count == 0 || Match(terms, symbol) is not var (score, matches)) continue;
            scored.Add((symbol, score, matches));
        }
        var order = Comparer<(Symbol Symbol, int Score, int[] Matches)>.Create((a, b) =>
        {
            if (a.Score != b.Score) return b.Score.CompareTo(a.Score);
            var ra = Rank(a.Symbol) ?? int.MaxValue;
            var rb = Rank(b.Symbol) ?? int.MaxValue;
            if (ra != rb) return ra.CompareTo(rb);
            return SwiftText.Count(a.Symbol.Name).CompareTo(SwiftText.Count(b.Symbol.Name));
        });
        var sorted = scored.OrderBy(s => s, order);
        return exact.Select(s => (s, Array.Empty<int>()))
            .Concat(sorted.Where(s => !exact.Contains(s.Symbol)).Select(s => (s.Symbol, s.Matches))).ToList();
    }

    /// <summary>Every term must start a different word of the name or keywords.</summary>
    private static (int, int[])? Match(List<(string Text, int? Start)> terms, Symbol symbol)
    {
        var used = new HashSet<int>();
        int score = 0;
        var matches = new List<int>();
        foreach (var term in terms.Select(t => t.Text))
        {
            // Without its last letter a long term still matches, so `smile` finds smiling.
            var termChars = SwiftText.Count(term);
            var stem = termChars >= 4 ? string.Concat(SwiftText.Characters(term)[..^1]) : term;
            // A whole word beats a prefix, a prefix beats a stem, so `pi` finds π before pig.
            int best = -1, points = 0;
            for (int i = 0; i < symbol.Words.Count; i++)
            {
                var word = symbol.Words[i].Text;
                if (used.Contains(i) || !word.StartsWith(stem, StringComparison.Ordinal)) continue;
                int p = word == term ? 3 : word.StartsWith(term, StringComparison.Ordinal) ? 1 : 0;
                // The last best, as Swift's max(by:) returns it.
                if (best < 0 || p >= points)
                {
                    best = i;
                    points = p;
                }
            }
            if (best < 0) return null;
            used.Add(best);
            score += points;
            int length = points > 0 ? termChars : SwiftText.Count(stem);
            if (symbol.Words[best].Start is { } start) matches.AddRange(Enumerable.Range(start, length));
        }
        if (used.Contains(0)) score += 1;
        matches.Sort();
        return (score, matches.ToArray());
    }
}
