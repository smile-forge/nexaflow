using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.ProductManager.ViewModels;

namespace Nexaflow.Features.ProductManager.ClientTools;

/// <summary>
/// What the person does with a row of the graph search results: open the result where it lives, or show it in the graph. Each leaves the
/// shell as the row's own buttons do; neither changes the product.
/// </summary>
internal static class ProductSearchTools
{
    public static IReadOnlyList<IClientTool> For(ProductSearchViewModel vm) =>
    [
        new DelegateClientTool(
            "open_search_result",
            "Open a search result where it lives, as the row's open button does: a product node focuses the Product page on it, anything with a file " +
            "behind it opens that file. Name the result by its id, as search_page lists them; add the line for a result found in a file's text.",
            Parameters,
            ToolSafety.SafeOperation,
            (args, _) => Act(vm, args, row => vm.OpenCommand.Execute(row), "Opened", requiresFile: true)),

        new DelegateClientTool(
            "show_search_result_in_graph",
            "Open the graph viewer on a search result, as the row's graph button does, to see where it sits among what it connects to. Name the result " +
            "by its id, as search_page lists them.",
            Parameters,
            ToolSafety.SafeOperation,
            (args, _) => Act(vm, args, row => vm.ShowInGraphCommand.Execute(row), "Showed", requiresFile: false)),
    ];

    private static readonly IReadOnlyList<ClientToolParameter> Parameters =
    [
        new("result", "The result's id, as search_page lists it (a node id, or a file's path for a result in text)."),
        new("line", "For a result found in a file's text, the line it was found on. Optional.", Required: false, Type: "number"),
    ];

    private static Task<ToolResult> Act(ProductSearchViewModel vm, System.Text.Json.Nodes.JsonObject args, Action<ProductSearchRow> act, string done, bool requiresFile)
    {
        var key = ToolArgs.Str(args, "result", "id", "node_id");
        var line = ToolArgs.IntOrNull(args, "line");
        var row = vm.Results.FirstOrDefault(r => string.Equals(r.NodeId, key, StringComparison.OrdinalIgnoreCase) && (line is null || r.Line == line));
        if (row is null)
            return Task.FromResult(ToolResult.Error($"No result '{key}' is listed; search_page lists them."));
        if (requiresFile && !row.CanOpen)
            return Task.FromResult(ToolResult.Error($"'{row.Label}' has nothing to open: it is not a node of the product and has no file behind it."));

        return vm.RunOnUiAsync(() =>
        {
            act(row);
            return ToolResult.Ok($"{done} {row.Label}", $"{done} '{row.Label}'.");
        });
    }
}
