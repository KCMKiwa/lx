namespace Lx.Core.Tests;

// No Swift original: checks that SwiftText reproduces what the ported code relied on from Swift
// and C (printf rounding, Double's description, characters as grapheme clusters).
public class SwiftTextTests
{
    [Theory]
    [InlineData(1234567.891, "1234567.891")]
    [InlineData(0.0001234, "0.0001234")]
    [InlineData(1.5e-5, "1.5e-05")]
    [InlineData(123456789012.0, "1.23456789e+11")]
    [InlineData(9999999999.5, "1e+10")]
    [InlineData(-0.5, "-0.5")]
    [InlineData(2.0 / 3, "0.6666666667")]
    public void FormatsLikePrintfG(double value, string expected)
    {
        Assert.Equal(expected, SwiftText.FormatG(value, 10));
    }

    [Theory]
    [InlineData(0.125, "0.12")]
    [InlineData(0.375, "0.38")]
    [InlineData(2.675, "2.67")]
    [InlineData(-0.001, "-0.00")]
    [InlineData(1234.5, "1234.50")]
    public void FormatsLikePrintfF(double value, string expected)
    {
        Assert.Equal(expected, SwiftText.FormatFixed(value, 2));
    }

    [Theory]
    [InlineData(0.9, "0.9")]
    [InlineData(0.0, "0.0")]
    [InlineData(1.0, "1.0")]
    [InlineData(100.0, "100.0")]
    [InlineData(1e-5, "1e-05")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.30000000000000004, "0.30000000000000004")]
    public void DescribesDoublesAsSwiftDoes(double value, string expected)
    {
        Assert.Equal(expected, SwiftText.Describe(value));
    }

    [Fact]
    public void CountsCharactersAsSwiftDoes()
    {
        Assert.Equal(1, SwiftText.Count("👍🏽"));
        Assert.Equal(1, SwiftText.Count("\r\n"));
        Assert.Equal(2, SwiftText.Count("é!"));
        Assert.Equal(["a", "\r\n", "b"], SwiftText.Characters("a\r\nb"));
    }

    [Fact]
    public void TrimsOnlyBlanks()
    {
        Assert.Equal("a\n", SwiftText.Trim(" \ta\n "));
        Assert.Equal("a", SwiftText.TrimAll(" \ta\n "));
    }

    [Fact]
    public void ReadsPathsAsNSStringDoes()
    {
        Assert.Equal("b.pdf", SwiftText.LastPathComponent("/a/b.pdf"));
        Assert.Equal("b", SwiftText.LastPathComponent("/a/b/"));
        Assert.Equal("/", SwiftText.LastPathComponent("/"));
        Assert.Equal("/Users/me", SwiftText.DeletingLastPathComponent("/Users/me/a.txt"));
        Assert.Equal("/", SwiftText.DeletingLastPathComponent("/a"));
        Assert.Equal("", SwiftText.DeletingLastPathComponent("a"));
    }

    [Fact]
    public void SortsNamesAsFinderDoes()
    {
        string[] names = ["file10", "File2", "file1"];
        Assert.Equal(["file1", "File2", "file10"], names.Order(Comparer<string>.Create(SwiftText.LocalizedStandardCompare)));
    }
}
