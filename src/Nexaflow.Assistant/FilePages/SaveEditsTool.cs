using System.Text;
using System.Text.Json.Nodes;

using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Assistant.FilePages;

/// <summary>Writes the edits made to files through their pages: one file's, or every one's.</summary>
internal sealed class SaveEditsTool(RunPages pages) : IClientTool
{
    public string Name => "save_edits";

    public string Description =>
        "Saves the edits made to files through their pages with use_file_tool, writing them to the files: 'file' names one, or " +
        "leave it out to save every file with unsaved edits.";

    public IReadOnlyList<ClientToolParameter> Parameters =>
        [new("file", "The file whose edits to save; left out, every file with unsaved edits.", Required: false)];

    /// <summary>Writing a file is approved first, as a page's own save is.</summary>
    public ToolSafety Safety => ToolSafety.RequiresApproval;

    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var named = ToolArgs.Str(arguments, "file", "path");
        IReadOnlyList<RunPages.FilePage> edited = named is { Length: > 0 }
            ? pages.Held(named) is { HoldsUnsavedEdits: true } held ? [held] : []
            : pages.Edited;
        if (edited.Count == 0)
            return ToolResult.Ok("nothing to save", named is { Length: > 0 }
                ? $"'{named}' holds no unsaved edits made through its page."
                : "No file worked on through its page holds unsaved edits.");

        var text   = new StringBuilder();
        var failed = 0;
        foreach (var page in edited)
        {
            var saved = await pages.SaveAsync(page, ct);
            if (!saved) failed++;
            text.Append(saved ? $"Saved '{page.Name}'." : $"'{page.Name}' could not be saved: it may be read-only or in use.").Append('\n');
        }
        return failed == 0
            ? ToolResult.Ok($"saved {edited.Count} file(s)", text.ToString().TrimEnd())
            : ToolResult.Error($"{failed} file(s) not saved", text.ToString().TrimEnd());
    }
}
