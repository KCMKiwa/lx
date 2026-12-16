using System.ComponentModel;
using System.Windows.Interop;
using Lx.Core;

namespace Lx;

/// <summary>
/// Global hotkeys through <c>RegisterHotKey</c>, which needs no permissions; Carbon's
/// <c>RegisterEventHotKey</c> on the Mac. The keys arrive as <c>WM_HOTKEY</c> at a message-only
/// window on the UI thread.
/// </summary>
internal sealed class HotkeyCenter : IDisposable
{
    private readonly HwndSource window;
    private readonly Dictionary<int, System.Action> actions = [];

    public HotkeyCenter()
    {
        window = CreateWindow();
        window.AddHook(WndProc);
    }

    /// <summary>A message-only window, or else a top-level one that is never shown.</summary>
    private static HwndSource CreateWindow()
    {
        var parameters = new HwndSourceParameters("lx hotkeys") { WindowStyle = 0, Width = 0, Height = 0 };
        try
        {
            var messageOnly = parameters;
            messageOnly.ParentWindow = Win32.HWND_MESSAGE;
            return new HwndSource(messageOnly);
        }
        catch (Win32Exception)
        {
            return new HwndSource(parameters);
        }
    }

    /// <summary>Registers <paramref name="hotkey"/>; returns false when the system refuses it (already taken).</summary>
    public bool Register(Hotkey hotkey, System.Action action)
    {
        if (hotkey.Win32VirtualKey is not { } key) return false;
        var id = actions.Count + 1;
        // MOD_NOREPEAT: a held hotkey fires once, as Carbon's does.
        if (!Win32.RegisterHotKey(window.Handle, id, hotkey.Win32Modifiers | Win32.MOD_NOREPEAT, key)) return false;
        actions[id] = action;
        return true;
    }

    public void UnregisterAll()
    {
        foreach (var id in actions.Keys) Win32.UnregisterHotKey(window.Handle, id);
        actions.Clear();
    }

    public void Dispose()
    {
        UnregisterAll();
        window.Dispose();
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == Win32.WM_HOTKEY && actions.TryGetValue((int)wParam.ToInt64(), out var action))
        {
            handled = true;
            action();
        }
        return IntPtr.Zero;
    }
}
