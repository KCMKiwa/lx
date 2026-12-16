using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Lx.Core;
using Frame = Lx.Core.Frame;

namespace Lx;

/// <summary>
/// A one-line message at the bottom of the screen under the pointer that fades out on its own.
/// It never takes focus or clicks, so it can confirm work done without the panel.
/// </summary>
/// <remarks>
/// A layered window, so it can fade: Windows' acrylic needs a window that is not layered, so the
/// toast has the solid, slightly translucent background of the panel's Windows 10 look. The
/// window reaches <see cref="ShadowMargin"/> past the toast so its shadow is not cut off.
/// </remarks>
internal sealed class Toast
{
    private const double Shown = 1.4, Fade = 0.25, ShadowMargin = 16;

    private readonly Window window;
    private readonly Border background;
    private readonly Canvas content = new();
    private readonly TextBlock label;
    private readonly IntPtr hwnd;
    /// <summary>Counts toasts, so only the latest fades out.</summary>
    private int count;

    public Toast()
    {
        label = Panel.Font.Label(Theme.Label);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        content.Children.Add(label);
        background = new Border
        {
            CornerRadius = new CornerRadius(PanelGeometry.ToastCornerRadius),
            Margin = new Thickness(ShadowMargin),
            Child = content,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black, Opacity = 0.3, BlurRadius = 14, ShadowDepth = 3, Direction = 270,
            },
        };
        window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Focusable = false,
            IsHitTestVisible = false,
            Title = "lx",
            Content = background,
        };
        hwnd = new WindowInteropHelper(window).EnsureHandle();
        Win32.SetExtendedStyle(hwnd,
            Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TOPMOST,
            remove: Win32.WS_EX_APPWINDOW);
    }

    public void Show(string text)
    {
        count++;
        var toast = count;
        label.Text = text;
        label.Foreground = Theme.Label;
        background.Background = Theme.Background;

        // An NSTextField label sized to fit: the text plus its inset on each side.
        var labelWidth = Panel.Font.Width(text) + 2 * PanelGeometry.LabelInset;
        var (work, scale) = Win32.ScreenUnderPointer();
        var area = new Frame(work.Left / scale, work.Top / scale, (work.Right - work.Left) / scale,
            (work.Bottom - work.Top) / scale);
        var (frame, labelFrame) = PanelGeometry.Toast(area, labelWidth, Panel.Font.LineHeight);
        Canvas.SetLeft(label, labelFrame.X + PanelGeometry.LabelInset);
        Canvas.SetTop(label, labelFrame.Y);
        label.Width = Math.Max(0, labelFrame.Width - 2 * PanelGeometry.LabelInset);
        label.Height = labelFrame.Height;
        background.Width = frame.Width;
        background.Height = frame.Height;

        window.BeginAnimation(UIElement.OpacityProperty, null);
        window.Opacity = 1;
        // Placed before it shows, so it never flashes where it last was. Twice: the first move may
        // bring the window to a screen of another scale, which resizes it.
        for (int pass = 0; pass < 2; pass++)
        {
            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST,
                (int)Math.Round((frame.X - ShadowMargin) * scale), (int)Math.Round((frame.Y - ShadowMargin) * scale),
                (int)Math.Round((frame.Width + 2 * ShadowMargin) * scale),
                (int)Math.Round((frame.Height + 2 * ShadowMargin) * scale), Win32.SWP_NOACTIVATE);
        }
        if (!window.IsVisible) window.Show();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Shown) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (count != toast) return;
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(Fade));
            fade.Completed += (_, _) =>
            {
                if (count == toast) window.Hide();
            };
            window.BeginAnimation(UIElement.OpacityProperty, fade);
        };
        timer.Start();
    }
}
