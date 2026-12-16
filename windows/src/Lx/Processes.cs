using System.Diagnostics;

namespace Lx;

/// <summary>
/// The running apps, as <c>NSWorkspace.runningApplications</c> lists them on the Mac: on Windows,
/// the processes with a window on the taskbar or in Alt+Tab. Call on the UI thread.
/// </summary>
internal static class Processes
{
    /// <summary>A running app: its process and its top-level windows, frontmost first.</summary>
    public sealed record App(int Pid, IReadOnlyList<IntPtr> Windows)
    {
        /// <summary>Every window is minimized: the nearest thing to the Mac's hidden app.</summary>
        public bool Hidden => Windows.All(Win32.IsIconic);
    }

    /// <summary>The apps with windows, in the order of their frontmost window, without lx.</summary>
    public static List<App> Running()
    {
        var own = Environment.ProcessId;
        var order = new List<int>();
        var windows = new Dictionary<int, List<IntPtr>>();
        Win32.EnumWindowsProc callback = (hwnd, _) =>
        {
            if (!IsAppWindow(hwnd)) return true;
            var pid = Owner(hwnd);
            if (pid == 0 || pid == own) return true;
            if (!windows.TryGetValue(pid, out var list))
            {
                list = [];
                windows[pid] = list;
                order.Add(pid);
            }
            list.Add(hwnd);
            return true;
        };
        Win32.EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return order.Select(pid => new App(pid, windows[pid])).ToList();
    }

    /// <summary>
    /// A window Alt+Tab would show: visible, not owned by another, not hidden by DWM, not a tool
    /// window (unless it asks for the taskbar) and with a title.
    /// </summary>
    private static bool IsAppWindow(IntPtr hwnd)
    {
        if (!Win32.IsWindowVisible(hwnd) || Win32.GetWindow(hwnd, Win32.GW_OWNER) != IntPtr.Zero) return false;
        var style = Win32.ExtendedStyle(hwnd);
        if ((style & Win32.WS_EX_TOOLWINDOW) != 0 && (style & Win32.WS_EX_APPWINDOW) == 0) return false;
        if (Win32.GetWindowTextLength(hwnd) == 0) return false;
        return !Win32.IsCloaked(hwnd);
    }

    /// <summary>
    /// The process a window stands for. A Store app's frame belongs to Application Frame Host; the app
    /// itself owns the window inside it. 0 for a frame without one (a suspended app's), which would
    /// otherwise stand for the host of every Store app.
    /// </summary>
    private static int Owner(IntPtr hwnd)
    {
        Win32.GetWindowThreadProcessId(hwnd, out var pid);
        if (Win32.ClassName(hwnd) != "ApplicationFrameWindow") return (int)pid;
        uint inner = 0;
        Win32.EnumWindowsProc callback = (child, _) =>
        {
            Win32.GetWindowThreadProcessId(child, out var childPid);
            if (childPid == pid || childPid == 0) return true;
            inner = childPid;
            return false;
        };
        Win32.EnumChildWindows(hwnd, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return (int)inner;
    }

    /// <summary>
    /// The app's name as Explorer shows it: its program's description, like "Google Chrome", else
    /// the program's name; null when the process is gone or out of reach.
    /// </summary>
    public static string? Name(int pid) => ImagePath(pid) is { } path ? Name(path) : ProcessName(pid);

    /// <summary>The description of the program at <paramref name="path"/>, else its file name.</summary>
    public static string Name(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            var description = info.FileDescription?.Trim();
            if (!string.IsNullOrEmpty(description)) return description;
        }
        catch (Exception e) when (e is FileNotFoundException or ArgumentException or IOException)
        {
        }
        return System.IO.Path.GetFileNameWithoutExtension(path);
    }

    /// <summary>The full path of the process's program, or null when Windows won't say.</summary>
    public static string? ImagePath(int pid)
    {
        try
        {
            return Win32.ImagePath(pid);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The process's short name, like <c>node</c>, as <c>lsof</c> names commands; null when it is gone.</summary>
    public static string? ProcessName(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The app whose window is in front, as the Mac's <c>frontmostApplication</c>; null for lx itself.</summary>
    public static string? Frontmost()
    {
        var window = Win32.GetForegroundWindow();
        if (window == IntPtr.Zero) return null;
        var pid = Owner(window);
        return pid == 0 || pid == Environment.ProcessId ? null : Name(pid);
    }

    /// <summary>Asks the app to quit, as closing each of its windows would; false when it took none of them.</summary>
    public static bool Quit(App app)
    {
        var asked = false;
        foreach (var window in app.Windows)
        {
            if (Win32.IsWindow(window) && Win32.PostMessage(window, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero)) asked = true;
        }
        return asked;
    }

    /// <summary>Ends the process at once; the reason when it could not.</summary>
    public static string? ForceQuit(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill();
            return null;
        }
        catch (ArgumentException)
        {
            return "No such process";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return e.Message;
        }
    }
}
