namespace Lx.Core.Tests;

// The pure logic behind the Windows app (src/Lx): key mapping, shortcut names, the panel's
// geometry, the Start menu scan and how scripts run. No Swift original; the expected values
// come from Panel.swift's frames and the Mac's key handling.

public class KeyStrokeTests
{
    private static KeyStroke Ctrl(uint vk, char? character = null, bool shift = false) =>
        new(vk, character, Control: true, Alt: false, Shift: shift, Win: false);

    [Fact]
    public void ChordsAndPlainKeys()
    {
        Assert.True(Ctrl('K', 'K').IsChord);
        Assert.True(new KeyStroke('K', 'K', false, true, false, false).IsChord);
        Assert.True(new KeyStroke('K', 'K', false, false, false, true).IsChord);
        Assert.False(new KeyStroke('K', 'K', false, false, true, false).IsChord);
        Assert.True(new KeyStroke(KeyStroke.Up, null, false, false, false, false).Plain);
        Assert.False(new KeyStroke(KeyStroke.Up, null, false, false, true, false).Plain);
        Assert.True(Ctrl('K').ControlOnly);
        Assert.False(Ctrl('K', shift: true).ControlOnly);
    }

    [Fact]
    public void RowDigitsAreCtrlOneToNine()
    {
        Assert.Equal(1, Ctrl('1').RowDigit);
        Assert.Equal(9, Ctrl('9').RowDigit);
        Assert.Equal(3, Ctrl(KeyStroke.Numpad0 + 3).RowDigit);
        Assert.Null(Ctrl('0').RowDigit);
        Assert.Null(Ctrl(KeyStroke.Numpad0).RowDigit);
        Assert.Null(Ctrl('1', shift: true).RowDigit);
        Assert.Null(new KeyStroke('1', '1', false, false, false, false).RowDigit);
    }

    [Fact]
    public void HotkeyOfAKeyPress()
    {
        var altSpace = new KeyStroke(0x20, ' ', false, true, false, false).Hotkey;
        Assert.Equal(Hotkey.Parse("alt+space", Platform.Windows), altSpace);
        // Ctrl is what cmd parses to on Windows, so ⌘, in a Mac-style config matches Ctrl+,.
        Assert.Equal(Hotkey.Parse("cmd+,", Platform.Windows), Ctrl(0xBC, ',').Hotkey);
        Assert.Equal(Hotkey.Parse("ctrl+shift+v", Platform.Windows), Ctrl('V', 'V', shift: true).Hotkey);
        Assert.Equal(Hotkey.Parse("win+f1", Platform.Windows), new KeyStroke(0x70, null, false, false, false, true).Hotkey);
        // No modifier, or a key lx cannot bind.
        Assert.Null(new KeyStroke('K', 'K', false, false, false, false).Hotkey);
        Assert.Null(Ctrl(0x91).Hotkey);
    }

    [Fact]
    public void FromWin32RoundTripsEveryBindableKey()
    {
        foreach (var text in new[] { "ctrl+a", "alt+z", "shift+ctrl+0", "ctrl+f12", "alt+return", "ctrl+delete", "ctrl+/" })
        {
            var hotkey = Hotkey.Parse(text, Platform.Windows);
            Assert.Equal(hotkey, Hotkey.FromWin32(hotkey.Win32VirtualKey!.Value, hotkey.Win32Modifiers));
        }
        Assert.Null(Hotkey.FromWin32('A', 0));
    }

    [Fact]
    public void PlatformText()
    {
        var hotkey = Hotkey.Parse("ctrl+opt+shift+t", Platform.Windows);
        Assert.Equal("ctrl+alt+shift+t", hotkey.PlatformText(Platform.Windows));
        Assert.Equal("ctrl+opt+shift+t", hotkey.PlatformText(Platform.Mac));
        Assert.Equal("alt+space", Hotkey.Parse("opt+space", Platform.Windows).PlatformText(Platform.Windows));
        Assert.Equal("ctrl+win+k", Hotkey.Parse("win+cmd+k", Platform.Windows).PlatformText(Platform.Windows));
        foreach (var text in new[] { "ctrl+alt+shift+t", "alt+space", "ctrl+win+k" })
        {
            Assert.Equal(text, Hotkey.Parse(text, Platform.Windows).PlatformText(Platform.Windows));
        }
    }
}

public class ShortcutTests
{
    [Fact]
    public void Labels()
    {
        Assert.Equal("Enter", Shortcut.Enter(Platform.Windows));
        Assert.Equal("↵", Shortcut.Enter(Platform.Mac));
        Assert.Equal("Esc", Shortcut.Escape(Platform.Windows));
        Assert.Equal("Ctrl+P", Shortcut.Command('p', Platform.Windows));
        Assert.Equal("⌘P", Shortcut.Command('p', Platform.Mac));
        Assert.Equal("Ctrl+Backspace", Shortcut.Command('⌫', Platform.Windows));
        Assert.Equal("Ctrl+Enter", Shortcut.Command('↵', Platform.Windows));
        Assert.Equal("Ctrl+Shift+C", Shortcut.ShiftCommand('c', Platform.Windows));
        Assert.Equal("⇧⌘C", Shortcut.ShiftCommand('c', Platform.Mac));
        Assert.Equal("Ctrl+3", Shortcut.Row(3, Platform.Windows));
        Assert.Equal("⌘3", Shortcut.Row(3, Platform.Mac));
    }

    [Fact]
    public void MatchesCtrlChords()
    {
        var ctrlP = new KeyStroke('P', 'P', true, false, false, false);
        Assert.True(Shortcut.Matches('p', false, ctrlP));
        Assert.False(Shortcut.Matches('p', true, ctrlP));
        Assert.False(Shortcut.Matches('o', false, ctrlP));
        Assert.True(Shortcut.Matches('p', true, ctrlP with { Shift = true }));
        Assert.False(Shortcut.Matches('p', false, ctrlP with { Alt = true }));
        Assert.False(Shortcut.Matches('p', false, ctrlP with { Control = false }));
        Assert.True(Shortcut.Matches('⌫', false, new KeyStroke(KeyStroke.Back, '\b', true, false, false, false)));
        Assert.True(Shortcut.Matches('↵', false, new KeyStroke(KeyStroke.Return, '\r', true, false, false, false)));
        Assert.False(Shortcut.Matches('↵', false, new KeyStroke(KeyStroke.Back, '\b', true, false, false, false)));
    }
}

public class PanelGeometryTests
{
    [Fact]
    public void HeightGrowsWithTheContent()
    {
        Assert.Equal(52, PanelGeometry.CurrentHeight(true, PanelLayout.List, 5, 0, null));
        // One row at least, so "no results" has room.
        Assert.Equal(52 + 10 + 26, PanelGeometry.CurrentHeight(false, PanelLayout.List, 0, 0, null));
        Assert.Equal(52 + 10 + 3 * 26, PanelGeometry.CurrentHeight(false, PanelLayout.List, 3, 0, null));
        Assert.Equal(380, PanelGeometry.CurrentHeight(false, PanelLayout.List, 40, 0, null));
        Assert.Equal(380, PanelGeometry.CurrentHeight(false, PanelLayout.ListAndDetail, 1, 0, null));
        Assert.Equal(Math.Round(52 + 10 + 40.4 + 22), PanelGeometry.CurrentHeight(false, PanelLayout.Detail, 0, 40.4, null));
        Assert.Equal(125, PanelGeometry.CurrentHeight(false, PanelLayout.Detail, 0, 40.5, null));
        // The ⌘K menu makes room for itself.
        var menu = PanelGeometry.MenuListHeight(3) + PanelGeometry.MenuFieldHeight;
        Assert.Equal(52 + 10 + menu + 8, PanelGeometry.CurrentHeight(false, PanelLayout.List, 1, 0, menu));
    }

    [Fact]
    public void QueryLine()
    {
        Assert.Equal(new Frame(0, 51, 680, 1), PanelGeometry.Separator(680, 380));
        Assert.Equal(new Frame(0, 51, 680, 1), PanelGeometry.Separator(680, 52 + 10 + 26));
        Assert.Equal(new Frame(648, 18, 16, 16), PanelGeometry.Spinner(680, 380));
        Assert.Equal(15, PanelGeometry.QueryTextTop(380, 22));
        Assert.Equal(680 - 16 - 16 - 16 - 8, PanelGeometry.FieldWidth(680, 16));
        Assert.Equal(680 - 32 - 16 - 8, PanelGeometry.HeadingMaxWidth(680));
    }

    [Fact]
    public void BodyAndPanes()
    {
        var body = PanelGeometry.Body(680, 380);
        Assert.Equal(new Frame(6, 56, 668, 318), body);
        var (list, detail) = PanelGeometry.ListAndDetail(body);
        Assert.Equal(new Frame(6, 56, 334, 318), list);
        Assert.Equal(new Frame(350, 56, 318, 318), detail);
        Assert.Equal(new Frame(12, 56, 656, 318), PanelGeometry.DetailOnly(body));
        Assert.Equal(new Frame(6, 300, 306, 18), PanelGeometry.Meta(318, 318));
        Assert.Equal(new Frame(0, 0, 318, 296), PanelGeometry.DetailContent(318, 318));
        Assert.True(PanelGeometry.PaneFits(detail));
        Assert.False(PanelGeometry.PaneFits(new Frame(0, 0, 100, 30)));
        Assert.Equal(new Frame(16, 59, 80, 20), PanelGeometry.EmptyLabel(body, 80, 20));
        Assert.Equal(656, PanelGeometry.DetailTextViewWidth());
    }

    [Fact]
    public void DetailColumns()
    {
        Assert.Equal((int)((680 - 24 - 22) / 9.0), PanelGeometry.DetailColumns(9));
        Assert.Equal(20, PanelGeometry.DetailColumns(100));
    }

    [Fact]
    public void Rows()
    {
        Assert.Equal(0, PanelGeometry.FirstVisibleRow(0, 10));
        Assert.Equal(0, PanelGeometry.FirstVisibleRow(12, 10));
        Assert.Equal(1, PanelGeometry.FirstVisibleRow(13, 10));
        Assert.Equal(0, PanelGeometry.FirstVisibleRow(500, 10));
        Assert.Equal(0, PanelGeometry.ScrollToVisible(0, 0, 100));
        Assert.Equal(5 * 26 + 26 - 100, PanelGeometry.ScrollToVisible(5, 0, 100));
        Assert.Equal(26, PanelGeometry.ScrollToVisible(1, 60, 100));
        Assert.Equal(40, PanelGeometry.ScrollToVisible(2, 40, 100));
        Assert.Equal(0, PanelGeometry.ClampOffset(-5, 200, 100));
        Assert.Equal(100, PanelGeometry.ClampOffset(150, 200, 100));
        Assert.Equal(0, PanelGeometry.ClampOffset(30, 50, 100));
        Assert.Equal(new Frame(2, 53, 330, 24), PanelGeometry.Selection(2, 334));
    }

    [Fact]
    public void RowCell()
    {
        var (hint, icon, title) = PanelGeometry.RowCell(334, 40, iconColumn: true, textHeight: 18);
        Assert.Equal(new Frame(334 - 40 - 10, 4, 40, 18), hint);
        Assert.Equal(new Frame(10, 4, 18, 18), icon);
        Assert.Equal(new Frame(36, 4, 334 - 40 - 36 - 20, 18), title);
        // A long hint gets at most 45% of the row; no hint, no room for one.
        (hint, _, title) = PanelGeometry.RowCell(200, 500, iconColumn: false, textHeight: 18);
        Assert.Equal(90, hint.Width);
        Assert.Equal(new Frame(10, 4, 200 - 90 - 10 - 20, 18), title);
        (hint, _, title) = PanelGeometry.RowCell(200, 0, iconColumn: false, textHeight: 18);
        Assert.Equal(0, hint.Width);
        Assert.Equal(170, title.Width);
    }

    [Fact]
    public void Menu()
    {
        Assert.Equal(3 * 26 + 8, PanelGeometry.MenuListHeight(3));
        Assert.Equal(8 * 26 + 8, PanelGeometry.MenuListHeight(12));
        var height = 3 * 26 + 8 + 36;
        Assert.Equal(new Frame(680 - 280 - 14, 380 - 14 - height, 280, height), PanelGeometry.Menu(3, 680, 380));
        var (list, separator, field) = PanelGeometry.MenuParts(3, 18);
        Assert.Equal(new Frame(4, 4, 272, 3 * 26), list);
        Assert.Equal(new Frame(0, height - 37, 280, 1), separator);
        Assert.Equal(new Frame(14, height - 9 - 18, 252, 18), field);
    }

    [Fact]
    public void Placement()
    {
        var work = new Frame(0, 0, 1920, 1040);
        Assert.Equal((620.0, 1040.0 / 3), PanelGeometry.Origin(work));
        var second = new Frame(1920, 100, 1280, 900);
        Assert.Equal((1920 + 640 - 340.0, 400.0), PanelGeometry.Origin(second));

        var (window, label) = PanelGeometry.Toast(work, 100, 20);
        Assert.Equal(new Frame(960 - 68, 1040 - 130 - 40, 136, 40), window);
        Assert.Equal(new Frame(18, 10, 100, 20), label);
        (window, _) = PanelGeometry.Toast(work, 5000, 20);
        Assert.Equal(1920 * 0.6 + 36, window.Width);
    }

    [Fact]
    public void FlippedFrames()
    {
        Assert.Equal(new Frame(1, 80, 3, 10), Frame.Flipped(1, 10, 3, 10, 100));
        var frame = new Frame(10, 20, 30, 40);
        Assert.Equal(40, frame.MaxX);
        Assert.Equal(60, frame.MaxY);
        Assert.Equal(25, frame.MidX);
        Assert.Equal(new Frame(12, 23, 26, 34), frame.Inset(2, 3));
    }
}

public sealed class StartMenuTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lx-startmenu-" + Guid.NewGuid().ToString("N"));

    public StartMenuTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    private string Touch(params string[] parts)
    {
        var path = Path.Combine([root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void FindsShortcutsSkippingUninstallers()
    {
        var common = Path.Combine(root, "common");
        var user = Path.Combine(root, "user");
        var notepad = Touch("common", "Accessories", "Notepad.lnk");
        Touch("common", "Accessories", "readme.txt");
        Touch("common", "Tool", "Uninstall Tool.lnk");
        Touch("common", "Tool", "Tool Uninstaller.LNK");
        var tool = Touch("common", "Tool", "Tool.lnk");
        Touch("common", ".hidden", "Secret.lnk");
        Touch("common", ".Hidden.lnk");
        var terminal = Touch("user", "Terminal.lnk");
        Touch("user", "notepad.lnk");

        var apps = StartMenuApps.Scan([common, user]);
        Assert.Equal(
            [new AppItem("Notepad", notepad), new AppItem("Tool", tool), new AppItem("Terminal", terminal)],
            apps);
        Assert.Equal(apps, new StartMenuApps([common, user]).Scan());
        Assert.Equal([common, user], ((IAppSource)new StartMenuApps([common, user])).Folders);
    }

    [Fact]
    public void StopsAtTheDepthAndSkipsMissingFolders()
    {
        var deep = Touch("a", "b", "c", "Deep.lnk");
        Assert.Empty(StartMenuApps.Scan([root], depth: 3));
        Assert.Equal([new AppItem("Deep", deep)], StartMenuApps.Scan([root], depth: 4));
        Assert.Empty(StartMenuApps.Scan([Path.Combine(root, "missing")]));
    }

    [Fact]
    public void Uninstallers()
    {
        Assert.True(StartMenuApps.IsUninstaller("Uninstall Foo"));
        Assert.True(StartMenuApps.IsUninstaller("Foo UNINSTALLER"));
        Assert.False(StartMenuApps.IsUninstaller("Install Helper"));
    }
}

public class ScriptLauncherTests
{
    [Fact]
    public void WhatRuns()
    {
        const string pathExt = ".COM;.EXE;.BAT;.CMD;.VBS;.JS;.MSC";
        Assert.True(ScriptLauncher.IsRunnable(@"C:\s\hello.cmd", pathExt, hasPython: false));
        Assert.True(ScriptLauncher.IsRunnable(@"C:\s\hello.BAT", pathExt, hasPython: false));
        Assert.True(ScriptLauncher.IsRunnable(@"C:\s\hello.ps1", pathExt, hasPython: false));
        Assert.True(ScriptLauncher.IsRunnable(@"C:\s\hello.vbs", pathExt, hasPython: false));
        Assert.False(ScriptLauncher.IsRunnable(@"C:\s\hello.py", pathExt, hasPython: false));
        Assert.True(ScriptLauncher.IsRunnable(@"C:\s\hello.py", pathExt, hasPython: true));
        Assert.False(ScriptLauncher.IsRunnable(@"C:\s\notes.txt", pathExt, hasPython: true));
        Assert.False(ScriptLauncher.IsRunnable(@"C:\s\console.msc", pathExt, hasPython: true));
        Assert.False(ScriptLauncher.IsRunnable(@"C:\s\hello", pathExt, hasPython: true));
        Assert.True(ScriptLauncher.IsRunnable(@"C:\s\hello.cmd", null, hasPython: false));
    }

    [Fact]
    public void HowItRuns()
    {
        string? Find(string name) => name switch
        {
            "powershell.exe" => @"C:\ps\powershell.exe",
            "python.exe" => @"C:\py\python.exe",
            "cscript.exe" => @"C:\w\cscript.exe",
            _ => null,
        };
        var ps = ScriptLauncher.Command(@"C:\s\a.ps1", "x y", Find)!.Value;
        Assert.Equal(@"C:\ps\powershell.exe", ps.FileName);
        Assert.Equal(["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", @"C:\s\a.ps1", "x y"], ps.Arguments);
        var py = ScriptLauncher.Command(@"C:\s\a.py", "q", Find)!.Value;
        Assert.Equal(@"C:\py\python.exe", py.FileName);
        Assert.Equal([@"C:\s\a.py", "q"], py.Arguments);
        Assert.Null(ScriptLauncher.Command(@"C:\s\a.py", "q", _ => null));
        var vbs = ScriptLauncher.Command(@"C:\s\a.vbs", "q", Find)!.Value;
        Assert.Equal(["//nologo", @"C:\s\a.vbs", "q"], vbs.Arguments);
        var cmd = ScriptLauncher.Command(@"C:\s\a.cmd", "", Find)!.Value;
        Assert.Equal(@"C:\s\a.cmd", cmd.FileName);
        Assert.Equal([""], cmd.Arguments);
        // Without the interpreter on PATH, Windows finds PowerShell itself.
        Assert.Equal("powershell.exe", ScriptLauncher.Command(@"C:\s\a.ps1", "", _ => null)!.Value.FileName);
    }

    [Fact]
    public void FindsProgramsOnPath()
    {
        var sep = Path.PathSeparator;
        var dirs = $"/a{sep} \"/b\" {sep}{sep}/c";
        var files = new HashSet<string> { Path.Combine("/b", "py.exe"), Path.Combine("/c", "tool.CMD"), Path.Combine("/a", "x.exe") };
        Assert.Equal(Path.Combine("/b", "py.exe"), ScriptLauncher.FindOnPath("py.exe", dirs, null, files.Contains));
        Assert.Equal(Path.Combine("/c", "tool.CMD"), ScriptLauncher.FindOnPath("tool", dirs, ".EXE;.CMD", files.Contains));
        Assert.Null(ScriptLauncher.FindOnPath("tool", dirs, ".EXE", files.Contains));
        Assert.Equal(Path.Combine("/a", "x.exe"), ScriptLauncher.FindOnPath("x.exe", dirs, ".EXE", files.Contains));
        Assert.Null(ScriptLauncher.FindOnPath("x", null, null, files.Contains));
    }
}
