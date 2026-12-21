using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Hdf5.Models;
using Nexaflow.IO.Hdf5;

namespace Nexaflow.Features.Hdf5.ViewModels;

/// <summary>
/// The AI's view of the page. <see cref="GetContext"/> carries everything the user can see — the tree as expanded, the selected
/// object with its whole details drawer, the slice, and the table window on screen — and the tools reach anything the user could
/// navigate to. Written in English for the model (<see cref="Hdf5Report"/>); the words on screen are localized.
/// </summary>
public sealed partial class Hdf5ViewModel
{
    private const int ContextTreeLines    = 300;
    private const int ContextTableRows    = 60;
    private const int ContextTableColumns = 24;

    public bool IsContextReady => !IsLoading && _showsUnderWay == 0 && Table?.IsReading != true;

    /// <summary>The file this page reads — so two viewers pinned at once keep their tools apart.</summary>
    public string? GetSecurityContext() => FilePath;

    /// <summary>The file this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    public string GetContext()
    {
        if (IsLoading) return $"An HDF5 viewer is opening {FilePath}.";
        if (LoadProblem is not null) return $"An HDF5 viewer that could not open {FilePath}: {LoadProblem}";

        var sb = new StringBuilder();
        sb.AppendLine($"HDF5 viewer on {FilePath}.");
        sb.AppendLine("Object tree as expanded on screen (indented; a group lists the members loaded so far):");
        int lines = 0;
        foreach (var root in Roots) AppendTree(sb, root, 0, ref lines);
        if (lines >= ContextTreeLines) sb.AppendLine("  … (more of the tree is expanded; call hdf5_list for any group)");
        if (TreeFilter.Length > 0) sb.AppendLine($"Tree filter \"{TreeFilter}\" hides objects whose name does not match.");

        if (Current is not { } o)
        {
            sb.AppendLine("Nothing is selected.");
        }
        else
        {
            sb.AppendLine();
            sb.AppendLine($"Selected: {o.Path}");
            sb.AppendLine(DetailsOpen ? "Details drawer (open):" : "Details drawer (closed, so the user does not see it now):");
            Hdf5Report.AppendObject(sb, o);
            AppendAttributes(sb, AllAttributes, AttributesProblem);
            if (AttributeFilter.Length > 0)
                sb.AppendLine($"  Attribute filter \"{AttributeFilter}\" shows {Attributes.Count} of {AllAttributes.Count}.");
            AppendContent(sb);
        }

        sb.AppendLine();
        sb.Append("Call hdf5_list for a group's members, hdf5_describe for any object's details and attributes, ")
          .Append("hdf5_read for dataset elements, and hdf5_select to show the user an object or a slice, and hdf5_set_view for the table's axes and column window, the filters and the details drawer.");
        return sb.ToString();
    }

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new DelegateClientTool("hdf5_list",
            "List the members of a group in the open HDF5 file: name, kind, and for datasets type and shape. " +
            "'path' is the group's absolute path (default /); 'skip' and 'take' page through large groups (take at most 1000).",
            [
                new ClientToolParameter("path", "absolute group path, e.g. /measurements", Required: false),
                new ClientToolParameter("skip", "members to skip (default 0)", Required: false, Type: "number"),
                new ClientToolParameter("take", "members to return (default 200, at most 1000)", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation, ListToolAsync),

        new DelegateClientTool("hdf5_describe",
            "Describe any object in the open HDF5 file: kind, type, shape, max shape, layout, chunk shape and fill value, " +
            "with every attribute and its value.",
            [new ClientToolParameter("path", "absolute object path, e.g. /measurements/temperature")],
            ToolSafety.SafeOperation, DescribeToolAsync),

        new DelegateClientTool("hdf5_read",
            "Read elements of a dataset in the open HDF5 file. 'start' and 'count' are comma-separated, one number per " +
            $"dimension (e.g. start '0,10', count '5,4'); without them the first elements are read. At most {Hdf5Report.ReadLimit} elements.",
            [
                new ClientToolParameter("path", "absolute dataset path"),
                new ClientToolParameter("start", "first index per dimension, comma-separated", Required: false),
                new ClientToolParameter("count", "how many per dimension, comma-separated", Required: false),
            ],
            ToolSafety.SafeOperation, ReadToolAsync),

        new DelegateClientTool("hdf5_select",
            "Show the user an object: selects it in the tree and, for a dataset, optionally scrolls the table to 'row' " +
            "and holds the dimensions that are neither rows nor columns at 'indices' (comma-separated, one per dimension).",
            [
                new ClientToolParameter("path", "absolute object path"),
                new ClientToolParameter("row", "0-based row to scroll the table to", Required: false, Type: "number"),
                new ClientToolParameter("indices", "an index per dimension, comma-separated", Required: false),
            ],
                ToolSafety.SafeOperation, SelectToolAsync) { OnScreenOnly = true },

            new DelegateClientTool("hdf5_set_view",
                "Change what the user's page shows, as its controls do. For the dataset on screen: 'row_axis' and 'column_axis' name the dimensions laid out as rows and columns " +
                "(choosing the other's dimension swaps them), and 'column_offset' moves the window along a wide table's columns. 'tree_filter' filters the object tree by name, " +
                "'attribute_filter' the details drawer's attributes (empty text clears either), and 'details' opens or closes the details drawer. Give at least one.",
                [
                    new ClientToolParameter("row_axis", "dimension to lay out as rows (0-based)", Required: false, Type: "number"),
                    new ClientToolParameter("column_axis", "dimension to lay out as columns (0-based)", Required: false, Type: "number"),
                    new ClientToolParameter("column_offset", "first column of the window shown (0-based)", Required: false, Type: "number"),
                    new ClientToolParameter("tree_filter", "text the tree's object names must contain; empty clears", Required: false),
                    new ClientToolParameter("attribute_filter", "text the attributes must contain; empty clears", Required: false),
                    new ClientToolParameter("details", "true opens the details drawer, false closes it", Required: false, Type: "boolean"),
                ],
                ToolSafety.SafeOperation, SetViewToolAsync) { OnScreenOnly = true },
    ];

    // ── Tools ─────────────────────────────────────────────────────────────

    private async Task<ToolResult> ListToolAsync(JsonObject args, CancellationToken ct)
    {
        if (_file is not { } file) return ToolResult.Error("No HDF5 file is open.");
        var path = Hdf5Path.Normalize(ToolArgs.Str(args, "path"));
        int skip = Math.Max(0, ToolArgs.Int(args, "skip", 0));
        int take = Math.Clamp(ToolArgs.Int(args, "take", 200), 1, 1000);
        try
        {
            var listing = await file.ListAsync(path, skip, take, ct);
            var sb = new StringBuilder();
            foreach (var o in listing.Items) sb.AppendLine(Hdf5Report.OneLine(o));
            if (listing.HasMore) sb.AppendLine($"… more members follow; call again with skip {skip + listing.Items.Count}.");
            if (listing.Problem is { } problem) sb.AppendLine($"Listing stopped at a member the reader could not decode: {problem}");
            return ToolResult.Ok($"{listing.Items.Count} members of {path}", sb.ToString());
        }
        catch (Hdf5Exception ex) { return ToolResult.Error(ex.Message); }
    }

    private async Task<ToolResult> DescribeToolAsync(JsonObject args, CancellationToken ct)
    {
        if (_file is not { } file) return ToolResult.Error("No HDF5 file is open.");
        var path = Hdf5Path.Normalize(ToolArgs.Str(args, "path"));
        try
        {
            var (o, attributes) = await file.DescribeAsync(path, ct);
            if (o is null) return ToolResult.Error($"Nothing in this file is at {path}.");
            var sb = new StringBuilder();
            Hdf5Report.AppendObject(sb, o);
            AppendAttributes(sb, [.. attributes.Select(RowOf)], null);
            return ToolResult.Ok($"{o.Path}: {o.Kind}", sb.ToString());
        }
        catch (Hdf5Exception ex) { return ToolResult.Error(ex.Message); }
    }

    private async Task<ToolResult> ReadToolAsync(JsonObject args, CancellationToken ct)
    {
        if (_file is not { } file) return ToolResult.Error("No HDF5 file is open.");
        var path = Hdf5Path.Normalize(ToolArgs.Str(args, "path"));
        try
        {
            return await Task.Run(() =>
            {
                var src = file.Source;
                if (src.Stat(file.Resolve(path)) is not { Dataset: { } info } dataset)
                    return ToolResult.Error($"{path} is not a dataset.");
                if (!Hdf5Report.TrySelection(info.Space, ToolArgs.Str(args, "start"), ToolArgs.Str(args, "count"), out var selection, out var why))
                    return ToolResult.Error(why);
                if (selection.ElementCount > Hdf5Report.ReadLimit)
                    return ToolResult.Error($"That is {selection.ElementCount} elements; read at most {Hdf5Report.ReadLimit} at a time.");
                var block = src.ReadBlock(dataset.Path, selection, ct);
                return ToolResult.Ok($"{block.Count} elements of {dataset.Path}", Hdf5Report.FormatBlock(block, selection));
            }, ct);
        }
        catch (Exception ex) when (ex is Hdf5Exception or ArgumentException) { return ToolResult.Error(ex.Message); }
    }

    private async Task<ToolResult> SelectToolAsync(JsonObject args, CancellationToken ct)
    {
        var path    = ToolArgs.Str(args, "path") ?? Hdf5Path.Root;
        var row     = ToolArgs.IntOrNull(args, "row");
        var indices = ToolArgs.Str(args, "indices");
        return await _shell.RunOnUiAsync(async () =>
        {
            if (await NavigateToAsync(path) is not { Object: { } o }) return ToolResult.Error("No HDF5 file is open.");
            if (!string.Equals(o.Path, Hdf5Path.Normalize(ResolveOrSelf(path)), StringComparison.Ordinal))
                return ToolResult.Error($"Nothing is at {path}; the nearest object shown is {o.Path}.");
            await (ShowTask ?? Task.CompletedTask);
            if (Table is { } table)
            {
                if (indices is { Length: > 0 } && Hdf5Report.TryParseIndices(indices, out var at)) table.Slice.SetIndices(at);
                if (row is { } r) await table.ScrollToAsync(r);
            }
            return ToolResult.Ok($"Showing {o.Path}", ContextOfSelection());
        });
    }

    private string ResolveOrSelf(string path) => _file is { } file ? file.Resolve(path) : path;

    // ── Context text ──────────────────────────────────────────────────────

    private string ContextOfSelection()
    {
        var sb = new StringBuilder();
        if (Current is { } o) Hdf5Report.AppendObject(sb, o);
        AppendContent(sb);
        return sb.ToString();
    }

    private static void AppendTree(StringBuilder sb, Hdf5NodeViewModel node, int depth, ref int lines)
    {
        if (lines >= ContextTreeLines || !node.IsVisible) return;
        var indent = new string(' ', 2 + depth * 2);
        sb.Append(indent).AppendLine(node.Role switch
        {
            Hdf5NodeRole.Object when node.Parent is null => "/ (root group)",
            Hdf5NodeRole.Object                          => Hdf5Report.OneLine(node.Object!),
            Hdf5NodeRole.More                            => "… more members not yet listed",
            Hdf5NodeRole.Stopped                         => $"listing stopped: {node.Detail}",
            _                                            => "(not expanded)",
        });
        lines++;
        if (node.Role != Hdf5NodeRole.Object || (!node.IsExpanded && node.Parent is not null)) return;
        foreach (var child in node.Children)
        {
            if (child.Role == Hdf5NodeRole.Loading) continue;
            AppendTree(sb, child, depth + 1, ref lines);
        }
    }

    private static void AppendAttributes(StringBuilder sb, IReadOnlyList<Hdf5AttributeRow> attributes, string? problem)
    {
        if (problem is not null) { sb.AppendLine($"  Attributes could not be read: {problem}"); return; }
        sb.AppendLine(attributes.Count == 0 ? "  No attributes." : $"  Attributes ({attributes.Count}):");
        foreach (var a in attributes)
            sb.AppendLine($"    {a.Name}: {a.TypeText} = {a.Value}" + (a.HasNote ? $" ({a.Note})" : string.Empty));
    }

    private void AppendContent(StringBuilder sb)
    {
        if (ContentMessage is { } message) sb.AppendLine($"Content pane: {message}");
        if (IsGroupContent)
        {
            sb.AppendLine("Content pane: the group's members by kind — " +
                          (GroupMembers.Count == 0 ? "none" : string.Join(", ", GroupMembers.Select(m => $"{m.Kind} {m.Count}"))) + ".");
            if (GroupProblem is { } gp) sb.AppendLine($"  Listing stopped early: {gp}");
        }
        if (Table is not { } t) return;

        var v = t.Slice.Snapshot();
        var layout = new StringBuilder($"Table: {t.TotalRowCount} rows");
        if (v.RowAxis >= 0 && v.Space.Rank > 1) layout.Append($" along dimension {v.RowAxis}");
        if (v.ColumnAxis >= 0)
            layout.Append($", columns along dimension {v.ColumnAxis} showing {v.ColumnOffset}–{v.ColumnOffset + v.ColumnCount - 1} of {t.Slice.ColumnExtent}");
        foreach (var f in t.Slice.FixedIndices) layout.Append($", dimension {f.Dimension} held at {(ulong)Math.Round(f.Index)}");
        sb.AppendLine(layout.Append('.').ToString());
        if (t.Problem is { } problem) { sb.AppendLine($"The table could not read its rows: {problem}"); return; }
        if (t.Window.Count == 0) return;

        var columns = t.Columns.Take(ContextTableColumns).ToList();
        int rows = Math.Min(t.Window.Count, ContextTableRows);
        sb.AppendLine($"Rows {t.Window[0].Index}–{t.Window[rows - 1].Index} as loaded on screen (index: {string.Join(" | ", columns)}):");
        foreach (var row in t.Window.Take(rows))
            sb.AppendLine($"  {row.Index}: {string.Join(" | ", row.Cells.Take(ContextTableColumns))}");
        if (t.Window.Count > rows || t.Columns.Count > columns.Count)
            sb.AppendLine("  … the loaded window is larger than shown here; call hdf5_read for any part of it.");
    }

    private async Task<ToolResult> SetViewToolAsync(JsonObject args, CancellationToken ct)
    {
        var rowAxis = ToolArgs.IntOrNull(args, "row_axis");
        var columnAxis = ToolArgs.IntOrNull(args, "column_axis");
        var columnOffset = ToolArgs.IntOrNull(args, "column_offset");
        var treeFilter = ToolArgs.Raw(args, "tree_filter");
        var attributeFilter = ToolArgs.Raw(args, "attribute_filter");
        bool? details = args.ContainsKey("details") ? ToolArgs.Bool(args, "details") : null;
        if (rowAxis is null && columnAxis is null && columnOffset is null && treeFilter is null && attributeFilter is null && details is null)
            return ToolResult.Error("Give at least one of row_axis, column_axis, column_offset, tree_filter, attribute_filter, details.");

        return await _shell.RunOnUiAsync(async () =>
        {
            if (_file is null) return ToolResult.Error("No HDF5 file is open.");
            if (rowAxis is not null || columnAxis is not null || columnOffset is not null)
            {
                if (Table?.Slice is not { } slice) return ToolResult.Error("No dataset is on screen to lay out; select one with hdf5_select.");
                if (rowAxis is { } r && (r < 0 || r >= slice.Axes.Count) || columnAxis is { } c && (c < 0 || c >= slice.Axes.Count))
                    return ToolResult.Error($"A dimension is 0 to {slice.Axes.Count - 1} for this dataset.");
                if ((rowAxis is not null && !slice.CanChooseAxes) || (columnAxis is not null && !slice.CanChooseColumns))
                    return ToolResult.Error("This dataset has no choice of rows and columns.");
                if (rowAxis is { } row) slice.RowAxis = slice.Axes[row];
                if (columnAxis is { } column) slice.ColumnAxis = slice.Axes[column];
                if (columnOffset is { } offset) slice.ColumnOffset = Math.Clamp(offset, 0, slice.ColumnOffsetMaximum);
            }
            if (treeFilter is not null) TreeFilter = treeFilter;
            if (attributeFilter is not null) AttributeFilter = attributeFilter;
            if (details is { } open) DetailsOpen = open;

            await (ShowTask ?? Task.CompletedTask);
            if (Table is { } table) await table.RefreshWindowAsync();
            return ToolResult.Ok("view changed", ContextOfSelection());
        });
    }
}
