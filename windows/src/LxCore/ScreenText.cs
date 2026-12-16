namespace Lx.Core;

/// <summary>
/// Reads an image on device: Vision on the Mac. The Windows app plugs in its own (like
/// Windows.Media.Ocr and a QR decoder); <see cref="ScreenText.ReadAsync"/> decides what wins.
/// </summary>
public interface IScreenTextReader
{
    /// <summary>The payloads of the QR codes in the image at <paramref name="imagePath"/>.</summary>
    Task<IReadOnlyList<string>> ReadCodesAsync(string imagePath, CancellationToken cancellationToken = default);

    /// <summary>The lines of text recognised in the image at <paramref name="imagePath"/>, top to bottom.</summary>
    Task<IReadOnlyList<string>> ReadLinesAsync(string imagePath, CancellationToken cancellationToken = default);
}

/// <summary>What <see cref="ReadAsync"/> found in an image: QR payloads win over the text.</summary>
public sealed class ScreenText : IEquatable<ScreenText>
{
    public enum Kinds
    {
        Codes,
        Lines,
        Nothing,
    }

    public Kinds Kind { get; }

    /// <summary>The QR payloads or the lines; empty for <see cref="Kinds.Nothing"/>.</summary>
    public IReadOnlyList<string> Items { get; }

    private ScreenText(Kinds kind, IReadOnlyList<string> items)
    {
        Kind = kind;
        Items = items;
    }

    public static ScreenText Codes(IReadOnlyList<string> codes) => new(Kinds.Codes, codes);

    public static ScreenText Lines(IReadOnlyList<string> lines) => new(Kinds.Lines, lines);

    public static readonly ScreenText Nothing = new(Kinds.Nothing, []);

    /// <summary>Reads QR codes and text from the image at <paramref name="imagePath"/> with <paramref name="reader"/>.</summary>
    public static async Task<ScreenText> ReadAsync(string imagePath, IScreenTextReader reader, CancellationToken cancellationToken = default)
    {
        var codes = (await reader.ReadCodesAsync(imagePath, cancellationToken)).Where(c => c != null).ToList();
        if (codes.Count > 0) return Pick(codes, []);
        var lines = await reader.ReadLinesAsync(imagePath, cancellationToken);
        return Pick([], lines);
    }

    /// <summary>QR payloads, each once and in order, else the non-blank lines, else nothing.</summary>
    internal static ScreenText Pick(IEnumerable<string> codes, IEnumerable<string> lines)
    {
        var seen = new HashSet<string>();
        var unique = codes.Where(c => c.Length > 0 && seen.Add(SwiftText.Canonical(c))).ToList();
        if (unique.Count > 0) return Codes(unique);
        var kept = lines.Select(SwiftText.Trim).Where(l => l.Length > 0).ToList();
        return kept.Count == 0 ? Nothing : Lines(kept);
    }

    /// <summary>
    /// How much to scale a <paramref name="width"/> × <paramref name="height"/> capture before
    /// Windows' OCR reads it: down to fit <paramref name="maxDimension"/>
    /// (<c>OcrEngine.MaxImageDimension</c>), else up to twice the size while that fits, since it
    /// misses small text that Vision reads.
    /// </summary>
    public static double OcrScale(int width, int height, uint maxDimension)
    {
        var longer = Math.Max(width, height);
        if (longer <= 0 || maxDimension == 0) return 1;
        if (longer > maxDimension) return (double)maxDimension / longer;
        return 2L * longer <= maxDimension ? 2 : 1;
    }

    /// <summary>What to copy, one payload or line per line; null when nothing was found.</summary>
    public string? Text => Kind == Kinds.Nothing ? null : string.Join("\n", Items);

    /// <summary>A short confirmation, like "copied 342 chars".</summary>
    public string Summary
    {
        get
        {
            switch (Kind)
            {
                case Kinds.Codes:
                    return Items.Count == 1 ? "copied QR code" : $"copied {Items.Count} QR codes";
                case Kinds.Lines:
                    var count = Text is { } text ? SwiftText.Count(text) : 0;
                    return count == 1 ? "copied 1 char" : $"copied {count} chars";
                default:
                    return "no text found";
            }
        }
    }

    public bool Equals(ScreenText? other) => other != null && Kind == other.Kind && Items.SequenceEqual(other.Items);

    public override bool Equals(object? obj) => Equals(obj as ScreenText);

    public override int GetHashCode() => HashCode.Combine(Kind, Items.Count);

    public override string ToString() => $"{Kind}([{string.Join(", ", Items)}])";
}
