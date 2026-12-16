using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lx.Core.Tests;

// Ported from Tests/LxCoreTests/AITests.swift.

/// <summary>Canned replies for <see cref="AI"/>, in order, recording what was sent.</summary>
internal sealed class Fake
{
    private readonly object gate = new();
    private readonly Queue<(int, string)> replies;

    public List<HttpRequest> Sent { get; } = [];

    public Fake(params (int, string)[] replies) => this.replies = new Queue<(int, string)>(replies);

    private (int, string) Next(HttpRequest request)
    {
        lock (gate)
        {
            Sent.Add(request);
            return replies.Count == 0 ? (500, "out of replies") : replies.Dequeue();
        }
    }

    public HTTP Http => new(
        (request, _) =>
        {
            var (status, body) = Next(request);
            return Task.FromResult((status, Lines(body.Split('\n'))));
        },
        (request, _) =>
        {
            var (status, body) = Next(request);
            return Task.FromResult((status, Encoding.UTF8.GetBytes(body)));
        });

    private static async IAsyncEnumerable<string> Lines(string[] lines)
    {
        foreach (var line in lines)
        {
            await Task.Yield();
            yield return line;
        }
    }

    public JsonObject Body(int n) => JsonNode.Parse(Sent[n].Body)!.AsObject();
}

/// <summary>A pass-through shrinker: decoding and scaling are the Windows app's.</summary>
internal sealed class SameImage : IImageShrinker
{
    public int? MaxSide { get; private set; }

    public byte[]? ShrinkToPng(byte[] data, int maxSide)
    {
        MaxSide = maxSide;
        return data.AsSpan().StartsWith(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }) ? data : null;
    }
}

public class AITests
{
    /// <summary>A stream that says <paramref name="parts"/> and ends with <paramref name="reason"/>.</summary>
    private static string Sse(string[] parts, string reason = "stop")
    {
        var lines = parts.Select(part =>
            "data: {\"choices\":[" + JsonSerializer.Serialize(new { delta = new { content = part } }) + "]}").ToList();
        lines.Add("data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"" + reason + "\"}]}");
        lines.Add("data: [DONE]");
        return string.Join("\n\n", lines);
    }

    private static AI Ai(Fake fake) => new("k") { Http = fake.Http, Pause = (_, _) => Task.CompletedTask };

    private sealed class Events
    {
        public List<AIEvent> All { get; } = [];

        public string Text => string.Concat(All.OfType<AIEvent.Text>().Select(t => t.Chunk));
    }

    [Fact]
    public async Task StreamsAnAnswer()
    {
        var fake = new Fake((200, Sse(["Hel", "lo"])));
        var events = new Events();
        var added = await Ai(fake).AnswerAsync([new ChatMessage.User("hi")], "high", e => events.All.Add(e));
        Assert.Equal([new ChatMessage.Assistant("Hello")], added);
        Assert.Equal("Hello", events.Text);
        var body = fake.Body(0);
        Assert.Equal("high", (string?)body["reasoning_effort"]);
        Assert.True((bool?)body["stream"]);
        var messages = body["messages"]!.AsArray();
        Assert.Equal(["system", "user"], messages.Select(m => (string?)m!["role"]));
        Assert.Equal("Bearer k", fake.Sent[0].Header("Authorization"));
        Assert.Equal("https://api.deepseek.com/chat/completions", fake.Sent[0].Url.AbsoluteUri);
    }

    [Fact]
    public async Task SendsPastedImages()
    {
        var fake = new Fake((200, Sse(["A cat."])), (200, Sse(["Grey."])));
        var png = AIImage.Prepare(TestPNG(4, 3), new SameImage())!;
        await Ai(fake).AnswerAsync([new ChatMessage.User("what is this", [png])], "low", _ => { });
        var messages = fake.Body(0)["messages"]!.AsArray();
        var parts = messages[1]!["content"]!.AsArray();
        Assert.Equal(["image_url", "text"], parts.Select(p => (string?)p!["type"]));
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), (string?)parts[0]!["image_url"]!["url"]);
        Assert.Equal("what is this", (string?)parts[1]!["text"]);

        await Ai(fake).AnswerAsync([new ChatMessage.User("", [png])], "low", _ => { });
        var alone = fake.Body(1)["messages"]!.AsArray();
        Assert.Single(alone[1]!["content"]!.AsArray());
    }

    [Fact]
    public void ShrinksLargeImages()
    {
        // The Swift test scales a real PNG with ImageIO; here scaling is IImageShrinker's, so
        // this checks that Prepare hands it the limit and passes on its refusal.
        var shrinker = new SameImage();
        Assert.NotNull(AIImage.Prepare(TestPNG(300, 100), shrinker, maxSide: 60));
        Assert.Equal(60, shrinker.MaxSide);
        Assert.NotNull(AIImage.Prepare(TestPNG(300, 100), shrinker));
        Assert.Equal(AIImage.MaxSide, shrinker.MaxSide);
        Assert.Null(AIImage.Prepare(Encoding.UTF8.GetBytes("not an image"), shrinker));
    }

    [Fact]
    public void ReadsImageTypes()
    {
        Assert.Equal("image/jpeg", AIImage.Mime([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("image/gif", AIImage.Mime(Encoding.UTF8.GetBytes("GIF89a")));
        Assert.Equal("image/webp", AIImage.Mime(Encoding.UTF8.GetBytes("RIFF\0\0\0\0WEBPVP8 ")));
        Assert.Equal("image/png", AIImage.Mime([0x89, 0x50, 0x4E, 0x47]));
    }

    [Fact]
    public async Task RunsToolsThenAnswers()
    {
        var call =
            """
            data: {"choices":[{"delta":{"content":"Let me look.","tool_calls":[{"index":0,"id":"c1","function":{"name":"search","arguments":"{\"query\":"}}]}}]}

            data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"swift 6\"}"}}]}}]}

            data: {"choices":[{"delta":{},"finish_reason":"tool_calls"}]}

            data: [DONE]
            """;
        var search = """{"results":[{"title":"Swift 6","url":"https://swift.org","summary":"Out now.","rerank_score":0.9}]}""";
        var fake = new Fake((200, call), (200, search), (200, Sse(["It shipped."])));
        var events = new Events();
        var added = await Ai(fake).AnswerAsync([new ChatMessage.User("swift?")], "low", e => events.All.Add(e));
        Assert.Contains(new AIEvent.Tool("searching swift 6"), events.All);
        Assert.Equal("Let me look.\n\nIt shipped.", events.Text);
        Assert.Equal(3, added.Count);
        Assert.Equal(
            new ChatMessage.Assistant("Let me look.", [new ToolCall("c1", "search", """{"query":"swift 6"}""")]),
            added[0]);
        var tool = Assert.IsType<ChatMessage.Tool>(added[1]);
        Assert.Equal("c1", tool.Id);
        Assert.Contains("1. Swift 6\nhttps://swift.org\nscore 0.9\nOut now.", tool.Content);
        Assert.Equal("/v1/tools/search", fake.Sent[1].Url.AbsolutePath);
        var messages = fake.Body(2)["messages"]!.AsArray();
        Assert.Equal(["system", "user", "assistant", "tool"], messages.Select(m => (string?)m!["role"]));
    }

    [Fact]
    public async Task ToolFailuresGoBackToTheModel()
    {
        var fake = new Fake((401, """{"error":{"message":"bad key"}}"""));
        var result = await Ai(fake).Run(new ToolCall("1", "fetch", """{"url":"https://a.org"}"""));
        Assert.Equal("error: DeepSeek answered 401: bad key", result);
        var bad = await Ai(fake).Run(new ToolCall("2", "fetch", """{"url":"file:///etc"}"""));
        Assert.StartsWith("error: fetch: file:///etc is no http", bad);
    }

    [Fact]
    public async Task RetriesWhatFailedOnTheWay()
    {
        var fake = new Fake((503, "busy"), (200, Sse(["ok"])));
        var added = await Ai(fake).AnswerAsync([new ChatMessage.User("q")], "low", _ => { });
        Assert.Equal([new ChatMessage.Assistant("ok")], added);
    }

    [Fact]
    public async Task ReportsRejections()
    {
        var fake = new Fake((401, """{"error":{"message":"Authentication Fails"}}"""));
        var error = await Assert.ThrowsAsync<AIError>(() => Ai(fake).AnswerAsync([new ChatMessage.User("q")], "low", _ => { }));
        Assert.Equal(AIError.Status(401, "Authentication Fails"), error);
        Assert.Single(fake.Sent);
    }

    [Fact]
    public void NoticesABrokenStream()
    {
        var stream = new ChatStream();
        _ = stream.Feed("""data: {"choices":[{"delta":{"content":"par"}}]}""");
        Assert.Throws<AIError>(() => stream.Finish());
        var bad = new ChatStream();
        Assert.Throws<AIError>(() => bad.Feed("""data: {"error":{"message":"nope"}}"""));
    }

    [Fact]
    public void IgnoresKeepAlives()
    {
        var stream = new ChatStream();
        Assert.Equal("", stream.Feed(": keep-alive"));
        Assert.Equal("", stream.Feed(""));
        Assert.Equal("x", stream.Feed("""data: {"choices":[{"delta":{"content":"x"}}]}"""));
    }

    [Fact]
    public void TruncatesLongOutput()
    {
        var text = string.Join("\n", Enumerable.Range(1, 100).Select(n => $"line {n}")) + "\n";
        var cut = AI.Truncate(text, budget: 100);
        Assert.StartsWith("line 1\n", cut);
        Assert.EndsWith("line 100\n", cut);
        Assert.Contains(" of 100 lines elided]", cut);
        Assert.True(cut.Length < 200);
        Assert.Equal("short", AI.Truncate("short", budget: 100));
    }

    /// <summary>A plain grey PNG of the given size.</summary>
    private static byte[] TestPNG(int width, int height)
    {
        var raw = new MemoryStream();
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte(0);
            for (int x = 0; x < width; x++) raw.Write([128, 128, 128, 255]);
        }
        var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) raw.WriteTo(zlib);
        var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bit depth
        header[9] = 6; // RGBA
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", compressed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        var length = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        png.Write(length);
        var typed = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        png.Write(typed);
        var crc = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
        png.Write(crc);
    }

    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }
}
