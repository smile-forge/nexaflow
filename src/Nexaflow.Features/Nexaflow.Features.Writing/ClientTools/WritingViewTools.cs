using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Writing.ViewModels;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Nexaflow.Features.Writing.ClientTools;

/// <summary>
/// What the toolbar and the changed-on-disk banner do beside the writing itself: opening the outline, reading the file again where it
/// changed under the reader, and saving the document as another file.
/// </summary>
internal static class WritingViewTools
{
    public static IReadOnlyList<IClientTool> For(WritingViewModel vm)
    {
        var tools = new List<IClientTool> { ReloadFromDisk(vm), SaveAs(vm) };
        if (vm.OffersOutline) tools.Add(ShowOutline(vm));
        return tools;
    }

    private static IClientTool ShowOutline(WritingViewModel vm) => new DelegateClientTool(
        "show_outline",
        "Open or close the outline panel beside the rendered document, which lists its headings and marks the section being read.",
        [new ClientToolParameter("show", "True to open the outline, false to close it.", Type: "boolean")],
        ToolSafety.SafeOperation,
        (args, _) =>
        {
            if (!vm.ShowRendered) return Task.FromResult(ToolResult.Error("The outline lists the rendered document: switch to the rendered or split view first (set_view_mode)."));
            vm.IsOutlineOpen = ToolArgs.Bool(args, "show", true);
            return Task.FromResult(ToolResult.Ok(vm.IsOutlineOpen ? "outline open" : "outline closed", vm.IsOutlineOpen ? "The outline is open." : "The outline is closed."));
        }) { OnScreenOnly = true };

    private static IClientTool ReloadFromDisk(WritingViewModel vm) => new DelegateClientTool(
        "reload_from_disk",
        "Read the file again as it is on disk, in place of what the page holds — for when it changed under the reader. Drops any unsaved edits.",
        [],
        ToolSafety.RequiresApproval,
        async (_, _) =>
        {
            await vm.ReloadFromToolAsync();
            return ToolResult.Ok("reloaded", "Read the file again from disk.");
        },
        parallelizable: false);

    private static IClientTool SaveAs(WritingViewModel vm) => new DelegateClientTool(
        "save_as",
        "Save the document as another file, which the page then shows. The file must be one of the types the document can be saved as: " +
        string.Join(", ", vm.SaveExtensions) + ".",
        [new ClientToolParameter("path", "The full path of the file to write.")],
        ToolSafety.RequiresApproval,
        async (args, _) =>
        {
            var path = ToolArgs.Str(args, "path");
            if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path)) return ToolResult.Error("Give the full path of the file to write.");
            if (!vm.SaveExtensions.Contains(Path.GetExtension(path), System.StringComparer.OrdinalIgnoreCase))
                return ToolResult.Error($"A document of this kind is saved as {string.Join(", ", vm.SaveExtensions)}.");
            if (!await vm.SaveToFromToolAsync(path)) return ToolResult.Error("save failed", "The save did not complete: the file may be read-only or in use by another program.");
            return ToolResult.Ok("saved as", $"Saved the document as {path}; the page now shows that file.");
        },
        parallelizable: false);
}
