using System.Text;
using System.Text.Json.Nodes;

using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Assistant.FilePages;

/// <summary>
/// Uses a tool of a file's own page on the file, as a tab of it would: the page's own tool, with its own arguments, its own
/// safety and its own announcement, so what is asked of the user is what the tab would ask. One file, or several in turn with
/// the same arguments, approved once.
/// </summary>
internal sealed class UseFileToolTool(RunPages pages) : IClientTool
{
    private const string ToolParameter = "tool", ArgumentsParameter = "arguments", FileParameter = "file", FilesParameter = "files";

    public string Name => "use_file_tool";

    public string Description =>
        "Uses a tool of a file's own page on the file, as a tab of it would (file_tools lists them): 'tool' names it, 'arguments' " +
        "holds its own arguments, and 'file' names the file, or 'files' several to use it on each in turn with the same arguments. " +
        "Asks the user first where the tool itself does. Edits made so stay unsaved until save_edits writes them; show_edits " +
        "opens them in tabs for the user.";

    public IReadOnlyList<ClientToolParameter> Parameters =>
    [
        new(ToolParameter, "The name of the page's tool, as file_tools lists it."),
        new(ArgumentsParameter, "The tool's own arguments, as file_tools describes them.", Required: false, Type: "object"),
        new(FileParameter, "The file: its name as get_file_list gives it, or its full path.", Required: false),
        new(FilesParameter, "Several files, to use the tool on each in turn with the same arguments.", Required: false, Type: "array", ItemType: "string"),
    ];

    public ToolSafety Safety => ToolSafety.RequiresApproval;

    public bool Parallelizable => false;

    /// <summary>
    /// The page's own tool's safety for each file: safe only where every file's page is already held and its tool runs
    /// unasked. A file whose page is not made yet cannot be asked, so the call is approved first.
    /// </summary>
    public ToolSafety SafetyOf(JsonObject arguments)
    {
        if (ToolArgs.Str(arguments, ToolParameter) is not { Length: > 0 } name) return ToolSafety.RequiresApproval;
        var files = Files(arguments);
        if (files.Count == 0) return ToolSafety.RequiresApproval;

        var asked = Asked(arguments);
        foreach (var file in files)
            if (pages.Held(file) is not { } page || pages.ToolOf(page, name) is not { } tool || tool.SafetyOf(asked) == ToolSafety.RequiresApproval)
                return ToolSafety.RequiresApproval;
        return ToolSafety.SafeOperation;
    }

    /// <summary>The page's own tool's announcement, for one file whose page is held.</summary>
    public ToolCallAnnouncement? Announce(JsonObject arguments)
        => ToolArgs.Str(arguments, ToolParameter) is { Length: > 0 } name && Files(arguments) is [var file]
        && pages.Held(file) is { } page && pages.ToolOf(page, name) is { } tool
            ? tool.Announce(Asked(arguments))
            : null;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        if (ToolArgs.Str(arguments, ToolParameter) is not { Length: > 0 } name)
            return ToolResult.Error("no tool named", "Name the page's tool in 'tool': file_tools lists them.");
        var files = Files(arguments);
        if (files.Count == 0)
            return ToolResult.Error("no file named", "Name the file in 'file', or several in 'files'.");

        if (files.Count == 1) return await UseAsync(files[0], name, Asked(arguments), ct);

        var results = new List<(string File, ToolResult Result)>();
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var result = await UseAsync(file, name, Asked(arguments), ct);
            if (result.HandedOff is { } work) result = await work.Finish(ct);
            results.Add((file, result));
        }
        return Together(name, results);
    }

    /// <summary>The tool used on one file, its result told as that file's.</summary>
    private async Task<ToolResult> UseAsync(string file, string name, JsonObject asked, CancellationToken ct)
    {
        var (page, refusal) = await pages.PageOfAsync(file, ct);
        if (page is null) return ToolResult.Error("no page", refusal);

        if (pages.ToolOf(page, name) is not { } tool)
            return ToolResult.Error($"no {name}",
                $"'{name}' is not a tool of the page '{page.Name}' opens in. It offers: {string.Join(", ", pages.ToolsOf(page).Select(t => t.Name))}.");

        var result = await tool.InvokeAsync(asked, ct);
        return result with { ModelText = $"[{page.Name}] {result.ModelText}" };
    }

    /// <summary>What one call on several files did, file by file.</summary>
    private static ToolResult Together(string name, IReadOnlyList<(string File, ToolResult Result)> results)
    {
        var failed = results.Count(r => r.Result.IsError || !r.Result.Success);
        var text   = new StringBuilder($"{name} on {results.Count} files, {results.Count - failed} done, {failed} not:");
        foreach (var (_, result) in results) text.Append('\n').Append(result.ModelText);

        var all = results.Select(r => r.Result).ToList();
        return new ToolResult(failed < results.Count, $"{name} on {results.Count - failed} of {results.Count} files", text.ToString(), failed == results.Count)
        {
            Attachments = Gathered(all.Select(r => r.Attachments)),
            Images      = Gathered(all.Select(r => r.Images)),
            Audio       = Gathered(all.Select(r => r.Audio)),
        };
    }

    private static IReadOnlyList<T>? Gathered<T>(IEnumerable<IReadOnlyList<T>?> lists)
        => lists.SelectMany(l => l ?? []).ToList() is { Count: > 0 } gathered ? gathered : null;

    /// <summary>The files named: 'file', and each of 'files'.</summary>
    private static IReadOnlyList<string> Files(JsonObject arguments)
    {
        var files = new List<string>();
        if (ToolArgs.Str(arguments, FileParameter, "path") is { Length: > 0 } one) files.Add(one);
        if (arguments[FilesParameter] is JsonArray many)
            foreach (var item in many)
                if (item?.GetValue<string>() is { Length: > 0 } named && !files.Contains(named, StringComparer.OrdinalIgnoreCase))
                    files.Add(named);
        return files;
    }

    /// <summary>The page's tool's own arguments, a copy of its own for each call.</summary>
    private static JsonObject Asked(JsonObject arguments)
        => arguments[ArgumentsParameter] is JsonObject asked ? (JsonObject)asked.DeepClone() : [];
}
