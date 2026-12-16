namespace Lx.Core;

/// <summary>
/// Converts queries like <c>5 km to mi</c>, <c>100f in c</c> or <c>1/3 cup as ml</c>: an amount (any
/// calculator expression), a unit, <c>to</c>, <c>in</c> or <c>as</c>, and a unit of the same kind. A
/// leading <c>=</c> is allowed, as with the calculator.
/// </summary>
public static class UnitConverter
{
    /// <param name="Value">The converted amount.</param>
    /// <param name="Unit">The target unit as typed, e.g. "mi".</param>
    public sealed record Conversion(double Value, string Unit);

    /// <summary>
    /// The converted amount, or null when the query is not a conversion between known units of
    /// one kind.
    /// </summary>
    public static Conversion? Convert(string query)
    {
        var text = SwiftText.Trim(query);
        if (text.StartsWith('=')) text = text[1..];
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Search the connector from the right so `5 in to cm` and `5 cm in in` both work.
        for (int index = words.Length - 1; index >= 0; index--)
        {
            if (!Connectors.Contains(SwiftText.Lower(words[index]))) continue;
            var target = string.Join(" ", words.Skip(index + 1));
            if (Unit(target) is not { } to) continue;
            var source = string.Join(" ", words.Take(index));
            if (Split(source) is not var (amount, unit) || unit.Kind != to.Kind) continue;
            var value = to.ValueFromBase(unit.Base(amount));
            if (!double.IsFinite(value)) return null;
            return new Conversion(value, target);
        }
        return null;
    }

    internal static readonly HashSet<string> Connectors = ["to", "in", "as"];

    /// <summary>Splits <c>2*5 km</c> into its value and unit, preferring the longest unit (<c>fl oz</c> over <c>oz</c>).</summary>
    private static (double Amount, UnitDef Unit)? Split(string text)
    {
        var chars = SwiftText.Characters(text);
        int offset = 0;
        for (int i = 0; i < chars.Length; offset += chars[i].Length, i++)
        {
            if (Unit(text[offset..]) is not { } unit) continue;
            if (Calculator.Evaluate("=" + text[..offset]) is not { } value) continue;
            return (value, unit);
        }
        return null;
    }

    /// <summary>Exact spelling first so <c>Mb</c> (megabit) and <c>MB</c> differ, then any case.</summary>
    internal static UnitDef? Unit(string name)
    {
        var trimmed = SwiftText.Trim(name);
        if (Units.TryGetValue(trimmed, out var unit)) return unit;
        return Lowercased.TryGetValue(SwiftText.Lower(trimmed), out var lower) ? lower : null;
    }

    internal enum Kind
    {
        Length, Area, Volume, Mass, Temperature, Time, Speed, Data, Energy, Pressure, Angle,
    }

    /// <summary><c>base = value * factor + offset</c>; only temperatures have an offset.</summary>
    internal sealed record UnitDef(Kind Kind, double Factor, double Offset = 0)
    {
        public double Base(double value) => value * Factor + Offset;

        public double ValueFromBase(double @base) => (@base - Offset) / Factor;
    }

    /// <summary>Every spelling of a unit, singular names also with a plural <c>s</c>.</summary>
    private static readonly (Kind, double, string[])[] Table =
    [
        (Kind.Length, 1e-9, ["nm", "nanometer", "nanometre"]),
        (Kind.Length, 1e-6, ["µm", "um", "micrometer", "micrometre", "micron"]),
        (Kind.Length, 0.001, ["mm", "millimeter", "millimetre"]),
        (Kind.Length, 0.01, ["cm", "centimeter", "centimetre"]),
        (Kind.Length, 0.1, ["dm", "decimeter", "decimetre"]),
        (Kind.Length, 1, ["m", "meter", "metre"]),
        (Kind.Length, 1000, ["km", "kilometer", "kilometre"]),
        (Kind.Length, 0.0254, ["in", "inch", "inches", "\""]),
        (Kind.Length, 0.3048, ["ft", "foot", "feet", "'"]),
        (Kind.Length, 0.9144, ["yd", "yard"]),
        (Kind.Length, 1609.344, ["mi", "mile"]),
        (Kind.Length, 1852, ["nmi", "nautical mile"]),
        (Kind.Length, 9.4607304725808e15, ["ly", "light year", "lightyear"]),

        (Kind.Area, 1e-6, ["mm2", "mm²"]),
        (Kind.Area, 1e-4, ["cm2", "cm²"]),
        (Kind.Area, 1, ["m2", "m²", "sqm"]),
        (Kind.Area, 100, ["a", "are"]),
        (Kind.Area, 10_000, ["ha", "hectare"]),
        (Kind.Area, 1e6, ["km2", "km²"]),
        (Kind.Area, 0.00064516, ["in2", "in²", "sqin"]),
        (Kind.Area, 0.09290304, ["ft2", "ft²", "sqft"]),
        (Kind.Area, 0.83612736, ["yd2", "yd²", "sqyd"]),
        (Kind.Area, 4046.8564224, ["ac", "acre"]),
        (Kind.Area, 2_589_988.110336, ["mi2", "mi²", "sqmi"]),

        (Kind.Volume, 1e-6, ["ml", "mL", "milliliter", "millilitre", "cm3", "cm³", "cc"]),
        (Kind.Volume, 1e-5, ["cl", "cL", "centiliter", "centilitre"]),
        (Kind.Volume, 1e-4, ["dl", "dL", "deciliter", "decilitre"]),
        (Kind.Volume, 0.001, ["l", "L", "liter", "litre"]),
        (Kind.Volume, 1, ["m3", "m³"]),
        (Kind.Volume, 4.92892159375e-6, ["tsp", "teaspoon"]),
        (Kind.Volume, 1.478676478125e-5, ["tbsp", "tablespoon"]),
        (Kind.Volume, 2.95735295625e-5, ["floz", "fl oz", "fluid ounce"]),
        (Kind.Volume, 2.365882365e-4, ["cup"]),
        (Kind.Volume, 4.73176473e-4, ["pt", "pint"]),
        (Kind.Volume, 9.46352946e-4, ["qt", "quart"]),
        (Kind.Volume, 3.785411784e-3, ["gal", "gallon"]),
        (Kind.Volume, 1.6387064e-5, ["in3", "in³"]),
        (Kind.Volume, 0.028316846592, ["ft3", "ft³"]),

        (Kind.Mass, 1e-6, ["mg", "milligram"]),
        (Kind.Mass, 0.001, ["g", "gram", "gramme"]),
        (Kind.Mass, 1, ["kg", "kilogram", "kilo"]),
        (Kind.Mass, 1000, ["t", "tonne", "metric ton"]),
        (Kind.Mass, 0.028349523125, ["oz", "ounce"]),
        (Kind.Mass, 0.45359237, ["lb", "lbs", "pound"]),
        (Kind.Mass, 6.35029318, ["st", "stone"]),
        (Kind.Mass, 0.0002, ["ct", "carat"]),

        (Kind.Time, 1e-9, ["ns", "nanosecond"]),
        (Kind.Time, 1e-6, ["µs", "us", "microsecond"]),
        (Kind.Time, 0.001, ["ms", "millisecond"]),
        (Kind.Time, 1, ["s", "sec", "second"]),
        (Kind.Time, 60, ["min", "minute"]),
        (Kind.Time, 3600, ["h", "hr", "hour"]),
        (Kind.Time, 86400, ["d", "day"]),
        (Kind.Time, 604_800, ["wk", "week"]),
        (Kind.Time, 2_629_746, ["mo", "month"]),
        (Kind.Time, 31_556_952, ["yr", "year"]),

        (Kind.Speed, 1, ["m/s", "mps"]),
        (Kind.Speed, 1 / 3.6, ["km/h", "kmh", "kph"]),
        (Kind.Speed, 0.44704, ["mph", "mi/h"]),
        (Kind.Speed, 1852.0 / 3600, ["kn", "kt", "knot"]),
        (Kind.Speed, 0.3048, ["ft/s", "fps"]),

        (Kind.Data, 1.0 / 8, ["b", "bit"]),
        (Kind.Data, 1, ["B", "byte"]),
        (Kind.Data, 1e3, ["kB", "KB", "kilobyte"]),
        (Kind.Data, 1e6, ["MB", "megabyte"]),
        (Kind.Data, 1e9, ["GB", "gigabyte"]),
        (Kind.Data, 1e12, ["TB", "terabyte"]),
        (Kind.Data, 1e15, ["PB", "petabyte"]),
        (Kind.Data, 1024, ["KiB", "kibibyte"]),
        (Kind.Data, 1_048_576, ["MiB", "mebibyte"]),
        (Kind.Data, 1_073_741_824, ["GiB", "gibibyte"]),
        (Kind.Data, 1_099_511_627_776, ["TiB", "tebibyte"]),
        (Kind.Data, 1e3 / 8, ["Kb", "kbit", "kilobit"]),
        (Kind.Data, 1e6 / 8, ["Mb", "Mbit", "megabit"]),
        (Kind.Data, 1e9 / 8, ["Gb", "Gbit", "gigabit"]),
        (Kind.Data, 1e12 / 8, ["Tb", "Tbit", "terabit"]),

        (Kind.Energy, 1, ["J", "joule"]),
        (Kind.Energy, 1000, ["kJ", "kilojoule"]),
        (Kind.Energy, 4.184, ["cal", "calorie"]),
        (Kind.Energy, 4184, ["kcal", "Cal", "kilocalorie"]),
        (Kind.Energy, 3600, ["Wh", "watt hour"]),
        (Kind.Energy, 3.6e6, ["kWh", "kilowatt hour"]),
        (Kind.Energy, 1055.05585262, ["BTU", "btu"]),

        (Kind.Pressure, 1, ["Pa", "pascal"]),
        (Kind.Pressure, 100, ["hPa", "mbar", "millibar"]),
        (Kind.Pressure, 1000, ["kPa", "kilopascal"]),
        (Kind.Pressure, 1e5, ["bar"]),
        (Kind.Pressure, 101_325, ["atm", "atmosphere"]),
        (Kind.Pressure, 6894.757293168, ["psi"]),
        (Kind.Pressure, 133.322387415, ["mmHg", "torr"]),

        (Kind.Angle, Math.PI / 180, ["deg", "degree", "°"]),
        (Kind.Angle, 1, ["rad", "radian"]),
        (Kind.Angle, Math.PI / 200, ["grad", "gon"]),
        (Kind.Angle, 2 * Math.PI, ["turn", "rev", "revolution"]),
    ];

    private static readonly (double, double, string[])[] Temperatures =
    [
        (1, 273.15, ["C", "°C", "celsius"]),
        (5.0 / 9, 459.67 * 5 / 9, ["F", "°F", "fahrenheit"]),
        (1, 0, ["K", "kelvin"]),
    ];

    /// <summary>Insertion order kept, so <see cref="Lowercased"/> is deterministic.</summary>
    private static readonly List<(string Name, UnitDef Unit)> UnitOrder = [];

    internal static readonly Dictionary<string, UnitDef> Units = BuildUnits();

    private static Dictionary<string, UnitDef> BuildUnits()
    {
        var units = new Dictionary<string, UnitDef>();
        void Put(string name, UnitDef unit)
        {
            if (units.ContainsKey(name)) return;
            units[name] = unit;
            UnitOrder.Add((name, unit));
        }
        void Add(UnitDef unit, string[] names)
        {
            foreach (var name in names)
            {
                Put(name, unit);
                // Long names (not symbols) also take a plural: miles, inches, light years.
                if (SwiftText.Count(name) > 3 && SwiftText.Characters(name).All(c => SwiftText.IsLetter(c) || c == " "))
                {
                    var plural = name.EndsWith("ch", StringComparison.Ordinal) ? name + "es" : name + "s";
                    Put(plural, unit);
                }
            }
        }
        foreach (var (kind, factor, names) in Table) Add(new UnitDef(kind, factor), names);
        foreach (var (factor, offset, names) in Temperatures)
        {
            Add(new UnitDef(Kind.Temperature, factor, offset), names);
        }
        return units;
    }

    /// <summary>
    /// For any-case lookup; where two units differ only in case (<c>MB</c>, <c>Mb</c>), the one
    /// listed first wins, so <c>mb</c> means megabytes.
    /// </summary>
    internal static readonly Dictionary<string, UnitDef> Lowercased = BuildLowercased();

    private static Dictionary<string, UnitDef> BuildLowercased()
    {
        var lowercased = new Dictionary<string, UnitDef>();
        var order = Table.SelectMany(t => t.Item3).Concat(Temperatures.SelectMany(t => t.Item3));
        foreach (var name in order)
        {
            var key = SwiftText.Lower(name);
            if (!lowercased.ContainsKey(key)) lowercased[key] = Units[name];
        }
        foreach (var (name, unit) in UnitOrder)
        {
            lowercased.TryAdd(SwiftText.Lower(name), unit);
        }
        return lowercased;
    }
}
