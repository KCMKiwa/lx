using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Parsers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Lx.Core;

/// <summary>A piece of text with one style, as <see cref="Markdown.Render"/> returns it for the panel to set.</summary>
public sealed record TextRun(string Text, TextStyle Style = TextStyle.None, Uri? Link = null);

[Flags]
public enum TextStyle
{
    None = 0,
    Bold = 1 << 0,
    Italic = 1 << 1,
    Code = 1 << 2,
    Strike = 1 << 3,
    /// <summary>Secondary text: quotes, rules, table lines.</summary>
    Dim = 1 << 4,
    Heading = 1 << 5,
}

/// <summary>
/// Renders Markdown as styled text for a monospaced panel, the way a terminal would: markers become
/// bullets and bars, tables are aligned, code keeps its lines. Blocks are read line by line, so text
/// still streaming in renders as far as it goes.
/// </summary>
public static partial class Markdown
{
    /// <summary>
    /// <paramref name="width"/> is how many characters fit on a line: a table wider than that wraps
    /// the text in its cells rather than letting the lines wrap.
    /// </summary>
    public static List<TextRun> Render(string text, int width = int.MaxValue)
    {
        var output = new Output();
        // Text from Windows ends lines with \r\n; one line each, like \n.
        var lines = text.Replace("\r\n", "\n").Split('\n');
        // The fence and info string of the open code block, null outside one.
        (string Mark, string Info)? fence = null;
        int i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = SwiftText.Trim(line);
            i += 1;
            if (fence is { } open)
            {
                if (trimmed.StartsWith(open.Mark, StringComparison.Ordinal) && trimmed.All(c => c == open.Mark[0]))
                {
                    fence = null;
                }
                else if (open.Info == "formula")
                {
                    // A display formula is laid out already: text, not code.
                    output.Line("  " + line);
                }
                else
                {
                    output.Line(line, TextStyle.Code);
                }
                continue;
            }
            if (Fence(trimmed) is { } mark)
            {
                fence = (mark, SwiftText.Trim(trimmed[mark.Length..]));
                continue;
            }
            if (IsTableRow(trimmed))
            {
                var rows = new List<string> { trimmed };
                while (i < lines.Length && IsTableRow(SwiftText.Trim(lines[i])))
                {
                    rows.Add(SwiftText.Trim(lines[i]));
                    i += 1;
                }
                Table(rows, width, output);
                continue;
            }
            output.Line("");
            Block(line, output);
        }
        return output.Runs;
    }

    /// <summary>A line's container and leaf markers: headings, rules, quotes and list items.</summary>
    private static void Block(string line, Output output)
    {
        var rest = line;
        int indentLength = 0;
        while (indentLength < rest.Length && rest[indentLength] is ' ' or '\t') indentLength++;
        var indent = rest[..indentLength];
        rest = rest[indentLength..];
        bool quoted = false;
        while (rest.StartsWith('>'))
        {
            rest = rest[1..];
            if (rest.StartsWith(' ')) rest = rest[1..];
            output.Append("│ ", TextStyle.Dim);
            quoted = true;
        }
        var @base = quoted ? TextStyle.Dim : TextStyle.None;
        if (IsRule(rest))
        {
            output.Append(indent + new string('─', 24), TextStyle.Dim);
            return;
        }
        if (Heading(rest) is { } level)
        {
            output.Append(indent);
            Inline(SafeDrop(rest, level + 1), @base | TextStyle.Bold | TextStyle.Heading, output);
            return;
        }
        output.Append(indent);
        if (rest.Length > 0 && rest[0] is '-' or '*' or '+' && rest.Length > 1 && rest[1] == ' ')
        {
            rest = rest[2..];
            if (rest.StartsWith("[ ] ", StringComparison.Ordinal))
            {
                output.Append("☐ ", @base);
                rest = rest[4..];
            }
            else if (SwiftText.Lower(rest).StartsWith("[x] ", StringComparison.Ordinal))
            {
                output.Append("☑ ", @base);
                rest = rest[4..];
            }
            else
            {
                output.Append("• ", @base);
            }
        }
        else
        {
            int digits = 0;
            while (digits < rest.Length && char.IsAsciiDigit(rest[digits])) digits++;
            if (digits > 0 && digits + 1 < rest.Length && rest[digits] is '.' or ')' && rest[digits + 1] == ' ')
            {
                output.Append(rest[..(digits + 2)], @base | TextStyle.Dim);
                rest = rest[(digits + 2)..];
            }
        }
        Inline(rest, @base, output);
    }

    private static string SafeDrop(string s, int n) => n >= s.Length ? "" : s[n..];

    /// <summary>
    /// Parses only inline syntax, as Foundation's <c>.inlineOnlyPreservingWhitespace</c> does: every
    /// block parser is off but the paragraph's, which inline parsing needs.
    /// </summary>
    private static readonly MarkdownPipeline InlinePipeline = BuildInlinePipeline();

    private static MarkdownPipeline BuildInlinePipeline()
    {
        var builder = new MarkdownPipelineBuilder()
            .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough | EmphasisExtraOptions.Subscript);
        builder.BlockParsers.RemoveAll(p => p is not ParagraphBlockParser);
        return builder.Build();
    }

    /// <summary>Emphasis, code spans, strikethrough and links, as CommonMark reads them.</summary>
    internal static void Inline(string text, TextStyle @base, Output output)
    {
        if (!text.Any(c => "*_`~[<\\&".Contains(c)))
        {
            output.AppendLinking(text, @base);
            return;
        }
        // Paragraphs drop the line's outer whitespace, which the inline-only parse keeps.
        int start = 0, end = text.Length;
        while (start < end && text[start] is ' ' or '\t') start++;
        while (end > start && text[end - 1] is ' ' or '\t') end--;
        var body = text[start..end];
        MarkdownDocument document;
        try
        {
            document = Markdig.Markdown.Parse(body, InlinePipeline);
        }
        catch (Exception)
        {
            output.AppendLinking(text, @base);
            return;
        }
        if (document.Count != 1 || document[0] is not ParagraphBlock { Inline: { } inline })
        {
            // A lone `[a]: b` reads as a link definition; inline-only parsing keeps it as text.
            output.AppendLinking(text, @base);
            return;
        }
        var pieces = new List<(string Text, TextStyle Style, Uri? Link)>();
        if (start > 0) pieces.Add((text[..start], @base, null));
        Collect(inline, @base, null, pieces);
        if (end < text.Length) pieces.Add((text[end..], @base, null));
        // Neighbours with the same attributes are one run, as in an AttributedString.
        var runs = new List<(StringBuilder Text, TextStyle Style, Uri? Link)>();
        foreach (var (piece, style, link) in pieces)
        {
            if (piece.Length == 0) continue;
            if (runs.Count > 0 && runs[^1].Style == style && runs[^1].Link == link)
            {
                runs[^1].Text.Append(piece);
            }
            else
            {
                runs.Add((new StringBuilder(piece), style, link));
            }
        }
        foreach (var (piece, style, link) in runs)
        {
            if (link == null && !style.HasFlag(TextStyle.Code))
            {
                output.AppendLinking(piece.ToString(), style);
            }
            else
            {
                output.Append(piece.ToString(), style, link);
            }
        }
    }

    private static void Collect(ContainerInline container, TextStyle style, Uri? link, List<(string, TextStyle, Uri?)> pieces)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    pieces.Add((literal.Content.ToString(), style, link));
                    break;
                case CodeInline code:
                    pieces.Add((code.Content, style | TextStyle.Code, link));
                    break;
                case EmphasisInline emphasis:
                    var added = emphasis.DelimiterChar switch
                    {
                        '~' => TextStyle.Strike,
                        _ when emphasis.DelimiterCount >= 2 => TextStyle.Bold,
                        _ => TextStyle.Italic,
                    };
                    Collect(emphasis, style | added, link, pieces);
                    break;
                case LinkInline { IsImage: true } image:
                    Collect(image, style, link, pieces);
                    break;
                case LinkInline anchor:
                    Collect(anchor, style, Url(anchor.GetDynamicUrl?.Invoke() ?? anchor.Url) ?? link, pieces);
                    break;
                case AutolinkInline auto:
                    var url = auto.IsEmail ? "mailto:" + auto.Url : auto.Url;
                    pieces.Add((auto.Url, style, Url(url) ?? link));
                    break;
                case HtmlEntityInline entity:
                    pieces.Add((entity.Transcoded.ToString(), style, link));
                    break;
                case HtmlInline html:
                    pieces.Add((html.Tag, style, link));
                    break;
                case LineBreakInline:
                    pieces.Add(("\n", style, link));
                    break;
                case ContainerInline nested:
                    Collect(nested, style, link, pieces);
                    break;
            }
        }
    }

    private static Uri? Url(string? text) =>
        text != null && Uri.TryCreate(text, UriKind.RelativeOrAbsolute, out var url) ? url : null;

    private static void Table(List<string> rows, int width, Output output)
    {
        var cells = new List<List<List<TextRun>>>();
        bool header = false;
        for (int n = 0; n < rows.Count; n++)
        {
            var parts = Split(rows[n]);
            if (n == 1 && parts.All(IsDelimiter))
            {
                header = true;
                continue;
            }
            cells.Add(parts.Select(part =>
            {
                var cell = new Output();
                Inline(part, n == 0 ? TextStyle.Bold : TextStyle.None, cell);
                return cell.Runs;
            }).ToList());
        }
        int columns = cells.Count == 0 ? 0 : cells.Max(r => r.Count);
        var widths = new int[columns];
        foreach (var row in cells)
        {
            for (int c = 0; c < row.Count; c++) widths[c] = Math.Max(widths[c], Width(row[c]));
        }
        widths = Fit(widths, width - 3 * (columns - 1));
        var lines = cells.Select(row => Enumerable.Range(0, columns)
            .Select(c => c < row.Count ? Wrap(row[c], widths[c]) : [[]]).ToList()).ToList();
        // Rows whose cells wrap need rules between them to tell where one ends.
        bool ruled = lines.Any(row => row.Any(cell => cell.Count > 1));
        var rule = string.Join("─┼─", widths.Select(w => new string('─', w)));
        for (int r = 0; r < lines.Count; r++)
        {
            var row = lines[r];
            if (r > 0 && (ruled || (r == 1 && header))) output.Line(rule, TextStyle.Dim);
            int height = row.Count == 0 ? 0 : row.Max(cell => cell.Count);
            for (int l = 0; l < height; l++)
            {
                output.Line("");
                for (int c = 0; c < columns; c++)
                {
                    if (c > 0) output.Append(" │ ", TextStyle.Dim);
                    var cell = l < row[c].Count ? row[c][l] : [];
                    foreach (var run in cell) output.Append(run.Text, run.Style, run.Link);
                    if (c < columns - 1) output.Append(new string(' ', Math.Max(widths[c] - Width(cell), 0)));
                }
            }
        }
        if (lines.Count == 1 && header) output.Line(rule, TextStyle.Dim);
    }

    /// <summary>
    /// Column widths summing to at most <paramref name="total"/>: narrow columns keep theirs, and the
    /// wide ones share what is left evenly. A column never gets narrower than a short word.
    /// </summary>
    internal static int[] Fit(int[] widths, int total)
    {
        if (widths.Sum() <= total) return widths;
        var fitted = (int[])widths.Clone();
        int left = total;
        var open = Enumerable.Range(0, widths.Length).OrderBy(c => widths[c]).ToList();
        while (open.Count > 0)
        {
            int c = open[0];
            int share = Math.Max(left / open.Count, 6);
            if (widths[c] <= share)
            {
                fitted[c] = widths[c];
            }
            else
            {
                foreach (var o in open) fitted[o] = Math.Min(widths[o], share);
                int extra = left - share * open.Count;
                foreach (var o in Enumerable.Reverse(open).Take(Math.Max(extra, 0))) fitted[o] += 1;
                break;
            }
            left -= widths[c];
            open.RemoveAt(0);
        }
        return fitted;
    }

    /// <summary><paramref name="runs"/> broken into lines of at most <paramref name="width"/> characters, between words where it can.</summary>
    internal static List<List<TextRun>> Wrap(List<TextRun> runs, int width)
    {
        if (Width(runs) <= width || width <= 0) return [runs];
        // Words as styled characters, each with the space before it.
        var words = new List<(Piece? Space, List<Piece> Chars)>();
        Piece? space = null;
        var word = new List<Piece>();
        foreach (var run in runs)
        {
            foreach (var ch in SwiftText.Characters(run.Text))
            {
                if (ch == " ")
                {
                    if (word.Count > 0) words.Add((space, word));
                    word = [];
                    space = new Piece(ch, run.Style, null);
                }
                else
                {
                    word.Add(new Piece(ch, run.Style, run.Link));
                }
            }
        }
        if (word.Count > 0) words.Add((space, word));

        var lines = new List<List<Piece>> { new() };
        foreach (var (sp, w) in words)
        {
            var chars = w;
            if (sp is { } s && lines[^1].Count > 0)
            {
                if (lines[^1].Count + 1 + chars.Count <= width)
                {
                    lines[^1].Add(s);
                }
                else
                {
                    lines.Add([]);
                }
            }
            while (lines[^1].Count + chars.Count > width)
            {
                // A word too long for a line of its own is cut.
                if (lines[^1].Count > 0 && chars.Count <= width)
                {
                    lines.Add([]);
                    continue;
                }
                int fits = width - lines[^1].Count;
                lines[^1].AddRange(chars.Take(fits));
                chars = chars.Skip(fits).ToList();
                lines.Add([]);
            }
            lines[^1].AddRange(chars);
        }
        if (lines.Count > 1 && lines[^1].Count == 0) lines.RemoveAt(lines.Count - 1);
        return lines.Select(line =>
        {
            var o = new Output();
            foreach (var piece in line) o.Append(piece.Char, piece.Style, piece.Link);
            return o.Runs;
        }).ToList();
    }

    private sealed record Piece(string Char, TextStyle Style, Uri? Link);

    private static int Width(List<TextRun> runs) => runs.Sum(r => SwiftText.Count(r.Text));

    /// <summary>The cells of <c>| a | b |</c>, keeping <c>\|</c> inside a cell.</summary>
    private static List<string> Split(string row)
    {
        var inner = row;
        if (inner.StartsWith('|')) inner = inner[1..];
        if (inner.EndsWith('|') && !inner.EndsWith("\\|", StringComparison.Ordinal)) inner = inner[..^1];
        var cells = new List<string>();
        var cell = new StringBuilder();
        bool escaped = false;
        foreach (var c in SwiftText.Characters(inner))
        {
            if (c == "|" && !escaped)
            {
                cells.Add(SwiftText.Trim(cell.ToString()));
                cell.Clear();
            }
            else if (c == "|")
            {
                // Drop the backslash before it.
                cell.Length -= 1;
                cell.Append(c);
            }
            else
            {
                cell.Append(c);
            }
            escaped = c == "\\";
        }
        cells.Add(SwiftText.Trim(cell.ToString()));
        return cells;
    }

    private static bool IsTableRow(string line) =>
        SwiftText.Count(line) > 1 && line.StartsWith('|') && line.EndsWith('|');

    private static bool IsDelimiter(string cell) => cell.Contains('-') && cell.All(c => c is '-' or ':' or ' ');

    private static string? Fence(string line)
    {
        foreach (var mark in new[] { '`', '~' })
        {
            int run = 0;
            while (run < line.Length && line[run] == mark) run++;
            if (run >= 3) return new string(mark, run);
        }
        return null;
    }

    private static bool IsRule(string line)
    {
        var chars = line.Where(c => c != ' ').ToList();
        if (chars.Count < 3 || chars[0] is not ('-' or '*' or '_')) return false;
        return chars.All(c => c == chars[0]);
    }

    private static int? Heading(string line)
    {
        int level = 0;
        while (level < line.Length && line[level] == '#') level++;
        if (level is < 1 or > 6 || level >= line.Length || line[level] != ' ') return null;
        return level;
    }

    /// <summary>Runs being built, merging neighbours of the same style.</summary>
    internal sealed partial class Output
    {
        public List<TextRun> Runs { get; } = [];

        private bool started;

        public void Append(string text, TextStyle style = TextStyle.None, Uri? link = null)
        {
            if (text.Length == 0) return;
            if (Runs.Count > 0 && Runs[^1].Style == style && Runs[^1].Link == link)
            {
                Runs[^1] = Runs[^1] with { Text = Runs[^1].Text + text };
            }
            else
            {
                Runs.Add(new TextRun(text, style, link));
            }
        }

        /// <summary>Appends <paramref name="text"/>, making the bare web addresses in it links.</summary>
        public void AppendLinking(string text, TextStyle style = TextStyle.None)
        {
            int position = 0;
            while (true)
            {
                var match = Address().Match(text, position);
                if (!match.Success) break;
                int end = match.Index + match.Length;
                // Punctuation ending a sentence is not part of the address.
                while (end > match.Index && ".,;:!?'\"".Contains(text[end - 1])) end--;
                var address = text[match.Index..end];
                Append(text[position..match.Index], style);
                Append(address, style, Uri.TryCreate(address, UriKind.Absolute, out var url) ? url : null);
                position = end;
            }
            Append(text[position..], style);
        }

        [GeneratedRegex(@"https?://[^\s<>()\[\]`]+")]
        private static partial Regex Address();

        /// <summary>Starts a line with <paramref name="text"/>, after a line break unless it is the first.</summary>
        public void Line(string text, TextStyle style = TextStyle.None)
        {
            if (started) Append("\n");
            started = true;
            Append(text, style);
        }
    }
}
