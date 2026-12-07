using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Json.Services;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Json.Models;

/// <summary>What <see cref="JsonFileModel.SaveAsync"/> did.</summary>
internal enum JsonSaveResult
{
    /// <summary>Nothing had changed, so nothing was written.</summary>
    Unchanged,

    /// <summary>Part of a windowed file was never read, so writing the tree would have cut it off: nothing was written.</summary>
    PartlyLoaded,

    /// <summary>The document was written back, and is unchanged again.</summary>
    Written,
}

/// <summary>
/// A JSON file as the page holds it: read into a tree of nodes — the whole of a small file, a window onto a large one — changed in
/// place, re-indented, asked JSONPath questions and written back. The tree is the one the page shows; what it does not decide is how
/// the tree is shown.
/// <para>
/// Nothing that would lose what was never read is allowed: while any part of a windowed file is still a placeholder, a save or a
/// re-indent is refused, because the tree serialised then is only the part that was read.
/// </para>
/// </summary>
internal sealed partial class JsonFileModel : ObservableObject
{
    private readonly IVirtualFileSystem _vfs;
    private readonly JsonPathEvaluator _evaluator;

    public JsonFileModel(string filePath, IVirtualFileSystem vfs, JsonPathEvaluator evaluator)
    {
        _vfs       = vfs;
        _evaluator = evaluator;
        Loader     = new JsonFileLoader(vfs);
        FilePath   = filePath;
    }

    /// <summary>The file the document is read from and written to.</summary>
    public string FilePath { get; private set; }

    /// <summary>What reads the file — whole, or a batch of top-level items at a time.</summary>
    public JsonFileLoader Loader { get; }

    /// <summary>How many bytes the file holds.</summary>
    public long FileSize { get; private set; }

    /// <summary>Whether the file is read a window at a time rather than whole.</summary>
    public bool IsLargeFile { get; private set; }

    /// <summary>The document's root, or null before it is read or when it could not be.</summary>
    [ObservableProperty] private JsonNodeModel? _root;

    /// <summary>How many nodes the tree holds.</summary>
    [ObservableProperty] private int _nodeCount;

    /// <summary>Whether the tree differs from the file.</summary>
    [ObservableProperty] private bool _isModified;

    /// <summary>Whether some of the file is still a placeholder — anything written or re-indented now would leave it out.</summary>
    public bool HasUnloadedSections => Root is not null && HoldsPlaceholders(Root);

    /// <summary>
    /// Reads <paramref name="filePath"/>: a small file whole, a large one as its front batch with a placeholder for the rest. The result
    /// says why when there is no tree to show.
    /// </summary>
    public async Task<LoadResult> LoadAsync(string filePath, CancellationToken ct)
    {
        FilePath = filePath;
        var result = await Loader.LoadAsync(filePath, ct);
        if (result.ErrorMessage is not null) return result;

        Root        = result.Root;
        NodeCount   = result.NodeCount;
        IsLargeFile = result.IsLargeFile;
        FileSize    = result.FileSizeBytes;
        IsModified  = false;
        return result;
    }

    /// <summary>Writes the tree back to the file, unless nothing changed or part of the file was never read.</summary>
    /// <exception cref="IOException">The file could not be written.</exception>
    public async Task<JsonSaveResult> SaveAsync()
    {
        if (!IsModified || Root is null) return JsonSaveResult.Unchanged;
        if (HasUnloadedSections) return JsonSaveResult.PartlyLoaded;

        await _vfs.WriteAllTextAsync(FilePath, JsonNodeSerializer.Serialize(Root), Encoding.UTF8);
        IsModified = false;
        return JsonSaveResult.Written;
    }

    /// <summary>Re-indents the whole document into a fresh tree. False, with nothing changed, while part of the file was never read.</summary>
    public bool Reformat()
    {
        if (Root is null || HasUnloadedSections) return false;

        var parsed = JsonNode.Parse(JsonNodeSerializer.Serialize(Root, indented: true));
        var count  = 0;
        Root       = JsonFileLoader.BuildModelFromJsonNode(parsed, null, null, null, ref count);
        NodeCount  = count;
        IsModified = true;
        return true;
    }

    /// <summary>
    /// Takes <paramref name="rawText"/> — the node's JSON as it was written in its text view — as <paramref name="node"/>'s new content.
    /// False, with the node as it was, when the text is not JSON or not the same kind of container.
    /// </summary>
    public bool CommitRawJson(JsonNodeModel node, string rawText)
    {
        // Text of a node some of whose items were never read is only the part that was: taking it in would drop the rest.
        if (HoldsPlaceholders(node)) return false;

        JsonNode? parsed;
        try { parsed = JsonNode.Parse(rawText); }
        catch (JsonException) { return false; }

        var count = 0;
        switch (node)
        {
            case JsonObjectNodeModel obj when parsed is JsonObject parsedObj:
                obj.Children.Clear();
                foreach (var (key, value) in parsedObj)
                    obj.Children.Add(JsonFileLoader.BuildModelFromJsonNode(value, obj, key, null, ref count));
                break;
            case JsonArrayNodeModel arr when parsed is JsonArray parsedArr:
                arr.Children.Clear();
                for (var i = 0; i < parsedArr.Count; i++)
                    arr.Children.Add(JsonFileLoader.BuildModelFromJsonNode(parsedArr[i], arr, null, i, ref count));
                break;
            default:
                return false;
        }

        IsModified = true;
        return true;
    }

    /// <summary>
    /// Moves <paramref name="moved"/> beside <paramref name="target"/>, before or after it, renumbering an array's items. Only between
    /// siblings, and only among siblings all read: false, with nothing moved, when the two have different parents or some of their
    /// siblings are still unread placeholders — whose places, and an array's numbering, would then be guesses.
    /// </summary>
    public bool Move(JsonNodeModel moved, JsonNodeModel target, bool insertBefore)
    {
        if (moved == target || moved.Parent is null || moved.Parent != target.Parent) return false;
        if (ChildrenOf(moved.Parent) is not { } siblings || siblings.Any(s => s is VirtualJsonNodeModel)) return false;

        siblings.Remove(moved);
        var at = siblings.IndexOf(target);
        siblings.Insert(insertBefore ? at : at + 1, moved);

        if (moved.Parent is JsonArrayNodeModel array)
            for (var i = 0; i < array.Children.Count; i++) array.Children[i].Index = i;

        IsModified = true;
        return true;
    }

    /// <summary>The nodes <paramref name="jsonPath"/> addresses, in document order; none before the document is read.</summary>
    public IReadOnlyList<JsonNodeModel> Query(string jsonPath)
        => Root is null ? [] : _evaluator.Evaluate(jsonPath, Root);

    /// <summary>A node's children, or null for a value.</summary>
    public static ObservableCollection<JsonNodeModel>? ChildrenOf(JsonNodeModel? node) => node switch
    {
        JsonObjectNodeModel obj => obj.Children,
        JsonArrayNodeModel arr  => arr.Children,
        _                       => null,
    };

    /// <summary>Whether a node holds anything to open.</summary>
    public static bool HasChildren(JsonNodeModel node) => ChildrenOf(node) is { Count: > 0 };

    private static bool HoldsPlaceholders(JsonNodeModel node)
        => node is VirtualJsonNodeModel || (ChildrenOf(node)?.Any(HoldsPlaceholders) ?? false);
}
