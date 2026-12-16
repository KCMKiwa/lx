using System.Windows.Media;
using Lx.Core;

namespace Lx;

/// <summary><c>2+3*4</c> (or <c>=pi</c>) in the launcher shows the result first; Enter copies it.</summary>
public sealed class CalculatorInline : Inline
{
    /// <summary>Windows' Calculator, as the Mac shows Calculator.app's icon.</summary>
    private static readonly string CalculatorPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "calc.exe");

    private readonly Lazy<ImageSource?> icon = new(() =>
        (File.Exists(CalculatorPath) ? Icon.App(CalculatorPath) : null) ?? Icon.Symbol("calculator"));

    public InlineResult? Match(string query)
    {
        if (Calculator.Evaluate(query) is not { } value) return null;
        var result = Calculator.Format(value);
        return new InlineResult(new PanelRow($"= {result}", hint: "copy", icon: icon.Value), new Action.Copy(result));
    }
}
