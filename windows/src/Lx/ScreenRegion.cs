using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace Lx;

/// <summary>
/// Picks a part of the screen, as <c>screencapture -i</c> does on the Mac: every screen dims, a
/// drag selects a region on one of them, Space switches to picking the window under the pointer
/// (a click takes it, Space again goes back), Esc cancels. Rectangles are in physical pixels of
/// the virtual screen, lx being per-monitor DPI aware.
/// </summary>
internal sealed class ScreenRegion
{
    private readonly List<Overlay> overlays = [];
    private readonly TaskCompletionSource<Win32.RECT?> picked = new();
    /// <summary>Space was pressed: a click takes the highlighted window.</summary>
    private bool windowMode;
    /// <summary>Where the drag started, and the screen it is held to.</summary>
    private Win32.POINT? start;
    private Win32.RECT startScreen;
    /// <summary>What shows undimmed: the region dragged so far, or the window under the pointer.</summary>
    private Win32.RECT? selection;

    private ScreenRegion()
    {
    }

    /// <summary>The region picked, or null when cancelled. Call on the UI thread.</summary>
    public static Task<Win32.RECT?> Pick()
    {
        var picker = new ScreenRegion();
        picker.Show();
        return picker.picked.Task;
    }

    private void Show()
    {
        foreach (var screen in Forms.Screen.AllScreens)
        {
            var bounds = screen.Bounds;
            overlays.Add(new Overlay(this, new Win32.RECT
            {
                Left = bounds.Left, Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Bottom,
            }));
        }
        if (overlays.Count == 0)
        {
            picked.TrySetResult(null);
            return;
        }
        foreach (var overlay in overlays) overlay.Present();
        // The keys go to the screen under the pointer.
        Win32.GetCursorPos(out var pointer);
        (overlays.FirstOrDefault(o => Contains(o.Bounds, pointer)) ?? overlays[0]).TakeFocus();
    }

    private static bool Contains(Win32.RECT rect, Win32.POINT point) =>
        point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top && point.Y < rect.Bottom;

    private void Pressed(Overlay overlay)
    {
        Win32.GetCursorPos(out var pointer);
        if (windowMode)
        {
            Finish(WindowAt(pointer));
            return;
        }
        start = pointer;
        startScreen = overlay.Bounds;
        selection = null;
        Redraw();
    }

    private void Moved()
    {
        Win32.GetCursorPos(out var pointer);
        if (windowMode)
        {
            selection = WindowAt(pointer);
        }
        else if (start is { } from)
        {
            // Held to the screen it started on, as the Mac's selection is.
            var x = Math.Clamp(pointer.X, startScreen.Left, startScreen.Right);
            var y = Math.Clamp(pointer.Y, startScreen.Top, startScreen.Bottom);
            selection = new Win32.RECT
            {
                Left = Math.Min(from.X, x), Top = Math.Min(from.Y, y), Right = Math.Max(from.X, x), Bottom = Math.Max(from.Y, y),
            };
        }
        Redraw();
    }

    private void Released()
    {
        if (windowMode || start == null) return;
        Moved();
        start = null;
        // A click without a drag selects nothing, and ends like Esc.
        Finish(selection is { } region && region.Right - region.Left >= 2 && region.Bottom - region.Top >= 2 ? region : null);
    }

    private void Key(Key key)
    {
        if (key == System.Windows.Input.Key.Escape)
        {
            Finish(null);
        }
        else if (key == System.Windows.Input.Key.Space && start == null)
        {
            windowMode = !windowMode;
            foreach (var overlay in overlays) overlay.Cursor = windowMode ? Cursors.Hand : Cursors.Cross;
            selection = null;
            Moved();
        }
    }

    private void Finish(Win32.RECT? region)
    {
        if (picked.Task.IsCompleted) return;
        foreach (var overlay in overlays) overlay.Close();
        overlays.Clear();
        _ = Settle(region);
    }

    /// <summary>Hands over the region once the dimmed screens are off the glass, so the capture misses them.</summary>
    private async Task Settle(Win32.RECT? region)
    {
        if (region != null)
        {
            try
            {
                Win32.DwmFlush();
            }
            catch (DllNotFoundException)
            {
            }
            await Task.Delay(100);
        }
        picked.TrySetResult(region);
    }

    /// <summary>
    /// The frame of the frontmost window under <paramref name="point"/>, not counting the overlays
    /// and the desktop.
    /// </summary>
    private Win32.RECT? WindowAt(Win32.POINT point)
    {
        var own = overlays.Select(o => o.Handle).ToHashSet();
        Win32.RECT? found = null;
        Win32.EnumWindowsProc callback = (hwnd, _) =>
        {
            if (own.Contains(hwnd) || !Win32.IsWindowVisible(hwnd) || Win32.IsIconic(hwnd) || Win32.IsCloaked(hwnd)) return true;
            // Click-through windows, like game and recording overlays, are not under the pointer.
            if ((Win32.ExtendedStyle(hwnd) & Win32.WS_EX_TRANSPARENT) != 0) return true;
            if (Win32.ClassName(hwnd) is "Progman" or "WorkerW") return true;
            var frame = Win32.FrameBounds(hwnd);
            if (frame.Right <= frame.Left || frame.Bottom <= frame.Top || !Contains(frame, point)) return true;
            found = frame;
            return false;
        };
        Win32.EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return found;
    }

    private void Redraw()
    {
        foreach (var overlay in overlays) overlay.Shade.InvalidateVisual();
    }

    /// <summary>One screen's dimmed cover.</summary>
    private sealed class Overlay : Window
    {
        private readonly ScreenRegion picker;

        public Overlay(ScreenRegion picker, Win32.RECT bounds)
        {
            this.picker = picker;
            Bounds = bounds;
            Shade = new ShadeView(picker, this);
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            // Nearly clear rather than clear, so the whole screen takes the pointer.
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Title = "lx";
            Cursor = Cursors.Cross;
            Content = Shade;
            Handle = new WindowInteropHelper(this).EnsureHandle();
            Win32.SetExtendedStyle(Handle, Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TOPMOST, remove: Win32.WS_EX_APPWINDOW);
            // No fade on closing, which the capture would catch.
            Win32.SetAttribute(Handle, Win32.DWMWA_TRANSITIONS_FORCEDISABLED, 1);
            MouseLeftButtonDown += (_, e) =>
            {
                CaptureMouse();
                picker.Pressed(this);
                e.Handled = true;
            };
            MouseMove += (_, _) => picker.Moved();
            MouseLeftButtonUp += (_, e) =>
            {
                ReleaseMouseCapture();
                picker.Released();
                e.Handled = true;
            };
            PreviewKeyDown += (_, e) =>
            {
                picker.Key(e.Key);
                e.Handled = true;
            };
        }

        public Win32.RECT Bounds { get; }
        public IntPtr Handle { get; }
        public ShadeView Shade { get; }

        public void Present()
        {
            // Placed before and after it shows, as the panel is: a move may bring it to a screen of
            // another scale, which resizes it.
            Place();
            Show();
            Place();
        }

        private void Place()
        {
            for (int pass = 0; pass < 2; pass++)
            {
                Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, Bounds.Left, Bounds.Top, Bounds.Right - Bounds.Left,
                    Bounds.Bottom - Bounds.Top, Win32.SWP_NOACTIVATE);
            }
        }

        public void TakeFocus()
        {
            Activate();
            Win32.SetForegroundWindow(Handle);
            Focus();
            Keyboard.Focus(this);
        }
    }

    /// <summary>Dims the screen but for the selection, which gets a thin light outline.</summary>
    private sealed class ShadeView : FrameworkElement
    {
        private static readonly Brush Dim = Frozen(new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)));
        private static readonly Pen Outline = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)), 1));
        private readonly ScreenRegion picker;
        private readonly Overlay overlay;

        public ShadeView(ScreenRegion picker, Overlay overlay)
        {
            this.picker = picker;
            this.overlay = overlay;
        }

        protected override void OnRender(DrawingContext context)
        {
            var all = new Rect(0, 0, ActualWidth, ActualHeight);
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            if (picker.selection is not { } region)
            {
                context.DrawRectangle(Dim, null, all);
                return;
            }
            // The selection in this screen's own units.
            var bounds = overlay.Bounds;
            var hole = new Rect(
                (region.Left - bounds.Left) / scale, (region.Top - bounds.Top) / scale,
                (region.Right - region.Left) / scale, (region.Bottom - region.Top) / scale);
            var shade = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(hole));
            context.DrawGeometry(Dim, null, shade);
            var visible = Rect.Intersect(all, hole);
            if (!visible.IsEmpty) context.DrawRectangle(null, Outline, Rect.Inflate(hole, -0.5, -0.5));
        }

        private static T Frozen<T>(T freezable) where T : Freezable
        {
            freezable.Freeze();
            return freezable;
        }
    }
}
