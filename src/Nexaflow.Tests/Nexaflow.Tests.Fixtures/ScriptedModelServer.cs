using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// A language model whose answers are written in advance: a loopback server speaking the chat-completions wire format, for a provider
/// to be pointed at by its base URL. What it is asked is answered by the newest rule that matches (<see cref="Answer"/>), streamed as
/// the format streams it, and kept (<see cref="Asked"/>), so what the app sent can be read back as well as what it made of the reply.
/// A request no rule matches is answered with <see cref="Unscripted"/>.
/// </summary>
public sealed class ScriptedModelServer : IDisposable
{
    /// <summary>What a request no rule matches is answered with.</summary>
    public const string Unscripted = "(nothing was scripted for this)";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stopped = new();
    private readonly IReadOnlyList<string> _models;
    private readonly Lock _gate = new();
    private readonly List<(Func<ModelRequest, bool> When, Func<ModelRequest, ScriptedReply> Reply)> _rules = [];

    /// <param name="models">The models it lists as its own; it answers to any.</param>
    public ScriptedModelServer(params string[] models)
    {
        _models = models;
        _listener.Start();
        _ = AcceptAsync();
    }

    /// <summary>The base URL a provider is configured with, with no trailing slash.</summary>
    public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/v1";

    /// <summary>Every completion asked for so far, in the order they came.</summary>
    public ConcurrentQueue<ModelRequest> Asked { get; } = new();

    /// <summary>Requests <paramref name="when"/> says yes to are answered with <paramref name="reply"/>, ahead of every rule before it.</summary>
    public void Answer(Func<ModelRequest, bool> when, Func<ModelRequest, ScriptedReply> reply)
    {
        lock (_gate) _rules.Insert(0, (when, reply));
    }

    /// <summary>A request whose last words from the user hold <paramref name="said"/> is answered with <paramref name="reply"/>.</summary>
    public void Answer(string said, ScriptedReply reply)
        => Answer(request => request.LastRole == "user" && request.LastSaid.Contains(said, StringComparison.Ordinal), _ => reply);

    private ScriptedReply ReplyTo(ModelRequest request)
    {
        lock (_gate)
        {
            foreach (var (when, reply) in _rules)
                if (when(request)) return reply(request);
        }
        return ScriptedReply.Says(Unscripted);
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true) _ = ServeAsync(await _listener.AcceptSocketAsync(_stopped.Token));
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException) { }   // stopped
    }

    /// <summary>One request, one answer, and the connection closed.</summary>
    private async Task ServeAsync(Socket socket)
    {
        using var owned = socket;
        try
        {
            await using var stream = new NetworkStream(socket);
            var (path, body) = await ReadRequestAsync(stream, _stopped.Token);

            if (path.EndsWith("/models", StringComparison.Ordinal))
            {
                var listed = new JsonObject
                {
                    ["object"] = "list",
                    ["data"] = new JsonArray([.. _models.Select(id => new JsonObject { ["id"] = id, ["object"] = "model", ["created"] = 0, ["owned_by"] = "scripted" })]),
                };
                await WriteHeadAsync(stream, "200 OK", "application/json");
                await WriteAsync(stream, listed.ToJsonString());
                return;
            }
            if (!path.EndsWith("/chat/completions", StringComparison.Ordinal))
            {
                await WriteHeadAsync(stream, "404 Not Found", "application/json");
                await WriteAsync(stream, """{"error":{"message":"not found"}}""");
                return;
            }

            var request = ModelRequest.Read(body);
            var reply = ReplyTo(request);
            Asked.Enqueue(request);

            await WriteHeadAsync(stream, "200 OK", "text/event-stream");
            await WriteEventAsync(stream, request.Model, new JsonObject { ["role"] = "assistant", ["content"] = reply.Opening });
            if (reply.HeldBy is { } held) await held.WaitAsync(_stopped.Token);
            if (reply.Text.Length > 0) await WriteEventAsync(stream, request.Model, new JsonObject { ["content"] = reply.Text });
            for (var i = 0; i < reply.Calls.Count; i++)
                await WriteEventAsync(stream, request.Model, new JsonObject
                {
                    ["tool_calls"] = new JsonArray(new JsonObject
                    {
                        ["index"] = i,
                        ["id"] = $"call_{Guid.NewGuid():N}",
                        ["type"] = "function",
                        ["function"] = new JsonObject { ["name"] = reply.Calls[i].Tool, ["arguments"] = reply.Calls[i].Arguments.ToJsonString() },
                    }),
                });
            await WriteEventAsync(stream, request.Model, [], reply.Calls.Count > 0 ? "tool_calls" : "stop");
            await WriteAsync(stream, "data: [DONE]\n\n");
        }
        catch (Exception e) when (e is IOException or OperationCanceledException) { }   // the client went away, or the server did
    }

    private static async Task<(string Path, string Body)> ReadRequestAsync(Stream stream, CancellationToken ct)
    {
        var head = new List<byte>();
        var one = new byte[1];
        while (!EndsWithBlankLine(head))
        {
            if (await stream.ReadAsync(one, ct) == 0) throw new IOException("The request ended before its headers did.");
            head.Add(one[0]);
        }

        var lines = Encoding.ASCII.GetString([.. head]).Split("\r\n");
        var length = lines.FirstOrDefault(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        var body = new byte[length is null ? 0 : int.Parse(length["Content-Length:".Length..])];
        await stream.ReadExactlyAsync(body, ct);
        return (lines[0].Split(' ')[1], Encoding.UTF8.GetString(body));

        static bool EndsWithBlankLine(List<byte> read)
            => read.Count >= 4 && read[^4] == '\r' && read[^3] == '\n' && read[^2] == '\r' && read[^1] == '\n';
    }

    private static Task WriteHeadAsync(Stream stream, string status, string type)
        => WriteAsync(stream, $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nConnection: close\r\n\r\n");

    private static Task WriteEventAsync(Stream stream, string model, JsonObject delta, string? finished = null)
        => WriteAsync(stream, "data: " + new JsonObject
        {
            ["id"] = "chatcmpl-scripted",
            ["object"] = "chat.completion.chunk",
            ["created"] = 0,
            ["model"] = model,
            ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["delta"] = delta, ["finish_reason"] = finished }),
        }.ToJsonString() + "\n\n");

    private static async Task WriteAsync(Stream stream, string text)
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
        await stream.FlushAsync();
    }

    public void Dispose()
    {
        _stopped.Cancel();
        _listener.Stop();
    }
}

/// <summary>What a scripted model answers: words, tools it calls, or both.</summary>
/// <param name="Text">What it says, after <paramref name="Opening"/> and once let go on.</param>
/// <param name="Calls">The tools it calls, with their arguments.</param>
public sealed record ScriptedReply(string Text, IReadOnlyList<(string Tool, JsonObject Arguments)> Calls)
{
    /// <summary>What it says at once, before it waits on <see cref="HeldBy"/>.</summary>
    public string Opening { get; init; } = "";

    /// <summary>What the rest of the reply waits for: a model still answering for as long as the test needs one.</summary>
    public Task? HeldBy { get; init; }

    public static ScriptedReply Says(string text) => new(text, []);

    public static ScriptedReply Calling(string tool, JsonObject arguments, string saying = "") => new(saying, [(tool, arguments)]);
}

/// <summary>One completion a model was asked for.</summary>
/// <param name="Model">The model asked.</param>
/// <param name="Messages">What it was given to read, in order: who said it, and the words.</param>
/// <param name="Tools">The tools it was offered.</param>
public sealed record ModelRequest(string Model, IReadOnlyList<(string Role, string Text)> Messages, IReadOnlyList<string> Tools)
{
    /// <summary>The instructions it was given.</summary>
    public string System => Messages.FirstOrDefault(message => message.Role == "system").Text ?? "";

    public string LastRole => Messages.Count > 0 ? Messages[^1].Role : "";

    public string LastSaid => Messages.Count > 0 ? Messages[^1].Text : "";

    internal static ModelRequest Read(string body)
    {
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        return new(
            root.GetProperty("model").GetString() ?? "",
            [.. root.GetProperty("messages").EnumerateArray().Select(m => (m.GetProperty("role").GetString() ?? "", Words(m)))],
            root.TryGetProperty("tools", out var tools)
                ? [.. tools.EnumerateArray().Select(t => t.GetProperty("function").GetProperty("name").GetString() ?? "")]
                : []);
    }

    /// <summary>A message's words: its content as text, or the text parts of one given in parts.</summary>
    private static string Words(JsonElement message) => !message.TryGetProperty("content", out var content) ? "" : content.ValueKind switch
    {
        JsonValueKind.String => content.GetString() ?? "",
        JsonValueKind.Array  => string.Concat(content.EnumerateArray().Select(part => part.TryGetProperty("text", out var text) ? text.GetString() : "")),
        _                    => "",
    };
}
