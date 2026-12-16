using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Lx.Core;
using Frame = Lx.Core.Frame;

namespace Lx;

/// <summary>
/// A monospace font at a size, with what the panel measures: <c>NSFont</c> on the Mac. Iosevka Term,
/// or Consolas at 90% when it is not installed, as <c>Panel.mono</c> falls back to the system's.
/// </summary>
public sealed class PanelFont
{
    public PanelFont(FontFamily family, double size)
    {
        Family = family;
        Size = size;
        Regular = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        Bold = new Typeface(family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        LineHeight = Measure("Ag", Regular).Height;
    }

    public FontFamily Family { get; }

    public double Size { get; }

    public Typeface Regular { get; }

    public Typeface Bold { get; }

    /// <summary>The height of a line of text, what a one-line label needs.</summary>
    public double LineHeight { get; }

    /// <summary>How wide <paramref name="text"/> is, trailing spaces included.</summary>
    public double Width(string text, bool bold = false) =>
        text.Length == 0 ? 0 : Measure(text, bold ? Bold : Regular).WidthIncludingTrailingWhitespace;

    private FormattedText Measure(string text, Typeface typeface) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, Size, Brushes.Black, 1.0);

    /// <summary>
    /// <paramref name="text"/> cut at the front with "…" until it fits in <paramref name="width"/>:
    /// AppKit's <c>byTruncatingHead</c>, for paths and headings whose end matters.
    /// </summary>
    public string TruncateHead(string text, double width)
    {
        if (Width(text) <= width) return text;
        var characters = SwiftText.Characters(text);
        for (int start = 1; start < characters.Length; start++)
        {
            var shown = "…" + string.Concat(characters[start..]);
            if (Width(shown) <= width) return shown;
        }
        return "…";
    }

    /// <summary>A one-line label in this font: <c>NSTextField(labelWithString:)</c>.</summary>
    public TextBlock Label(Brush color) => new()
    {
        FontFamily = Family,
        FontSize = Size,
        Foreground = color,
        TextWrapping = TextWrapping.NoWrap,
        IsHitTestVisible = false,
        Focusable = false,
    };
}

/// <summary>A row: title left, hint right, both monospace. <c>RowCell</c> in Panel.swift.</summary>
internal sealed class RowCell : FrameworkElement
{
    private readonly Image icon = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock title;
    private readonly TextBlock hint;
    private readonly VisualCollection children;
    private bool iconColumn;
    private string hintText = "";

    public RowCell()
    {
        Focusable = false;
        title = Panel.Font.Label(Theme.Label);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        hint = Panel.Font.Label(Theme.TertiaryLabel);
        hint.TextAlignment = TextAlignment.Right;
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        children = new VisualCollection(this) { icon, title, hint };
    }

    public void Show(PanelRow row, bool iconColumn)
    {
        this.iconColumn = iconColumn;
        icon.Source = iconColumn ? row.Icon : null;
        icon.Visibility = iconColumn ? Visibility.Visible : Visibility.Collapsed;
        title.Inlines.Clear();
        foreach (var run in TitleRuns(row)) title.Inlines.Add(run);
        hint.Foreground = Theme.TertiaryLabel;
        SetHint(row.Hint);
    }

    public void SetHint(string text)
    {
        hintText = text;
        InvalidateMeasure();
        InvalidateArrange();
    }

    /// <summary>The title with the matched characters bold.</summary>
    private static IEnumerable<Run> TitleRuns(PanelRow row)
    {
        var color = row.Dim ? Theme.SecondaryLabel : Theme.Label;
        if (row.Matches.Length == 0)
        {
            yield return new Run(row.Title) { Foreground = color };
            yield break;
        }
        var matched = new HashSet<int>(row.Matches);
        var characters = SwiftText.Characters(row.Title);
        int start = 0;
        while (start < characters.Length)
        {
            var bold = matched.Contains(start);
            int end = start;
            while (end < characters.Length && matched.Contains(end) == bold) end++;
            yield return new Run(string.Concat(characters[start..end]))
            {
                Foreground = color,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            };
            start = end;
        }
    }

    protected override int VisualChildrenCount => children.Count;

    protected override Visual GetVisualChild(int index) => children[index];

    private (Frame Hint, Frame Icon, Frame Title) Frames(double width)
    {
        var inset = PanelGeometry.LabelInset;
        var natural = hintText.Length == 0 ? 0 : Panel.Font.Width(hintText) + 2 * inset;
        return PanelGeometry.RowCell(width, natural, iconColumn, Panel.Font.LineHeight);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? PanelGeometry.Width : availableSize.Width;
        var (hintFrame, _, titleFrame) = Frames(width);
        var inset = PanelGeometry.LabelInset;
        hint.Text = Panel.Font.TruncateHead(hintText, Math.Max(0, hintFrame.Width - 2 * inset));
        hint.Measure(new Size(Math.Max(0, hintFrame.Width - 2 * inset), hintFrame.Height));
        title.Measure(new Size(Math.Max(0, titleFrame.Width - 2 * inset), titleFrame.Height));
        icon.Measure(new Size(PanelGeometry.IconSize, PanelGeometry.IconSize));
        return new Size(width, PanelGeometry.RowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (hintFrame, iconFrame, titleFrame) = Frames(finalSize.Width);
        var inset = PanelGeometry.LabelInset;
        hint.Arrange(Rect(hintFrame.Inset(inset, 0)));
        icon.Arrange(Rect(iconFrame));
        title.Arrange(Rect(titleFrame.Inset(inset, 0)));
        return finalSize;
    }

    public static Rect Rect(Frame frame) =>
        new(frame.X, frame.Y, Math.Max(0, frame.Width), Math.Max(0, frame.Height));
}

/// <summary>
/// The list: rows 26 high that scroll, a quiet fill behind the selected one, and an overlay
/// scroller. It selects the row under the pointer as the pointer moves; scrolling under a still
/// pointer does not. <c>HoverTable</c>, <c>NSScrollView</c> and <c>RowBackground</c> in Panel.swift.
/// </summary>
internal sealed class HoverTable : FrameworkElement
{
    private readonly VisualCollection children;
    private readonly Dictionary<int, RowCell> cells = [];
    private readonly Stack<RowCell> spare = new();
    private readonly OverlayScroller scroller = new();
    private int count;
    private double offset;
    private Point lastPointer = new(double.NaN, double.NaN);
    private int pressedRow = -1;

    public HoverTable()
    {
        Focusable = false;
        ClipToBounds = true;
        children = new VisualCollection(this) { scroller };
        scroller.Scrolled += value => Offset = value;
    }

    /// <summary>Fills a cell with its row.</summary>
    public Action<RowCell, int>? Configure { get; set; }

    /// <summary>The pointer moved over a row.</summary>
    public Action<int>? OnHover { get; set; }

    /// <summary>A row was clicked, after it was selected: the table's action.</summary>
    public Action<int>? OnClick { get; set; }

    /// <summary>The selection changed, by a click or <see cref="SelectRow"/>.</summary>
    public System.Action? SelectionChanged { get; set; }

    /// <summary>The list scrolled.</summary>
    public System.Action? Scrolled { get; set; }

    public int Count => count;

    public int SelectedRow { get; private set; } = -1;

    public double Offset
    {
        get => offset;
        set
        {
            var clamped = PanelGeometry.ClampOffset(value, count * PanelGeometry.RowHeight, Viewport);
            if (clamped == offset) return;
            offset = clamped;
            scroller.Flash();
            InvalidateMeasure();
            InvalidateVisual();
            Scrolled?.Invoke();
        }
    }

    /// <summary>The list's height as last laid out by the panel, which sets it before WPF's layout pass runs.</summary>
    private double Viewport => double.IsNaN(Height) ? ActualHeight : Height;

    /// <summary>The top row, counting one only once at least half of it shows.</summary>
    public int FirstVisibleRow => PanelGeometry.FirstVisibleRow(offset, count);

    /// <summary>Forgets every row and asks <see cref="Configure"/> again; keeps the selection if it still exists.</summary>
    public void ReloadData(int count)
    {
        this.count = count;
        foreach (var cell in cells.Values) Recycle(cell);
        cells.Clear();
        if (SelectedRow >= count) SelectedRow = -1;
        offset = PanelGeometry.ClampOffset(offset, count * PanelGeometry.RowHeight, Viewport);
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Selects <paramref name="row"/>, telling <see cref="SelectionChanged"/> when it is new.</summary>
    public void SelectRow(int row)
    {
        if (row == SelectedRow) return;
        SelectedRow = row;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    public void DeselectAll() => SelectRow(-1);

    public void ScrollRowToVisible(int row)
    {
        if (row < 0 || row >= count) return;
        Offset = PanelGeometry.ScrollToVisible(row, offset, Viewport);
    }

    /// <summary>Calls <paramref name="body"/> for every row on screen, e.g. to redraw hints.</summary>
    public void EnumerateAvailableRows(Action<RowCell, int> body)
    {
        foreach (var (row, cell) in cells) body(cell, row);
    }

    /// <summary>The row at <paramref name="y"/> in the list's coordinates, or -1.</summary>
    public int RowAt(double y)
    {
        var row = (int)Math.Floor((y + offset) / PanelGeometry.RowHeight);
        return row >= 0 && row < count ? row : -1;
    }

    /// <summary>Takes the pointer's position as seen, so a panel opening under it selects nothing until it moves.</summary>
    public void ResetPointer(Point screen) => lastPointer = screen;

    protected override int VisualChildrenCount => children.Count;

    protected override Visual GetVisualChild(int index) => children[index];

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = double.IsInfinity(availableSize.Height) ? count * PanelGeometry.RowHeight : availableSize.Height;
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        // Only the rows on screen have cells.
        int first = Math.Max(0, (int)Math.Floor(offset / PanelGeometry.RowHeight));
        int last = Math.Min(count - 1, (int)Math.Floor((offset + height) / PanelGeometry.RowHeight));
        foreach (var row in cells.Keys.Where(r => r < first || r > last).ToList())
        {
            Recycle(cells[row]);
            cells.Remove(row);
        }
        for (int row = first; row <= last; row++)
        {
            if (cells.ContainsKey(row)) continue;
            var cell = spare.Count > 0 ? spare.Pop() : new RowCell();
            if (cell.Parent == null && VisualTreeHelper.GetParent(cell) == null) children.Insert(children.Count - 1, cell);
            cell.Visibility = Visibility.Visible;
            Configure?.Invoke(cell, row);
            cells[row] = cell;
        }
        foreach (var cell in cells.Values) cell.Measure(new Size(width, PanelGeometry.RowHeight));
        scroller.Measure(availableSize);
        return new Size(width, Math.Min(height, count * PanelGeometry.RowHeight));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (row, cell) in cells)
        {
            cell.Arrange(new Rect(0, row * PanelGeometry.RowHeight - offset, finalSize.Width, PanelGeometry.RowHeight));
        }
        scroller.Update(offset, finalSize.Height, count * PanelGeometry.RowHeight);
        scroller.Arrange(new Rect(finalSize));
        return finalSize;
    }

    private void Recycle(RowCell cell)
    {
        cell.Visibility = Visibility.Collapsed;
        spare.Push(cell);
    }

    protected override void OnRender(DrawingContext context)
    {
        // A hit-test surface over the whole list, and the selected row's quiet fill.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (SelectedRow < 0 || SelectedRow >= count) return;
        var frame = PanelGeometry.Selection(SelectedRow, RenderSize.Width);
        var rect = new Rect(frame.X, frame.Y - offset, Math.Max(0, frame.Width), frame.Height);
        context.DrawRoundedRectangle(Theme.Selection, null, rect, 6, 6);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var lines = SystemParameters.WheelScrollLines;
        var step = lines < 0 ? Viewport : lines * 16.0;
        Offset -= e.Delta / 120.0 * step;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var screen = PointToScreen(e.GetPosition(this));
        if (Math.Abs(screen.X - lastPointer.X) < 0.5 && Math.Abs(screen.Y - lastPointer.Y) < 0.5) return;
        lastPointer = screen;
        var row = RowAt(e.GetPosition(this).Y);
        if (row >= 0) OnHover?.Invoke(row);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        pressedRow = RowAt(e.GetPosition(this).Y);
        if (pressedRow >= 0)
        {
            SelectRow(pressedRow);
            CaptureMouse();
        }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
        var row = RowAt(e.GetPosition(this).Y);
        var pressed = pressedRow;
        pressedRow = -1;
        if (row >= 0 && row == pressed) OnClick?.Invoke(row);
        e.Handled = true;
    }
}

/// <summary>
/// AppKit's overlay scroller: a thin knob over the right edge that shows while scrolling or
/// while the pointer is over it, then fades. It can be dragged.
/// </summary>
internal sealed class OverlayScroller : FrameworkElement
{
    private const double Thickness = 7, Inset = 2, MinKnob = 18;
    private double offset, viewport, extent;
    private readonly DispatcherTimer fade = new() { Interval = TimeSpan.FromSeconds(0.8) };
    private double? dragStart;
    private double dragOffset;

    public OverlayScroller()
    {
        Opacity = 0;
        fade.Tick += (_, _) =>
        {
            fade.Stop();
            if (IsMouseOver || dragStart != null) return;
            BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromSeconds(0.25)));
        };
    }

    /// <summary>The knob was dragged; the new scroll offset.</summary>
    public event Action<double>? Scrolled;

    private bool Scrollable => extent > viewport + 0.5 && viewport > 0;

    public void Update(double offset, double viewport, double extent)
    {
        this.offset = offset;
        this.viewport = viewport;
        this.extent = extent;
        InvalidateVisual();
    }

    /// <summary>Shows the knob for a moment, as scrolling does.</summary>
    public void Flash()
    {
        if (!Scrollable) return;
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        fade.Stop();
        fade.Start();
    }

    private Rect Knob()
    {
        var track = Math.Max(0, viewport - 2 * Inset);
        var length = Math.Max(MinKnob, track * viewport / extent);
        var travel = Math.Max(0, track - length);
        var max = Math.Max(1, extent - viewport);
        var y = Inset + travel * Math.Clamp(offset / max, 0, 1);
        return new Rect(RenderSize.Width - Thickness - Inset, y, Thickness, Math.Min(length, track));
    }

    protected override void OnRender(DrawingContext context)
    {
        if (!Scrollable) return;
        // Only the strip under the knob takes the pointer.
        context.DrawRectangle(Brushes.Transparent, null,
            new Rect(RenderSize.Width - Thickness - 2 * Inset, 0, Thickness + 2 * Inset, RenderSize.Height));
        context.DrawRoundedRectangle(Theme.Scroller, null, Knob(), Thickness / 2, Thickness / 2);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        Flash();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Flash();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!Scrollable) return;
        var y = e.GetPosition(this).Y;
        var knob = Knob();
        if (y < knob.Top || y > knob.Bottom)
        {
            // A click on the track pages towards it.
            Scrolled?.Invoke(offset + (y < knob.Top ? -viewport : viewport));
        }
        dragStart = y;
        dragOffset = offset;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragStart is not { } start || !IsMouseCaptured) return;
        var track = Math.Max(1, viewport - 2 * Inset - Knob().Height);
        var delta = (e.GetPosition(this).Y - start) / track * (extent - viewport);
        Scrolled?.Invoke(dragOffset + delta);
        Flash();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        dragStart = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Flash();
    }
}

/// <summary>
/// The small spinning indicator at the end of the query line: twelve spokes going round, as
/// AppKit's <c>NSProgressIndicator</c> in its spinning style.
/// </summary>
internal sealed class Spinner : FrameworkElement
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 12) };
    private int step;

    public Spinner()
    {
        IsHitTestVisible = false;
        timer.Tick += (_, _) =>
        {
            step = (step + 1) % 12;
            InvalidateVisual();
        };
    }

    public void StartAnimation() => timer.Start();

    public void StopAnimation() => timer.Stop();

    protected override void OnRender(DrawingContext context)
    {
        var size = Math.Min(RenderSize.Width, RenderSize.Height);
        if (size <= 0) return;
        var center = new Point(RenderSize.Width / 2, RenderSize.Height / 2);
        var outer = size / 2;
        var inner = outer * 0.5;
        var color = Theme.LabelColor;
        for (int i = 0; i < 12; i++)
        {
            // The spoke at the current step is darkest; those behind it fade.
            var age = (step - i + 12) % 12;
            var alpha = Math.Max(0.15, 1 - age / 12.0) * 0.7;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), color.R, color.G, color.B)), size / 10)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            var angle = i * Math.PI / 6 - Math.PI / 2;
            var (sin, cos) = Math.SinCos(angle);
            context.DrawLine(pen, new Point(center.X + cos * inner, center.Y + sin * inner),
                new Point(center.X + cos * outer * 0.92, center.Y + sin * outer * 0.92));
        }
    }
}
