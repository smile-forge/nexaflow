using System.Text.Json.Nodes;

using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Assistant.FilePages;

/// <summary>Opens files whose edits made through their pages are not saved in tabs of their own, edits and all, for the user.</summary>
internal sealed class ShowEditsTool(RunPages pages) : IClientTool
{
    public string Name => "show_edits";

    public string Description =>
        "Opens files whose edits made through their pages are not saved in tabs of their own, edits and all, for the user to look " +
        "over and save or drop: 'file' names one, or leave it out for every one. The tabs are the user's from then on.";

    public IReadOnlyList<ClientToolParameter> Parameters =>
        [new("file", "The file to show; left out, every file with unsaved edits.", Required: false)];

    public ToolSafety Safety => ToolSafety.SafeOperation;

    public bool Parallelizable => false;

    public Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var named = ToolArgs.Str(arguments, "file", "path");
        IReadOnlyList<RunPages.FilePage> unsaved = named is { Length: > 0 }
            ? pages.Held(named) is { Made: true, HoldsUnsavedEdits: true } held ? [held] : []
            : pages.Unsaved;
        if (unsaved.Count == 0)
            return Task.FromResult(ToolResult.Ok("nothing to show", "No file worked on through its page, outside a tab, holds unsaved edits."));

        foreach (var page in unsaved) pages.Show(page);
        var names = string.Join(", ", unsaved.Select(p => $"'{p.Name}'"));
        return Task.FromResult(ToolResult.Ok($"opened {unsaved.Count} tab(s)",
            $"Opened {names} in tabs of their own, with the unsaved edits: they are the user's to save or drop now."));
    }
}
