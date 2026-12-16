using System.Globalization;

namespace Lx.Core;

/// <summary>
/// Tells which language a text is in: NaturalLanguage's recogniser on the Mac. The Windows app
/// plugs in its own; <see cref="Languages.Detect"/> maps the answer onto the supported languages.
/// </summary>
public interface ILanguageRecognizer
{
    /// <summary>
    /// The dominant language of <paramref name="text"/> as a BCP 47 code (<c>de</c>, <c>zh-Hant</c>),
    /// limited to <paramref name="constraints"/> (bare codes, and <c>zh-Hans</c>/<c>zh-Hant</c> for
    /// Chinese); null when it can't tell.
    /// </summary>
    string? DominantLanguage(string text, IReadOnlyCollection<string> constraints);
}

/// <summary>Why <c>translate</c>'s arguments don't name a language pair.</summary>
public sealed class LanguageError : Exception, IEquatable<LanguageError>
{
    public enum Kinds
    {
        Missing,
        Unknown,
        Same,
    }

    public Kinds Kind { get; }

    /// <summary>The unknown word, or the language given twice; empty for <see cref="Kinds.Missing"/>.</summary>
    public string Value { get; }

    private LanguageError(Kinds kind, string value, string message) : base(message)
    {
        Kind = kind;
        Value = value;
    }

    public static LanguageError Missing() => new(Kinds.Missing, "", "give the languages: [from] <to>, like de en or fr");

    public static LanguageError Unknown(string word) => new(Kinds.Unknown, word, $"no language “{word}”");

    public static LanguageError Same(string id) => new(Kinds.Same, id, $"{Languages.Name(id)} twice");

    public string Description => Message;

    public override string ToString() => Message;

    public bool Equals(LanguageError? other) => other != null && Kind == other.Kind && Value == other.Value;

    public override bool Equals(object? obj) => Equals(obj as LanguageError);

    public override int GetHashCode() => HashCode.Combine(Kind, Value);
}

/// <summary>Languages named by code (<c>de</c>, <c>pt-PT</c>) among the identifiers the translator supports.</summary>
public static class Languages
{
    /// <summary>
    /// The supported identifier <paramref name="word"/> names. A bare code picks the plain language,
    /// <c>de</c> over <c>de-CH</c>; a full identifier like <c>de-CH</c> picks that variant.
    /// </summary>
    public static string? Lookup(string word, IReadOnlyList<string> supported)
    {
        var key = SwiftText.Fold(word.Replace("_", "-"));
        var exact = supported.FirstOrDefault(id => SwiftText.Fold(id) == key);
        if (exact != null) return exact;
        var matches = supported.Where(id => SwiftText.Fold(Subtags(id).Language) == key).ToList();
        return matches.FirstOrDefault(m => !m.Contains('-')) ?? matches.FirstOrDefault();
    }

    /// <summary>The English name, like "German" or "German (Switzerland)".</summary>
    public static string Name(string id)
    {
        try
        {
            var name = CultureInfo.GetCultureInfo(id, predefinedOnly: true).EnglishName;
            return string.IsNullOrEmpty(name) ? id : name;
        }
        catch (CultureNotFoundException)
        {
            return id;
        }
    }

    /// <summary>
    /// Whether <paramref name="a"/> and <paramref name="b"/> are the same language in the same script:
    /// <c>de</c> and <c>de-CH</c> are, <c>zh</c> and <c>zh-TW</c> are not.
    /// </summary>
    public static bool Same(string a, string b)
    {
        var x = Maximal(a);
        var y = Maximal(b);
        return x.Language == y.Language && x.Script == y.Script;
    }

    /// <summary>The language of <paramref name="text"/> among <paramref name="candidates"/>, null when it can't tell.</summary>
    public static string? Detect(string text, IReadOnlyList<string> candidates, ILanguageRecognizer? recognizer)
    {
        if (recognizer == null) return null;
        var constraints = candidates.Select(Natural).Distinct().ToList();
        var found = recognizer.DominantLanguage(text, constraints);
        if (found == null) return null;
        var matches = candidates.Where(c => Same(c, found)).ToList();
        return matches.FirstOrDefault(m => !m.Contains('-')) ?? matches.FirstOrDefault();
    }

    /// <summary>NaturalLanguage's name for <paramref name="id"/>: the bare code, but Chinese by script.</summary>
    internal static string Natural(string id)
    {
        var (language, script) = Maximal(id);
        if (language != "zh") return language;
        return script == "Hant" ? "zh-Hant" : "zh-Hans";
    }

    /// <summary>The language, script and region subtags of an identifier, as given.</summary>
    internal static (string Language, string? Script, string? Region) Subtags(string id)
    {
        var parts = id.Replace('_', '-').Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return (id, null, null);
        string? script = null, region = null;
        foreach (var part in parts.Skip(1))
        {
            if (script == null && region == null && part.Length == 4 && part.All(char.IsAsciiLetter))
            {
                script = char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant();
            }
            else if (region == null && (part.Length == 2 && part.All(char.IsAsciiLetter) || part.Length == 3 && part.All(char.IsAsciiDigit)))
            {
                region = part.ToUpperInvariant();
            }
        }
        return (parts[0].ToLowerInvariant(), script, region);
    }

    /// <summary>
    /// <paramref name="id"/>'s language and script with the script filled in from CLDR's likely
    /// subtags, like <c>Latn</c> for <c>de</c> and <c>Hant</c> for <c>zh-TW</c>; what
    /// <c>Locale.Language.maximalIdentifier</c> gives on the Mac.
    /// </summary>
    internal static (string Language, string Script) Maximal(string id)
    {
        var (language, script, region) = Subtags(id);
        if (script != null) return (language, script);
        if (region != null && RegionScripts.TryGetValue($"{language}-{region}", out var byRegion)) return (language, byRegion);
        return (language, LikelyScripts.TryGetValue(language, out var likely) ? likely : "Latn");
    }

    /// <summary>Where CLDR's likely script depends on the region.</summary>
    private static readonly Dictionary<string, string> RegionScripts = new()
    {
        ["zh-TW"] = "Hant", ["zh-HK"] = "Hant", ["zh-MO"] = "Hant", ["zh-CN"] = "Hans", ["zh-SG"] = "Hans",
        ["zh-MY"] = "Hans", ["sr-ME"] = "Latn", ["sr-RO"] = "Latn", ["sr-RU"] = "Latn", ["sr-TR"] = "Latn",
        ["pa-PK"] = "Arab", ["uz-AF"] = "Arab", ["uz-CN"] = "Cyrl", ["az-IR"] = "Arab", ["az-IQ"] = "Arab",
        ["az-RU"] = "Cyrl", ["ms-CC"] = "Arab", ["mn-CN"] = "Mong", ["ku-LB"] = "Arab", ["ha-CM"] = "Arab",
        ["ha-SD"] = "Arab", ["kk-AF"] = "Arab", ["kk-CN"] = "Arab", ["kk-IR"] = "Arab", ["ky-CN"] = "Arab",
        ["tg-PK"] = "Arab", ["sd-IN"] = "Deva", ["bs-ME"] = "Latn",
    };

    /// <summary>CLDR's likely script of each language not written in Latin.</summary>
    private static readonly Dictionary<string, string> LikelyScripts = new()
    {
        ["am"] = "Ethi", ["ar"] = "Arab", ["as"] = "Beng", ["be"] = "Cyrl", ["bg"] = "Cyrl", ["bn"] = "Beng",
        ["bo"] = "Tibt", ["ckb"] = "Arab", ["dv"] = "Thaa", ["dz"] = "Tibt", ["el"] = "Grek", ["fa"] = "Arab",
        ["gu"] = "Gujr", ["he"] = "Hebr", ["iw"] = "Hebr", ["hi"] = "Deva", ["hy"] = "Armn", ["ja"] = "Jpan",
        ["ka"] = "Geor", ["kk"] = "Cyrl", ["km"] = "Khmr", ["kn"] = "Knda", ["ko"] = "Kore", ["ky"] = "Cyrl",
        ["lo"] = "Laoo", ["mk"] = "Cyrl", ["ml"] = "Mlym", ["mn"] = "Cyrl", ["mr"] = "Deva", ["my"] = "Mymr",
        ["ne"] = "Deva", ["or"] = "Orya", ["pa"] = "Guru", ["ps"] = "Arab", ["ru"] = "Cyrl", ["sa"] = "Deva",
        ["sd"] = "Arab", ["si"] = "Sinh", ["sr"] = "Cyrl", ["ta"] = "Taml", ["te"] = "Telu", ["tg"] = "Cyrl",
        ["th"] = "Thai", ["ti"] = "Ethi", ["tt"] = "Cyrl", ["ug"] = "Arab", ["uk"] = "Cyrl", ["ur"] = "Arab",
        ["yi"] = "Hebr", ["zh"] = "Hans", ["ba"] = "Cyrl", ["cv"] = "Cyrl", ["ce"] = "Cyrl", ["os"] = "Cyrl",
        ["sah"] = "Cyrl", ["iu"] = "Cans", ["chr"] = "Cher", ["ii"] = "Yiii", ["mni"] = "Beng", ["sat"] = "Olck",
        ["ks"] = "Arab", ["ku"] = "Latn", ["yue"] = "Hant", ["lzh"] = "Hans",
    };
}

/// <summary><c>translate [from] &lt;to&gt;</c>: a target and maybe a source, as supported identifiers.</summary>
public sealed record LanguagePair(string? Source, string Target)
{
    public LanguagePair(string target) : this(null, target) { }

    /// <summary>Which way to translate a text.</summary>
    public abstract record Direction
    {
        private Direction() { }

        public sealed record Translate(string From, string To) : Direction;

        /// <summary>The text is in the target already and there is no source to flip to.</summary>
        public sealed record Already(string Language) : Direction;

        /// <summary>No source given and the text's language is unclear.</summary>
        public sealed record Unknown : Direction;
    }

    /// <summary>
    /// Leading languages and the text after them: the first word is the target, or the source when
    /// the second word is a language too. <c>en de Krankenhaus</c> is English and German with the
    /// text "Krankenhaus". Throws <see cref="LanguageError"/>.
    /// </summary>
    public static (LanguagePair Pair, string Text) Parse(string text, IReadOnlyList<string> supported)
    {
        if (Word(text, 0) is not var (first, afterFirst)) throw LanguageError.Missing();
        if (Languages.Lookup(first, supported) is not { } id) throw LanguageError.Unknown(first);
        var pair = new LanguagePair(id);
        var rest = afterFirst;
        if (Word(text, afterFirst) is var (second, afterSecond) && Languages.Lookup(second, supported) is { } target)
        {
            if (Languages.Same(id, target)) throw LanguageError.Same(id);
            pair = new LanguagePair(id, target);
            rest = afterSecond;
        }
        return (pair, SwiftText.TrimAll(text[rest..]));
    }

    /// <summary>The first word of <paramref name="text"/> from <paramref name="start"/> and where what follows it starts.</summary>
    private static (string, int)? Word(string text, int start)
    {
        int i = start;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i >= text.Length) return null;
        int end = i;
        while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
        return (text[i..end], end);
    }

    /// <summary>
    /// The way to translate text detected as <paramref name="detected"/>: a pair flips when the text
    /// is in its target, a lone target needs the text in another language.
    /// </summary>
    public Direction DirectionFor(string? detected)
    {
        if (Source is { } source)
        {
            if (detected != null && Languages.Same(detected, Target)) return new Direction.Translate(Target, source);
            return new Direction.Translate(source, Target);
        }
        if (detected == null) return new Direction.Unknown();
        if (Languages.Same(detected, Target)) return new Direction.Already(Target);
        return new Direction.Translate(detected, Target);
    }

    /// <summary>
    /// <see cref="DirectionFor(string?)"/> for <paramref name="text"/>, telling only source from target
    /// when both are given.
    /// </summary>
    public Direction DirectionFor(string text, IReadOnlyList<string> supported, ILanguageRecognizer? recognizer)
    {
        IReadOnlyList<string> candidates = Source is { } source ? [source, Target] : supported;
        return DirectionFor(Languages.Detect(text, candidates, recognizer));
    }
}
