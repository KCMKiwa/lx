namespace Lx.Core;

/// <summary>
/// Evaluates arithmetic typed into the launcher: <c>+ - * / % ^</c>, parentheses, <c>pi</c>,
/// <c>e</c> and a few functions (<c>sqrt(2)</c>). Only queries that actually compute something
/// match, so a bare number or a name like "1Password" does not; a leading <c>=</c> forces it
/// (<c>=pi</c>).
/// </summary>
public static class Calculator
{
    /// <summary>The value of <paramref name="query"/>, or null when it is not a complete computation or not finite.</summary>
    public static double? Evaluate(string query)
    {
        var text = SwiftText.Trim(query);
        bool forced = text.StartsWith('=');
        if (forced) text = text[1..];
        var parser = new Parser(text);
        if (parser.Parse() is not { } value || !(forced || parser.Computed) || !double.IsFinite(value))
        {
            return null;
        }
        return value;
    }

    /// <summary>Whole numbers without a fraction, everything else to ten significant digits.</summary>
    public static string Format(double value)
    {
        if (value == Math.Round(value, MidpointRounding.AwayFromZero) && Math.Abs(value) < 1e15)
        {
            return ((long)value).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return SwiftText.FormatG(value, 10);
    }

    internal static readonly Dictionary<string, double> Constants = new()
    {
        ["pi"] = Math.PI,
        ["e"] = Math.E,
    };

    internal static readonly Dictionary<string, Func<double, double>> Functions = new()
    {
        ["sqrt"] = Math.Sqrt, ["abs"] = Math.Abs, ["round"] = v => Math.Round(v, MidpointRounding.AwayFromZero),
        ["floor"] = Math.Floor, ["ceil"] = Math.Ceiling,
        ["ln"] = Math.Log, ["log"] = Math.Log10,
        ["sin"] = Math.Sin, ["cos"] = Math.Cos, ["tan"] = Math.Tan,
        ["asin"] = Math.Asin, ["acos"] = Math.Acos,
        ["atan"] = Math.Atan, ["arcsin"] = Math.Asin,
        ["arccos"] = Math.Acos, ["arctan"] = Math.Atan,
    };

    /// <summary>
    /// Recursive descent over the grammar, lowest precedence first:
    /// <code>
    /// sum     = product (("+" | "-") product)*
    /// product = unary (("*" | "/" | "%") unary)*
    /// unary   = ("-" | "+") unary | power
    /// power   = atom ("^" unary)?
    /// atom    = number | "(" sum ")" | constant | function "(" sum ")"
    /// </code>
    /// </summary>
    internal sealed class Parser
    {
        private string text;

        /// <summary>Set once an operator or function is applied.</summary>
        public bool Computed { get; private set; }

        public Parser(string text) => this.text = text;

        public double? Parse()
        {
            if (Sum() is not { } value) return null;
            SkipSpace();
            return text.Length == 0 ? value : null;
        }

        private double? Sum()
        {
            if (Product() is not { } value) return null;
            while (Take('+', '-') is { } op)
            {
                if (Product() is not { } rhs) return null;
                value = op == '+' ? value + rhs : value - rhs;
                Computed = true;
            }
            return value;
        }

        private double? Product()
        {
            if (Unary() is not { } value) return null;
            while (Take('*', '/', '%', '×', '÷') is { } op)
            {
                if (Unary() is not { } rhs) return null;
                switch (op)
                {
                    case '*' or '×': value *= rhs; break;
                    case '/' or '÷': value /= rhs; break;
                    // truncatingRemainder, which C#'s % is for doubles.
                    default: value %= rhs; break;
                }
                Computed = true;
            }
            return value;
        }

        private double? Unary()
        {
            if (Take('-', '+') is { } op)
            {
                if (Unary() is not { } value) return null;
                return op == '-' ? -value : value;
            }
            return Power();
        }

        private double? Power()
        {
            if (Atom() is not { } @base) return null;
            if (Take('^') == null) return @base;
            if (Unary() is not { } exponent) return null;
            Computed = true;
            return Math.Pow(@base, exponent);
        }

        private double? Atom()
        {
            SkipSpace();
            if (Take('(') != null)
            {
                if (Sum() is not { } value || Take(')') == null) return null;
                return value;
            }
            if (text.Length > 0)
            {
                var first = SwiftText.Characters(text[..Math.Min(text.Length, 8)])[0];
                if (SwiftText.IsNumber(first) || first == ".")
                {
                    int n = 0;
                    while (n < text.Length && (char.IsAsciiDigit(text[n]) || text[n] == '.')) n++;
                    var digits = text[..n];
                    text = text[n..];
                    return SwiftText.ParseDouble(digits);
                }
            }
            int length = 0;
            while (length < text.Length && char.IsAsciiLetter(text[length])) length++;
            var name = text[..length].ToLowerInvariant();
            if (name.Length == 0) return null;
            text = text[length..];
            if (Constants.TryGetValue(name, out var constant)) return constant;
            if (!Functions.TryGetValue(name, out var function) || Take('(') == null
                || Sum() is not { } argument || Take(')') == null)
            {
                return null;
            }
            Computed = true;
            return function(argument);
        }

        /// <summary>Consumes the next non-space character if it is one of <paramref name="options"/>.</summary>
        private char? Take(params char[] options)
        {
            SkipSpace();
            if (text.Length == 0 || !options.Contains(text[0])) return null;
            // A character followed by a combining mark is another Swift Character.
            if (text.Length > 1 && SwiftText.Characters(text[..2]).Length == 1) return null;
            var next = text[0];
            text = text[1..];
            return next;
        }

        private void SkipSpace()
        {
            int i = 0;
            while (i < text.Length && text[i] == ' ') i++;
            text = text[i..];
        }
    }
}
