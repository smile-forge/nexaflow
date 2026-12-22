using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// A model for a journey to talk to: enough of Ollama's API, served on this machine's loopback by the test itself, for the app to take
/// it for one. It says the replies it is given in turn, so what the assistant does is the journey's to decide, and nothing leaves the
/// machine or has to be installed on it.
/// </summary>
public sealed class LoopbackModel : IDisposable
{
    public const string Name = "journey:latest";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentQueue<string> _replies = new();

    public LoopbackModel()
    {
        _listener.Start();
        _ = AnswerAllAsync();
    }

    public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    /// <summary>What it says next, after what it was already given to say. With nothing left it says "Done.".</summary>
    public void Says(params string[] replies)
    {
        foreach (var reply in replies) _replies.Enqueue(reply);
    }

    /// <summary>A reply that calls <paramref name="tool"/>, as a model with no tool calling of its own writes one.</summary>
    public static string Calls(string tool, object arguments) => $"```client_tool\n{JsonSerializer.Serialize(new { tool, arguments })}\n```";

    /// <summary>Seeds a workspace's configuration under <paramref name="configDir"/> so that this answers for General Intelligence.</summary>
    public void Seed(string configDir, string workspace = "Default")
    {
        Write("ollama", new { ConfigName = "ollama", FriendlyName = "Ollama", Url });
        Write("ai-abilities", new
        {
            ConfigName   = "ai-abilities",
            FriendlyName = "AI",
            Columns      = new[] { new { Id = "chat", ProviderName = "Ollama", Model = Name, Kind = "Language", AssemblyFileName = "Nexaflow.Providers.Ollama.dll" } },
            Assignments  = new { GeneralIntelligence = new[] { "chat" }, Disambiguation = Array.Empty<string>(), Documents = Array.Empty<string>(), SpeechIn = Array.Empty<string>(), ImageEditing = Array.Empty<string>() },
            LocalSeeded  = true,
        });

        void Write(string config, object value)
        {
            var folder = Directory.CreateDirectory(Path.Combine(configDir, "Contexts", workspace, config)).FullName;
            File.WriteAllText(Path.Combine(folder, "config_0.0.0.1.json"), JsonSerializer.Serialize(value));
        }
    }

    private async Task AnswerAllAsync()
    {
        try { while (true) _ = AnswerAsync(await _listener.AcceptTcpClientAsync()); }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }   // stopped
    }

    /// <summary>One request, one answer, and the connection closed.</summary>
    private async Task AnswerAsync(TcpClient client)
    {
        using var owned = client;
        try
        {
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            var path   = (await reader.ReadLineAsync())?.Split(' ') is [_, var target, ..] ? target : string.Empty;
            var length = 0;
            var chunked = false;
            for (var header = await reader.ReadLineAsync(); !string.IsNullOrEmpty(header); header = await reader.ReadLineAsync())
            {
                if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(header[15..]);
                if (header.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase)) chunked = header.Contains("chunked", StringComparison.OrdinalIgnoreCase);
            }
            await ReadBodyAsync(reader, length, chunked);   // read whole, so the client is not cut off as it sends

            var content = Encoding.UTF8.GetBytes(Reply(path));
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/x-ndjson\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n"));
            await stream.WriteAsync(content);
        }
        catch (IOException) { }   // the app went away mid-answer
    }

    private static async Task ReadBodyAsync(StreamReader reader, int length, bool chunked)
    {
        if (chunked)
        {
            while (await reader.ReadLineAsync() is { } size && Convert.ToInt32(size.Split(';')[0], 16) is > 0 and var bytes)
            {
                await SkipAsync(reader, bytes);
                await reader.ReadLineAsync();
            }
            return;
        }
        await SkipAsync(reader, length);
    }

    private static async Task SkipAsync(StreamReader reader, int bytes)
    {
        var one = new char[1];
        while (bytes > 0 && await reader.ReadAsync(one) == 1) bytes -= char.IsSurrogate(one[0]) ? 2 : Encoding.UTF8.GetByteCount(one);
    }

    private string Reply(string path) => path switch
    {
        "/api/tags"     => JsonSerializer.Serialize(new { models = new[] { new { name = Name, model = Name, size = 1, digest = "journey", modified_at = "2026-01-01T00:00:00Z", details = new { family = "journey", format = "gguf" } } } }),
        "/api/show"     => """{"details":{"family":"journey","format":"gguf"},"model_info":{"general.architecture":"journey","journey.context_length":32768},"capabilities":["completion"]}""",
        "/api/generate" => JsonSerializer.Serialize(new { model = Name, created_at = "2026-01-01T00:00:00Z", response = "", done = true, done_reason = "load" }) + "\n",
        "/api/chat"     => Said(_replies.TryDequeue(out var reply) ? reply : "Done."),
        "/api/version"  => """{"version":"0.12.0"}""",
        "/api/ps"       => """{"models":[]}""",
        _               => "{}",
    };

    private static string Said(string text) =>
        JsonSerializer.Serialize(new { model = Name, created_at = "2026-01-01T00:00:00Z", message = new { role = "assistant", content = text }, done = false }) + "\n"
      + JsonSerializer.Serialize(new { model = Name, created_at = "2026-01-01T00:00:00Z", message = new { role = "assistant", content = "" }, done = true, done_reason = "stop" }) + "\n";

    public void Dispose() => _listener.Stop();
}
