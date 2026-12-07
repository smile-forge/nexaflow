using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Json.Models;
using Nexaflow.Localization;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Json.ViewModels;

/// <summary>
/// One row of the page's flat display list: a node of the tree, indented by its depth, or something drawn in a node's place — its text,
/// its table, a placeholder for what a windowed file has not read yet.
/// </summary>
public abstract partial class JsonDisplayItem : ObservableObject
{
    public JsonNodeModel Node  { get; set; } = null!;
    public int           Depth { get; init; }

    /// <summary>True when a "?" page search matched this item's subtree. On the base rather than on
    /// JsonTreeDisplayItem so tree rows, table rows and virtual rows all wash the same way.</summary>
    [ObservableProperty] private bool _isSearchHit;

    /// <summary>What the row is called to a screen reader, and what UI Automation finds it by.</summary>
    public virtual string AccessibleName => Node?.DisplayKey ?? string.Empty;
}

/// <summary>A node as a row of the tree: its key, its type or value, and the toggle that opens it.</summary>
public sealed partial class JsonTreeDisplayItem : JsonDisplayItem
{
    [ObservableProperty] private bool _isExpanded;

    public bool HasChildren { get; init; }

    // Pre-computed display labels set at creation time
    public string  KeyLabel   { get; init; } = string.Empty;
    public string  TypeLabel  { get; init; } = string.Empty;
    public bool    IsValue    { get; init; }
    public JsonValueKind ValueKind { get; init; }

    /// <summary>The node's key or index (<c>$</c> for the root), then its type or value as the row shows it.</summary>
    public override string AccessibleName => $"{Node.DisplayKey} {TypeLabel}";

    /// <summary>Whether the row has a key to show: a property's name or an item's index — the root has neither.</summary>
    public bool HasKeyLabel => KeyLabel.Length > 0;

    /// <summary>The value is a string — the colour words take.</summary>
    public bool IsStringValue  => IsValue && ValueKind == JsonValueKind.String;

    /// <summary>The value is true or false — the colour a switch takes.</summary>
    public bool IsBooleanValue => IsValue && ValueKind is JsonValueKind.True or JsonValueKind.False;

    /// <summary>The value is a number — read in the text colour.</summary>
    public bool IsNumberValue  => IsValue && ValueKind == JsonValueKind.Number;
}

/// <summary>Something drawn beneath a node's row in place of its subtree: its text, or its table. At most one at a time.</summary>
public abstract class JsonInlineContentDisplayItem : JsonDisplayItem
{
    public abstract NodeViewMode ViewMode { get; }
}

/// <summary>A node's JSON as it is written, in an editor of its own beneath its row.</summary>
public sealed class JsonInlineTextDisplayItem : JsonInlineContentDisplayItem
{
    private EditedDocument? _document;

    public override NodeViewMode ViewMode => NodeViewMode.Text;

    public override string AccessibleName => Str.Format("Json.Row.TextOf", Node.DisplayKey);

    /// <summary>The node's JSON when it was opened as text.</summary>
    public string RawJson { get; init; } = string.Empty;

    /// <summary>
    /// The node's JSON as it is written in Text mode: the document the inline editor shows and writes in, made from <see cref="RawJson"/>
    /// the first time it is shown, and the row's own — so a recycled editor shows whichever row it is given, as that row was left.
    /// </summary>
    public EditedDocument Document => _document ??= new EditedDocument(RawJson);
}

/// <summary>A nested array of objects as a table beneath its row.</summary>
public sealed class JsonInlineTableDisplayItem : JsonInlineContentDisplayItem
{
    internal JsonInlineTableDisplayItem(JsonTable table) => Table = table;

    public override NodeViewMode ViewMode => NodeViewMode.Table;

    public override string AccessibleName => Str.Format("Json.Row.TableOf", Node.DisplayKey);

    /// <summary>The array as a table: its columns, and its rows in the order last asked for.</summary>
    internal JsonTable Table { get; }

    /// <summary>The table's columns, for the grid that draws it.</summary>
    public IReadOnlyList<string> Columns => Table.Columns;

    /// <summary>The table's rows, which the grid sorts by handing the order back to them.</summary>
    public System.Collections.IList Rows => Table.Rows;
}

/// <summary>
/// A top-level item a windowed file has not read yet: it holds the item's place, so the list is as long as the file and scrolls as it
/// would, until the item's batch is read in.
/// </summary>
public sealed partial class JsonVirtualDisplayItem : JsonDisplayItem
{
    /// <summary>
    /// For pre-populated placeholder items: the zero-based depth-1 root child index
    /// this row represents in the file. -1 means the item has a real VirtualJsonNodeModel
    /// sentinel in Root.Children (use Node instead).
    /// </summary>
    public int RootChildIndex { get; init; } = -1;

    public override string AccessibleName => Str.Get("Json.Tree.Loading");
}

/// <summary>A top-level item of the root array as a row of the table the whole document is shown as.</summary>
public sealed partial class JsonTableRowDisplayItem : JsonDisplayItem
{
    /// <summary>The item's cells, one per column of the table.</summary>
    public IReadOnlyList<string> Cells { get; init; } = [];
}
