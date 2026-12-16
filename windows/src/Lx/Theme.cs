using System.Windows.Media;
using Microsoft.Win32;

namespace Lx;

/// <summary>
/// The Mac's semantic colours (<c>NSColor.labelColor</c> and friends) for the system's light or dark
/// app theme, which it reads from the registry. <see cref="Reload"/> after the theme changes, then
/// <see cref="Changed"/> tells the panel and toast to repaint.
/// </summary>
internal static class Theme
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Apps use the dark theme: <c>AppsUseLightTheme</c> is 0.</summary>
    public static bool IsDark { get; private set; }

    /// <summary>The taskbar and tray are dark: <c>SystemUsesLightTheme</c> is 0.</summary>
    public static bool TrayIsDark { get; private set; }

    /// <summary>After <see cref="Reload"/> found a different theme.</summary>
    public static event System.Action? Changed;

    public static Brush Label { get; private set; } = Brushes.Black;
    public static Brush SecondaryLabel { get; private set; } = Brushes.Gray;
    public static Brush TertiaryLabel { get; private set; } = Brushes.Gray;
    public static Brush Placeholder { get; private set; } = Brushes.Gray;
    public static Brush Separator { get; private set; } = Brushes.LightGray;
    public static Brush Link { get; private set; } = Brushes.Blue;
    public static Brush Orange { get; private set; } = Brushes.Orange;
    /// <summary>The quiet fill behind the selected row: the label colour at 10%.</summary>
    public static Brush Selection { get; private set; } = Brushes.LightGray;
    /// <summary>The overlay scroller's knob.</summary>
    public static Brush Scroller { get; private set; } = Brushes.Gray;
    /// <summary>The panel's and toast's background where there is no acrylic (Windows 10), standing in for the menu material.</summary>
    public static Brush Background { get; private set; } = Brushes.White;
    /// <summary>The ⌘K menu's background, standing in for the popover material.</summary>
    public static Brush Popover { get; private set; } = Brushes.White;
    public static Color LabelColor { get; private set; } = Colors.Black;

    static Theme()
    {
        Load();
    }

    /// <summary>Reads the theme again; raises <see cref="Changed"/> when it differs.</summary>
    public static void Reload()
    {
        var (dark, tray) = (IsDark, TrayIsDark);
        Load();
        if (dark != IsDark || tray != TrayIsDark) Changed?.Invoke();
    }

    private static void Load()
    {
        IsDark = ReadDword("AppsUseLightTheme", 1) == 0;
        TrayIsDark = ReadDword("SystemUsesLightTheme", 0) == 0;
        // macOS's values: label 85%, secondary 50 (55 dark), tertiary 26 (25 dark), separator 10.
        var ink = IsDark ? Colors.White : Colors.Black;
        LabelColor = WithAlpha(ink, 0.85);
        Label = Solid(LabelColor);
        SecondaryLabel = Solid(WithAlpha(ink, IsDark ? 0.55 : 0.5));
        TertiaryLabel = Solid(WithAlpha(ink, IsDark ? 0.25 : 0.26));
        Placeholder = Solid(WithAlpha(ink, 0.25));
        Separator = Solid(WithAlpha(ink, 0.1));
        Selection = Solid(WithAlpha(ink, 0.1));
        Scroller = Solid(WithAlpha(ink, 0.45));
        // NSColor.linkColor and .systemOrange.
        Link = Solid(IsDark ? Color.FromRgb(0x41, 0x9C, 0xFF) : Color.FromRgb(0x00, 0x68, 0xDA));
        Orange = Solid(IsDark ? Color.FromRgb(0xFF, 0x9F, 0x0A) : Color.FromRgb(0xFF, 0x95, 0x00));
        Background = Solid(IsDark ? Color.FromArgb(0xF5, 0x2C, 0x2C, 0x2C) : Color.FromArgb(0xF5, 0xF0, 0xF0, 0xF0));
        Popover = Solid(IsDark ? Color.FromArgb(0xF0, 0x38, 0x38, 0x38) : Color.FromArgb(0xF0, 0xFA, 0xFA, 0xFA));
    }

    private static int ReadDword(string name, int fallback)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Personalize);
            return key?.GetValue(name) is int value ? value : fallback;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return fallback;
        }
    }

    private static Color WithAlpha(Color color, double alpha) =>
        Color.FromArgb((byte)Math.Round(alpha * 255), color.R, color.G, color.B);

    private static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
