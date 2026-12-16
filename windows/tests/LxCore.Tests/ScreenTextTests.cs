namespace Lx.Core.Tests;

// Ported from Tests/LxCoreTests/ScreenTextTests.swift. The Swift suite also reads rendered text
// and a generated QR code with Vision; recognition is the Windows app's IScreenTextReader, so here
// a fake reader checks what ReadAsync makes of its answers instead.
public class ScreenTextTests
{
    [Fact]
    public void PrefersCodesOverLines()
    {
        Assert.Equal(ScreenText.Codes(["a", "b"]), ScreenText.Pick(["a", "", "b", "a"], ["x"]));
        Assert.Equal(ScreenText.Lines(["one", "two"]), ScreenText.Pick([], [" one ", "  ", "two"]));
        Assert.Equal(ScreenText.Nothing, ScreenText.Pick([""], [" "]));
    }

    [Fact]
    public void JoinsLines()
    {
        Assert.Equal("a\nb", ScreenText.Codes(["a", "b"]).Text);
        Assert.Equal("a\nb", ScreenText.Lines(["a", "b"]).Text);
        Assert.Null(ScreenText.Nothing.Text);
    }

    [Fact]
    public void Summarises()
    {
        Assert.Equal("copied QR code", ScreenText.Codes(["a"]).Summary);
        Assert.Equal("copied 2 QR codes", ScreenText.Codes(["a", "b"]).Summary);
        Assert.Equal("copied 1 char", ScreenText.Lines(["a"]).Summary);
        Assert.Equal("copied 4 chars", ScreenText.Lines(["ab", "c"]).Summary);
        Assert.Equal("no text found", ScreenText.Nothing.Summary);
    }

    private sealed class FakeReader(string[] codes, string[] lines) : IScreenTextReader
    {
        public int LinesRead { get; private set; }

        public Task<IReadOnlyList<string>> ReadCodesAsync(string imagePath, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(codes);

        public Task<IReadOnlyList<string>> ReadLinesAsync(string imagePath, CancellationToken cancellationToken = default)
        {
            LinesRead++;
            return Task.FromResult<IReadOnlyList<string>>(lines);
        }
    }

    [Fact]
    public async Task ReadsText()
    {
        var found = await ScreenText.ReadAsync("text.png", new FakeReader([], ["Hello world", "Second line"]));
        Assert.Equal(ScreenText.Lines(["Hello world", "Second line"]), found);
    }

    [Fact]
    public async Task ReadsQRCode()
    {
        var reader = new FakeReader(["https://example.com/lx"], ["ignored"]);
        Assert.Equal(ScreenText.Codes(["https://example.com/lx"]), await ScreenText.ReadAsync("code.png", reader));
        Assert.Equal(0, reader.LinesRead);
    }

    [Fact]
    public async Task FindsNothingOnABlankImage()
    {
        Assert.Equal(ScreenText.Nothing, await ScreenText.ReadAsync("blank.png", new FakeReader([], [])));
    }
}
