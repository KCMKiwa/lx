using System.Globalization;
using System.Numerics;
using System.Text;

namespace Lx.Core;

/// <summary>
/// Swift's string semantics, which the ported logic depends on: character sets as Foundation
/// defines them, counting by grapheme cluster (Swift's <c>Character</c>), printf formatting
/// and Swift's description of a <c>Double</c>. No Swift original; it backs every ported file.
/// </summary>
internal static class SwiftText
{
    /// <summary>Foundation's <c>CharacterSet.whitespaces</c>: general category Zs and tab.</summary>
    public static bool IsBlank(char c) =>
        c == '\t' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator;

    /// <summary>Foundation's <c>CharacterSet.whitespacesAndNewlines</c>.</summary>
    public static bool IsBlankOrNewline(char c)
    {
        if (c is >= '\t' and <= '\r' || c == '\u0085') return true;
        var cat = CharUnicodeInfo.GetUnicodeCategory(c);
        return cat is UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator;
    }

    /// <summary>Foundation's <c>CharacterSet.newlines</c>.</summary>
    public static bool IsNewlineSet(char c) =>
        c is >= '\n' and <= '\r' || c == '\u0085' || c == '\u2028' || c == '\u2029';

    /// <summary>Swift's <c>Character.isNewline</c> for a single UTF-16 unit.</summary>
    public static bool IsNewline(char c) => IsNewlineSet(c);

    /// <summary><c>trimmingCharacters(in: .whitespaces)</c>.</summary>
    public static string Trim(string s)
    {
        int start = 0, end = s.Length;
        while (start < end && IsBlank(s[start])) start++;
        while (end > start && IsBlank(s[end - 1])) end--;
        return s.Substring(start, end - start);
    }

    /// <summary><c>trimmingCharacters(in: .whitespacesAndNewlines)</c>.</summary>
    public static string TrimAll(string s)
    {
        int start = 0, end = s.Length;
        while (start < end && IsBlankOrNewline(s[start])) start++;
        while (end > start && IsBlankOrNewline(s[end - 1])) end--;
        return s.Substring(start, end - start);
    }

    /// <summary><c>components(separatedBy: .newlines)</c>: every newline character splits.</summary>
    public static string[] SplitNewlineSet(string s)
    {
        var parts = new List<string>();
        int start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (!IsNewlineSet(s[i])) continue;
            parts.Add(s.Substring(start, i - start));
            start = i + 1;
        }
        parts.Add(s.Substring(start));
        return parts.ToArray();
    }

    /// <summary>
    /// <c>split(whereSeparator: \.isWhitespace)</c>: the words between runs of whitespace,
    /// each with its offset in <paramref name="s"/>.
    /// </summary>
    public static List<(string Text, int Start)> Words(string s)
    {
        var words = new List<(string, int)>();
        int i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            if (i >= s.Length) break;
            int start = i;
            while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
            words.Add((s.Substring(start, i - start), start));
        }
        return words;
    }

    /// <summary><c>split(whereSeparator: \.isNewline)</c>: non-empty lines.</summary>
    public static List<string> Lines(string s)
    {
        var lines = new List<string>();
        int start = 0;
        for (int i = 0; i <= s.Length; i++)
        {
            if (i < s.Length && !IsNewline(s[i])) continue;
            if (i > start) lines.Add(s.Substring(start, i - start));
            start = i + 1;
        }
        return lines;
    }

    /// <summary>The string's grapheme clusters, which Swift calls characters.</summary>
    public static string[] Characters(string s)
    {
        bool simple = true;
        foreach (var c in s)
        {
            if (c >= 0x7F || c == '\r') { simple = false; break; }
        }
        if (simple)
        {
            var chars = new string[s.Length];
            for (int i = 0; i < s.Length; i++) chars[i] = s[i].ToString();
            return chars;
        }
        var list = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(s);
        while (e.MoveNext()) list.Add((string)e.Current);
        return list.ToArray();
    }

    /// <summary>Swift's <c>String.count</c>: grapheme clusters.</summary>
    public static int Count(string s)
    {
        bool simple = true;
        foreach (var c in s)
        {
            if (c >= 0x7F || c == '\r') { simple = false; break; }
        }
        return simple ? s.Length : new StringInfo(s).LengthInTextElements;
    }

    /// <summary>The first <paramref name="n"/> characters (grapheme clusters).</summary>
    public static string Prefix(string s, int n)
    {
        if (n <= 0) return "";
        var chars = Characters(s);
        return chars.Length <= n ? s : string.Concat(chars.Take(n));
    }

    /// <summary>The first rune of a character, for Unicode property checks.</summary>
    public static Rune FirstRune(string character) =>
        Rune.TryGetRuneAt(character, 0, out var r) ? r : new Rune(character[0] & 0x7F);

    /// <summary>Swift's <c>Character.isLetter</c>.</summary>
    public static bool IsLetter(string character) => Rune.IsLetter(FirstRune(character));

    /// <summary>Swift's <c>Character.isNumber</c>.</summary>
    public static bool IsNumber(string character) => Rune.IsNumber(FirstRune(character));

    /// <summary>Swift's <c>Character.isWhitespace</c>.</summary>
    public static bool IsWhitespace(string character) => Rune.IsWhiteSpace(FirstRune(character));

    /// <summary>Swift's <c>Character.isUppercase</c>.</summary>
    public static bool IsUppercase(string character) => Rune.IsUpper(FirstRune(character));

    /// <summary>Swift's <c>Character.isLowercase</c>.</summary>
    public static bool IsLowercase(string character) => Rune.IsLower(FirstRune(character));

    /// <summary>Swift's <c>Character.isASCII</c>.</summary>
    public static bool IsAscii(string character) => character.Length == 1 && character[0] < 0x80;

    /// <summary><c>lowercased()</c>.</summary>
    public static string Lower(string s) => s.ToLowerInvariant();

    /// <summary>
    /// <c>folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil)</c>.
    /// </summary>
    public static string Fold(string s)
    {
        var decomposed = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    /// <summary>Swift's <c>String</c> ordering: Unicode scalar values of the NFC form.</summary>
    public static int CompareScalars(string a, string b)
    {
        a = a.Normalize(NormalizationForm.FormC);
        b = b.Normalize(NormalizationForm.FormC);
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

    /// <summary>Canonical equality, as Swift's <c>==</c> on strings.</summary>
    public static string Canonical(string s) => s.Normalize(NormalizationForm.FormC);

    /// <summary>
    /// <c>localizedStandardCompare</c>, as Finder sorts: case-insensitive, with runs of digits
    /// compared by value.
    /// </summary>
    public static int LocalizedStandardCompare(string a, string b)
    {
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var da = a[si..i].TrimStart('0');
                var db = b[sj..j].TrimStart('0');
                if (da.Length != db.Length) return da.Length < db.Length ? -1 : 1;
                int d = string.CompareOrdinal(da, db);
                if (d != 0) return d < 0 ? -1 : 1;
                continue;
            }
            int ei = i, ej = j;
            while (ei < a.Length && !char.IsAsciiDigit(a[ei])) ei++;
            while (ej < b.Length && !char.IsAsciiDigit(b[ej])) ej++;
            int r = compare.Compare(a[i..ei], b[j..ej], CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth);
            if (r != 0) return r < 0 ? -1 : 1;
            i = ei;
            j = ej;
        }
        int rest = (a.Length - i).CompareTo(b.Length - j);
        return rest;
    }

    // MARK: - Paths, as NSString treats them (with \ also a separator, for Windows paths)

    private static bool IsSeparator(char c) => c == '/' || c == '\\';

    /// <summary><c>(path as NSString).lastPathComponent</c>.</summary>
    public static string LastPathComponent(string path)
    {
        var trimmed = path;
        while (trimmed.Length > 1 && IsSeparator(trimmed[^1])) trimmed = trimmed[..^1];
        if (trimmed.Length == 1 && IsSeparator(trimmed[0])) return trimmed;
        int i = trimmed.Length - 1;
        while (i >= 0 && !IsSeparator(trimmed[i])) i--;
        return trimmed[(i + 1)..];
    }

    /// <summary><c>(path as NSString).deletingLastPathComponent</c>.</summary>
    public static string DeletingLastPathComponent(string path)
    {
        var trimmed = path;
        while (trimmed.Length > 1 && IsSeparator(trimmed[^1])) trimmed = trimmed[..^1];
        int i = trimmed.Length - 1;
        while (i >= 0 && !IsSeparator(trimmed[i])) i--;
        if (i < 0) return "";
        if (i == 0) return trimmed[..1];
        var parent = trimmed[..i];
        while (parent.Length > 1 && IsSeparator(parent[^1])) parent = parent[..^1];
        return parent;
    }

    /// <summary><c>(file as NSString).deletingPathExtension</c>.</summary>
    public static string DeletingPathExtension(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    // MARK: - Numbers

    /// <summary>
    /// Swift's <c>Double(text)</c> for what the ported code passes it: optional sign, digits,
    /// a point and an exponent. nil when it is not a number.
    /// </summary>
    public static double? ParseDouble(string text)
    {
        if (text.Length == 0) return null;
        foreach (var c in text)
        {
            if (!(char.IsAsciiDigit(c) || c is '.' or '+' or '-' or 'e' or 'E')) return null;
        }
        return double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign
            | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>Swift's <c>Int(text)</c>: an optional sign and decimal digits only.</summary>
    public static long? ParseInt(string text)
    {
        if (text.Length == 0) return null;
        return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v)
            ? v : null;
    }

    /// <summary>The exact decimal digits of a finite double and the power of ten they scale by.</summary>
    private static (BigInteger Digits, int Scale) Exact(double value)
    {
        long bits = BitConverter.DoubleToInt64Bits(Math.Abs(value));
        int exponent = (int)((bits >> 52) & 0x7FF);
        long mantissa = bits & 0xFFFFFFFFFFFFFL;
        if (exponent == 0) exponent++;
        else mantissa |= 1L << 52;
        exponent -= 1075;
        if (exponent >= 0) return (new BigInteger(mantissa) << exponent, 0);
        // m * 2^e = m * 5^-e / 10^-e
        return (new BigInteger(mantissa) * BigInteger.Pow(5, -exponent), -exponent);
    }

    /// <summary><paramref name="n"/> divided by 10^<paramref name="drop"/>, rounded half to even.</summary>
    private static BigInteger RoundOff(BigInteger n, int drop)
    {
        if (drop <= 0) return n * BigInteger.Pow(10, -drop);
        var divisor = BigInteger.Pow(10, drop);
        var q = BigInteger.DivRem(n, divisor, out var r);
        var twice = r * 2;
        if (twice > divisor || (twice == divisor && !q.IsEven)) q += 1;
        return q;
    }

    /// <summary><c>String(format: "%.Nf", value)</c>, exactly as C's printf rounds.</summary>
    public static string FormatFixed(double value, int decimals)
    {
        if (double.IsNaN(value)) return "nan";
        if (double.IsInfinity(value)) return value > 0 ? "inf" : "-inf";
        var (digits, scale) = Exact(value);
        var rounded = RoundOff(digits, scale - decimals);
        var text = rounded.ToString(CultureInfo.InvariantCulture).PadLeft(decimals + 1, '0');
        var sign = value < 0 || (value == 0 && double.IsNegative(value)) ? "-" : "";
        if (decimals == 0) return sign + text;
        return sign + text[..^decimals] + "." + text[^decimals..];
    }

    /// <summary><c>String(format: "%.Ng", value)</c>, exactly as C's printf formats it.</summary>
    public static string FormatG(double value, int precision)
    {
        if (double.IsNaN(value)) return "nan";
        if (double.IsInfinity(value)) return value > 0 ? "inf" : "-inf";
        if (precision == 0) precision = 1;
        var sign = value < 0 || (value == 0 && double.IsNegative(value)) ? "-" : "";
        if (value == 0) return sign + "0";
        var (digits, scale) = Exact(value);
        int length = digits.ToString(CultureInfo.InvariantCulture).Length;
        int exp = length - 1 - scale;
        var r = RoundOff(digits, length - precision);
        if (r.ToString(CultureInfo.InvariantCulture).Length > precision)
        {
            exp++;
            r /= 10;
        }
        var mantissa = r.ToString(CultureInfo.InvariantCulture);
        if (exp < -4 || exp >= precision)
        {
            var frac = mantissa[1..].TrimEnd('0');
            var e = (exp < 0 ? "-" : "+") + Math.Abs(exp).ToString("00", CultureInfo.InvariantCulture);
            return sign + mantissa[0] + (frac.Length > 0 ? "." + frac : "") + "e" + e;
        }
        int decimals = precision - 1 - exp;
        string text;
        if (decimals <= 0)
        {
            text = mantissa + new string('0', -decimals);
        }
        else
        {
            var padded = mantissa.PadLeft(decimals + 1, '0');
            var whole = padded[..^decimals];
            var frac = padded[^decimals..].TrimEnd('0');
            text = frac.Length > 0 ? whole + "." + frac : whole;
        }
        return sign + text;
    }

    /// <summary>
    /// Swift's <c>"\(double)"</c>: the shortest digits that round-trip, with <c>.0</c> on whole
    /// numbers and an exponent below 1e-4 or above 2^54, as SwiftDtoa does.
    /// </summary>
    public static string Describe(double value)
    {
        if (double.IsNaN(value)) return "nan";
        if (double.IsInfinity(value)) return value > 0 ? "inf" : "-inf";
        if (value == 0) return double.IsNegative(value) ? "-0.0" : "0.0";
        var r = Math.Abs(value).ToString("E16", CultureInfo.InvariantCulture);
        // Shortest round trip: try fewer digits until it no longer parses back.
        string best = r;
        for (int p = 0; p <= 16; p++)
        {
            var candidate = Math.Abs(value).ToString("E" + p, CultureInfo.InvariantCulture);
            if (double.Parse(candidate, CultureInfo.InvariantCulture) == Math.Abs(value))
            {
                best = candidate;
                break;
            }
        }
        int ePos = best.IndexOf('E');
        var digits = best[..ePos].Replace(".", "").TrimEnd('0');
        if (digits.Length == 0) digits = "0";
        int exp = int.Parse(best[(ePos + 1)..], CultureInfo.InvariantCulture);
        var sign = value < 0 ? "-" : "";
        double magnitude = Math.Abs(value);
        if (magnitude < 1e-4 || magnitude > 18014398509481984.0)
        {
            var frac = digits.Length > 1 ? "." + digits[1..] : "";
            return sign + digits[0] + frac + "e" + (exp < 0 ? "-" : "+")
                + Math.Abs(exp).ToString("00", CultureInfo.InvariantCulture);
        }
        string text;
        if (exp >= digits.Length - 1)
        {
            text = digits + new string('0', exp - (digits.Length - 1)) + ".0";
        }
        else if (exp >= 0)
        {
            text = digits[..(exp + 1)] + "." + digits[(exp + 1)..];
        }
        else
        {
            text = "0." + new string('0', -exp - 1) + digits;
        }
        return sign + text;
    }

    /// <summary>Seconds since 1970, as <c>Date.timeIntervalSince1970</c>.</summary>
    public static double Seconds(DateTimeOffset date) =>
        (date.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / (double)TimeSpan.TicksPerSecond;

    /// <summary><c>Date(timeIntervalSince1970:)</c>.</summary>
    public static DateTimeOffset FromSeconds(double seconds) =>
        DateTimeOffset.UnixEpoch.AddTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
}
