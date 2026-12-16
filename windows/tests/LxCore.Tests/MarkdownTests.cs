namespace Lx.Core.Tests;

// Ported from Tests/LxCoreTests/MarkdownTests.swift.
public class MarkdownTests
{
    private static string Text(IEnumerable<TextRun> runs) => string.Concat(runs.Select(r => r.Text));

    private static TextStyle? Style(string part, IEnumerable<TextRun> runs) =>
        runs.FirstOrDefault(r => r.Text.Contains(part, StringComparison.Ordinal))?.Style;

    [Fact]
    public void RendersInlineMarkup()
    {
        var runs = Markdown.Render("A **bold**, *slanted* `code` and [link](https://x.org) ~~gone~~.");
        Assert.Equal("A bold, slanted code and link gone.", Text(runs));
        Assert.Equal(TextStyle.Bold, Style("bold", runs));
        Assert.Equal(TextStyle.Italic, Style("slanted", runs));
        Assert.Equal(TextStyle.Code, Style("code", runs));
        Assert.Equal(TextStyle.Strike, Style("gone", runs));
        Assert.Equal(new Uri("https://x.org"), runs.First(r => r.Text == "link").Link);
    }

    [Fact]
    public void LinksBareAddresses()
    {
        var runs = Markdown.Render("See https://go.dev/dl/. Or `https://no.link` and **https://b.org**");
        Assert.Equal("See https://go.dev/dl/. Or https://no.link and https://b.org", Text(runs));
        Assert.Equal(new Uri("https://go.dev/dl/"), runs.First(r => r.Text == "https://go.dev/dl/").Link);
        Assert.Null(runs.First(r => r.Text == "https://no.link").Link);
        var bold = runs.First(r => r.Text == "https://b.org");
        Assert.Equal(new Uri("https://b.org"), bold.Link);
        Assert.Equal(TextStyle.Bold, bold.Style);
    }

    [Fact]
    public void KeepsEscapedMarkupAsText()
    {
        Assert.Equal("ax² + b_c = 5*3", Text(Markdown.Render(@"ax² \+ b\_c = 5\*3")));
    }

    [Fact]
    public void RendersBlocks()
    {
        var runs = Markdown.Render(
            """
            # Title
            - one
            - [x] done
            2. two
            > quoted
            ---
            plain
            """);
        Assert.Equal(
            """
            Title
            • one
            ☑ done
            2. two
            │ quoted
            ────────────────────────
            plain
            """,
            Text(runs));
        Assert.Equal(TextStyle.Bold | TextStyle.Heading, Style("Title", runs));
        Assert.Equal(TextStyle.Dim, Style("quoted", runs));
    }

    [Fact]
    public void KeepsCodeBlocksVerbatimWithoutFences()
    {
        var runs = Markdown.Render("before\n```sh\necho **hi**\n```\nafter");
        Assert.Equal("before\necho **hi**\nafter", Text(runs));
        Assert.Equal(TextStyle.Code, Style("echo", runs));
    }

    [Fact]
    public void SetsFormulaBlocksAsIndentedText()
    {
        var runs = Markdown.Render("roots\n```formula\nx = ─\n    2\n```\nend");
        Assert.Equal("roots\n  x = ─\n      2\nend", Text(runs));
        Assert.Equal(TextStyle.None, Style("x = ", runs));
    }

    [Fact]
    public void RendersAnOpenCodeBlockWhileItStreams()
    {
        Assert.Equal("let a", Text(Markdown.Render("```\nlet a")));
    }

    [Fact]
    public void AlignsTables()
    {
        var runs = Markdown.Render(
            """
            | Name | Size |
            |---|--:|
            | **lx** | 1 |
            | a \| b | 200 |
            """);
        Assert.Equal(
            """
            Name  │ Size
            ──────┼─────
            lx    │ 1
            a | b │ 200
            """,
            Text(runs));
        Assert.Equal(TextStyle.Bold, Style("Name", runs));
    }

    [Fact]
    public void WrapsWideTablesInTheirCells()
    {
        var runs = Markdown.Render(
            """
            | Tool | What it does |
            |---|---|
            | lx | a launcher for macOS with an ai mode |
            | fw | watches files |
            """, width: 24);
        Assert.Equal(
            """
            Tool │ What it does
            ─────┼──────────────────
            lx   │ a launcher for
                 │ macOS with an ai
                 │ mode
            ─────┼──────────────────
            fw   │ watches files
            """,
            Text(runs));
    }

    [Fact]
    public void FitsColumnsIntoWidth()
    {
        Assert.Equal([4, 10], Markdown.Fit([4, 10], 20));
        Assert.Equal([4, 13, 13], Markdown.Fit([4, 30, 30], 30));
        Assert.Equal(["abc", "def", "gh"], Markdown.Wrap([new TextRun("abcdefgh")], 3).Select(l => string.Concat(l.Select(r => r.Text))));
    }
}
