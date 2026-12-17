using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lx;

/// <summary>What <c>NSWorkspace</c> does for lx on the Mac: open files, apps and URLs, show files, find icons.</summary>
internal static class Workspace
{
    /// <summary>Opens a file, app, shortcut or URL as Explorer would. False when nothing could open it.</summary>
    public static bool Open(Uri url)
    {
        var target = url.IsFile ? url.LocalPath : url.AbsoluteUri;
        return Open(target);
    }

    /// <summary>Opens <paramref name="target"/>, a path or URL, through the shell.</summary>
    public static bool Open(string target, string? arguments = null)
    {
        try
        {
            var info = new ProcessStartInfo(target) { UseShellExecute = true };
            if (arguments != null) info.Arguments = arguments;
            Process.Start(info)?.Dispose();
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            Log.Error($"open {target}: {e.Message}");
            return false;
        }
    }

    /// <summary>Shows the file in Explorer, selected: <c>activateFileViewerSelecting</c>.</summary>
    public static void Reveal(Uri url)
    {
        var path = url.IsFile ? url.LocalPath : url.ToString();
        Open("explorer.exe", $"/select,\"{path}\"");
    }

    /// <summary>The program that opens files with <paramref name="extension"/>, like ".toml"; null when none does.</summary>
    public static string? DefaultApp(string extension)
    {
        try
        {
            uint length = 0;
            Win32.AssocQueryString(Win32.ASSOCF_INIT_IGNOREUNKNOWN, Win32.ASSOCSTR_EXECUTABLE, extension, null, null, ref length);
            if (length == 0) return null;
            var buffer = new char[length];
            if (Win32.AssocQueryString(
                    Win32.ASSOCF_INIT_IGNOREUNKNOWN, Win32.ASSOCSTR_EXECUTABLE, extension, null, buffer, ref length) != 0)
            {
                return null;
            }
            var app = new string(buffer, 0, (int)Math.Max(0, length - 1));
            return app.Length == 0 ? null : app;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// The shell's icon for <paramref name="path"/>, 48 px where the shell has it, else 32 px;
    /// <c>NSWorkspace.icon(forFile:)</c>. Call on an STA thread: the UI thread, or the launcher's icon thread.
    /// </summary>
    public static ImageSource? Icon(string path)
    {
        var info = new Win32.SHFILEINFO();
        var size = (uint)Marshal.SizeOf<Win32.SHFILEINFO>();
        try
        {
            if (Win32.SHGetFileInfo(path, 0, ref info, size, Win32.SHGFI_SYSICONINDEX) != IntPtr.Zero
                && ExtraLarge(info.iIcon) is { } large)
            {
                return large;
            }
            info = new Win32.SHFILEINFO();
            if (Win32.SHGetFileInfo(path, 0, ref info, size, Win32.SHGFI_ICON | Win32.SHGFI_LARGEICON) == IntPtr.Zero
                || info.hIcon == IntPtr.Zero)
            {
                return null;
            }
            return FromIcon(info.hIcon);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            return null;
        }
    }

    /// <summary>The icon at <paramref name="index"/> of the shell's 48 px image list.</summary>
    private static ImageSource? ExtraLarge(int index)
    {
        var iid = Win32.IID_IImageList;
        if (Win32.SHGetImageList(Win32.SHIL_EXTRALARGE, ref iid, out var list) != 0 || list == IntPtr.Zero) return null;
        try
        {
            var icon = Win32.ImageList_GetIcon(list, index, Win32.ILD_TRANSPARENT);
            return icon == IntPtr.Zero ? null : FromIcon(icon);
        }
        finally
        {
            Marshal.Release(list);
        }
    }

    /// <summary>A frozen image of <paramref name="icon"/>, which it destroys.</summary>
    private static ImageSource? FromIcon(IntPtr icon)
    {
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is COMException or ArgumentException)
        {
            return null;
        }
        finally
        {
            Win32.DestroyIcon(icon);
        }
    }
}
