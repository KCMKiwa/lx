using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lx.Core;
using ZXing;
using Drawing = System.Drawing;
using WinImaging = global::Windows.Graphics.Imaging;
using WinOcr = global::Windows.Media.Ocr;
using WinStorage = global::Windows.Storage;

namespace Lx;

/// <summary>
/// <c>ocr</c>: select a screen region with a crosshair (<see cref="ScreenRegion"/>) and copy its
/// text, or the payload of the QR codes in it, confirmed by a toast. Esc in the crosshair cancels
/// quietly.
/// </summary>
public sealed class OCRCommand : Command
{
    private static readonly WindowsScreenTextReader Reader = new();
    /// <summary>A crosshair is up; a second one would fight it for the pointer.</summary>
    private static bool picking;

    public override string Id => "ocr";
    public override string Name => "ocr";
    public override ImageSource? Icon => Lx.Icon.Symbol("text.viewfinder");

    // Windows asks no permission for screen captures, so unlike the Mac there is nothing to check.
    public override Action Run(string argument) => new Action.Background(Capture);

    private static async Task<Action> Capture()
    {
        if (picking) return new Action.Close();
        Win32.RECT? picked;
        picking = true;
        try
        {
            picked = await ScreenRegion.Pick();
        }
        finally
        {
            picking = false;
        }
        if (picked is not { } region) return new Action.Close();
        string path;
        try
        {
            path = await Task.Run(() => Grab(region));
        }
        catch (Exception e) when (e is ExternalException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return new Action.Show($"screen capture failed: {e.Message}");
        }
        try
        {
            var found = await ScreenText.ReadAsync(path, Reader);
            if (found.Text is not { } text) return new Action.Toast(found.Summary);
            return new Action.Toast(found.Summary, new Action.Copy(text));
        }
        catch (Exception e)
        {
            return new Action.Show($"ocr failed: {e.Message}");
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Error($"removing {path} failed: {e.Message}");
            }
        }
    }

    /// <summary>Saves the pixels of <paramref name="region"/> (physical, virtual-screen) to a temporary PNG.</summary>
    private static string Grab(Win32.RECT region)
    {
        var width = region.Right - region.Left;
        var height = region.Bottom - region.Top;
        var path = Path.Combine(Path.GetTempPath(), $"lx-ocr-{Guid.NewGuid()}.png");
        using var bitmap = new Drawing.Bitmap(width, height, Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
        {
            // CaptureBlt takes layered windows too, as screencapture does.
            graphics.CopyFromScreen(region.Left, region.Top, 0, 0, new Drawing.Size(width, height),
                Drawing.CopyPixelOperation.SourceCopy | Drawing.CopyPixelOperation.CaptureBlt);
        }
        bitmap.Save(path, Drawing.Imaging.ImageFormat.Png);
        return path;
    }
}

/// <summary>Reads screen captures with Windows.Media.Ocr and QR codes with ZXing.Net; Vision on the Mac.</summary>
internal sealed class WindowsScreenTextReader : IScreenTextReader
{
    public Task<IReadOnlyList<string>> ReadCodesAsync(string imagePath, CancellationToken cancellationToken = default) =>
        Task.Run(() => Codes(imagePath), cancellationToken);

    private static IReadOnlyList<string> Codes(string imagePath)
    {
        BitmapSource image;
        using (var stream = File.OpenRead(imagePath))
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            image = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
        }
        var width = image.PixelWidth;
        var height = image.PixelHeight;
        var pixels = new byte[width * height * 4];
        image.CopyPixels(pixels, width * 4, 0);
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options =
            {
                PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE },
                TryHarder = true,
            },
        };
        var results = reader.DecodeMultiple(pixels, width, height, RGBLuminanceSource.BitmapFormat.BGRA32);
        return results == null ? [] : results.Select(r => r.Text).Where(t => t != null).ToList();
    }

    public async Task<IReadOnlyList<string>> ReadLinesAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        // The languages of the user's profile that have OCR installed; none gives null.
        var engine = WinOcr.OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException(
                "Windows has no text recognition for your languages: add one with its optical character recognition in Settings → Time & language → Language & region");
        var file = await WinStorage.StorageFile.GetFileFromPathAsync(imagePath).AsTask(cancellationToken);
        using var stream = await file.OpenAsync(WinStorage.FileAccessMode.Read).AsTask(cancellationToken);
        var decoder = await WinImaging.BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken);
        var max = WinOcr.OcrEngine.MaxImageDimension;
        var scale = ScreenText.OcrScale((int)decoder.PixelWidth, (int)decoder.PixelHeight, max);
        var transform = new WinImaging.BitmapTransform
        {
            ScaledWidth = Scaled(decoder.PixelWidth, scale, max),
            ScaledHeight = Scaled(decoder.PixelHeight, scale, max),
            InterpolationMode = WinImaging.BitmapInterpolationMode.Fant,
        };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(
            WinImaging.BitmapPixelFormat.Bgra8, WinImaging.BitmapAlphaMode.Premultiplied, transform,
            WinImaging.ExifOrientationMode.IgnoreExifOrientation, WinImaging.ColorManagementMode.DoNotColorManage)
            .AsTask(cancellationToken);
        var result = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken);
        return result.Lines.Select(line => line.Text).ToList();
    }

    private static uint Scaled(uint side, double scale, uint max) =>
        (uint)Math.Clamp(Math.Round(side * scale), 1, max);
}
