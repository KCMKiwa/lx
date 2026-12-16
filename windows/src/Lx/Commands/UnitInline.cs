using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary><c>5 km to mi</c> (or <c>in</c>, <c>as</c>) in the launcher shows the converted amount; Enter copies it.</summary>
public sealed class UnitInline : Inline
{
    private readonly Lazy<ImageSource> icon = new(() => Icon.Symbol("ruler"));

    public InlineResult? Match(string query)
    {
        if (UnitConverter.Convert(query) is not { } conversion) return null;
        var result = Calculator.Format(conversion.Value);
        return new InlineResult(
            new PanelRow($"= {result} {conversion.Unit}", hint: "copy", icon: icon.Value), new Action.Copy(result));
    }
}
