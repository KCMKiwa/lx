using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Lx;

/// <summary>
/// Sends Ctrl+V to the window that was in front. The Mac's panel never activates, so the app
/// behind it keeps the focus; a Windows window can only take the keyboard by activating, so
/// the panel remembers which window had it on opening and hands it back on closing. Sending
/// keys needs no permission on Windows, so nothing is asked.
/// </summary>
internal static class Paster
{
    private static IntPtr frontmost;

    /// <summary>Remembers the window in front, as the panel <paramref name="panel"/> opens.</summary>
    public static void RememberFrontmost(IntPtr panel)
    {
        var window = Win32.GetForegroundWindow();
        frontmost = window == panel ? IntPtr.Zero : window;
    }

    /// <summary>Gives the keyboard back to the window that had it before the panel opened.</summary>
    public static void RestoreFrontmost()
    {
        if (frontmost != IntPtr.Zero && Win32.IsWindow(frontmost)) Win32.SetForegroundWindow(frontmost);
    }

    /// <summary>Presses Ctrl+V in the window in front, once the panel has gone.</summary>
    public static void Paste()
    {
        // Give the panel a moment to go so the keys reach the app's own window.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.05) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            const ushort v = 0x56;
            var inputs = new[]
            {
                Win32.Key(Win32.VK_CONTROL, true), Win32.Key(v, true),
                Win32.Key(v, false), Win32.Key(Win32.VK_CONTROL, false),
            };
            if (Win32.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Win32.INPUT>()) != inputs.Length)
                Log.Error($"paste: SendInput failed ({Marshal.GetLastWin32Error()}), left the clip on the clipboard");
        };
        timer.Start();
    }
}

/// <summary>
/// The system clipboard. Another app may hold it open for a moment, which makes WPF throw, so
/// writes are retried a few times before giving up.
/// </summary>
internal static class Pasteboard
{
    public static bool SetString(string text) => Write(() => Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true));

    public static bool SetObjects(IDataObject objects) => Write(() => Clipboard.SetDataObject(objects, true));

    private static bool Write(System.Action write)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                write();
                return true;
            }
            catch (COMException e) when (attempt < 5)
            {
                Log.Info($"clipboard busy ({e.HResult:X8}), retrying");
                Thread.Sleep(20);
            }
            catch (Exception e)
            {
                Log.Error($"clipboard: {e.Message}");
                return false;
            }
        }
    }
}
