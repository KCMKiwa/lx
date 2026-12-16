using System.Text;
using System.Text.RegularExpressions;

namespace Lx.Core;

/// <summary>A keyword that opens a URL with the rest of the query in it, like <c>gh swift</c>.</summary>
public sealed partial record Quicklink(string Keyword, string Url)
{
    /// <summary><see cref="Url"/> with the query in place of <c>{query}</c>.</summary>
    public Uri? UrlFor(string query) => Expand(Url, query);

    /// <summary>
    /// <paramref name="template"/> with every <c>{query}</c> replaced by <paramref name="query"/>,
    /// percent-encoded. null when the result is not an absolute URL (one with a scheme).
    /// </summary>
    public static Uri? Expand(string template, string query)
    {
        var text = template.Replace("{query}", Encode(query));
        if (!SchemePattern().IsMatch(text)) return null;
        return Uri.TryCreate(text, UriKind.Absolute, out var url) ? url : null;
    }

    /// <summary>
    /// Percent-encodes everything but RFC 3986 unreserved characters, including <c>&amp;</c>,
    /// <c>+</c> and <c>#</c>.
    /// </summary>
    internal static string Encode(string query)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(query))
        {
            char c = (char)b;
            if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '.' or '_' or '~')
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('%').Append(b.ToString("X2"));
            }
        }
        return sb.ToString();
    }

    /// <summary>An RFC 3986 scheme, which Foundation's <c>URL.scheme</c> requires.</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]*:")]
    private static partial Regex SchemePattern();
}
