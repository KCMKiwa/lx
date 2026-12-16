using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lx.Core;

namespace Lx;

/// <summary>
/// Decoding, converting and shrinking images with WPF's imaging (WIC): what ImageIO and
/// <c>NSBitmapImageRep</c> do on the Mac. Frozen results, so any thread may use them.
/// </summary>
internal static class Images
{
    /// <summary>The first frame of the image in <paramref name="data"/>, loaded now; null when it isn't an image.</summary>
    public static BitmapSource? Decode(byte[] data)
    {
        try
        {
            var decoder = BitmapDecoder.Create(
                new MemoryStream(data), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return null;
            var frame = decoder.Frames[0];
            frame.Freeze();
            return frame;
        }
        catch (Exception e) when (IsDecodeError(e))
        {
            return null;
        }
    }

    /// <summary>The image file at <paramref name="path"/> for a preview, without keeping the file open.</summary>
    public static ImageSource? Load(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (IsDecodeError(e) || e is UnauthorizedAccessException || e is UriFormatException)
        {
            return null;
        }
    }

    /// <summary>Width and height of the image in <paramref name="data"/>, read from its header; null when it isn't one.</summary>
    public static (int Width, int Height)? Size(byte[] data)
    {
        try
        {
            var decoder = BitmapDecoder.Create(
                new MemoryStream(data), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (decoder.Frames.Count == 0) return null;
            var frame = decoder.Frames[0];
            return frame.PixelWidth > 0 && frame.PixelHeight > 0 ? (frame.PixelWidth, frame.PixelHeight) : null;
        }
        catch (Exception e) when (IsDecodeError(e))
        {
            return null;
        }
    }

    /// <summary>The image as PNG.</summary>
    public static byte[] EncodePng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>A clipboard DIB (<c>CF_DIB</c>) as PNG; null when it can't be read.</summary>
    public static byte[]? DibToPng(byte[] dib)
    {
        if (Dib.ToBmp(dib) is not { } bmp || Decode(bmp) is not { } image) return null;
        try
        {
            return EncodePng(image);
        }
        catch (Exception e) when (IsDecodeError(e))
        {
            return null;
        }
    }

    internal static bool IsDecodeError(Exception e) =>
        e is NotSupportedException or FileFormatException or ArgumentException or COMException or InvalidOperationException
            or OverflowException or IOException;
}

/// <summary>
/// Shrinks pasted images for <c>ai</c>, as ImageIO's thumbnails do on the Mac: the EXIF orientation
/// applied, the longer side at most the given size, as PNG.
/// </summary>
internal sealed class ImageShrinker : IImageShrinker
{
    public byte[]? ShrinkToPng(byte[] data, int maxSide)
    {
        if (Images.Decode(data) is not BitmapSource image) return null;
        try
        {
            BitmapSource oriented = Orientation(image) is { } transform ? new TransformedBitmap(image, transform) : image;
            var longer = Math.Max(oriented.PixelWidth, oriented.PixelHeight);
            BitmapSource sized = longer > maxSide
                ? new TransformedBitmap(oriented, new ScaleTransform((double)maxSide / longer, (double)maxSide / longer))
                : oriented;
            return Images.EncodePng(sized);
        }
        catch (Exception e) when (Images.IsDecodeError(e))
        {
            return null;
        }
    }

    /// <summary>What turns the image upright, from its EXIF orientation; null when it is upright.</summary>
    private static Transform? Orientation(BitmapSource image)
    {
        ushort orientation = 1;
        try
        {
            if (image.Metadata is BitmapMetadata metadata && metadata.GetQuery("System.Photo.Orientation") is ushort value)
            {
                orientation = value;
            }
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException or COMException)
        {
        }
        Transform[] steps = orientation switch
        {
            2 => [new ScaleTransform(-1, 1)],
            3 => [new RotateTransform(180)],
            4 => [new ScaleTransform(1, -1)],
            5 => [new ScaleTransform(-1, 1), new RotateTransform(270)],
            6 => [new RotateTransform(90)],
            7 => [new ScaleTransform(-1, 1), new RotateTransform(90)],
            8 => [new RotateTransform(270)],
            _ => [],
        };
        if (steps.Length == 0) return null;
        if (steps.Length == 1) return steps[0];
        var group = new TransformGroup();
        foreach (var step in steps) group.Children.Add(step);
        return group;
    }
}
