using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lx.Core;

namespace Lx;

/// <summary>
/// Watches the clipboard and turns new contents into <see cref="NewClip"/>s. The Mac polls the
/// pasteboard's change count; Windows tells a listener window (<c>AddClipboardFormatListener</c>),
/// so lx reads each change once the copying app is done.
/// </summary>
internal sealed class ClipboardWatcher : IDisposable
{
    /// <summary>Changes this close together are one copy, read once, as the Mac's half-second poll reads them.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(0.1);
    /// <summary>The clipboard is busy for a moment while another app writes it; tries before giving up.</summary>
    private const int Attempts = 5;

    private HwndSource? window;
    private readonly DispatcherTimer settle = new() { Interval = Settle };
    private int attempt;

    public ClipboardWatcher()
    {
        settle.Tick += (_, _) =>
        {
            settle.Stop();
            Poll();
        };
    }

    public Action<NewClip>? OnClip { get; set; }

    /// <summary>
    /// Where history images are stored. A history image put back on the clipboard carries its
    /// stored file as a file drop, which is read as the image again, not as a copied file.
    /// </summary>
    public string? ImageDir { get; set; }

    public bool IsEnabled
    {
        get => window != null;
        set
        {
            if (value == IsEnabled) return;
            if (!value)
            {
                Stop();
                return;
            }
            // Only copies from now on: what was copied before recording started is never imported.
            var parameters = new HwndSourceParameters("lx clipboard") { WindowStyle = 0, Width = 0, Height = 0 };
            HwndSource source;
            try
            {
                var messageOnly = parameters;
                messageOnly.ParentWindow = Win32.HWND_MESSAGE;
                source = new HwndSource(messageOnly);
            }
            catch (Win32Exception)
            {
                source = new HwndSource(parameters);
            }
            source.AddHook(WndProc);
            if (!Win32.AddClipboardFormatListener(source.Handle))
            {
                Log.Error($"clipboard: can't listen for changes ({Marshal.GetLastWin32Error()})");
                source.Dispose();
                return;
            }
            window = source;
        }
    }

    public void Dispose() => Stop();

    private void Stop()
    {
        settle.Stop();
        if (window == null) return;
        Win32.RemoveClipboardFormatListener(window.Handle);
        window.Dispose();
        window = null;
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == Win32.WM_CLIPBOARDUPDATE)
        {
            handled = true;
            attempt = 0;
            settle.Stop();
            settle.Start();
        }
        return IntPtr.Zero;
    }

    private void Poll()
    {
        NewClip? clip;
        try
        {
            clip = Read();
        }
        catch (Exception e) when (e is COMException or ExternalException or OutOfMemoryException)
        {
            // Still being written, or held open by another app: try again in a moment.
            if (++attempt < Attempts) settle.Start();
            else Log.Info($"clipboard: gave up reading ({e.Message})");
            return;
        }
        if (clip != null && window != null) OnClip?.Invoke(clip);
    }

    private NewClip? Read()
    {
        var data = Clipboard.GetDataObject();
        if (data == null) return null;
        var formats = data.GetFormats(false);
        if (ClipboardPrivacy.Skip(formats, () => Dword(data, ClipboardPrivacy.HistoryFormat))) return null;
        var app = Processes.Frontmost();

        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths
            && !paths.All(IsStoredImage))
        {
            return new NewClip(ClipKind.Files) { Text = string.Join("\n", paths), App = app };
        }

        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text
            && !text.All(char.IsWhiteSpace))
        {
            var size = Encoding.UTF8.GetByteCount(text);
            if (size > ClipboardStore.MaxTextBytes)
            {
                Log.Info($"clipboard: skipped {size} bytes of text, over the limit");
                return null;
            }
            // Kept as the UTF-8 of the strings WPF reads, and written back as those strings.
            var rtf = TextBytes(data, DataFormats.Rtf);
            var html = TextBytes(data, DataFormats.Html);
            return new NewClip(rtf == null && html == null ? ClipKind.Text : ClipKind.Rich)
            {
                Text = text, Rtf = rtf, Html = html, App = app,
            };
        }

        // A DIB runs several times the size of its PNG; past that, converting it would stall the
        // UI thread for an image too large to keep anyway.
        var png = Bytes(data, "PNG");
        if (png == null && Bytes(data, DataFormats.Dib, 5L * ClipboardStore.MaxImageBytes) is { } dib)
        {
            png = Images.DibToPng(dib);
        }
        if (png != null && png.Length > ClipboardStore.MaxImageBytes)
        {
            Log.Info($"clipboard: skipped a {png.Length}-byte image, over the limit");
            return null;
        }
        if (png != null && Images.Size(png) is var (width, height))
        {
            return new NewClip(ClipKind.Image) { Png = png, Width = width, Height = height, App = app };
        }
        return null;
    }

    private bool IsStoredImage(string path)
    {
        if (ImageDir == null) return false;
        try
        {
            var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            return string.Equals(
                folder?.TrimEnd('\\'), System.IO.Path.GetFullPath(ImageDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>A text format's string as UTF-8; null when absent or blank.</summary>
    private static byte[]? TextBytes(IDataObject data, string format) =>
        data.GetDataPresent(format) && data.GetData(format) is string { Length: > 0 } text
            ? Encoding.UTF8.GetBytes(text)
            : null;

    /// <summary>
    /// The raw bytes of a format WPF hands over as a stream, like <c>PNG</c> or a DIB, unless longer
    /// than <paramref name="limit"/>; null when absent.
    /// </summary>
    internal static byte[]? Bytes(IDataObject data, string format, long limit = long.MaxValue)
    {
        if (!data.GetDataPresent(format, false) || data.GetData(format, false) is not System.IO.Stream stream) return null;
        if (stream.CanSeek && stream.Length > limit) return null;
        // ToArray reads all of it, wherever the stream stands; a stream lx put there may be read already.
        if (stream is MemoryStream memory) return memory.ToArray();
        using var copy = new MemoryStream();
        if (stream.CanSeek) stream.Position = 0;
        stream.CopyTo(copy);
        return copy.Length > limit ? null : copy.ToArray();
    }

    private static uint? Dword(IDataObject data, string format) =>
        Bytes(data, format, 64) is { Length: >= 4 } bytes ? BitConverter.ToUInt32(bytes, 0) : null;

    /// <summary>
    /// What to write to the clipboard to put an entry back. The listener then moves it to the top.
    /// </summary>
    public static IDataObject Objects(ClipEntry entry, ClipboardStore store)
    {
        var data = new DataObject();
        switch (entry.Kind)
        {
            case ClipKind.Text:
                data.SetData(DataFormats.UnicodeText, FullText(entry, store));
                break;
            case ClipKind.Rich:
                data.SetData(DataFormats.UnicodeText, FullText(entry, store));
                try
                {
                    var (rtf, html) = store.RichData(entry.Id);
                    if (rtf != null) data.SetData(DataFormats.Rtf, Encoding.UTF8.GetString(rtf));
                    if (html != null) data.SetData(DataFormats.Html, Encoding.UTF8.GetString(html));
                }
                catch (DatabaseError e)
                {
                    Log.Error($"clipboard: {e.Message}");
                }
                break;
            case ClipKind.Image:
                // The stored file goes with the image data, so Explorer, which takes files but not
                // image data, pastes the file, while image targets take PNG or the bitmap. No plain
                // text: a text editor would paste the path.
                if (store.ImagePath(entry) is not { } path) break;
                byte[] png;
                try
                {
                    png = File.ReadAllBytes(path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    break;
                }
                data.SetData("PNG", new MemoryStream(png), false);
                if (Images.Decode(png) is { } bitmap) data.SetImage(bitmap);
                data.SetData(DataFormats.FileDrop, new[] { path });
                break;
            case ClipKind.Files:
                data.SetData(DataFormats.FileDrop, entry.Files.ToArray());
                // Explorer copies rather than moves what is pasted.
                data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1)), false);
                break;
        }
        return data;
    }

    private static string FullText(ClipEntry entry, ClipboardStore store)
    {
        try
        {
            return store.Text(entry.Id);
        }
        catch (DatabaseError)
        {
            return entry.Text;
        }
    }
}
