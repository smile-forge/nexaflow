using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.ProductManager.Graph.ViewModels;

namespace Nexaflow.Features.ProductManager.Graph.ClientTools;

/// <summary>
/// What the person does in the graph's toolbar and Segments rail beyond re-centring on a node: how far out and how confident the
/// neighbourhood reaches, which segments and hyperedges it shows, going back, returning to the product root, and opening the selected
/// node's source. Each leaves the page as its control does.
/// </summary>
internal static class GraphViewTools
{
    public static IReadOnlyList<IClientTool> For(GraphViewModel vm) =>
    [
        new DelegateClientTool(
            "set_graph_view",
            "Change what the graph shows around its focus, as the toolbar and the Segments rail do. Only what is given changes: hops (how many edges " +
            "out, 1 to 10), min_confidence (0 to 1; edges below it are dropped), show_hyperedges, segments_expanded (the rail open or folded), " +
            "segment with segment_visible (show or hide one segment by its label), show_all_segments (true shows every segment again).",
            [
                new ClientToolParameter("hops", "How many edges out from the focus, 1 to 10.", Required: false, Type: "number"),
                new ClientToolParameter("min_confidence", "Edges below this confidence are dropped, 0 to 1.", Required: false, Type: "number"),
                new ClientToolParameter("show_hyperedges", "Show the hyperedges.", Required: false, Type: "boolean"),
                new ClientToolParameter("segments_expanded", "Open or fold the Segments rail.", Required: false, Type: "boolean"),
                new ClientToolParameter("segment", "A segment's label, from read_graph's rail or the context.", Required: false),
                new ClientToolParameter("segment_visible", "With segment: show (true) or hide (false) it.", Required: false, Type: "boolean"),
                new ClientToolParameter("show_all_segments", "true to show every segment again.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var told = string.Empty;
                await vm.RunOnUiAsync(() => told = Apply(vm, args));
                return told.StartsWith("error:", StringComparison.Ordinal) ? ToolResult.Error(told[6..].Trim()) : ToolResult.Ok("graph view changed", told);
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "graph_back",
            "Go back to the node the graph was focused on before, as the Back button does.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                if (!vm.BackCommand.CanExecute(null)) return ToolResult.Error("There is no earlier focus to go back to.");
                await vm.RunOnUiAsync(() => vm.BackCommand.Execute(null));
                return ToolResult.Ok("went back", $"Focused again on \"{vm.FocusLabel}\".");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "reset_graph_focus",
            "Re-centre the graph on the product's root and lay it out afresh, as the Root button does.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                await vm.RunOnUiAsync(() => vm.ResetFocusCommand.Execute(null));
                return ToolResult.Ok("focus reset", $"Focused on \"{vm.FocusLabel}\", the product's root.");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "open_node_in_code",
            "Open the source of the node the graph has selected in a Code or Markdown tab, at the node's place in it, as the node drawer's button does. " +
            "focus_node selects a node first.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                if (vm.SelectedNode is not { HasFile: true } node) return ToolResult.Error("The selected node has no source file to open.");
                await vm.RunOnUiAsync(() => vm.OpenInCodeCommand.Execute(null));
                return ToolResult.Ok("opened", $"Opened the source of \"{node.Label}\".");
            }),
    ];

    /// <summary>Sets what is given, as the controls do. Runs on the UI thread. Starts with "error:" when it cannot.</summary>
    private static string Apply(GraphViewModel vm, System.Text.Json.Nodes.JsonObject args)
    {
        if (!vm.IsLoaded || vm.HasError) return "error: The graph is not loaded.";
        var hops = ToolArgs.IntOrNull(args, "hops");
        var confidence = ToolArgs.DoubleOrNull(args, "min_confidence");
        if (hops is < 1 or > 10) return "error: hops is from 1 to 10.";
        if (confidence is < 0 or > 1) return "error: min_confidence is from 0 to 1.";

        var segment = ToolArgs.Str(args, "segment");
        CommunitySegmentViewModel? picked = null;
        if (segment is not null)
        {
            picked = vm.Communities.FirstOrDefault(c => string.Equals(c.Label, segment, StringComparison.OrdinalIgnoreCase));
            if (picked is null) return $"error: No segment '{segment}'. The segments are: {string.Join(", ", vm.Communities.Select(c => c.Label))}.";
            if (ToolArgs.BoolOrNull(args, "segment_visible") is null) return "error: Say with segment_visible whether to show or hide it.";
        }

        if (hops is { } h) vm.HopRadius = h;
        if (confidence is { } c) vm.MinConfidence = c;
        if (ToolArgs.BoolOrNull(args, "show_hyperedges") is { } edges) vm.ShowHyperEdges = edges;
        if (ToolArgs.BoolOrNull(args, "segments_expanded") is { } expanded) vm.IsSegmentsRailExpanded = expanded;
        if (ToolArgs.BoolOrNull(args, "show_all_segments") == true) vm.ShowAllCommunitiesCommand.Execute(null);
        if (picked is not null) picked.IsVisible = ToolArgs.BoolOrNull(args, "segment_visible") == true;

        return $"The graph shows {vm.HopRadius} hop(s) around \"{vm.FocusLabel}\" at confidence {vm.MinConfidence:0.##} and above, {vm.Nodes.Count} node(s).";
    }
}
