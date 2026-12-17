using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using System.Windows.Threading;
using Lx.Core;
using Frame = Lx.Core.Frame;

namespace Lx;

/// <summary>One row of the result list: text on the left, a dim hint on the right.</summary>
public struct PanelRow
{
    private string? title;
    private string? hint;
    private int[]? matches;
    private string? id;

    public PanelRow(
        string title, string hint = "", bool dim = false, ImageSource? icon = null, int[]? matches = null,
        string id = "")
    {
        this.title = title;
        this.hint = hint;
        Dim = dim;
        Icon = icon;
        this.matches = matches;
        this.id = id;
    }

    public string Title
    {
        readonly get => title ?? "";
        set => title = value;
    }

    public string Hint
    {
        readonly get => hint ?? "";
        set => hint = value;
    }

    public bool Dim { get; set; }

    public ImageSource? Icon { get; set; }

    /// <summary>Character offsets (as Swift counts characters) of the title drawn bold, e.g. where the query matched.</summary>
    public int[] Matches
    {
        readonly get => matches ?? [];
        set => matches = value;
    }

    /// <summary>Identifies the row across refreshes, so the selection can stay on it.</summary>
    public string Id
    {
        readonly get => id ?? "";
        set => id = value;
    }
}

/// <summary>One entry of the ⌘K menu; <see cref="Key"/> is its shortcut, shown as the hint.</summary>
public sealed class PanelAction
{
    public PanelAction(string title, string key, System.Action run)
    {
        Title = title;
        Key = key;
        Run = run;
    }

    public PanelAction(string title, System.Action run) : this(title, "", run)
    {
    }

    public string Title { get; }

    public string Key { get; }

    public System.Action Run { get; }
}

/// <summary>
/// The floating text-only panel: a prompt and query line, then a list, a detail pane, or both
/// side by side. A topmost tool window with no title bar, out of the taskbar and Alt+Tab, on
/// acrylic with rounded corners where Windows 11 has them.
/// </summary>
public sealed class Panel : Window
{
    // Before the fonts, which it initialises.
    private static readonly Lazy<FontFamily?> Iosevka = new(FindIosevka);

    public static readonly PanelFont Font = Mono(PanelGeometry.FontSize);
    public static readonly PanelFont QueryFont = Mono(PanelGeometry.QueryFontSize);
    public static readonly PanelFont MetaFont = Mono(PanelGeometry.MetaFontSize);

    /// <summary>Iosevka Term, or Consolas at 90% when it is not installed, as the Mac falls back to the system monospace font.</summary>
    public static PanelFont Mono(double size) =>
        Iosevka.Value is { } family ? new PanelFont(family, size) : new PanelFont(new FontFamily("Consolas"), size * 0.9);

    private static FontFamily? FindIosevka()
    {
        const string name = "Iosevka Term";
        bool Named(FontFamily family) =>
            string.Equals(family.Source.Split('#').Last(), name, StringComparison.OrdinalIgnoreCase)
            || family.FamilyNames.Values.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        if (Fonts.SystemFontFamilies.Any(Named)) return new FontFamily(name);
        // Fonts installed for one user aren't in WPF's system collection.
        var user = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
        try
        {
            if (Directory.Exists(user)) return Fonts.GetFontFamilies(user + Path.DirectorySeparatorChar).FirstOrDefault(Named);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        return null;
    }

    public Action<string>? OnQuery { get; set; }
    public Action<int>? OnSelect { get; set; }
    public Action<int>? OnSubmit { get; set; }
    public Func<int, bool>? OnTab { get; set; }
    public System.Action? OnCancel { get; set; }
    public Func<KeyStroke, int, bool>? OnKey { get; set; }
    /// <summary>↑ (-1) or ↓ (1) before it moves the selection; true means it was handled.</summary>
    public Func<int, bool>? OnHistory { get; set; }
    /// <summary>The ⌘K menu for a row; none means Ctrl+K does nothing.</summary>
    public Func<int, IReadOnlyList<PanelAction>>? OnActions { get; set; }
    /// <summary>
    /// While set, a key pressed with Ctrl, Alt or Win goes here instead of the field, for recording
    /// a hotkey; true means it was taken.
    /// </summary>
    public Func<KeyStroke, bool>? OnRecord { get; set; }
    /// <summary>
    /// A key pressed with Ctrl, Alt or Win, for <c>[panel_hotkeys]</c>, before the panel's own
    /// shortcuts; true means it was taken. Recording comes first.
    /// </summary>
    public Func<KeyStroke, bool>? OnHotkey { get; set; }
    /// <summary>After the panel hides, however that happened.</summary>
    public System.Action? OnDismiss { get; set; }
    /// <summary>A link in the text was clicked.</summary>
    public Action<Uri>? OnLink { get; set; }

    /// <summary>Whether any row has an icon; a list with none needs no room for them.</summary>
    private bool rowsHaveIcons;
    private bool showIcons;

    /// <summary>Leaves room for an icon in front of every row; rows without one stay aligned.</summary>
    public bool ShowIcons
    {
        get => showIcons;
        set
        {
            if (showIcons == value) return;
            showIcons = value;
            // Reloading drops the selection; keep it, or a refresh jumps back to the top.
            var row = table.SelectedRow;
            table.ReloadData(rows.Count);
            if (row >= 0 && row < rows.Count) table.SelectRow(row);
        }
    }

    /// <summary>Acrylic and DWM's rounded corners (Windows 11 22H2 and later); else a solid rounded panel.</summary>
    private static readonly bool HasBackdrop = Environment.OSVersion.Version.Build >= 22621;

    private readonly IntPtr hwnd;
    /// <summary>Where there is no acrylic: the solid rounded background and its outline, over and under the views.</summary>
    private readonly Border background = new() { IsHitTestVisible = false };
    private readonly Border outline = new() { IsHitTestVisible = false };
    private readonly Canvas root = new() { ClipToBounds = true };
    private readonly TextBlock prompt = QueryFont.Label(Theme.SecondaryLabel);
    private readonly TextBox queryField = QueryField(QueryFont);
    private readonly TextBlock placeholder = QueryFont.Label(Theme.Placeholder);
    /// <summary>
    /// Instead of the query line, for a list you browse. The field keeps the focus, invisible,
    /// until <c>/</c> brings it back to filter.
    /// </summary>
    private readonly TextBlock headingLabel = QueryFont.Label(Theme.Label);
    /// <summary><c>/</c> was pressed under a heading: the query line is back, prompted by "heading /".</summary>
    private bool searching;
    /// <summary>The mode's own prompt and placeholder, for when no heading replaces them.</summary>
    private string modePrompt = "";
    private string modePlaceholder = "";
    private readonly Border separator = new() { SnapsToDevicePixels = true };
    private readonly HoverTable table = new();
    private readonly Spinner spinner = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock emptyLabel = Font.Label(Theme.TertiaryLabel);
    private readonly RichTextBox detailText = DetailTextView();
    /// <summary>Lays out a copy of the text off screen, for its height.</summary>
    private readonly RichTextBox detailMeasure = DetailTextView();
    private readonly OverlayScroller detailScroller = new();
    private readonly Grid detailImageBox = new() { Visibility = Visibility.Collapsed };
    private readonly Image detailImage = new()
    {
        Stretch = Stretch.Uniform,
        StretchDirection = StretchDirection.DownOnly,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly TextBlock detailMeta = MetaFont.Label(Theme.TertiaryLabel);
    private readonly Canvas detailPane = new() { ClipToBounds = true };
    private IReadOnlyList<TextRun>? detailRuns;
    private double? detailHeight;

    /// <summary>
    /// The ⌘K overlay: the selected row's actions above the bottom-right corner, with their own
    /// filter line, while the list and preview stay visible behind.
    /// </summary>
    private readonly Border menuBox = new() { Visibility = Visibility.Collapsed };
    private readonly Canvas menuContent = new() { ClipToBounds = true };
    private readonly HoverTable menuTable = new();
    private readonly Border menuSeparator = new() { SnapsToDevicePixels = true };
    private readonly TextBox menuField = QueryField(Font);
    private readonly TextBlock menuPlaceholder = Font.Label(Theme.Placeholder);
    private IReadOnlyList<PanelAction> menuActions = [];
    private List<PanelAction> menuShown = [];

    private bool MenuOpen => menuBox.Visibility == Visibility.Visible;

    private IReadOnlyList<PanelRow> rows = [];
    private PanelLayout layoutMode = PanelLayout.List;
    private bool commandHeld;

    /// <summary>Ctrl alone is held: the first nine visible rows show Ctrl+1…Ctrl+9 as their hint.</summary>
    private bool CommandHeld
    {
        get => commandHeld;
        set
        {
            if (commandHeld == value) return;
            commandHeld = value;
            UpdateHints();
        }
    }

    /// <summary>Shows the hints once Ctrl has been held alone for a moment, so chords like Ctrl+K don't flash them.</summary>
    private DispatcherTimer? hintTimer;
    /// <summary>Ctrl took part in a chord since it went down; no hints until it is released.</summary>
    private bool chordUsed;
    /// <summary>The window's height as last set, in device-independent pixels.</summary>
    private double frameHeight = PanelGeometry.QueryHeight;
    /// <summary>Where the field draws its text inside its frame, measured once it is laid out.</summary>
    private Point fieldInset = new(PanelGeometry.LabelInset, 0);
    private Point menuFieldInset = new(PanelGeometry.LabelInset, 0);
    private bool shown;
    private bool dismissing;
    /// <summary>Set when lx quits, so closing the window is not turned into hiding it.</summary>
    public bool AllowClose { get; set; }
    /// <summary>Set while code changes a field's text, which the Mac does not report as typing.</summary>
    private bool settingText;

    private bool collapsed;

    /// <summary>Shrinks the panel to the query line, keeping its top edge in place.</summary>
    public bool Collapsed
    {
        get => collapsed;
        set
        {
            if (collapsed == value) return;
            collapsed = value;
            Fit();
        }
    }

    private bool busy;

    /// <summary>
    /// Slow work is running: a spinner shows at the end of the query line, once it has taken
    /// long enough to notice.
    /// </summary>
    public bool Busy
    {
        get => busy;
        set
        {
            if (busy == value) return;
            busy = value;
            if (!busy)
            {
                spinner.StopAnimation();
                spinner.Visibility = Visibility.Collapsed;
                return;
            }
            _ = ShowSpinnerSoon();
        }
    }

    private async Task ShowSpinnerSoon()
    {
        await Task.Delay(TimeSpan.FromSeconds(PanelGeometry.SpinnerDelay));
        if (!busy || spinner.Visibility == Visibility.Visible) return;
        spinner.Visibility = Visibility.Visible;
        spinner.StartAnimation();
    }

    /// <summary>As tall as the content needs, up to the panel's size: the rows, the text, or the ⌘K menu.</summary>
    private double CurrentHeight => PanelGeometry.CurrentHeight(
        collapsed, layoutMode, rows.Count,
        !collapsed && layoutMode == PanelLayout.Detail ? DetailTextHeight : 0,
        MenuOpen ? PanelGeometry.MenuListHeight(menuActions.Count) + PanelGeometry.MenuFieldHeight : null);

    /// <summary>The height of the text laid out at the width of a panel it fills.</summary>
    private double DetailTextHeight
    {
        get
        {
            if (detailHeight is { } cached) return cached;
            detailMeasure.Document = Document(detailRuns ?? []);
            detailMeasure.Width = PanelGeometry.DetailTextViewWidth();
            detailMeasure.Measure(new Size(PanelGeometry.DetailTextViewWidth(), double.PositiveInfinity));
            var height = detailMeasure.DesiredSize.Height;
            detailHeight = height;
            return height;
        }
    }

    /// <summary>Resizes to <see cref="CurrentHeight"/>, keeping the top edge in place.</summary>
    private void Fit()
    {
        var height = CurrentHeight;
        if (height != frameHeight) SetHeight(height);
        LayoutPanel();
    }

    private void SetHeight(double height)
    {
        frameHeight = height;
        root.Height = height;
        var scale = Scale;
        Win32.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, (int)Math.Round(PanelGeometry.Width * scale),
            (int)Math.Round(height * scale), Win32.SWP_NOMOVE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
    }

    /// <summary>Physical pixels per device-independent pixel on the panel's screen.</summary>
    private double Scale
    {
        get
        {
            try
            {
                var dpi = Win32.GetDpiForWindow(hwnd);
                if (dpi > 0) return dpi / 96.0;
            }
            catch (EntryPointNotFoundException)
            {
            }
            return VisualTreeHelper.GetDpi(this).DpiScaleX;
        }
    }

    public Panel()
    {
        Title = "lx";
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = PanelGeometry.Width;
        Height = PanelGeometry.QueryHeight;
        Background = Brushes.Transparent;
        UseLayoutRounding = true;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.None);
        KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.None);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.None);
        if (HasBackdrop)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 0,
                GlassFrameThickness = new Thickness(-1),
                ResizeBorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false,
            });
        }
        else
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
        }
        BuildViews();
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        Deactivated += (_, _) =>
        {
            if (!dismissing) Dismiss();
        };
        Closing += (_, e) =>
        {
            if (AllowClose) return;
            e.Cancel = true;
            Dismiss();
        };
        Theme.Changed += ApplyTheme;
        ApplyTheme();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        // Out of the taskbar and Alt+Tab.
        Win32.SetExtendedStyle(handle, Win32.WS_EX_TOOLWINDOW, Win32.WS_EX_APPWINDOW);
        if (!HasBackdrop) return;
        if (HwndSource.FromHwnd(handle)?.CompositionTarget is { } target) target.BackgroundColor = Colors.Transparent;
        var margins = new Win32.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        try
        {
            Win32.DwmExtendFrameIntoClientArea(handle, ref margins);
        }
        catch (DllNotFoundException)
        {
        }
        Win32.SetAttribute(handle, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, Win32.DWMWCP_ROUND);
        Win32.SetAttribute(handle, Win32.DWMWA_SYSTEMBACKDROP_TYPE, Win32.DWMSBT_TRANSIENTWINDOW);
    }

    private IntPtr WndProc(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Alt alone would open the window menu and swallow the next keys.
        if (message == Win32.WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0) == Win32.SC_KEYMENU)
        {
            handled = true;
            return IntPtr.Zero;
        }
        if (message == Win32.WM_SETTINGCHANGE && lParam != IntPtr.Zero
            && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
        {
            Theme.Reload();
        }
        return IntPtr.Zero;
    }

    // MARK: - Public API

    /// <summary>Whether the panel is on screen: <c>isVisible</c> on the Mac.</summary>
    public bool IsShown => shown;

    public string Query
    {
        get => queryField.Text;
        set
        {
            SetText(queryField, value);
            if (heading != null)
            {
                searching = value.Length > 0;
                ApplyHeading();
            }
        }
    }

    /// <summary>Pastes the clipboard at the end of the query, as Ctrl+V would after moving there.</summary>
    public void PasteIntoQuery()
    {
        if (!queryField.IsKeyboardFocused) Keyboard.Focus(queryField);
        queryField.CaretIndex = queryField.Text.Length;
        queryField.Paste();
    }

    private string? heading;

    /// <summary>
    /// Shows the heading, like "settings › hotkeys", in place of the query line, until <c>/</c>
    /// starts a search; null brings the query line back. Earlier parts of the path are dim.
    /// </summary>
    public string? Heading
    {
        get => heading;
        set
        {
            heading = value;
            searching = false;
            ApplyHeading();
        }
    }

    /// <summary>The heading, cut at the front to <paramref name="width"/>, its last part bright and the rest dim.</summary>
    private void SetHeadingText(double width)
    {
        headingLabel.Inlines.Clear();
        var parts = heading?.Split(" › ") ?? [];
        if (parts.Length == 0) return;
        var last = parts[^1];
        var full = string.Join(" › ", parts);
        var text = QueryFont.TruncateHead(full, width);
        var lastStart = Math.Max(0, text.Length - last.Length);
        if (lastStart > 0) headingLabel.Inlines.Add(new Run(text[..lastStart]) { Foreground = Theme.SecondaryLabel });
        headingLabel.Inlines.Add(new Run(text[lastStart..]) { Foreground = Theme.Label });
    }

    /// <summary>The heading while browsing; while searching, the query line prompted by the heading.</summary>
    private void ApplyHeading()
    {
        var browsing = heading != null && !searching;
        headingLabel.Visibility = browsing ? Visibility.Visible : Visibility.Collapsed;
        queryField.Opacity = browsing ? 0 : 1;
        if (heading != null && searching)
        {
            prompt.Text = heading + " /";
            prompt.Visibility = Visibility.Visible;
            placeholder.Text = "filter";
        }
        else
        {
            prompt.Text = modePrompt;
            prompt.Visibility = modePrompt.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            placeholder.Text = modePlaceholder;
        }
        LayoutPanel();
    }

    /// <summary>Back from searching to the heading, with the filter cleared.</summary>
    private void EndSearch()
    {
        searching = false;
        SetText(queryField, "");
        ApplyHeading();
        OnQuery?.Invoke("");
    }

    public int SelectedIndex => table.SelectedRow;

    public void SetPrompt(string text, string placeholder)
    {
        modePrompt = text;
        modePlaceholder = placeholder;
        ApplyHeading();
    }

    public void SetLayout(PanelLayout layout)
    {
        layoutMode = layout;
        Fit();
    }

    /// <summary>Replaces the rows and selects <paramref name="select"/> (clamped). Closes the ⌘K menu.</summary>
    public void SetRows(IReadOnlyList<PanelRow> rows, int select = 0)
    {
        CloseMenu();
        this.rows = rows;
        rowsHaveIcons = rows.Any(r => r.Icon != null);
        table.ReloadData(rows.Count);
        Fit();
        var index = rows.Count == 0 ? -1 : Math.Min(Math.Max(select, 0), rows.Count - 1);
        if (index >= 0)
        {
            table.SelectRow(index);
            table.ScrollRowToVisible(index);
        }
        else
        {
            table.DeselectAll();
        }
        OnSelect?.Invoke(index);
    }

    /// <summary>
    /// Shows <paramref name="text"/> from the top, or with <paramref name="follow"/> where it was
    /// scrolled to, staying at the end if it was there, so text that grows, like a streamed answer,
    /// can be read as it comes.
    /// </summary>
    public void ShowDetail(string text, bool follow = false) => ShowDetail(runs: [new TextRun(text)], follow);

    /// <summary>How many characters fit on a line of detail text filling the panel's width.</summary>
    public int DetailColumns => PanelGeometry.DetailColumns(Font.Width("0"));

    /// <summary>Shows styled text like <see cref="ShowDetail(string, bool)"/>; links open on click.</summary>
    public void ShowDetail(IReadOnlyList<TextRun> runs, bool follow = false)
    {
        // The same text, like `ai`'s transcript while a follow-up is typed, keeps its scroll.
        if (detailText.Visibility == Visibility.Visible && detailRuns != null && detailRuns.SequenceEqual(runs)) return;
        ShowDetail(follow, () =>
        {
            detailRuns = runs.ToList();
            detailHeight = null;
            detailText.Document = Document(detailRuns);
        });
    }

    /// <summary>The text as a document: the panel font, with bold, italic, code (orange), dim, struck and linked runs.</summary>
    private FlowDocument Document(IReadOnlyList<TextRun> runs)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        foreach (var run in runs)
        {
            Span span;
            if (run.Link is { } link)
            {
                var hyperlink = new Hyperlink
                {
                    NavigateUri = link,
                    Foreground = Theme.Link,
                    Cursor = Cursors.Hand,
                    TextDecorations = TextDecorations.Underline,
                };
                hyperlink.Click += (_, _) => OnLink?.Invoke(link);
                span = hyperlink;
            }
            else
            {
                var color = Theme.Label;
                if (run.Style.HasFlag(TextStyle.Code)) color = Theme.Orange;
                if (run.Style.HasFlag(TextStyle.Dim)) color = Theme.SecondaryLabel;
                span = new Span { Foreground = color };
            }
            if (run.Style.HasFlag(TextStyle.Bold)) span.FontWeight = FontWeights.Bold;
            if (run.Style.HasFlag(TextStyle.Italic)) span.FontStyle = FontStyles.Italic;
            if (run.Style.HasFlag(TextStyle.Strike))
            {
                var decorations = new TextDecorationCollection(TextDecorations.Strikethrough);
                if (run.Link != null) decorations.Add(TextDecorations.Underline);
                span.TextDecorations = decorations;
            }
            var lines = run.Text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) span.Inlines.Add(new LineBreak());
                if (lines[i].Length > 0) span.Inlines.Add(new Run(lines[i]));
            }
            paragraph.Inlines.Add(span);
        }
        return new FlowDocument(paragraph)
        {
            FontFamily = Font.Family,
            FontSize = Font.Size,
            Foreground = Theme.Label,
            TextAlignment = TextAlignment.Left,
            PagePadding = new Thickness(
                PanelGeometry.TextInsetX + PanelGeometry.LinePadding, PanelGeometry.TextInsetY,
                PanelGeometry.TextInsetX + PanelGeometry.LinePadding, PanelGeometry.TextInsetY),
        };
    }

    private void ShowDetail(bool follow, System.Action set)
    {
        var atEnd = detailText.VerticalOffset + detailText.ViewportHeight >= detailText.ExtentHeight - 4;
        var origin = detailText.VerticalOffset;
        detailImageBox.Visibility = Visibility.Collapsed;
        detailText.Visibility = Visibility.Visible;
        set();
        Fit();
        if (!follow)
        {
            detailText.ScrollToHome();
        }
        else if (atEnd)
        {
            detailText.ScrollToEnd();
        }
        else
        {
            detailText.ScrollToVerticalOffset(origin);
        }
    }

    public void ShowDetail(ImageSource? image)
    {
        detailText.Visibility = Visibility.Collapsed;
        detailScroller.Update(0, 0, 0);
        detailImageBox.Visibility = Visibility.Visible;
        detailImage.Source = image;
    }

    /// <summary>The dim line of facts under the preview: <c>detailMeta.stringValue</c>.</summary>
    public string DetailMeta
    {
        get => detailMeta.Text;
        set => detailMeta.Text = value;
    }

    /// <summary>
    /// Shows the panel centred on the screen under the pointer, its top a third of the way down,
    /// and takes the keyboard. Remembers the window that had it, to give it back.
    /// </summary>
    public void Present()
    {
        if (!shown) Paster.RememberFrontmost(hwnd);
        Place();
        LayoutPanel();
        // Ctrl may still be down from the hotkey; hints wait for it to be pressed again.
        ResetHints(chordUsed: Win32.IsDown(Win32.VK_CONTROL));
        Win32.GetCursorPos(out var pointer);
        table.ResetPointer(new Point(pointer.X, pointer.Y));
        menuTable.ResetPointer(new Point(pointer.X, pointer.Y));
        shown = true;
        Show();
        Place();
        Activate();
        Win32.SetForegroundWindow(hwnd);
        Keyboard.Focus(queryField);
        queryField.SelectAll();
    }

    /// <summary>
    /// Shows the panel once off screen, without taking the keyboard, and hides it again once it is
    /// drawn: WPF's first layout, text setup and render then happen while lx starts, not on the
    /// first opening.
    /// </summary>
    public void Warm()
    {
        if (shown || IsVisible) return;
        Win32.SetWindowPos(hwnd, IntPtr.Zero, -32000, -32000, 0, 0,
            Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
        ShowActivated = false;
        try
        {
            Show();
        }
        finally
        {
            ShowActivated = true;
        }
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            // Unless the hotkey opened it meanwhile.
            if (!shown) Hide();
        });
    }

    /// <summary>Moves the panel to the screen under the pointer, at its current height.</summary>
    private void Place()
    {
        var height = CurrentHeight;
        frameHeight = height;
        root.Height = height;
        var (work, scale) = Win32.ScreenUnderPointer();
        // Twice: the first move may bring the window to a screen of another scale.
        for (int pass = 0; pass < 2; pass++)
        {
            var area = new Frame(work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top);
            var width = PanelGeometry.Width * scale;
            var (x, y) = PanelGeometry.Origin(area, width);
            Win32.SetWindowPos(hwnd, Win32.HWND_TOPMOST, (int)Math.Round(x), (int)Math.Round(y),
                (int)Math.Round(width), (int)Math.Round(height * scale), Win32.SWP_NOACTIVATE);
            scale = Scale;
        }
    }

    /// <summary>
    /// Hides the panel. Unless <paramref name="restoreFocus"/> is false, as after opening something
    /// that takes the focus itself, the window that had the keyboard before gets it back.
    /// </summary>
    public void Dismiss(bool restoreFocus = true)
    {
        if (dismissing) return;
        dismissing = true;
        try
        {
            CloseMenu();
            Busy = false;
            ResetHints(chordUsed: false);
            if (shown)
            {
                shown = false;
                if (restoreFocus && Win32.GetForegroundWindow() == hwnd) Paster.RestoreFrontmost();
                Hide();
            }
            OnDismiss?.Invoke();
        }
        finally
        {
            dismissing = false;
        }
    }

    // MARK: - Views

    private static TextBox QueryField(PanelFont font)
    {
        var box = new TextBox
        {
            FontFamily = font.Family,
            FontSize = font.Size,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            FocusVisualStyle = null,
            AcceptsReturn = false,
            AcceptsTab = false,
            TextWrapping = TextWrapping.NoWrap,
            VerticalContentAlignment = VerticalAlignment.Top,
            IsUndoEnabled = true,
        };
        // Just the text: no border, background or focus colours from the Windows theme.
        var template = new ControlTemplate(typeof(TextBox));
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(UIElement.FocusableProperty, false);
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        template.VisualTree = host;
        box.Template = template;
        return box;
    }

    private static RichTextBox DetailTextView() => new()
    {
        IsReadOnly = true,
        IsDocumentEnabled = true,
        IsUndoEnabled = false,
        AutoWordSelection = false,
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(0),
        FocusVisualStyle = null,
        VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        FontFamily = Font.Family,
        FontSize = Font.Size,
    };

    private void BuildViews()
    {
        var stack = new Grid();
        stack.Children.Add(background);
        stack.Children.Add(root);
        stack.Children.Add(outline);
        Content = stack;
        root.Width = PanelGeometry.Width;
        root.Height = frameHeight;
        root.HorizontalAlignment = HorizontalAlignment.Left;
        root.VerticalAlignment = VerticalAlignment.Top;
        if (!HasBackdrop)
        {
            background.CornerRadius = new CornerRadius(PanelGeometry.CornerRadius);
            outline.CornerRadius = new CornerRadius(PanelGeometry.CornerRadius);
            outline.BorderThickness = new Thickness(1);
        }

        prompt.Visibility = Visibility.Collapsed;
        headingLabel.Visibility = Visibility.Collapsed;
        queryField.TextChanged += (_, _) => FieldChanged();
        DataObject.AddPastingHandler(queryField, OneLinePaste);
        queryField.Loaded += (_, _) => Dispatcher.InvokeAsync(MeasureFieldInsets, DispatcherPriority.Loaded);
        emptyLabel.Text = "no results";
        emptyLabel.Visibility = Visibility.Collapsed;

        table.Configure = (cell, row) =>
        {
            if (row < 0 || row >= rows.Count) return;
            var shownRow = rows[row];
            shownRow.Hint = Hint(row);
            cell.Show(shownRow, showIcons && rowsHaveIcons);
        };
        table.SelectionChanged = () =>
        {
            // A click on another row leaves the menu's item behind.
            CloseMenu();
            OnSelect?.Invoke(SelectedIndex);
        };
        table.OnClick = row => OnSubmit?.Invoke(row);
        // Hovering over the list behind the ⌘K menu would close it.
        table.OnHover = row =>
        {
            if (!MenuOpen) Select(row, table);
        };
        // The Ctrl+1…Ctrl+9 hints follow the rows as the list scrolls.
        table.Scrolled = () =>
        {
            if (CommandHeld) UpdateHints();
        };

        detailText.Visibility = Visibility.Collapsed;
        detailText.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            detailScroller.Update(e.VerticalOffset, e.ViewportHeight, e.ExtentHeight);
            if (e.VerticalChange != 0 || e.ExtentHeightChange != 0) detailScroller.Flash();
        }));
        detailScroller.Scrolled += offset => detailText.ScrollToVerticalOffset(offset);
        detailMeasure.Visibility = Visibility.Hidden;
        detailMeasure.IsHitTestVisible = false;
        detailMeta.TextTrimming = TextTrimming.CharacterEllipsis;
        RenderOptions.SetBitmapScalingMode(detailImage, BitmapScalingMode.HighQuality);
        detailImageBox.Children.Add(detailImage);
        foreach (UIElement view in new UIElement[] { detailText, detailScroller, detailImageBox, detailMeta })
        {
            detailPane.Children.Add(view);
        }

        BuildMenu();
        foreach (UIElement view in new UIElement[]
                 {
                     detailMeasure, prompt, placeholder, queryField, headingLabel, spinner, separator, table, emptyLabel,
                     detailPane, menuBox,
                 })
        {
            root.Children.Add(view);
        }
        LayoutPanel();
    }

    private void BuildMenu()
    {
        menuBox.Effect = new DropShadowEffect
        {
            Color = Colors.Black,
            Opacity = 0.3,
            BlurRadius = 14,
            ShadowDepth = 4,
            Direction = 270,
        };
        menuBox.CornerRadius = new CornerRadius(PanelGeometry.MenuCornerRadius);
        menuBox.BorderThickness = new Thickness(1);
        menuBox.Child = menuContent;

        menuTable.Configure = (cell, row) =>
        {
            if (row < 0 || row >= menuShown.Count) return;
            var action = menuShown[row];
            var matches = Fuzzy.Positions(menuField.Text, action.Title);
            cell.Show(new PanelRow(action.Title, action.Key, matches: matches), iconColumn: false);
        };
        menuTable.OnClick = RunMenu;
        menuTable.OnHover = row => Select(row, menuTable);
        menuPlaceholder.Text = "search actions";
        menuField.TextChanged += (_, _) =>
        {
            if (settingText) return;
            UpdatePlaceholders();
            FilterMenu();
        };
        menuField.Loaded += (_, _) => Dispatcher.InvokeAsync(MeasureFieldInsets, DispatcherPriority.Loaded);
        foreach (UIElement view in new UIElement[] { menuTable, menuSeparator, menuPlaceholder, menuField })
        {
            menuContent.Children.Add(view);
        }
    }

    /// <summary>Where each field draws its first character, so text and placeholder line up with the Mac's.</summary>
    private void MeasureFieldInsets()
    {
        static Point Inset(TextBox box, Point fallback)
        {
            var rect = box.GetRectFromCharacterIndex(0);
            return rect.IsEmpty || double.IsNaN(rect.X) ? fallback : new Point(rect.X, rect.Y);
        }
        var (oldField, oldMenu) = (fieldInset, menuFieldInset);
        fieldInset = Inset(queryField, fieldInset);
        menuFieldInset = Inset(menuField, menuFieldInset);
        if (oldField != fieldInset || oldMenu != menuFieldInset)
        {
            LayoutPanel();
            if (MenuOpen) LayoutMenu();
        }
    }

    /// <summary>Sized for all of the item's actions, so filtering does not make it jump.</summary>
    private void LayoutMenu()
    {
        var count = menuActions.Count;
        var frame = PanelGeometry.Menu(count, PanelGeometry.Width, frameHeight);
        Place(menuBox, frame);
        menuContent.Width = Math.Max(0, frame.Width - 2);
        menuContent.Height = Math.Max(0, frame.Height - 2);
        var lineHeight = Font.LineHeight;
        var (list, line, filter) = PanelGeometry.MenuParts(count, lineHeight);
        // The border's 1 px sits inside the menu's frame.
        var shift = new Vector(-1, -1);
        Place(menuTable, Offset(list, shift));
        Place(menuSeparator, Offset(line, shift));
        PlaceField(menuField, menuFieldInset, Offset(filter, shift));
        Place(menuPlaceholder, Offset(filter, shift).Inset(PanelGeometry.LabelInset, 0));
    }

    private static Frame Offset(Frame frame, Vector by) => frame with { X = frame.X + by.X, Y = frame.Y + by.Y };

    /// <summary>Plain frame layout, as Panel.swift's: everything placed from the window's height.</summary>
    private void LayoutPanel()
    {
        var w = PanelGeometry.Width;
        var h = frameHeight;
        var pad = PanelGeometry.Pad;
        var inset = PanelGeometry.LabelInset;

        // The prompt and the query share a line height and a top, so they share a baseline.
        var lineHeight = QueryFont.LineHeight;
        var top = PanelGeometry.QueryTextTop(h, lineHeight);
        var x = pad;
        if (prompt.Visibility == Visibility.Visible)
        {
            var width = QueryFont.Width(prompt.Text) + 2 * inset;
            Place(prompt, new Frame(x + inset, top, width - 2 * inset, lineHeight));
            x += width + 4;
        }
        Place(spinner, PanelGeometry.Spinner(w, h));
        var fieldFrame = new Frame(x, top, PanelGeometry.FieldWidth(w, x), lineHeight);
        PlaceField(queryField, fieldInset, fieldFrame);
        Place(placeholder, fieldFrame.Inset(inset, 0));
        if (headingLabel.Visibility == Visibility.Visible)
        {
            var natural = QueryFont.Width(heading ?? "") + 2 * inset;
            var width = Math.Min(natural + 4, PanelGeometry.HeadingMaxWidth(w));
            SetHeadingText(width - 2 * inset);
            Place(headingLabel, new Frame(pad + inset, top, width - 2 * inset, lineHeight));
        }
        UpdatePlaceholders();
        Place(separator, PanelGeometry.Separator(w, h));
        separator.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        emptyLabel.Visibility = collapsed || layoutMode != PanelLayout.List || rows.Count > 0
            ? Visibility.Collapsed : Visibility.Visible;
        if (MenuOpen) LayoutMenu();
        if (collapsed)
        {
            table.Visibility = Visibility.Collapsed;
            detailPane.Visibility = Visibility.Collapsed;
            return;
        }

        var body = PanelGeometry.Body(w, h);
        Frame pane;
        switch (layoutMode)
        {
            case PanelLayout.List:
                table.Visibility = Visibility.Visible;
                detailPane.Visibility = Visibility.Collapsed;
                Place(table, body);
                var labelWidth = Font.Width(emptyLabel.Text);
                Place(emptyLabel, PanelGeometry.EmptyLabel(body, labelWidth + 2 * inset, Font.LineHeight).Inset(inset, 0));
                pane = new Frame(0, 0, detailPane.Width, detailPane.Height);
                break;
            case PanelLayout.Detail:
                table.Visibility = Visibility.Collapsed;
                detailPane.Visibility = Visibility.Visible;
                pane = PanelGeometry.DetailOnly(body);
                Place(detailPane, pane);
                break;
            default:
                table.Visibility = Visibility.Visible;
                detailPane.Visibility = Visibility.Visible;
                var (list, detail) = PanelGeometry.ListAndDetail(body);
                Place(table, list);
                Place(detailPane, detail);
                pane = detail;
                break;
        }
        if (double.IsNaN(pane.Width) || double.IsNaN(pane.Height) || !PanelGeometry.PaneFits(pane)) return;
        Place(detailMeta, PanelGeometry.Meta(pane.Width, pane.Height).Inset(inset, 0));
        var content = PanelGeometry.DetailContent(pane.Width, pane.Height);
        Place(detailText, content);
        Place(detailScroller, content);
        Place(detailImageBox, content.Inset(6, 6));
    }

    private static void Place(FrameworkElement view, Frame frame)
    {
        Canvas.SetLeft(view, frame.X);
        Canvas.SetTop(view, frame.Y);
        view.Width = Math.Max(0, frame.Width);
        view.Height = Math.Max(0, frame.Height);
    }

    /// <summary>A text field whose text, <paramref name="inset"/> into the box, starts where AppKit draws it in <paramref name="frame"/>.</summary>
    private static void PlaceField(TextBox box, Point inset, Frame frame)
    {
        var text = frame.Inset(PanelGeometry.LabelInset, 0);
        Place(box, new Frame(text.X - inset.X, text.Y - inset.Y, text.Width + 2 * inset.X, text.Height + 2 * inset.Y));
    }

    private void UpdatePlaceholders()
    {
        var browsing = heading != null && !searching;
        placeholder.Visibility = !browsing && queryField.Text.Length == 0 && placeholder.Text.Length > 0
            ? Visibility.Visible : Visibility.Collapsed;
        menuPlaceholder.Visibility = menuField.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Repaints in the current light or dark colours.</summary>
    private void ApplyTheme()
    {
        if (HasBackdrop)
        {
            Win32.SetAttribute(hwnd, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, Theme.IsDark ? 1 : 0);
        }
        else
        {
            background.Background = Theme.Background;
            outline.BorderBrush = Theme.Separator;
        }
        prompt.Foreground = Theme.SecondaryLabel;
        foreach (var box in new[] { queryField, menuField })
        {
            box.Foreground = Theme.Label;
            box.CaretBrush = Theme.Label;
        }
        placeholder.Foreground = Theme.Placeholder;
        menuPlaceholder.Foreground = Theme.Placeholder;
        separator.Background = Theme.Separator;
        menuSeparator.Background = Theme.Separator;
        emptyLabel.Foreground = Theme.TertiaryLabel;
        detailMeta.Foreground = Theme.TertiaryLabel;
        menuBox.Background = Theme.Popover;
        menuBox.BorderBrush = Theme.Separator;
        detailText.Foreground = Theme.Label;
        if (detailRuns != null) detailText.Document = Document(detailRuns);
        if (heading != null) LayoutPanel();
        var row = table.SelectedRow;
        table.ReloadData(rows.Count);
        if (row >= 0) table.SelectRow(row);
        menuTable.ReloadData(menuShown.Count);
        spinner.InvalidateVisual();
    }

    // MARK: - Keyboard

    private static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    /// <summary>The key of <paramref name="e"/>, looking through Alt (System) and dead keys.</summary>
    private static Key RealKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key,
    };

    private static KeyStroke Stroke(Key key, bool repeat)
    {
        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        var mapped = Win32.MapVirtualKey(vk, Win32.MAPVK_VK_TO_CHAR) & 0x7FFF;
        var mods = Keyboard.Modifiers;
        return new KeyStroke(
            vk, mapped == 0 ? null : (char)mapped, mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Alt),
            mods.HasFlag(ModifierKeys.Shift), mods.HasFlag(ModifierKeys.Windows), repeat);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || e.Key == Key.ImeProcessed) return;
        var key = RealKey(e);
        if (IsModifier(key))
        {
            ModifiersChanged(key, down: true);
            return;
        }
        var stroke = Stroke(key, e.IsRepeat);
        if (stroke.Control)
        {
            chordUsed = true;
            CancelHintTimer();
        }
        if (stroke.IsChord && (OnRecord?.Invoke(stroke) == true || OnHotkey?.Invoke(stroke) == true))
        {
            e.Handled = true;
            return;
        }
        var editingField = queryField.IsKeyboardFocused;
        var editingMenu = menuField.IsKeyboardFocused;
        // Esc from anywhere else, like the selectable detail text after a click. The query fields
        // handle it themselves below.
        if (key == Key.Escape && stroke.Plain && !editingField && !editingMenu)
        {
            if (MenuOpen) CloseMenu();
            else OnCancel?.Invoke();
            e.Handled = true;
            return;
        }
        if (stroke.Control && PerformKeyEquivalent(key, stroke))
        {
            e.Handled = true;
            return;
        }
        if (editingMenu)
        {
            e.Handled = MenuCommand(key, stroke);
        }
        else if (editingField)
        {
            e.Handled = FieldCommand(key, stroke);
        }
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        var key = RealKey(e);
        if (IsModifier(key)) ModifiersChanged(key, down: false);
    }

    /// <summary>Ctrl+K, Ctrl+1…9 and the mode's shortcuts, before the field sees the key.</summary>
    private bool PerformKeyEquivalent(Key key, KeyStroke stroke)
    {
        if (stroke.ControlOnly && key == Key.K)
        {
            if (MenuOpen) CloseMenu();
            else OpenMenu();
            return true;
        }
        if (stroke.RowDigit is { } digit && !MenuOpen)
        {
            SelectVisible(digit - 1);
            return true;
        }
        // Shortcuts still act on the selected item while the menu is open.
        if (OnKey?.Invoke(stroke, SelectedIndex) == true)
        {
            CloseMenu();
            return true;
        }
        return false;
    }

    /// <summary>The query field's keys: <c>control(_:textView:doCommandBy:)</c>.</summary>
    private bool FieldCommand(Key key, KeyStroke stroke)
    {
        var bare = !stroke.Control && !stroke.Alt && !stroke.Win;
        switch (key)
        {
            case Key.Up when stroke.Plain:
                if (OnHistory?.Invoke(-1) != true) Move(-1);
                return true;
            case Key.Down when stroke.Plain:
                if (OnHistory?.Invoke(1) != true) Move(1);
                return true;
            case Key.PageUp when stroke.Plain:
                Move(-8);
                return true;
            case Key.PageDown when stroke.Plain:
                Move(8);
                return true;
            case Key.Enter when bare:
                OnSubmit?.Invoke(SelectedIndex);
                return true;
            case Key.Tab when bare:
                // Unlike the Mac's field, which hands an unwanted Tab on, it never moves the focus.
                if (!stroke.Shift) OnTab?.Invoke(SelectedIndex);
                return true;
            case Key.Escape when stroke.Plain:
                if (searching) EndSearch();
                else OnCancel?.Invoke();
                return true;
            case Key.Back when stroke.Plain && searching && queryField.Text.Length == 0:
                EndSearch();
                return true;
            default:
                return false;
        }
    }

    private bool MenuCommand(Key key, KeyStroke stroke)
    {
        var bare = !stroke.Control && !stroke.Alt && !stroke.Win;
        switch (key)
        {
            case Key.Up when stroke.Plain:
                Step(menuTable, -1);
                return true;
            case Key.Down when stroke.Plain:
                Step(menuTable, 1);
                return true;
            case Key.Enter when bare:
                RunMenu(menuTable.SelectedRow);
                return true;
            case Key.Escape when stroke.Plain:
                CloseMenu();
                return true;
            case Key.Tab:
                return true;
            default:
                return false;
        }
    }

    /// <summary>Keeps the query on one line: pasted line breaks become spaces.</summary>
    private void OneLinePaste(object sender, DataObjectPastingEventArgs e)
    {
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText) is not string text || !text.Any(SwiftText.IsNewline)) return;
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, OneLine(text));
        e.DataObject = data;
    }

    private static string OneLine(string text) =>
        string.Join(" ", text.Split(text.Where(SwiftText.IsNewline).Distinct().ToArray(), StringSplitOptions.RemoveEmptyEntries));

    private void FieldChanged()
    {
        UpdatePlaceholders();
        if (settingText) return;
        if (queryField.Text.Any(SwiftText.IsNewline)) SetText(queryField, OneLine(queryField.Text));
        // Under a heading, keys do nothing until `/` starts a search.
        if (heading != null && !searching)
        {
            var typed = queryField.Text;
            SetText(queryField, "");
            if (typed == "/")
            {
                searching = true;
                ApplyHeading();
            }
            return;
        }
        OnQuery?.Invoke(queryField.Text);
    }

    /// <summary>Sets a field's text as code does, without reporting it as typing; the cursor goes to the end.</summary>
    private void SetText(TextBox box, string text)
    {
        if (box.Text == text) return;
        settingText = true;
        try
        {
            box.Text = text;
            box.CaretIndex = text.Length;
        }
        finally
        {
            settingText = false;
        }
        UpdatePlaceholders();
    }

    private void Move(int delta)
    {
        if (layoutMode == PanelLayout.Detail)
        {
            var line = Font.Family.LineSpacing * Font.Size;
            var y = detailText.VerticalOffset + delta * 3 * line;
            var max = Math.Max(0, detailText.ExtentHeight - detailText.ViewportHeight);
            detailText.ScrollToVerticalOffset(Math.Min(Math.Max(0, y), max));
            return;
        }
        Step(table, delta);
    }

    private static void Step(HoverTable table, int delta)
    {
        var count = table.Count;
        if (count <= 0) return;
        Select(Math.Min(Math.Max(table.SelectedRow + delta, 0), count - 1), table);
    }

    private static void Select(int row, HoverTable table)
    {
        if (row == table.SelectedRow) return;
        table.SelectRow(row);
        table.ScrollRowToVisible(row);
    }

    // MARK: - Row shortcuts

    /// <summary>Selects the <paramref name="offset"/>th row from the top of the list, as ↑ ↓ would.</summary>
    private void SelectVisible(int offset)
    {
        if (collapsed || layoutMode == PanelLayout.Detail) return;
        var row = table.FirstVisibleRow + offset;
        if (row >= 0 && row < rows.Count) Select(row, table);
    }

    /// <summary>The hint for <paramref name="row"/>: its shortcut while Ctrl is held, else its own.</summary>
    private string Hint(int row)
    {
        var offset = row - table.FirstVisibleRow;
        if (!CommandHeld || MenuOpen || offset < 0 || offset >= 9) return rows[row].Hint;
        return Shortcut.Row(offset + 1);
    }

    /// <summary>Starts the hint delay when Ctrl alone goes down, hides the hints otherwise.</summary>
    private void ModifiersChanged(Key changed, bool down)
    {
        bool Down(Key a, Key b) =>
            a == changed || b == changed ? down || Keyboard.IsKeyDown(a == changed ? b : a) : Keyboard.IsKeyDown(a) || Keyboard.IsKeyDown(b);
        var control = Down(Key.LeftCtrl, Key.RightCtrl);
        var alt = Down(Key.LeftAlt, Key.RightAlt);
        var shift = Down(Key.LeftShift, Key.RightShift);
        var win = Down(Key.LWin, Key.RWin);
        if (!control) chordUsed = false;
        if (!(control && !alt && !shift && !win) || chordUsed)
        {
            CancelHintTimer();
            CommandHeld = false;
            return;
        }
        if (CommandHeld || hintTimer != null) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(PanelGeometry.HintDelay) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            hintTimer = null;
            CommandHeld = true;
        };
        hintTimer = timer;
        timer.Start();
    }

    private void CancelHintTimer()
    {
        hintTimer?.Stop();
        hintTimer = null;
    }

    private void ResetHints(bool chordUsed)
    {
        CancelHintTimer();
        this.chordUsed = chordUsed;
        CommandHeld = false;
    }

    /// <summary>Redraws the hints of every row on screen, e.g. when Ctrl goes down or up.</summary>
    private void UpdateHints()
    {
        table.EnumerateAvailableRows((cell, row) =>
        {
            if (row >= 0 && row < rows.Count) cell.SetHint(Hint(row));
        });
    }

    // MARK: - Action menu

    private void OpenMenu()
    {
        if (collapsed) return;
        var actions = OnActions?.Invoke(SelectedIndex) ?? [];
        if (actions.Count == 0) return;
        menuActions = actions;
        SetText(menuField, "");
        menuBox.Visibility = Visibility.Visible;
        LayoutMenu();
        FilterMenu();
        UpdateHints();
        Fit();
        Keyboard.Focus(menuField);
    }

    /// <summary>Hides the menu and puts the cursor back at the end of the query.</summary>
    private void CloseMenu()
    {
        if (!MenuOpen) return;
        menuBox.Visibility = Visibility.Collapsed;
        menuActions = [];
        menuShown = [];
        UpdateHints();
        Fit();
        Keyboard.Focus(queryField);
        queryField.CaretIndex = queryField.Text.Length;
    }

    private void FilterMenu()
    {
        menuShown = menuActions.Where(a => Fuzzy.Score(menuField.Text, a.Title) != null).ToList();
        menuTable.ReloadData(menuShown.Count);
        if (menuShown.Count == 0)
        {
            menuTable.DeselectAll();
        }
        else
        {
            menuTable.SelectRow(0);
            menuTable.ScrollRowToVisible(0);
        }
    }

    private void RunMenu(int index)
    {
        if (index < 0 || index >= menuShown.Count) return;
        var action = menuShown[index];
        CloseMenu();
        action.Run();
    }
}
