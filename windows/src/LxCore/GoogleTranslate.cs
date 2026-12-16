using System.Text;
using System.Text.Json;

namespace Lx.Core;

/// <summary>Why a translation through <see cref="GoogleTranslate"/> failed.</summary>
public sealed class TranslationError : Exception
{
    public TranslationError(string message) : base(message)
    {
    }

    public override string ToString() => Message;
}

/// <summary>
/// <c>translate</c> on Windows, which has no on-device Apple Translation: Google's free
/// <c>translate_a/single</c> endpoint, which also tells the language of the text it was given with
/// <c>sl=auto</c>. The identifiers are those of <see cref="Languages"/> (<c>de</c>, <c>zh-TW</c>,
/// <c>he</c>); <see cref="Code"/> turns them into Google's (<c>zh-CN</c>, <c>iw</c>).
/// </summary>
public static class GoogleTranslate
{
    /// <summary>The languages Google translates, as identifiers like the Mac's minimal ones.</summary>
    public static readonly IReadOnlyList<string> Supported =
    [
        "af", "ak", "am", "ar", "as", "ay", "az", "be", "bg", "bho", "bm", "bn", "bs", "ca", "ceb", "ckb", "co",
        "cs", "cy", "da", "de", "doi", "dv", "ee", "el", "en", "eo", "es", "et", "eu", "fa", "fi", "fr", "fy",
        "ga", "gd", "gl", "gn", "gom", "gu", "ha", "haw", "he", "hi", "hmn", "hr", "ht", "hu", "hy", "id", "ig",
        "ilo", "is", "it", "ja", "jv", "ka", "kk", "km", "kn", "ko", "kri", "ku", "ky", "la", "lb", "lg", "ln",
        "lo", "lt", "lus", "lv", "mai", "mg", "mi", "mk", "ml", "mn", "mni-Mtei", "mr", "ms", "mt", "my", "ne",
        "nl", "no", "nso", "ny", "om", "or", "pa", "pl", "ps", "pt", "pt-PT", "qu", "ro", "ru", "rw", "sa", "sd",
        "si", "sk", "sl", "sm", "sn", "so", "sq", "sr", "st", "su", "sv", "sw", "ta", "te", "tg", "th", "ti",
        "tk", "tl", "tr", "ts", "tt", "ug", "uk", "ur", "uz", "vi", "xh", "yi", "yo", "zh", "zh-TW", "zu",
    ];

    /// <summary>Longer queries go in a form body: Google refuses very long URLs.</summary>
    internal const int MaxQueryLength = 4000;

    /// <summary>Google's code for a supported identifier: Chinese by region, Hebrew and Javanese by old codes.</summary>
    public static string Code(string id) => id switch
    {
        "zh" => "zh-CN",
        "he" => "iw",
        "jv" => "jw",
        _ => id,
    };

    /// <summary>The supported identifier for a code Google answers with, like <c>iw</c> or <c>zh-CN</c>.</summary>
    public static string Identifier(string code) => code switch
    {
        "zh-CN" or "zh-cn" => "zh",
        "zh-tw" => "zh-TW",
        "iw" => "he",
        "jw" => "jv",
        _ => code,
    };

    /// <summary>
    /// The request translating <paramref name="text"/> from <paramref name="from"/> (null: let Google
    /// tell) into <paramref name="to"/>; a GET, or a form POST for long text.
    /// </summary>
    public static HttpRequest Request(string text, string? from, string to)
    {
        var parameters = $"client=gtx&sl={Uri.EscapeDataString(from == null ? "auto" : Code(from))}"
            + $"&tl={Uri.EscapeDataString(Code(to))}&dt=t&ie=UTF-8&oe=UTF-8";
        var query = Uri.EscapeDataString(text);
        const string endpoint = "https://translate.googleapis.com/translate_a/single?";
        HttpRequest request;
        if (query.Length <= MaxQueryLength)
        {
            request = new HttpRequest { Url = new Uri($"{endpoint}{parameters}&q={query}"), Method = "GET" };
        }
        else
        {
            request = new HttpRequest
            {
                Url = new Uri(endpoint + parameters), Method = "POST", Body = Encoding.UTF8.GetBytes($"q={query}"),
            };
            request.Headers["Content-Type"] = "application/x-www-form-urlencoded; charset=utf-8";
        }
        request.Headers["Accept"] = "application/json";
        request.Headers["User-Agent"] = "Mozilla/5.0";
        request.Timeout = TimeSpan.FromSeconds(15);
        return request;
    }

    /// <summary>
    /// The translation in Google's answer, its sentences joined, and the source language it names
    /// as a supported identifier (null when it names none). Throws <see cref="TranslationError"/>
    /// for anything else.
    /// </summary>
    public static (string Translation, string? Detected) Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0) throw Unexpected();
            var text = new StringBuilder();
            var sentences = root[0];
            if (sentences.ValueKind == JsonValueKind.Array)
            {
                foreach (var sentence in sentences.EnumerateArray())
                {
                    if (sentence.ValueKind == JsonValueKind.Array && sentence.GetArrayLength() > 0
                        && sentence[0].ValueKind == JsonValueKind.String)
                    {
                        text.Append(sentence[0].GetString());
                    }
                }
            }
            else if (sentences.ValueKind != JsonValueKind.Null)
            {
                throw Unexpected();
            }
            string? detected = null;
            if (root.GetArrayLength() > 2 && root[2].ValueKind == JsonValueKind.String
                && root[2].GetString() is { Length: > 0 } code && code != "auto")
            {
                detected = Identifier(code);
            }
            return (text.ToString(), detected);
        }
        catch (JsonException)
        {
            throw Unexpected();
        }
    }

    /// <summary>
    /// Translates <paramref name="text"/> through <paramref name="http"/>; see <see cref="Request"/> and
    /// <see cref="Parse"/>. Cancelling <paramref name="cancellationToken"/> throws
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async Task<(string Translation, string? Detected)> TranslateAsync(
        HTTP http, string text, string? from, string to, CancellationToken cancellationToken = default)
    {
        int status;
        byte[] body;
        try
        {
            (status, body) = await http.Data(Request(text, from, to), cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or TimeoutException)
        {
            throw new TranslationError($"can't reach Google Translate: {e.Message}");
        }
        if (status != 200) throw new TranslationError($"Google Translate answered {status}");
        return Parse(Encoding.UTF8.GetString(body));
    }

    private static TranslationError Unexpected() => new("Google Translate's answer made no sense");
}

/// <summary>
/// Hands <see cref="Languages.Detect"/> a language told by someone else, like Google with
/// <c>sl=auto</c>: the Windows stand-in for NaturalLanguage's recogniser.
/// </summary>
public sealed class KnownLanguage : ILanguageRecognizer
{
    private readonly string? language;

    public KnownLanguage(string? language)
    {
        this.language = language;
    }

    public string? DominantLanguage(string text, IReadOnlyCollection<string> constraints) => language;
}
