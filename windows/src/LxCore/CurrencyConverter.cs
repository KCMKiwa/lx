using System.Globalization;
using System.Text.RegularExpressions;

namespace Lx.Core;

/// <summary>
/// Converts money like <c>100 usd to chf</c>, <c>$20 in €</c> or <c>5*12 eur as gbp</c> with the
/// European Central Bank's daily reference rates: an amount (any calculator expression) with a
/// currency code or symbol before or after it, <c>to</c>, <c>in</c> or <c>as</c>, and a currency. A
/// leading <c>=</c> is allowed, as with the calculator.
/// </summary>
public static partial class CurrencyConverter
{
    /// <summary>The ECB's reference rates, published on working days around 16:00 CET.</summary>
    public static readonly Uri Source = new("https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml");

    /// <param name="Date">The day the rates were set, like "2026-12-10".</param>
    /// <param name="PerEuro">Units of each currency per euro, EUR included, keyed by upper-case code.</param>
    public sealed record Rates(string Date, IReadOnlyDictionary<string, double> PerEuro)
    {
        /// <summary>
        /// More than five days old: the ECB skips weekends and holidays, so a few days is normal,
        /// but more means fetching has been failing.
        /// </summary>
        public bool IsStale(DateTimeOffset? at = null)
        {
            var now = at ?? DateTimeOffset.Now;
            if (!DateTimeOffset.TryParseExact(Date + "T16:00:00Z", "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var day))
            {
                return true;
            }
            return (now - day).TotalSeconds > 5 * 86400;
        }

        /// <summary>Every ECB currency at 1.0, to recognise a conversion before real rates are in.</summary>
        public static readonly Rates Placeholder = new("",
            "EUR USD JPY CZK DKK GBP HUF PLN RON SEK CHF ISK NOK TRY AUD BRL CAD CNY HKD IDR ILS INR KRW MXN MYR NZD PHP SGD THB ZAR"
                .Split(' ').ToDictionary(c => c, _ => 1.0));

        public bool Equals(Rates? other) =>
            other != null && Date == other.Date && PerEuro.Count == other.PerEuro.Count
            && PerEuro.All(kv => other.PerEuro.TryGetValue(kv.Key, out var v) && v == kv.Value);

        public override int GetHashCode() => HashCode.Combine(Date, PerEuro.Count);
    }

    /// <param name="Value">The converted amount.</param>
    /// <param name="Currency">The target currency's code, e.g. "CHF".</param>
    public sealed record Conversion(double Value, string Currency);

    /// <summary>Reads the ECB's <c>eurofxref-daily.xml</c>; null when it holds no date or no rates.</summary>
    public static Rates? Parse(string xml)
    {
        var date = DatePattern().Match(xml);
        if (!date.Success) return null;
        var perEuro = new Dictionary<string, double> { ["EUR"] = 1.0 };
        foreach (Match match in RatePattern().Matches(xml))
        {
            if (SwiftText.ParseDouble(match.Groups[2].Value) is { } rate && rate > 0)
            {
                perEuro[match.Groups[1].Value] = rate;
            }
        }
        if (perEuro.Count <= 1) return null;
        return new Rates(date.Groups[1].Value, perEuro);
    }

    [GeneratedRegex(@"time=['""](\d{4}-\d{2}-\d{2})['""]", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"currency=['""]([A-Z]{3})['""]\s+rate=['""]([0-9.]+)['""]", RegexOptions.CultureInvariant)]
    private static partial Regex RatePattern();

    /// <summary>
    /// The converted amount, or null when the query is not a conversion between two currencies in
    /// <paramref name="rates"/>.
    /// </summary>
    public static Conversion? Convert(string query, Rates rates)
    {
        var text = SwiftText.Trim(query);
        if (text.StartsWith('=')) text = text[1..];
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int index = words.Length - 1; index >= 0; index--)
        {
            if (!UnitConverter.Connectors.Contains(SwiftText.Lower(words[index]))) continue;
            var target = string.Join(" ", words.Skip(index + 1));
            if (Code(target, rates) is not { } to || !rates.PerEuro.TryGetValue(to, out var toRate)) continue;
            if (Split(string.Join(" ", words.Take(index)), rates) is not var (amount, from)
                || !rates.PerEuro.TryGetValue(from, out var fromRate))
            {
                continue;
            }
            var value = amount / fromRate * toRate;
            if (!double.IsFinite(value)) return null;
            return new Conversion(value, to);
        }
        return null;
    }

    /// <summary>Two decimals, as money is written.</summary>
    public static string Format(double value) => SwiftText.FormatFixed(value, 2);

    internal static readonly Dictionary<string, string> Symbols = new()
    {
        ["$"] = "USD", ["€"] = "EUR", ["£"] = "GBP", ["¥"] = "JPY", ["₹"] = "INR", ["₩"] = "KRW", ["₺"] = "TRY",
        ["₪"] = "ILS", ["₱"] = "PHP", ["฿"] = "THB",
    };

    /// <summary>The code for a currency typed as a code in any case or as a symbol.</summary>
    internal static string? Code(string name, Rates rates)
    {
        var trimmed = SwiftText.Trim(name);
        if (Symbols.TryGetValue(trimmed, out var code)) return code;
        var upper = trimmed.ToUpperInvariant();
        return rates.PerEuro.ContainsKey(upper) ? upper : null;
    }

    /// <summary>Splits <c>$5*2</c>, <c>10 usd</c> or <c>chf 3</c> into the amount and the currency's code.</summary>
    private static (double, string)? Split(string text, Rates rates)
    {
        var names = Symbols.Keys.Concat(rates.PerEuro.Keys);
        var lower = SwiftText.Lower(text);
        foreach (var name in names)
        {
            string rest;
            var lowerName = SwiftText.Lower(name);
            if (lower.EndsWith(lowerName, StringComparison.Ordinal))
            {
                rest = text[..^name.Length];
            }
            else if (lower.StartsWith(lowerName, StringComparison.Ordinal))
            {
                rest = text[name.Length..];
            }
            else
            {
                continue;
            }
            if (Code(name, rates) is not { } code || Calculator.Evaluate("=" + rest) is not { } amount) continue;
            return (amount, code);
        }
        return null;
    }
}
