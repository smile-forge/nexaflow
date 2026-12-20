using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.ClientTools;

/// <summary>
/// The Product page's version menu and its take-snapshot card: which version of the product the page shows, and committing the
/// current tree as a new read-only snapshot. Both leave the page as its controls do.
/// </summary>
internal static class ProductPageTools
{
    public static IReadOnlyList<IClientTool> For(ProductViewModel vm) =>
    [
        new DelegateClientTool(
            "product_show_version",
            "Show a version of the product on the page, as the version menu does: 'Current' is the live, editable tree, any other name is a " +
            "committed, read-only snapshot. Without a version it lists the versions there are and which one is shown.",
            [new ClientToolParameter("version", "The version to show: 'Current' or a snapshot's name.", Required: false)],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var version = ToolArgs.Str(args, "version");
                var listed = string.Join(", ", vm.Versions);
                if (string.IsNullOrWhiteSpace(version))
                    return ToolResult.Ok("versions", $"Showing '{vm.SelectedVersion}'. The versions are: {listed}.");

                var named = vm.Versions.FirstOrDefault(v => string.Equals(v, version.Trim(), StringComparison.OrdinalIgnoreCase));
                if (named is null) return ToolResult.Error($"No version '{version}'. The versions are: {listed}.");

                await vm.RunOnUiAsync(() => vm.SelectedVersion = named);
                var editable = vm.IsEditable ? "the live tree, which can be edited" : "a snapshot, which is read-only";
                return ToolResult.Ok($"showing {named}", $"Showing '{named}', {editable}.");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "product_show_node",
            "Move the Product page to a node, as clicking its arc or a needs-attention row does, so the user sees the node you are talking about. " +
            "Changes only what the page shows.",
            [new ClientToolParameter("node_id", "The node id, from product_survey, product_zoom or product_needs_attention.")],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var id = ToolArgs.Str(args, "node_id");
                var shown = false;
                await vm.RunOnUiAsync(() => shown = vm.TryShowNode(id));
                return shown
                    ? ToolResult.Ok($"showing {id}", $"The page now shows '{id}'.")
                    : ToolResult.Error($"No node '{id}'. Use product_zoom / product_survey to find node ids.");
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "product_open_snaplink",
            "Open what a snaplink points at - the code, the document or the web address - in a tab, as the arrow beside the link does. Name the node, " +
            "the concern for a link on a concern rather than on the node, and the link by index (product_zoom numbers them) or match.",
            [
                new ClientToolParameter("node_id", "The node id."),
                new ClientToolParameter("concern", "The concern tag, for a link on a concern rather than the node.", Required: false),
                new ClientToolParameter("index", "Which snaplink, as numbered by product_zoom.", Required: false),
                new ClientToolParameter("match", "...or a substring of its display; it must match exactly one.", Required: false),
            ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var (link, refused) = ProductTools.SnaplinkNamed(vm.ProductRoot, args);
                if (link is null) return refused!;
                await vm.RunOnUiAsync(() => vm.OpenSnaplink(link));
                return ToolResult.Ok($"opened {link.Display}", $"Opened [{link.Type}] {link.Display}.");
            }),

        new DelegateClientTool(
            "product_take_snapshot",
            "Commit the product's current tree as a new read-only snapshot under a version name, as the take-snapshot card does, and show it. " +
            "Writes the snapshot into the product's export folder, so the user is asked first.",
            [new ClientToolParameter("version", "The new snapshot's version name, e.g. 'v1.2.0'.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var version = ToolArgs.Str(args, "version");
                if (string.IsNullOrWhiteSpace(version)) return ToolResult.Error("Give the new snapshot's 'version' name.");

                string? refused = null;
                await vm.RunOnUiAsync(() => refused = vm.TakeSnapshotAs(version));
                return refused is null
                    ? ToolResult.Ok($"took snapshot {version.Trim()}", $"Took snapshot '{version.Trim()}' and showing it.")
                    : ToolResult.Error(refused);
            }),
    ];
}
