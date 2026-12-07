using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Font.Models;
using Nexaflow.Features.Font.ViewModels;

namespace Nexaflow.Features.Font.ClientTools;

/// <summary>
/// Returns the details-panel contents (identity, style &amp; metrics, licensing, technical) for any font in the compare list — not
/// just the selected one. Read-only: it reads the font's faces (an installed family's from the font store, once) and changes nothing
/// on the page. The AI references a font by its 1-based list index or its name (see the page context).
/// </summary>
public sealed class FontDetailsTool(FontViewModel vm) : IClientTool
{
    public string Name => "get_font_details";

    public string Description =>
        "Read the full metadata (identity, style & metrics, licensing, technical) of a font in the " +
        "compare list. Reference it by its 1-based index in the list or by its name; omit to use the " +
        "currently selected font.";

    public IReadOnlyList<ClientToolParameter> Parameters =>
    [
        new("font", "The font to describe: its 1-based index in the compare list, or its name. " +
                    "Omit for the currently selected font.", Required: false),
    ];

    public ToolSafety Safety => ToolSafety.SafeOperation;
    public bool Parallelizable => true;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var item = vm.ResolveFont(ToolArgs.Str(arguments, "font"));
        if (item is null)
            return ToolResult.Error(
                "No matching font.",
                "No font matched that reference. Reference a font by its 1-based index in the compare " +
                "list or by its name; the page context lists them.");

        if (!item.CanRender)
            return ToolResult.Ok(
                $"{item.DisplayName} could not be loaded.",
                $"\"{item.DisplayName}\" could not be loaded: {item.LoadError}");

        var faces = await item.Font.ReadFacesAsync().WaitAsync(ct);

        var sb = new StringBuilder();
        sb.AppendLine($"Details for \"{item.DisplayName}\" ({item.SourceLabel}):");
        foreach (var row in FontDetailRows.For(item.Font, faces, item.SelectedFace?.Face))
        {
            if (row.IsHeader) sb.Append('\n').Append('[').Append(row.Label).Append("]\n");
            else sb.Append("  ").Append(row.Label).Append(": ").Append(row.Value).Append('\n');
        }

        return ToolResult.Ok($"Read details for {item.DisplayName}.", sb.ToString());
    }
}
