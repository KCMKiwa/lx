namespace Lx.Core;

/// <summary>A rectangle with its origin at the top left and y growing down, as WPF and Win32 place things.</summary>
public readonly record struct Frame(double X, double Y, double Width, double Height)
{
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public double MidX => X + Width / 2;

    /// <summary>Shrunk by <paramref name="dx"/> on the left and right and <paramref name="dy"/> at the top and bottom.</summary>
    public Frame Inset(double dx, double dy) => new(X + dx, Y + dy, Width - 2 * dx, Height - 2 * dy);

    /// <summary>
    /// An AppKit rectangle, whose origin is the bottom left of a container
    /// <paramref name="containerHeight"/> tall, in top-left coordinates.
    /// </summary>
    public static Frame Flipped(double x, double y, double width, double height, double containerHeight) =>
        new(x, containerHeight - y - height, width, height);
}

/// <summary>What fills the panel under the query line. <c>Panel.Layout</c> on the Mac.</summary>
public enum PanelLayout
{
    /// <summary>Rows.</summary>
    List,
    /// <summary>Rows with the preview of the selected one beside them.</summary>
    ListAndDetail,
    /// <summary>Text filling the panel.</summary>
    Detail,
}

/// <summary>
/// The panel's sizes and frames, from <c>Panel.swift</c>, in top-left coordinates. AppKit points
/// are WPF device-independent pixels one to one; the Mac's bottom-up frames are flipped here so
/// the panel keeps its exact geometry.
/// </summary>
public static class PanelGeometry
{
    /// <summary>The panel's width and tallest height, <c>Panel(size:)</c> in <c>LauncherController</c>.</summary>
    public const double Width = 680, MaxHeight = 380;
    public const double QueryHeight = 52;
    public const double RowHeight = 26;
    /// <summary>Left and right padding of the query line.</summary>
    public const double Pad = 16;
    /// <summary>The spinner's side.</summary>
    public const double Spin = 16;
    /// <summary>The panel's rounded corners.</summary>
    public const double CornerRadius = 12;
    /// <summary>The query and heading font, the row font and the meta line font.</summary>
    public const double QueryFontSize = 19, FontSize = 15, MetaFontSize = 12.5;
    /// <summary>
    /// How far an AppKit text field draws its text inside its frame, left and right; its
    /// <c>sizeToFit</c> width includes both.
    /// </summary>
    public const double LabelInset = 2;
    /// <summary><c>detailText.textContainerInset</c>, and the text container's line fragment padding.</summary>
    public const double TextInsetX = 6, TextInsetY = 8, LinePadding = 5;
    public const double IconSize = 18;
    public const double MenuWidth = 280, MenuFieldHeight = 36, MenuMargin = 14, MenuCornerRadius = 10;
    /// <summary>How long ⌘ (Ctrl) must be held alone before the rows show number hints, in seconds.</summary>
    public const double HintDelay = 0.3;
    /// <summary>How long slow work runs before the spinner shows, in seconds.</summary>
    public const double SpinnerDelay = 0.25;

    /// <summary>Swift's <c>rounded()</c>: to nearest, halves away from zero.</summary>
    public static double Round(double value) => Math.Round(value, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The panel's height: just the query line when collapsed, else as tall as the rows, the text
    /// (<paramref name="detailTextHeight"/>) or the open ⌘K menu (<paramref name="menuHeight"/>)
    /// need, up to <paramref name="maxHeight"/>.
    /// </summary>
    public static double CurrentHeight(
        bool collapsed, PanelLayout layout, int rowCount, double detailTextHeight, double? menuHeight,
        double maxHeight = MaxHeight)
    {
        if (collapsed) return QueryHeight;
        double content = layout switch
        {
            PanelLayout.List => Math.Max(rowCount, 1) * RowHeight,
            PanelLayout.ListAndDetail => maxHeight,
            _ => detailTextHeight + 22,
        };
        if (menuHeight is { } menu) content = Math.Max(content, menu + 8);
        return Math.Min(maxHeight, Round(QueryHeight + 10 + content));
    }

    /// <summary>The top of a query line text frame <paramref name="lineHeight"/> tall, centred in the query line.</summary>
    public static double QueryTextTop(double height, double lineHeight)
    {
        var lineY = height - QueryHeight;
        var textY = Round(lineY + (QueryHeight - lineHeight) / 2);
        return height - textY - lineHeight;
    }

    /// <summary>The spinner at the end of the query line.</summary>
    public static Frame Spinner(double width, double height)
    {
        var lineY = height - QueryHeight;
        return Frame.Flipped(width - Pad - Spin, Round(lineY + (QueryHeight - Spin) / 2), Spin, Spin, height);
    }

    /// <summary>The query field from <paramref name="x"/> to the spinner.</summary>
    public static double FieldWidth(double width, double x) => width - x - Pad - Spin - 8;

    /// <summary>The widest a heading may be, so it stops short of the spinner.</summary>
    public static double HeadingMaxWidth(double width) => width - 2 * Pad - Spin - 8;

    /// <summary>The line under the query line.</summary>
    public static Frame Separator(double width, double height) => Frame.Flipped(0, height - QueryHeight, width, 1, height);

    /// <summary>Everything under the query line.</summary>
    public static Frame Body(double width, double height) =>
        Frame.Flipped(6, 6, width - 12, height - QueryHeight - 10, height);

    /// <summary>The list and the preview of a <see cref="PanelLayout.ListAndDetail"/> layout.</summary>
    public static (Frame List, Frame Detail) ListAndDetail(Frame body)
    {
        var listWidth = Round(body.Width * 0.5);
        return (new Frame(body.X, body.Y, listWidth, body.Height),
            new Frame(body.X + listWidth + 10, body.Y, body.Width - listWidth - 16, body.Height));
    }

    /// <summary>The text of a <see cref="PanelLayout.Detail"/> layout.</summary>
    public static Frame DetailOnly(Frame body) => body.Inset(6, 0);

    /// <summary>Whether a preview pane is big enough to lay out its text, image and meta line.</summary>
    public static bool PaneFits(Frame pane) => pane.Width > 12 && pane.Height > 34;

    /// <summary>The meta line at the bottom of a preview pane, in the pane's own coordinates.</summary>
    public static Frame Meta(double paneWidth, double paneHeight) => Frame.Flipped(6, 0, paneWidth - 12, 18, paneHeight);

    /// <summary>The scrolling text above the meta line, in the pane's own coordinates.</summary>
    public static Frame DetailContent(double paneWidth, double paneHeight) =>
        Frame.Flipped(0, 22, paneWidth, paneHeight - 22, paneHeight);

    /// <summary>The "no results" label: inside the first row's slot of the list.</summary>
    public static Frame EmptyLabel(Frame body, double labelWidth, double labelHeight) =>
        new(body.X + 10, body.Y + (RowHeight - labelHeight) / 2, labelWidth, labelHeight);

    /// <summary>
    /// How many characters <paramref name="advance"/> wide fit on a line of text filling the panel:
    /// the body's and the preview's insets and the text's own come off.
    /// </summary>
    public static int DetailColumns(double advance, double width = Width)
    {
        var padding = 2 * (TextInsetX + LinePadding);
        return Math.Max((int)((width - 24 - padding) / advance), 20);
    }

    /// <summary>The width of a text view filling the panel, which <c>detailTextHeight</c> lays the text out at.</summary>
    public static double DetailTextViewWidth(double width = Width) => width - 24;

    // MARK: - Rows

    /// <summary>
    /// The top row of a list scrolled to <paramref name="offset"/>, counting one only once at least
    /// half of it shows.
    /// </summary>
    public static int FirstVisibleRow(double offset, int count)
    {
        var y = offset + RowHeight / 2;
        var row = (int)Math.Floor(y / RowHeight);
        return row >= 0 && row < count ? row : 0;
    }

    /// <summary>The scroll offset that shows <paramref name="row"/>, moving as little as possible.</summary>
    public static double ScrollToVisible(int row, double offset, double viewport)
    {
        var top = row * RowHeight;
        var bottom = top + RowHeight;
        if (top < offset) return top;
        if (bottom > offset + viewport) return Math.Max(0, bottom - viewport);
        return offset;
    }

    /// <summary>The scroll offset clamped to the content.</summary>
    public static double ClampOffset(double offset, double content, double viewport) =>
        Math.Max(0, Math.Min(offset, content - viewport));

    /// <summary>The quiet fill behind the selected row, in the list's coordinates.</summary>
    public static Frame Selection(int row, double width) => new(2, row * RowHeight + 1, width - 4, RowHeight - 2);

    /// <summary>
    /// A row's hint, icon and title frames. <paramref name="hintWidth"/> is the hint's natural width,
    /// 0 for none; a long one, like a folder path, gives way to the title.
    /// </summary>
    public static (Frame Hint, Frame Icon, Frame Title) RowCell(
        double width, double hintWidth, bool iconColumn, double textHeight)
    {
        var shown = hintWidth <= 0 ? 0 : Math.Min(hintWidth, width * 0.45);
        var y = (RowHeight - textHeight) / 2;
        var hint = new Frame(width - shown - 10, y, shown, textHeight);
        var icon = new Frame(10, (RowHeight - IconSize) / 2, IconSize, IconSize);
        var x = iconColumn ? 10 + IconSize + 8 : 10;
        var title = new Frame(x, y, width - shown - x - 20, textHeight);
        return (hint, icon, title);
    }

    // MARK: - ⌘K menu

    /// <summary>The menu's list height: up to eight actions, so filtering does not make it jump.</summary>
    public static double MenuListHeight(int actionCount) => Math.Min(actionCount, 8) * RowHeight + 8;

    /// <summary>The ⌘K menu above the panel's bottom-right corner.</summary>
    public static Frame Menu(int actionCount, double width, double height)
    {
        var menuHeight = MenuListHeight(actionCount) + MenuFieldHeight;
        return Frame.Flipped(width - MenuWidth - MenuMargin, MenuMargin, MenuWidth, menuHeight, height);
    }

    /// <summary>The menu's list, separator and filter line, in the menu's own coordinates.</summary>
    public static (Frame List, Frame Separator, Frame Field) MenuParts(int actionCount, double fieldLineHeight)
    {
        var listHeight = MenuListHeight(actionCount);
        var height = listHeight + MenuFieldHeight;
        var field = Frame.Flipped(
            14, Round((MenuFieldHeight - fieldLineHeight) / 2), MenuWidth - 28, fieldLineHeight, height);
        var separator = Frame.Flipped(0, MenuFieldHeight, MenuWidth, 1, height);
        var list = Frame.Flipped(4, MenuFieldHeight + 4, MenuWidth - 8, listHeight - 8, height);
        return (list, separator, field);
    }

    // MARK: - Placement

    /// <summary>
    /// The panel's top-left corner on a screen whose work area (the screen without the taskbar)
    /// is <paramref name="workArea"/>: centred, its top a third of the way down.
    /// </summary>
    public static (double X, double Y) Origin(Frame workArea, double width = Width) =>
        (workArea.MidX - width / 2, workArea.Y + workArea.Height / 3);

    /// <summary>The toast's padding around its text.</summary>
    public const double ToastPadX = 18, ToastPadY = 10, ToastCornerRadius = 10;

    /// <summary>
    /// The toast for a label of <paramref name="labelWidth"/> by <paramref name="labelHeight"/>:
    /// centred, its bottom an eighth of the way up the work area, at most 60% as wide.
    /// </summary>
    public static (Frame Window, Frame Label) Toast(Frame workArea, double labelWidth, double labelHeight)
    {
        var width = Math.Min(labelWidth, workArea.Width * 0.6);
        var windowWidth = width + ToastPadX * 2;
        var windowHeight = labelHeight + ToastPadY * 2;
        var window = new Frame(
            workArea.MidX - windowWidth / 2, workArea.MaxY - workArea.Height / 8 - windowHeight, windowWidth,
            windowHeight);
        return (window, new Frame(ToastPadX, ToastPadY, width, labelHeight));
    }
}
