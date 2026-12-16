using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Lx.Core;

/// <summary>
/// <c>keep awake</c> on Windows, which has no <c>pmset disablesleep</c>: lx keeps the system from
/// sleeping while it runs and sets the lid-close action of the power plan to "do nothing" with
/// <c>powercfg</c>, remembering the plan's own values to put back. <see cref="SleepSetting"/> is the
/// Mac's half.
/// </summary>
public static partial class LidSetting
{
    /// <summary>The <c>powercfg</c> arguments reading the lid-close action of <paramref name="scheme"/>.</summary>
    public static string[] QueryArguments(string scheme) => ["/query", scheme, "SUB_BUTTONS", "LIDACTION"];

    /// <summary>The <c>powercfg</c> runs setting the lid-close action of <paramref name="scheme"/>, then applying it.</summary>
    public static string[][] SetArguments(string scheme, uint ac, uint dc) =>
    [
        ["/setacvalueindex", scheme, "SUB_BUTTONS", "LIDACTION", ac.ToString(System.Globalization.CultureInfo.InvariantCulture)],
        ["/setdcvalueindex", scheme, "SUB_BUTTONS", "LIDACTION", dc.ToString(System.Globalization.CultureInfo.InvariantCulture)],
        ["/setactive", "SCHEME_CURRENT"],
    ];

    /// <summary>
    /// The plugged-in and on-battery indexes from <c>powercfg /query … LIDACTION</c>: the last two
    /// lines ending in a hex value, whatever language labels them. Null when there are not two.
    /// </summary>
    public static (uint AC, uint DC)? Parse(string output)
    {
        var values = new List<uint>();
        foreach (var line in SwiftText.SplitNewlineSet(output))
        {
            var match = HexValue().Match(line);
            if (match.Success) values.Add(Convert.ToUInt32(match.Groups[1].Value, 16));
        }
        return values.Count < 2 ? null : (values[^2], values[^1]);
    }

    /// <summary>The GUID of the active power plan in <c>powercfg /getactivescheme</c>'s output.</summary>
    public static string? Scheme(string output)
    {
        var match = Guid().Match(output);
        return match.Success ? match.Value.ToLowerInvariant() : null;
    }

    [GeneratedRegex(@":\s*0x([0-9a-fA-F]{1,8})\s*$")]
    private static partial Regex HexValue();

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex Guid();
}

/// <summary>
/// Keep awake's state on Windows, kept in <c>keep-awake.json</c> so it outlasts lx as the Mac's
/// <c>pmset</c> flag does: whether it is on, and the power plan's lid-close action to put back.
/// </summary>
public sealed record KeepAwakeState(bool On, string Scheme = "", uint AC = 1, uint DC = 1)
{
    public static readonly KeepAwakeState Off = new(false);

    public string Encode() =>
        new JsonObject { ["on"] = On, ["scheme"] = Scheme, ["ac"] = AC, ["dc"] = DC }.ToJsonString();

    /// <summary>The state in <paramref name="json"/>; <see cref="Off"/> when it cannot be read.</summary>
    public static KeepAwakeState Decode(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject item) return Off;
            return new KeepAwakeState(
                item["on"]?.GetValue<bool>() ?? false, item["scheme"]?.GetValue<string>() ?? "",
                item["ac"]?.GetValue<uint>() ?? 1, item["dc"]?.GetValue<uint>() ?? 1);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return Off;
        }
    }
}
