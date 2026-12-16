using System.Buffers.Binary;

namespace Lx.Core;

/// <summary>
/// Device-independent bitmaps, the image format most Windows apps copy (<c>CF_DIB</c>,
/// <c>CF_DIBV5</c>); the Mac's clipboard has TIFF in their place. A DIB is a BMP file without its
/// 14-byte file header, which <see cref="ToBmp"/> adds back so any BMP decoder reads it.
/// </summary>
public static class Dib
{
    private const uint BiBitfields = 3, BiAlphaBitfields = 6;

    /// <summary>The DIB as a BMP file; null when its header makes no sense.</summary>
    public static byte[]? ToBmp(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < 12) return null;
        var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(dib);
        long offset;
        if (headerSize == 12)
        {
            // BITMAPCOREHEADER: RGBTRIPLE colours for 8 bits and fewer.
            var bits = BinaryPrimitives.ReadUInt16LittleEndian(dib[10..]);
            offset = 12 + (bits <= 8 ? 3L << bits : 0);
        }
        else if (headerSize >= 40 && dib.Length >= 40)
        {
            var bits = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
            var compression = BinaryPrimitives.ReadUInt32LittleEndian(dib[16..]);
            var used = BinaryPrimitives.ReadUInt32LittleEndian(dib[32..]);
            long masks = headerSize == 40 ? compression switch
            {
                BiBitfields => 12,
                BiAlphaBitfields => 16,
                _ => 0,
            } : 0;
            long colours = used != 0 ? used : bits is > 0 and <= 8 ? 1L << bits : 0;
            offset = headerSize + masks + 4 * colours;
        }
        else
        {
            return null;
        }
        if (offset > dib.Length) return null;
        var file = new byte[14 + dib.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(2), (uint)file.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(10), (uint)(14 + offset));
        dib.CopyTo(file.AsSpan(14));
        return file;
    }
}
