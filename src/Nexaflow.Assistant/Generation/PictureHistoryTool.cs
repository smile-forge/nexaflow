using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Assistant.Generation;

/// <summary>
/// <c>picture_history</c>: the workspace's generation history as compact text — a line for each picture its models made, newest
/// first, narrowed by words of the prompt, the model and the kind of making; or, for one picture, everything its record says. It
/// only reads: to draw one again the assistant asks generate_image with what the record holds.
/// </summary>
internal sealed class PictureHistoryTool(IGenerationHistory history) : IClientTool
{
    /// <summary>The entries listed when no limit is given.</summary>
    internal const int DefaultLimit = 10;

    /// <summary>The longest a prompt is quoted in a listing.</summary>
    internal const int PromptLength = 120;

    private static readonly IReadOnlyList<string> Kinds = [.. Enum.GetNames<MakingKind>().Select(k => k.ToLowerInvariant())];

    public string Name => "picture_history";

    public string Description =>
        "The pictures made in this workspace, newest first: a line for each with its id, when, the kind of making, the model, the prompt, "
        + "the seed, where it was saved and whether the file is still there. Give 'path' for everything one picture's record holds — "
        + "to draw it again exactly, pass its prompt, seed and settings to generate_image.";

    public IReadOnlyList<ClientToolParameter> Parameters =>
    [
        new("query", "Words the prompt holds.", Required: false),
        new("model", "The model's name or id.", Required: false),
        new("kind", "The kind of making.", Required: false, Choices: Kinds),
        new("period", "How far back: the past day, week, month or year. Any time when not given.", Required: false,
            Choices: [.. GenerationPeriods.All.Select(p => p.Name.ToLowerInvariant())]),
        new("limit", $"How many to list, the newest — {DefaultLimit} when not given.", Required: false, Type: "integer"),
        new("path", "A picture's path: everything its record holds, instead of a list.", Required: false),
    ];

    public ToolSafety Safety => ToolSafety.SafeOperation;

    public bool Parallelizable => true;

    public Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct) => Task.Run(() => Answer(arguments), ct);

    private ToolResult Answer(JsonObject arguments)
    {
        if (ToolArgs.Str(arguments, "path") is { Length: > 0 } path)
            return history.Find(path) is { } entry
                ? ToolResult.Ok($"how {Path.GetFileName(entry.Path)} was made", Record(entry))
                : ToolResult.Error("not in the history", $"No picture made in this workspace was saved at '{path}'.");

        MakingKind? kind = null;
        if (ToolArgs.Str(arguments, "kind") is { Length: > 0 } named)
        {
            if (!Enum.TryParse<MakingKind>(named, ignoreCase: true, out var parsed))
                return ToolResult.Error("no such kind", $"'kind' is one of {string.Join(", ", Kinds)}; '{named}' is not.");
            kind = parsed;
        }
        DateTimeOffset? since = null;
        if (ToolArgs.Str(arguments, "period") is { Length: > 0 } back)
        {
            if (GenerationPeriods.All.FirstOrDefault(p => string.Equals(p.Name, back, StringComparison.OrdinalIgnoreCase)) is not { Name: not null } period)
                return ToolResult.Error("no such period", "'period' is day, week, month or year.");
            since = DateTimeOffset.Now - period.Back;
        }
        int limit = Math.Max(1, ToolArgs.IntOrNull(arguments, "limit") ?? DefaultLimit);
        var entries = history.Query(new GenerationQuery(ToolArgs.Str(arguments, "query"), ToolArgs.Str(arguments, "model"), kind, since, limit));
        if (entries.Count == 0)
            return ToolResult.Ok("no pictures", history.IsRecording ? "No picture made in this workspace matches." : "No picture matches; the history is turned off in Options, so nothing new is added.");
        return ToolResult.Ok($"{entries.Count} picture(s)", string.Join('\n', entries.Select(Line)));
    }

    /// <summary>One entry as a line: id, when, kind, model, prompt cut short, seed, path, and whether its file is there.</summary>
    internal static string Line(GenerationEntry entry)
    {
        var made = entry.Made;
        var prompt = made.Prompt.ReplaceLineEndings(" ");
        if (prompt.Length > PromptLength) prompt = prompt[..(PromptLength - 1)] + "…";
        var line = new StringBuilder()
            .Append(entry.Id[..8]).Append(" | ")
            .Append(made.Made.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(" | ")
            .Append(made.Kind.ToString().ToLowerInvariant()).Append(" | ")
            .Append(made.Model.Name).Append(" | \"").Append(prompt).Append('"');
        if (made.Seed is { } seed) line.Append(" | seed ").Append(seed.ToString(CultureInfo.InvariantCulture));
        line.Append(" | ").Append(entry.Path).Append(File.Exists(entry.Path) ? "" : entry.Kept ? " (moved or deleted)" : " (not saved)");
        if (entry.Pinned) line.Append(" | pinned");
        return line.ToString();
    }

    /// <summary>Everything one entry's record says, a property a line.</summary>
    private static string Record(GenerationEntry entry)
    {
        var text = new StringBuilder()
            .Append("path: ").Append(entry.Path).Append(File.Exists(entry.Path) ? "" : entry.Kept ? " (moved or deleted)" : " (not saved)").Append('\n');
        foreach (var (name, values) in entry.Made.Properties())
            text.Append(name).Append(": ").Append(string.Join("; ", values)).Append('\n');
        return text.ToString().TrimEnd();
    }
}
