using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace Lx;

/// <summary>
/// An icon in the notification area, the Windows stand-in for an <c>NSStatusItem</c> in the
/// Mac's menu bar: lx has no window or taskbar button, and shows one only while something runs,
/// like a timer or keep awake. Clicking it, with either button, opens its menu, which is built
/// afresh each time like an <c>NSMenuDelegate</c>'s <c>menuNeedsUpdate</c>.
/// </summary>
/// <remarks>
/// The notification area shows no text beside an icon, so <see cref="Title"/> (the countdown the
/// Mac shows in the menu bar) is the icon's tooltip, and a few characters of it, like a timer's
/// <c>12m</c>, can take the glyph's place in the icon (<see cref="Badge"/>). Create, change and
/// dispose it on the UI thread.
/// </remarks>
internal sealed class StatusItem : IDisposable
{
    private readonly Forms.NotifyIcon icon = new();
    private readonly Forms.ContextMenuStrip menu = new();
    private readonly string symbol;
    private System.Drawing.Icon? image;
    private string? badge;

    /// <summary>
    /// Shows an icon drawing <paramref name="symbol"/>, the SF Symbol name the Mac uses (see
    /// <see cref="Icon.Symbol"/>), with <paramref name="title"/> as its tooltip.
    /// </summary>
    public StatusItem(string symbol, string title)
    {
        this.symbol = symbol;
        menu.ShowImageMargin = false;
        menu.Opening += (_, e) =>
        {
            menu.Items.Clear();
            foreach (var (text, run) in Menu())
            {
                menu.Items.Add(text, null, (_, _) => run());
            }
            e.Cancel = menu.Items.Count == 0;
        };
        icon.ContextMenuStrip = menu;
        icon.MouseUp += (_, e) =>
        {
            // The right button opens the menu by itself; the left one does on the Mac.
            if (e.Button == Forms.MouseButtons.Left) ShowContextMenu?.Invoke(icon, null);
        };
        Title = title;
        Draw();
        Theme.Changed += Draw;
        icon.Visible = true;
    }

    /// <summary>The tooltip: what the Mac shows as the item's title, like a timer's time left.</summary>
    public string Title
    {
        get => icon.Text;
        // NotifyIcon refuses tooltips of 128 characters or more.
        set => icon.Text = value.Length > 127 ? value[..126] + "…" : value;
    }

    /// <summary>
    /// Text drawn in the icon instead of the glyph, like a timer's <c>12m</c>; three characters fit.
    /// Null shows the glyph.
    /// </summary>
    public string? Badge
    {
        get => badge;
        set
        {
            if (value == badge) return;
            badge = value;
            Draw();
        }
    }

    /// <summary>The menu's entries, asked for each time it opens: a title and what choosing it does.</summary>
    public Func<IReadOnlyList<(string Title, System.Action Run)>> Menu { get; set; } = () => [];

    /// <summary>Removes the icon.</summary>
    public void Dispose()
    {
        Theme.Changed -= Draw;
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
        image?.Dispose();
    }

    /// <summary>NotifyIcon opens its menu on a left click only through this private method.</summary>
    private static readonly MethodInfo? ShowContextMenu =
        typeof(Forms.NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>The glyph, white on a dark taskbar and black on a light one, as a menu bar template image.</summary>
    private void Draw()
    {
        var size = Math.Max(16, Forms.SystemInformation.SmallIconSize.Width);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var shape = badge != null
                ? Icon.Text(badge, size, new Rect(0, 0, size, size))
                : Icon.Glyph(symbol, size, new Rect(0, 0, size, size));
            if (shape != null) context.DrawGeometry(Theme.TrayIsDark ? Brushes.White : Brushes.Black, null, shape);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        using var picture = new System.Drawing.Bitmap(stream);
        var handle = picture.GetHicon();
        try
        {
            using var borrowed = System.Drawing.Icon.FromHandle(handle);
            var previous = image;
            image = (System.Drawing.Icon)borrowed.Clone();
            icon.Icon = image;
            previous?.Dispose();
        }
        finally
        {
            Win32.DestroyIcon(handle);
        }
    }
}
