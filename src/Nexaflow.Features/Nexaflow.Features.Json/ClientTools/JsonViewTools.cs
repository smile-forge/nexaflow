using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Json.ViewModels;
using System.Collections.Generic;

namespace Nexaflow.Features.Json.ClientTools;

/// <summary>
/// How the node the user has selected is drawn — as a tree, a table or its own text — the toolbar's three mode toggles. The model reads
/// the document with the read tools and is told which node is selected; it does not move the user about it or write in it.
/// </summary>
internal static class JsonViewTools
{
    public static IReadOnlyList<IClientTool> For(JsonViewModel vm) =>
    [
        new DelegateClientTool(
            "show_selected_node_as",
            "Draw the node the user has selected (named in the page's context) as a \"tree\", a \"table\" (an array of objects, or the whole document when it is one) " +
            "or its \"text\" - the three view modes of the toolbar. Changes only how it is shown.",
            [ new ClientToolParameter("mode", "\"tree\", \"table\" or \"text\".") ],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                if (vm.Root is null) return Task.FromResult(ToolResult.Error("No JSON is loaded."));
                switch (ToolArgs.Str(args, "mode")?.ToLowerInvariant())
                {
                    case "tree":
                        vm.IsTreeModeActive = true;
                        break;
                    case "table":
                        if (!vm.IsTableModeAvailable) return Task.FromResult(ToolResult.Error("The selected node can't be shown as a table: only an array of objects can."));
                        vm.IsTableModeActive = true;
                        break;
                    case "text":
                        vm.IsTextModeActive = true;
                        break;
                    default:
                        return Task.FromResult(ToolResult.Error("The mode is tree, table or text."));
                }

                var shown = vm.IsTableModeActive ? "table" : vm.IsTextModeActive ? "text" : "tree";
                return Task.FromResult(ToolResult.Ok($"shown as {shown}", $"The selected node is shown as a {shown}."));
            }) { OnScreenOnly = true },
    ];
}
