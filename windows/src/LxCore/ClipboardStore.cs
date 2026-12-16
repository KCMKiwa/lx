using System.Security.Cryptography;
using System.Text;

namespace Lx.Core;

/// <summary>One clipboard history entry as listed; heavy payloads (RTF, HTML) load on demand.</summary>
/// <param name="Text">
/// The first <see cref="ClipboardStore.PreviewLength"/> characters of the plain text, or for
/// <see cref="ClipKind.Files"/> all file paths joined by newlines. Empty for images.
/// <see cref="ClipboardStore.Text"/> has the full text.
/// </param>
/// <param name="Length">Characters in the full text.</param>
public sealed record ClipEntry(
    long Id, ClipKind Kind, string Text, int Length, string? ImageFile, int Width, int Height, string? App,
    bool Pinned, DateTimeOffset Date)
{
    public IReadOnlyList<string> Files => Kind == ClipKind.Files ? Text.Split('\n') : [];

    /// <summary>The single line shown in the list.</summary>
    public string Title
    {
        get
        {
            switch (Kind)
            {
                case ClipKind.Text or ClipKind.Rich:
                    var line = SwiftText.Lines(Text).FirstOrDefault(l => !l.All(char.IsWhiteSpace)) ?? "";
                    return string.Join(" ", SwiftText.Words(line).Select(w => w.Text));
                case ClipKind.Image:
                    return $"[img] {Width}×{Height} png";
                default:
                    var names = Files.Select(SwiftText.LastPathComponent).ToList();
                    if (names.Count == 1) return $"[file] {names[0]}";
                    return $"[files] {names.Count} · {string.Join(", ", names)}";
            }
        }
    }
}

public enum ClipKind
{
    Text,
    Rich,
    Image,
    Files,
}

public static class ClipKinds
{
    /// <summary>The kind's name as stored in the database.</summary>
    public static string RawValue(this ClipKind kind) => kind switch
    {
        ClipKind.Text => "text",
        ClipKind.Rich => "rich",
        ClipKind.Image => "image",
        _ => "files",
    };

    public static ClipKind? FromRawValue(string? raw) => raw switch
    {
        "text" => ClipKind.Text,
        "rich" => ClipKind.Rich,
        "image" => ClipKind.Image,
        "files" => ClipKind.Files,
        _ => null,
    };
}

/// <summary>What the clipboard held, ready to be stored.</summary>
public sealed record NewClip(ClipKind Kind)
{
    public ClipKind Kind { get; set; } = Kind;
    public string Text { get; set; } = "";
    public byte[]? Rtf { get; set; }
    public byte[]? Html { get; set; }
    public byte[]? Png { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string? App { get; set; }
}

/// <summary>Clipboard history in SQLite, with images as PNG files next to the database.</summary>
public sealed class ClipboardStore
{
    /// <summary>Pinned clips do not count towards this limit.</summary>
    public const int Limit = 500;
    /// <summary>Characters of text loaded per entry for listing and searching.</summary>
    public const int PreviewLength = 2000;
    /// <summary>
    /// Text, RTF or HTML larger than this many bytes is not kept: the text skips the clip, an
    /// oversized RTF or HTML payload is dropped and the clip kept as plain text.
    /// </summary>
    public const int MaxTextBytes = 1_000_000;
    /// <summary>PNGs larger than this many bytes are not kept.</summary>
    public const int MaxImageBytes = 20_000_000;

    private readonly Database db;
    public string ImageDir { get; }
    /// <summary>The listed entries with their lowercased search text, until the next write.</summary>
    private List<(ClipEntry Entry, string Haystack)>? cache;

    public ClipboardStore(Database db, string imageDir)
    {
        this.db = db;
        ImageDir = imageDir;
        Directory.CreateDirectory(imageDir);
        db.Exec(
            """
            CREATE TABLE IF NOT EXISTS clips (
              id INTEGER PRIMARY KEY,
              hash TEXT NOT NULL UNIQUE,
              kind TEXT NOT NULL,
              text TEXT NOT NULL,
              rtf BLOB,
              html BLOB,
              image TEXT,
              width INTEGER NOT NULL DEFAULT 0,
              height INTEGER NOT NULL DEFAULT 0,
              app TEXT,
              pinned INTEGER NOT NULL DEFAULT 0,
              ts REAL NOT NULL
            )
            """);
        Trim();
    }

    /// <summary>
    /// Stores a clip. A clip already in history moves to the top instead of duplicating. Clips
    /// over <see cref="MaxTextBytes"/> or <see cref="MaxImageBytes"/> are skipped.
    /// </summary>
    public void Add(NewClip newClip, DateTimeOffset? at = null)
    {
        if (Capped(newClip) is not { } clip) return;

        var hash = Hash(clip);
        string? imageName = null;
        if (clip.Png is { } png)
        {
            var name = $"{hash}.png";
            var url = Path.Combine(ImageDir, name);
            if (!File.Exists(url)) File.WriteAllBytes(url, png);
            imageName = name;
        }
        db.Run(
            """
            INSERT INTO clips (hash, kind, text, rtf, html, image, width, height, app, ts)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            ON CONFLICT(hash) DO UPDATE SET kind = excluded.kind, rtf = excluded.rtf,
              html = excluded.html, app = excluded.app, ts = excluded.ts
            """,
            [
                hash, clip.Kind.RawValue(), clip.Text, Database.Value.Optional(clip.Rtf),
                Database.Value.Optional(clip.Html), Database.Value.Optional(imageName), (long)clip.Width,
                (long)clip.Height, Database.Value.Optional(clip.App), SwiftText.Seconds(at ?? DateTimeOffset.Now),
            ]);
        cache = null;
        Trim();
    }

    /// <summary>All entries, pinned first, then newest first. Cached until the next write.</summary>
    public List<ClipEntry> List() => Entries().Select(e => e.Entry).ToList();

    /// <summary>
    /// Entries whose text preview, app or title contains every whitespace-separated word of
    /// <paramref name="query"/>.
    /// </summary>
    public List<ClipEntry> Search(string query)
    {
        var words = SwiftText.Words(SwiftText.Lower(query)).Select(w => w.Text).ToList();
        return Entries().Where(item => words.All(w => item.Haystack.Contains(w, StringComparison.Ordinal)))
            .Select(e => e.Entry).ToList();
    }

    private List<(ClipEntry Entry, string Haystack)> Entries()
    {
        if (cache != null) return cache;
        var output = new List<(ClipEntry, string)>();
        db.Run(
            """
            SELECT id, kind, CASE kind WHEN 'files' THEN text ELSE substr(text, 1, ?) END,
              length(text), image, width, height, app, pinned, ts FROM clips
            ORDER BY pinned DESC, ts DESC
            """, [(long)PreviewLength],
            row =>
            {
                var entry = new ClipEntry(
                    row.Int(0), ClipKinds.FromRawValue(row.Text(1)) ?? ClipKind.Text, row.Text(2) ?? "",
                    (int)row.Int(3), row.Text(4), (int)row.Int(5), (int)row.Int(6), row.Text(7),
                    row.Int(8) != 0, SwiftText.FromSeconds(row.Double(9)));
                output.Add((entry, SwiftText.Lower($"{entry.Text} {entry.App ?? ""} {entry.Title}")));
            });
        cache = output;
        return output;
    }

    /// <summary>The full plain text of an entry, or its first <paramref name="maxLength"/> characters.</summary>
    public string Text(long id, int? maxLength = null)
    {
        var text = "";
        db.Run("SELECT substr(text, 1, ?) FROM clips WHERE id = ?", [(long)(maxLength ?? int.MaxValue), id],
            row => text = row.Text(0) ?? "");
        return text;
    }

    /// <summary>The rich payloads of an entry, for writing it back to the clipboard.</summary>
    public (byte[]? Rtf, byte[]? Html) RichData(long id)
    {
        (byte[]?, byte[]?) result = (null, null);
        db.Run("SELECT rtf, html FROM clips WHERE id = ?", [id], row => result = (row.Blob(0), row.Blob(1)));
        return result;
    }

    public string? ImagePath(ClipEntry entry) => entry.ImageFile == null ? null : Path.Combine(ImageDir, entry.ImageFile);

    public void SetPinned(long id, bool pinned)
    {
        db.Run("UPDATE clips SET pinned = ? WHERE id = ?", [pinned ? 1L : 0L, id]);
        cache = null;
        if (!pinned) Trim();
    }

    public void Delete(long id) => DeleteRows("WHERE id = ?", [id]);

    /// <summary>Deletes every unpinned entry.</summary>
    public void Clear() => DeleteRows("WHERE pinned = 0", []);

    /// <summary>Drops the oldest unpinned entries beyond <see cref="Limit"/>.</summary>
    private void Trim() =>
        DeleteRows(
            """
            WHERE pinned = 0 AND id NOT IN (
              SELECT id FROM clips WHERE pinned = 0 ORDER BY ts DESC LIMIT ?)
            """, [(long)Limit]);

    private void DeleteRows(string whereClause, IReadOnlyList<Database.Value> values)
    {
        var images = new List<string>();
        db.Run($"SELECT image FROM clips {whereClause}", values, row =>
        {
            if (row.Text(0) is { } name) images.Add(name);
        });
        db.Run($"DELETE FROM clips {whereClause}", values);
        cache = null;
        foreach (var name in images)
        {
            try
            {
                File.Delete(Path.Combine(ImageDir, name));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// The clip as it is stored: null when blank or too large, without RTF or HTML over
    /// <see cref="MaxTextBytes"/>.
    /// </summary>
    internal static NewClip? Capped(NewClip original)
    {
        var clip = original with { };
        if (clip.Kind == ClipKind.Image)
        {
            if (clip.Png is not { } png || png.Length > MaxImageBytes) return null;
            return clip;
        }
        if (Encoding.UTF8.GetByteCount(clip.Text) > MaxTextBytes || clip.Text.All(char.IsWhiteSpace)) return null;
        if (clip.Rtf is { } rtf && rtf.Length > MaxTextBytes) clip.Rtf = null;
        if (clip.Html is { } html && html.Length > MaxTextBytes) clip.Html = null;
        if (clip.Kind == ClipKind.Rich && clip.Rtf == null && clip.Html == null) clip.Kind = ClipKind.Text;
        return clip;
    }

    internal static string Hash(NewClip clip)
    {
        byte[] key = clip.Kind switch
        {
            ClipKind.Text or ClipKind.Rich => Encoding.UTF8.GetBytes($"t:{clip.Text}"),
            ClipKind.Files => Encoding.UTF8.GetBytes($"f:{clip.Text}"),
            _ => [.. Encoding.UTF8.GetBytes("i:"), .. clip.Png ?? []],
        };
        return Convert.ToHexString(SHA256.HashData(key), 0, 16).ToLowerInvariant();
    }
}

/// <summary>
/// Which clips must not be recorded on Windows: the formats password managers and other apps add
/// to ask clipboard history and viewers to leave them alone, as <c>org.nspasteboard.ConcealedType</c>
/// and its kin do on the Mac (<c>ClipboardWatcher.skipTypes</c>).
/// </summary>
public static class ClipboardPrivacy
{
    /// <summary>Its presence alone asks to be skipped.</summary>
    public static readonly IReadOnlyList<string> SkipFormats =
    [
        "ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore",
    ];

    /// <summary>A DWORD; 0 keeps the clip out of Windows' own clipboard history, and so out of lx's.</summary>
    public const string HistoryFormat = "CanIncludeInClipboardHistory";

    /// <summary>
    /// Whether a clip offering <paramref name="formats"/> is concealed or transient;
    /// <paramref name="historyValue"/> reads the <see cref="HistoryFormat"/> DWORD (null when it can't).
    /// </summary>
    public static bool Skip(IEnumerable<string> formats, Func<uint?> historyValue)
    {
        var list = formats.ToList();
        if (list.Any(f => SkipFormats.Contains(f))) return true;
        return list.Contains(HistoryFormat) && historyValue() == 0;
    }
}
