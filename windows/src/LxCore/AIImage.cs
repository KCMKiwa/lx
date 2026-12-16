namespace Lx.Core;

/// <summary>
/// Decodes and scales images: ImageIO on the Mac. The Windows app plugs in its own (like WPF's
/// BitmapDecoder); <see cref="AIImage.Prepare"/> calls it.
/// </summary>
public interface IImageShrinker
{
    /// <summary>
    /// The image in <paramref name="data"/> as PNG, its longer side at most <paramref name="maxSide"/>
    /// pixels (smaller images keep their size), with its EXIF orientation applied; null when it
    /// isn't an image.
    /// </summary>
    byte[]? ShrinkToPng(byte[] data, int maxSide);
}

/// <summary>Images pasted into <c>ai</c>, made small enough to send.</summary>
public static class AIImage
{
    /// <summary>
    /// DeepSeek bills an image as at most 1024 tokens, so more pixels than this only make the
    /// request slower.
    /// </summary>
    public const int MaxSide = 2048;

    /// <summary>The image as PNG, its longer side at most <paramref name="maxSide"/>; null when it isn't an image.</summary>
    public static byte[]? Prepare(byte[] data, IImageShrinker shrinker, int maxSide = MaxSide) =>
        data.Length == 0 ? null : shrinker.ShrinkToPng(data, maxSide);

    /// <summary>A <c>data:</c> URL for the chat API, its type read from the data's first bytes.</summary>
    internal static string DataURL(byte[] data) => $"data:{Mime(data)};base64,{Convert.ToBase64String(data)}";

    internal static string Mime(byte[] data)
    {
        var head = data.Take(12).ToArray();
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return "image/jpeg";
        if (head.Length >= 4 && head[0] == 'G' && head[1] == 'I' && head[2] == 'F' && head[3] == '8') return "image/gif";
        if (head.Length == 12 && head[0] == 'R' && head[1] == 'I' && head[2] == 'F' && head[3] == 'F'
            && head[8] == 'W' && head[9] == 'E' && head[10] == 'B' && head[11] == 'P')
        {
            return "image/webp";
        }
        return "image/png";
    }
}
