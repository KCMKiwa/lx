using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Lx;

/// <summary>Command icons, so they all share one size and style.</summary>
public static class Icon
{
    public static readonly Size Size = new(32, 32);

    private static readonly Dictionary<string, ImageSource> Symbols = [];

    /// <summary>The icon of the app or file at <paramref name="path"/>, e.g. Calculator for the calculator.</summary>
    public static ImageSource? App(string path) => Workspace.Icon(path);

    /// <summary>
    /// A glyph on a tile drawn to match the Mac's Clear (dark) icon style: dark glass, light rim,
    /// grey glyph. <paramref name="symbol"/> is the SF Symbol name the Mac draws; Windows draws the
    /// closest Segoe icon font glyph.
    /// </summary>
    public static ImageSource Symbol(string symbol)
    {
        if (Symbols.TryGetValue(symbol, out var cached)) return cached;
        var image = Draw(symbol);
        Symbols[symbol] = image;
        return image;
    }

    /// <summary>The glyph standing in for each SF Symbol lx uses: an icon font code point, or text in Segoe UI.</summary>
    private static readonly Dictionary<string, (bool IconFont, string Glyph)> Glyphs = new()
    {
        ["ruler"] = (true, ""),
        ["dollarsign.arrow.circlepath"] = (false, "$"),
        ["link"] = (true, ""),
        ["terminal"] = (true, ""),
        ["globe"] = (true, ""),
        ["doc.badge.plus"] = (true, ""),
        ["power"] = (true, ""),
        ["gearshape"] = (true, ""),
        ["character.book.closed"] = (true, ""),
        ["doc.text.magnifyingglass"] = (true, ""),
        ["sparkles"] = (false, "✦"),
        ["doc.on.clipboard"] = (true, ""),
        ["face.smiling"] = (true, ""),
        ["xmark.octagon"] = (true, ""),
        ["translate"] = (true, ""),
        ["timer"] = (true, ""),
        ["cup.and.heat.waves"] = (false, "☕"),
        ["text.viewfinder"] = (true, ""),
        ["calculator"] = (true, ""),
    };

    /// <summary>Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on Windows 10.</summary>
    private static readonly Lazy<FontFamily> IconFont = new(() =>
        new FontFamily(Fonts.SystemFontFamilies.Any(f => f.Source == "Segoe Fluent Icons")
            ? "Segoe Fluent Icons" : "Segoe MDL2 Assets"));

    private static ImageSource Draw(string symbol)
    {
        var rect = new Rect(Size);
        var tile = Rect.Inflate(rect, -3.2, -3.2);
        var radius = tile.Width * 0.225;
        var shape = new RectangleGeometry(tile, radius, radius);
        var group = new DrawingGroup();

        // The tile's soft shadow, a little below it.
        var shadow = new RectangleGeometry(new Rect(tile.X - 0.4, tile.Y - 0.1, tile.Width + 0.8, tile.Height + 0.8), radius + 0.4, radius + 0.4);
        group.Children.Add(new GeometryDrawing(Brush(Color.FromArgb(77, 0, 0, 0)), null, shadow));
        group.Children.Add(new GeometryDrawing(Brush(Gray(0.17)), null, shape));
        var gradient = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Gray(0.24), 0), new GradientStop(Gray(0.17), 0.12),
                new GradientStop(Gray(0.16), 0.85), new GradientStop(Gray(0.24), 1),
            },
        };
        gradient.Freeze();
        group.Children.Add(new GeometryDrawing(gradient, null, shape));
        // A 1 pt rim clipped to the tile: only its inner half shows.
        var rim = new Pen(Brush(Color.FromArgb(56, 255, 255, 255)), 0.5);
        rim.Freeze();
        var inner = Rect.Inflate(tile, -0.25, -0.25);
        group.Children.Add(new GeometryDrawing(null, rim, new RectangleGeometry(inner, radius - 0.25, radius - 0.25)));

        if (Glyph(symbol, tile.Width * 0.52, tile) is { } geometry)
        {
            group.Children.Add(new GeometryDrawing(Brush(Gray(0.9)), null, geometry));
        }
        // The image keeps the tile's full 32 × 32 box, transparent around it.
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(rect)));
        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    /// <summary>
    /// The glyph standing in for <paramref name="symbol"/> at font size <paramref name="size"/>,
    /// centred in <paramref name="box"/>; null when the font has nothing to draw. The tray icon
    /// draws it alone, as the menu bar draws the bare SF Symbol.
    /// </summary>
    internal static Geometry? Glyph(string symbol, double size, Rect box)
    {
        var (iconFont, glyph) = Glyphs.TryGetValue(symbol, out var known) ? known : (false, "?");
        var typeface = iconFont
            ? new Typeface(IconFont.Value, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal)
            : new Typeface(new FontFamily("Segoe UI Symbol, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var text = new FormattedText(
            glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, Brushes.White, 1.0);
        var geometry = text.BuildGeometry(new Point(0, 0));
        var bounds = geometry.Bounds;
        if (bounds.IsEmpty) return null;
        geometry.Transform = new TranslateTransform(
            box.X + (box.Width - bounds.Width) / 2 - bounds.X, box.Y + (box.Height - bounds.Height) / 2 - bounds.Y);
        return geometry;
    }

    /// <summary>
    /// <paramref name="text"/> in bold Segoe UI, as large as fits <paramref name="box"/> across and
    /// at most <paramref name="size"/> × 0.6 high, centred in it; null when there is nothing to draw.
    /// The tray icon of a timer draws its time left this way.
    /// </summary>
    internal static Geometry? Text(string text, double size, Rect box)
    {
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Condensed);
        var formatted = new FormattedText(
            text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size * 0.6, Brushes.White, 1.0);
        var geometry = formatted.BuildGeometry(new Point(0, 0));
        var bounds = geometry.Bounds;
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return null;
        var scale = Math.Min(1, box.Width / bounds.Width);
        var group = new TransformGroup();
        group.Children.Add(new TranslateTransform(-bounds.X - bounds.Width / 2, -bounds.Y - bounds.Height / 2));
        group.Children.Add(new ScaleTransform(scale, scale));
        group.Children.Add(new TranslateTransform(box.X + box.Width / 2, box.Y + box.Height / 2));
        geometry.Transform = group;
        return geometry;
    }

    private static Color Gray(double white)
    {
        var v = (byte)Math.Round(white * 255);
        return Color.FromRgb(v, v, v);
    }

    private static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
