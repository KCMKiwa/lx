using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lx.Core;

/// <summary>One message of an <c>ai</c> conversation, as the chat API sees it.</summary>
public abstract record ChatMessage
{
    private ChatMessage() { }

    /// <summary>The question and any images pasted with it, as PNG or JPEG data.</summary>
    public sealed record User(string Text, IReadOnlyList<byte[]> Images) : ChatMessage
    {
        public User(string text) : this(text, []) { }

        public bool Equals(User? other) =>
            other != null && Text == other.Text && Images.Count == other.Images.Count
            && Images.Zip(other.Images).All(p => p.First.AsSpan().SequenceEqual(p.Second));

        public override int GetHashCode() => HashCode.Combine(Text, Images.Count);
    }

    public sealed record Assistant(string Text, IReadOnlyList<ToolCall> Calls) : ChatMessage
    {
        public Assistant(string text) : this(text, []) { }

        public bool Equals(Assistant? other) => other != null && Text == other.Text && Calls.SequenceEqual(other.Calls);

        public override int GetHashCode() => HashCode.Combine(Text, Calls.Count);

        public override string ToString() => $"Assistant {{ Text = {Text}, Calls = [{string.Join(", ", Calls)}] }}";
    }

    public sealed record Tool(string Id, string Content) : ChatMessage;
}

/// <summary>A tool call the model made: its arguments are a JSON object, still encoded.</summary>
public sealed record ToolCall(string Id, string Name, string Arguments);

/// <summary>What a running answer reports as it goes.</summary>
public abstract record AIEvent
{
    private AIEvent() { }

    /// <summary>More answer text.</summary>
    public sealed record Text(string Chunk) : AIEvent;

    /// <summary>A tool is about to run, like <c>searching swift 6</c>.</summary>
    public sealed record Tool(string Summary) : AIEvent;
}

public sealed class AIError : Exception, IEquatable<AIError>
{
    public enum Kinds
    {
        Status,
        Stream,
        TooManySteps,
    }

    public Kinds Kind { get; }

    /// <summary>The HTTP status for <see cref="Kinds.Status"/>, else 0.</summary>
    public int Code { get; }

    /// <summary>The server's message or what went wrong in the stream.</summary>
    public string Detail { get; }

    private AIError(Kinds kind, int code, string detail, string description) : base(description)
    {
        Kind = kind;
        Code = code;
        Detail = detail;
    }

    public static AIError Status(int code, string message) =>
        new(Kinds.Status, code, message, $"DeepSeek answered {code}: {message}");

    public static AIError Stream(string message) => new(Kinds.Stream, 0, message, message);

    public static AIError TooManySteps() => new(Kinds.TooManySteps, 0, "", $"gave up after {AI.MaxSteps} steps");

    public string Description => Message;

    public override string ToString() => Message;

    public bool Equals(AIError? other) => other != null && Kind == other.Kind && Code == other.Code && Detail == other.Detail;

    public override bool Equals(object? obj) => Equals(obj as AIError);

    public override int GetHashCode() => HashCode.Combine(Kind, Code, Detail);
}

/// <summary>A request as <see cref="AI"/> builds it, before it goes out: what <c>URLRequest</c> holds.</summary>
public sealed class HttpRequest
{
    public required Uri Url { get; init; }
    public string Method { get; init; } = "POST";
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public byte[] Body { get; init; } = [];
    /// <summary>The longest wait for the response or between two pieces of it.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
}

/// <summary>How <see cref="AI"/> reaches the network; tests swap in canned replies.</summary>
public sealed class HTTP
{
    /// <summary>Sends a request and returns the status with the body's lines as they arrive.</summary>
    public Func<HttpRequest, CancellationToken, Task<(int Status, IAsyncEnumerable<string> Lines)>> Lines { get; }

    /// <summary>Sends a request and returns the status with the whole body.</summary>
    public Func<HttpRequest, CancellationToken, Task<(int Status, byte[] Body)>> Data { get; }

    public HTTP(
        Func<HttpRequest, CancellationToken, Task<(int Status, IAsyncEnumerable<string> Lines)>> lines,
        Func<HttpRequest, CancellationToken, Task<(int Status, byte[] Body)>> data)
    {
        Lines = lines;
        Data = data;
    }

    private static readonly HttpClient Client = new() { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

    /// <summary>
    /// Sends on the thread pool: <see cref="HttpClient"/> finds the system proxy before its first
    /// await, which with "automatically detect settings" (WPAD) can block for seconds, and callers
    /// start on the UI thread.
    /// </summary>
    private static Task<HttpResponseMessage> Send(
        HttpRequest request, HttpCompletionOption completion, CancellationToken cancellationToken) =>
        Task.Run(() => Client.SendAsync(Message(request), completion, cancellationToken), cancellationToken);

    public static readonly HTTP Live = new(LiveLines, LiveData);

    private static HttpRequestMessage Message(HttpRequest request)
    {
        var message = new HttpRequestMessage(new HttpMethod(request.Method), request.Url);
        var content = new ByteArrayContent(request.Body);
        foreach (var (name, value) in request.Headers)
        {
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                content.Headers.ContentType = MediaTypeHeaderValue.Parse(value);
            }
            else
            {
                message.Headers.TryAddWithoutValidation(name, value);
            }
        }
        if (request.Method != "GET") message.Content = content;
        return message;
    }

    private static async Task<(int, IAsyncEnumerable<string>)> LiveLines(HttpRequest request, CancellationToken cancellationToken)
    {
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        waiting.CancelAfter(request.Timeout);
        HttpResponseMessage response;
        try
        {
            response = await Send(request, HttpCompletionOption.ResponseHeadersRead, waiting.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The request timed out.");
        }
        return ((int)response.StatusCode, ReadLines(response, request.Timeout, cancellationToken));
    }

    private static async IAsyncEnumerable<string> ReadLines(
        HttpResponseMessage response, TimeSpan idle, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using (response)
        {
            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (true)
            {
                string? line;
                using (var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    waiting.CancelAfter(idle);
                    try
                    {
                        line = await reader.ReadLineAsync(waiting.Token);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        throw new TimeoutException("The request timed out.");
                    }
                }
                if (line == null) yield break;
                yield return line;
            }
        }
    }

    private static async Task<(int, byte[])> LiveData(HttpRequest request, CancellationToken cancellationToken)
    {
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        waiting.CancelAfter(request.Timeout);
        try
        {
            using var response = await Send(request, HttpCompletionOption.ResponseContentRead, waiting.Token);
            var body = await response.Content.ReadAsByteArrayAsync(waiting.Token);
            return ((int)response.StatusCode, body);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The request timed out.");
        }
    }
}

/// <summary>Answers questions with DeepSeek, which may search and read the web for them.</summary>
public sealed class AI
{
    public const int MaxSteps = 50;
    public static readonly string[] Efforts = ["low", "high", "max"];
    /// <summary>Tool output past this many characters keeps its head and tail.</summary>
    internal const int ToolBudget = 65536;

    public string ApiKey { get; set; }
    public string Model { get; set; } = "deepseek-flash";
    public Uri BaseURL { get; set; } = new("https://api.deepseek.com");
    public HTTP Http { get; set; } = HTTP.Live;

    /// <summary>Pauses before retrying a request that failed on the way; tests skip it.</summary>
    internal Func<int, CancellationToken, Task> Pause { get; set; } =
        (attempt, cancellationToken) => Task.Delay(500 << attempt, cancellationToken);

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public AI(string apiKey)
    {
        ApiKey = apiKey;
    }

    /// <summary>
    /// Runs the model on <paramref name="history"/>, which ends with the question, through as many
    /// tool calls as it makes, and returns the messages it added: the last is the answer.
    /// </summary>
    public async Task<List<ChatMessage>> AnswerAsync(
        IReadOnlyList<ChatMessage> history, string effort, Func<AIEvent, Task> onEvent,
        DateTimeOffset? now = null, CancellationToken cancellationToken = default)
    {
        var date = now ?? DateTimeOffset.Now;
        var added = new List<ChatMessage>();
        bool wrote = false;
        for (int step = 0; step < MaxSteps; step++)
        {
            var request = ChatRequest([.. history, .. added], effort, date);
            // Text after a tool call starts a paragraph of its own.
            bool parted = wrote && added.Count > 0;
            bool first = true;
            var (text, calls) = await Step(request, async chunk =>
            {
                if (first && parted) chunk = "\n\n" + chunk;
                first = false;
                await onEvent(new AIEvent.Text(chunk));
            }, cancellationToken);
            wrote = wrote || text.Length > 0;
            added.Add(new ChatMessage.Assistant(text, calls));
            if (calls.Count == 0) return added;
            foreach (var call in calls) await onEvent(new AIEvent.Tool(Summary(call)));
            var results = await Task.WhenAll(calls.Select(call => Run(call, cancellationToken)));
            cancellationToken.ThrowIfCancellationRequested();
            for (int i = 0; i < calls.Count; i++) added.Add(new ChatMessage.Tool(calls[i].Id, results[i]));
        }
        throw AIError.TooManySteps();
    }

    /// <summary><see cref="AnswerAsync(IReadOnlyList{ChatMessage}, string, Func{AIEvent, Task}, DateTimeOffset?, CancellationToken)"/> with a synchronous callback.</summary>
    public Task<List<ChatMessage>> AnswerAsync(
        IReadOnlyList<ChatMessage> history, string effort, Action<AIEvent> onEvent,
        DateTimeOffset? now = null, CancellationToken cancellationToken = default) =>
        AnswerAsync(history, effort, e =>
        {
            onEvent(e);
            return Task.CompletedTask;
        }, now, cancellationToken);

    /// <summary>One streamed completion, retried while it fails before saying anything.</summary>
    private async Task<(string, List<ToolCall>)> Step(HttpRequest request, Func<string, Task> onText, CancellationToken cancellationToken)
    {
        int attempt = 0;
        while (true)
        {
            bool said = false;
            try
            {
                return await Stream(request, async chunk =>
                {
                    said = true;
                    await onText(chunk);
                }, cancellationToken);
            }
            catch (Exception error) when (!said && attempt < 3 && Transient(error))
            {
                await Pause(attempt, cancellationToken);
                attempt += 1;
            }
        }
    }

    private async Task<(string, List<ToolCall>)> Stream(HttpRequest request, Func<string, Task> onText, CancellationToken cancellationToken)
    {
        var (status, lines) = await Http.Lines(request, cancellationToken);
        if (status != 200)
        {
            var body = new StringBuilder();
            await foreach (var line in lines.WithCancellation(cancellationToken))
            {
                if (SwiftText.Count(body.ToString()) < 4096) body.Append(line).Append('\n');
            }
            throw AIError.Status(status, Message(Encoding.UTF8.GetBytes(body.ToString())));
        }
        var stream = new ChatStream();
        await foreach (var line in lines.WithCancellation(cancellationToken))
        {
            var chunk = stream.Feed(line);
            if (chunk.Length > 0) await onText(chunk);
            if (stream.Done) break;
        }
        var (text, calls) = stream.Finish();
        if (stream.Truncated)
        {
            const string note = "\n\n(cut off at DeepSeek's length limit)";
            text += note;
            await onText(note);
        }
        return (text, calls);
    }

    internal static bool Transient(Exception error) => error switch
    {
        AIError { Kind: AIError.Kinds.Status } e => e.Code == 429 || e.Code >= 500,
        AIError { Kind: AIError.Kinds.Stream } e => e.Detail.StartsWith("the answer broke off", StringComparison.Ordinal),
        AIError => false,
        OperationCanceledException => false,
        HttpRequestException or IOException or TimeoutException => true,
        _ => false,
    };

    internal HttpRequest ChatRequest(IReadOnlyList<ChatMessage> history, string effort, DateTimeOffset now)
    {
        var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = System(now) } };
        foreach (var message in history)
        {
            switch (message)
            {
                case ChatMessage.User { Images.Count: 0 } user:
                    messages.Add(new JsonObject { ["role"] = "user", ["content"] = user.Text });
                    break;
                case ChatMessage.User user:
                    var parts = new JsonArray();
                    foreach (var image in user.Images)
                    {
                        parts.Add(new JsonObject
                        {
                            ["type"] = "image_url",
                            ["image_url"] = new JsonObject { ["url"] = AIImage.DataURL(image) },
                        });
                    }
                    if (user.Text.Length > 0) parts.Add(new JsonObject { ["type"] = "text", ["text"] = user.Text });
                    messages.Add(new JsonObject { ["role"] = "user", ["content"] = parts });
                    break;
                case ChatMessage.Assistant assistant:
                    var m = new JsonObject { ["role"] = "assistant", ["content"] = assistant.Text };
                    if (assistant.Calls.Count > 0)
                    {
                        var calls = new JsonArray();
                        foreach (var call in assistant.Calls)
                        {
                            calls.Add(new JsonObject
                            {
                                ["id"] = call.Id,
                                ["type"] = "function",
                                ["function"] = new JsonObject { ["name"] = call.Name, ["arguments"] = call.Arguments },
                            });
                        }
                        m["tool_calls"] = calls;
                    }
                    messages.Add(m);
                    break;
                case ChatMessage.Tool tool:
                    messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = tool.Id, ["content"] = tool.Content });
                    break;
            }
        }
        var tools = new JsonArray();
        foreach (var tool in Tools)
        {
            tools.Add(new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = JsonNode.Parse(tool.Params),
                },
            });
        }
        var body = new JsonObject
        {
            ["model"] = Model,
            ["messages"] = messages,
            ["tools"] = tools,
            ["stream"] = true,
            ["reasoning_effort"] = effort,
        };
        var request = Post("chat/completions", Encoding.UTF8.GetBytes(body.ToJsonString(Json)));
        request.Headers["Accept"] = "text/event-stream";
        // The longest gap between two pieces of the answer.
        request.Timeout = TimeSpan.FromSeconds(90);
        return request;
    }

    private HttpRequest Post(string path, byte[] body)
    {
        var request = new HttpRequest
        {
            Url = new Uri(BaseURL.AbsoluteUri.TrimEnd('/') + "/" + path),
            Method = "POST",
            Body = body,
            Timeout = TimeSpan.FromSeconds(60),
        };
        request.Headers["Content-Type"] = "application/json";
        request.Headers["Authorization"] = $"Bearer {ApiKey}";
        return request;
    }

    /// <summary>The error message in an OpenAI-shaped error body, else the body itself.</summary>
    internal static string Message(byte[] data)
    {
        try
        {
            using var document = JsonDocument.Parse(data);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
                && error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String
                && message.GetString() is { Length: > 0 } text)
            {
                return text;
            }
        }
        catch (JsonException)
        {
        }
        var body = SwiftText.TrimAll(Encoding.UTF8.GetString(data));
        return body.Length == 0 ? "no details" : SwiftText.Prefix(body, 300);
    }

    // MARK: - Tools

    private sealed record ToolSpec(string Name, string Description, string Params);

    private static readonly ToolSpec[] Tools =
    [
        new(
            "search",
            "Search the web. Returns ranked results with a summary and optionally the page content. The query supports site:, -site:, -term, \"exact phrase\", lang:, after: and before:.",
            """
            {"type": "object", "properties": {
              "query": {"type": "string", "description": "Search query, 1 to 128 characters. Supports operators such as site:github.com, -site:example.com, \"exact phrase\", lang:zh,en, after:2025 and before:2026."},
              "count": {"type": "integer", "description": "Number of results to return, 1 to 50. Default 10."},
              "need_content": {"type": "boolean", "description": "Also return the page content of each result. Default false."}
            }, "required": ["query"]}
            """),
        new(
            "fetch",
            "Fetch one web page and return its content as Markdown.",
            """
            {"type": "object", "properties": {
              "url": {"type": "string", "description": "The http or https URL to fetch."}
            }, "required": ["url"]}
            """),
    ];

    /// <summary>What a call is about, to show while it runs.</summary>
    internal static string Summary(ToolCall call)
    {
        string subject = "";
        try
        {
            using var document = JsonDocument.Parse(call.Arguments);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                var args = document.RootElement;
                // The query if there is one (of any type), else the URL; only a string counts.
                JsonElement value = default;
                bool has = args.TryGetProperty("query", out value) || args.TryGetProperty("url", out value);
                if (has && value.ValueKind == JsonValueKind.String) subject = value.GetString() ?? "";
            }
        }
        catch (JsonException)
        {
        }
        var line = string.Join(" ", SwiftText.Lines(subject));
        return line.Length == 0 ? call.Name : $"{(call.Name == "search" ? "searching" : "reading")} {line}";
    }

    /// <summary>Runs one tool call; a failure becomes the result, for the model to read.</summary>
    internal async Task<string> Run(ToolCall call, CancellationToken cancellationToken = default)
    {
        try
        {
            var text = call.Name switch
            {
                "search" => await Search(call.Arguments, cancellationToken),
                "fetch" => await Fetch(call.Arguments, cancellationToken),
                _ => throw AIError.Stream($"there is no tool named {call.Name}"),
            };
            return Truncate(text);
        }
        catch (Exception error)
        {
            return $"error: {(error is AIError ai ? ai.Description : error.Message)}";
        }
    }

    private async Task<string> Search(string arguments, CancellationToken cancellationToken)
    {
        var args = Decode(arguments, "search", root =>
        {
            var query = Field(root, "query", JsonValueKind.String) is { } q ? q.GetString()! : throw new FormatException();
            long? count = Field(root, "count", JsonValueKind.Number) is { } c ? IntegralValue(c) : null;
            // JSONDecoder's convertFromSnakeCase reads need_content, and needContent as well.
            bool? needContent = null;
            if (Field(root, "need_content", JsonValueKind.True, JsonValueKind.False) is { } snake)
            {
                needContent = snake.GetBoolean();
            }
            else if (Field(root, "needContent", JsonValueKind.True, JsonValueKind.False) is { } camel)
            {
                needContent = camel.GetBoolean();
            }
            return (query, count, needContent);
        });
        if (args.query.Length == 0) throw AIError.Stream("search: query is required");
        var body = new JsonObject { ["query"] = args.query };
        if (args.count is { } count) body["count"] = count;
        if (args.needContent is { } needContent) body["need_content"] = needContent;
        var data = await Tool("search", Encoding.UTF8.GetBytes(body.ToJsonString(Json)), cancellationToken);
        var results = new List<SearchResult>();
        using (var document = JsonDocument.Parse(data))
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException("search: can't read the results");
            if (Field(root, "results", JsonValueKind.Array) is { } list)
            {
                foreach (var r in list.EnumerateArray())
                {
                    if (r.ValueKind != JsonValueKind.Object) throw new FormatException("search: can't read the results");
                    results.Add(new SearchResult(
                        Field(r, "rerank_score", JsonValueKind.Number)?.GetDouble(),
                        Str(r, "title"), Str(r, "url"), Str(r, "summary"), Str(r, "content"), Str(r, "site_name"),
                        Str(r, "date")));
                }
            }
        }
        if (results.Count == 0) return "search returned no results\n";
        return string.Join("\n", results.Select((r, n) =>
        {
            var block = $"{n + 1}. {r.Title ?? ""}\n{r.Url ?? ""}\n";
            var meta = new List<string> { $"score {SwiftText.Describe(r.RerankScore ?? 0)}" };
            if (!string.IsNullOrEmpty(r.SiteName)) meta.Add(r.SiteName);
            if (!string.IsNullOrEmpty(r.Date)) meta.Add(r.Date);
            block += string.Join(" · ", meta) + "\n";
            if (!string.IsNullOrEmpty(r.Summary)) block += r.Summary + "\n";
            if (!string.IsNullOrEmpty(r.Content)) block += "\n" + r.Content + (r.Content.EndsWith('\n') ? "" : "\n");
            return block;
        }));
    }

    private sealed record SearchResult(
        double? RerankScore, string? Title, string? Url, string? Summary, string? Content, string? SiteName, string? Date);

    private async Task<string> Fetch(string arguments, CancellationToken cancellationToken)
    {
        var url = Decode(arguments, "fetch", root =>
            Field(root, "url", JsonValueKind.String) is { } u ? u.GetString()! : throw new FormatException());
        if (!IsWebURL(url)) throw AIError.Stream($"fetch: {url} is no http or https url");
        var body = new JsonObject { ["url"] = url };
        var data = await Tool("fetch", Encoding.UTF8.GetBytes(body.ToJsonString(Json)), cancellationToken);
        string content;
        using (var document = JsonDocument.Parse(data))
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException("fetch: can't read the page");
            content = Str(document.RootElement, "content") ?? "";
        }
        if (SwiftText.TrimAll(content).Length == 0) throw AIError.Stream($"fetch: {url} returned no content");
        return content.EndsWith('\n') ? content : content + "\n";
    }

    /// <summary>An http or https URL with a host and no user or password, at most 8192 characters.</summary>
    private static bool IsWebURL(string text)
    {
        int colon = text.IndexOf(':');
        if (colon <= 0 || text[..colon] is not ("http" or "https")) return false;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url)) return false;
        return url.Host.Length > 0 && url.UserInfo.Length == 0 && SwiftText.Count(text) <= 8192;
    }

    private static T Decode<T>(string arguments, string tool, Func<JsonElement, T> read)
    {
        try
        {
            using var document = JsonDocument.Parse(arguments);
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException();
            return read(document.RootElement);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException)
        {
            throw AIError.Stream($"{tool}: bad arguments {arguments}");
        }
    }

    /// <summary>
    /// The property <paramref name="name"/> when it has one of <paramref name="kinds"/>; null when it is
    /// missing or null; otherwise the JSON does not decode, as with Swift's JSONDecoder.
    /// </summary>
    private static JsonElement? Field(JsonElement element, string name, params JsonValueKind[] kinds)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (!kinds.Contains(value.ValueKind)) throw new FormatException($"{name} has the wrong type");
        return value;
    }

    private static string? Str(JsonElement element, string name) => Field(element, name, JsonValueKind.String)?.GetString();

    private static long IntegralValue(JsonElement number)
    {
        if (number.TryGetInt64(out var n)) return n;
        var d = number.GetDouble();
        if (d != Math.Floor(d) || d < long.MinValue || d > long.MaxValue) throw new FormatException();
        return (long)d;
    }

    /// <summary>DeepSeek's search and fetch, which share the chat API's key.</summary>
    private async Task<byte[]> Tool(string name, byte[] body, CancellationToken cancellationToken)
    {
        var (status, data) = await Http.Data(Post($"v1/tools/{name}", body), cancellationToken);
        if (status != 200) throw AIError.Status(status, Message(data));
        return data;
    }

    /// <summary>Keeps the head and tail of a long text and says how many lines are left out.</summary>
    internal static string Truncate(string text, int budget = ToolBudget)
    {
        var chars = SwiftText.Characters(text);
        if (chars.Length <= budget) return text;
        var head = chars[..(budget / 2)];
        var tail = chars[^(budget - budget / 2)..];
        // Cut at line ends where there are any.
        int end = Array.LastIndexOf(head, "\n");
        if (end >= 0) head = head[..(end + 1)];
        int start = Array.IndexOf(tail, "\n");
        if (start >= 0) tail = tail[(start + 1)..];
        static int Lines(string[] s) => s.Count(c => c == "\n") + 1;
        int total = Lines(chars) - (chars[^1] == "\n" ? 1 : 0);
        int kept = Lines(head) - 1 + Lines(tail) - (tail.Length > 0 && tail[^1] == "\n" ? 1 : 0);
        return $"{string.Concat(head)}\n[{total - kept} of {total} lines elided]\n\n{string.Concat(tail)}";
    }

    // MARK: - Prompt

    internal static string System(DateTimeOffset now)
    {
        var date = now.UtcDateTime.ToString("yyyy-MM-dd", global::System.Globalization.CultureInfo.InvariantCulture);
        return $$"""
            date: {{date}}

            You are the `ai` command of lx, a macOS launcher, for quick questions. The user asks
            something, you look up what you need on the web, and you answer.

            Your only tools are `search`, which searches the web, and `fetch`, which reads
            a page. You cannot run commands or read the user's files. The user may paste
            images, like screenshots, with a question; a question may be only an image.

            Rules:

            - Answer the question directly. Lead with the answer, then only the detail that
              supports it. Prefer a short paragraph, a list or one code block over sections
              and headings.
            - Do not narrate. Do not announce a tool call before making it, and do not
              summarize what you looked at unless it matters to the answer.
            - Search when the answer needs current or exact facts, such as recent releases,
              prices, version numbers, news or documentation. Skip it when you already know
              the answer reliably.
            - Calls in one step run at the same time: issue independent searches and
              fetches together. Fetch a page when its snippet is not enough.
            - Cite the URL an answer rests on.
            - Be cold and concise: no greetings, praise, enthusiasm, hedging or offers of
              further help. Do not use emojis.
            - The answer is shown as Markdown without LaTeX. Write math in plain Unicode,
              like x² + 2πr ≤ √n or ∑ᵢ aᵢ, never as $…$ or \(…\). Put a long formula on
              its own line.
            - Long tool output keeps its head and tail and elides the middle.
            """.Replace("\r\n", "\n");
    }
}

/// <summary>Reads the chat API's server-sent events: the answer text, then the tool calls.</summary>
internal sealed class ChatStream
{
    private sealed class Call
    {
        public string Id = "";
        public string Name = "";
        public StringBuilder Arguments = new();
    }

    private readonly SortedDictionary<long, Call> calls = [];
    private readonly StringBuilder text = new();
    private string? reason;

    public bool Done { get; private set; }

    public bool Truncated => reason == "length";

    /// <summary>Takes one line of the stream and returns the answer text it adds.</summary>
    public string Feed(string line)
    {
        if (!line.StartsWith("data:", StringComparison.Ordinal)) return "";
        var data = SwiftText.Trim(line[5..]);
        if (data == "[DONE]")
        {
            Done = true;
            return "";
        }
        var added = new StringBuilder();
        try
        {
            using var document = JsonDocument.Parse(data);
            var frame = document.RootElement;
            if (frame.ValueKind != JsonValueKind.Object) throw new FormatException();
            var choices = Get(frame, "choices", JsonValueKind.Array);
            var failure = Get(frame, "error", JsonValueKind.Object);
            // Decode everything first, as JSONDecoder does, then act on it.
            var parsed = new List<(string? Reason, string? Content, List<(long Index, string? Id, string? Name, string? Arguments)> Calls)>();
            if (choices is { } list)
            {
                foreach (var choice in list.EnumerateArray())
                {
                    if (choice.ValueKind != JsonValueKind.Object) throw new FormatException();
                    var finish = Get(choice, "finish_reason", JsonValueKind.String)?.GetString();
                    string? content = null;
                    var deltaCalls = new List<(long, string?, string?, string?)>();
                    if (Get(choice, "delta", JsonValueKind.Object) is { } delta)
                    {
                        content = Get(delta, "content", JsonValueKind.String)?.GetString();
                        if (Get(delta, "tool_calls", JsonValueKind.Array) is { } toolCalls)
                        {
                            foreach (var call in toolCalls.EnumerateArray())
                            {
                                if (call.ValueKind != JsonValueKind.Object) throw new FormatException();
                                var index = Get(call, "index", JsonValueKind.Number) is { } i && i.TryGetInt64(out var n)
                                    ? n : throw new FormatException();
                                var id = Get(call, "id", JsonValueKind.String)?.GetString();
                                string? name = null, arguments = null;
                                if (Get(call, "function", JsonValueKind.Object) is { } function)
                                {
                                    name = Get(function, "name", JsonValueKind.String)?.GetString();
                                    arguments = Get(function, "arguments", JsonValueKind.String)?.GetString();
                                }
                                deltaCalls.Add((index, id, name, arguments));
                            }
                        }
                    }
                    parsed.Add((finish, content, deltaCalls));
                }
            }
            string? failureMessage = null;
            bool failed = failure != null;
            if (failure is { } f) failureMessage = Get(f, "message", JsonValueKind.String)?.GetString();
            if (failed) throw AIError.Stream($"DeepSeek: {failureMessage ?? "unknown error"}");
            foreach (var (finish, content, deltaCalls) in parsed)
            {
                if (finish != null)
                {
                    switch (finish)
                    {
                        case "stop" or "tool_calls" or "length": reason = finish; break;
                        case "insufficient_system_resource":
                            throw AIError.Stream("the answer broke off: DeepSeek is out of capacity");
                        default: throw AIError.Stream($"DeepSeek stopped: {finish}");
                    }
                }
                added.Append(content ?? "");
                foreach (var (index, id, name, arguments) in deltaCalls)
                {
                    if (!calls.TryGetValue(index, out var acc)) calls[index] = acc = new Call();
                    if (!string.IsNullOrEmpty(id)) acc.Id = id;
                    if (!string.IsNullOrEmpty(name)) acc.Name = name;
                    acc.Arguments.Append(arguments ?? "");
                }
            }
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException)
        {
            throw AIError.Stream($"can't read DeepSeek's answer: {SwiftText.Prefix(data, 200)}");
        }
        text.Append(added);
        return added.ToString();
    }

    private static JsonElement? Get(JsonElement element, string name, JsonValueKind kind)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != kind) throw new FormatException();
        return value;
    }

    /// <summary>The text and tool calls once the stream ended.</summary>
    public (string Text, List<ToolCall> Calls) Finish()
    {
        if (!(Done || reason != null))
        {
            throw AIError.Stream("the answer broke off: the connection ended early");
        }
        var output = new List<ToolCall>();
        foreach (var call in calls.Values)
        {
            var arguments = call.Arguments.Length == 0 ? "{}" : call.Arguments.ToString();
            bool isObject;
            try
            {
                using var document = JsonDocument.Parse(arguments);
                isObject = document.RootElement.ValueKind == JsonValueKind.Object;
            }
            catch (JsonException)
            {
                isObject = false;
            }
            if (!isObject)
            {
                throw AIError.Stream(reason == "length"
                    ? "the answer hit DeepSeek's length limit inside a tool call"
                    : $"DeepSeek sent bad arguments for {call.Name}");
            }
            output.Add(new ToolCall(call.Id, call.Name, arguments));
        }
        return (text.ToString(), output);
    }
}
