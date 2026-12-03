using System.Text;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// What an edit reads of a PDF's text beyond one value: references followed to what they name, number and name trees read flat, and
/// where a destination goes (12.3.2) — the page it names, however it is named.
/// </summary>
internal sealed class PdfLookup(PdfObjects objects)
{
    /// <summary>How many references are followed one after another before what they name is taken to be nothing.</summary>
    private const int MostHops = 8;

    /// <summary>How deep a tree is read: past any real document's.</summary>
    private const int Deepest = 32;

    private Dictionary<string, ContentNode>? _destinations;

    /// <summary>The objects read.</summary>
    public PdfObjects Objects => objects;

    /// <summary><paramref name="value"/>, or — where it is a reference — the value it names; null where that is no object.</summary>
    public ContentNode? Resolved(ContentNode? value)
    {
        for (var hops = 0; hops < MostHops && PdfValues.Reference(value) is { } number; hops++)
            value = objects.Object(number)?.Part(Roles.Body);

        return PdfValues.Reference(value) is null ? value : null;
    }

    /// <summary>The value <paramref name="dictionary"/> gives <paramref name="key"/>, references followed on both.</summary>
    public ContentNode? Entry(ContentNode? dictionary, string key) => Resolved(PdfValues.Entry(Resolved(dictionary), key));

    /// <summary>The items of a value that may be one or an array of them — a page's <c>/Contents</c>, an element's <c>/K</c>.</summary>
    public IReadOnlyList<ContentNode> Items(ContentNode? value)
    {
        if (value is null || value.Kind == PdfKinds.Null) return [];
        if (value.Kind == PdfKinds.Array) return [.. PdfValues.Items(value)];

        return Resolved(value) is { Kind: PdfKinds.Array } array ? [.. PdfValues.Items(array)] : [value];
    }

    /// <summary>Every key of a number tree (7.9.7) with its value, in the order of its keys.</summary>
    public List<(int Key, ContentNode Value)> NumberTree(ContentNode? tree)
    {
        var found = new List<(int Key, ContentNode Value)>();
        Walk(tree, "Nums", 0, [], (key, value) =>
        {
            if (PdfValues.Number(Resolved(key)) is { } number) found.Add(((int)number, value));
        });

        return [.. found.OrderBy(static pair => pair.Key)];
    }

    /// <summary>Every key of a name tree (7.9.6) — what it says, and as it is written — with its value, in the order they are written.</summary>
    public List<(string Key, ContentNode Written, ContentNode Value)> NameTree(ContentNode? tree)
    {
        var found = new List<(string Key, ContentNode Written, ContentNode Value)>();
        Walk(tree, "Names", 0, [], (key, value) =>
        {
            if (Key(Resolved(key)) is { } name) found.Add((name, key, value));
        });

        return found;
    }

    /// <summary>The objects a tree's nodes below its root are: what goes with the tree where it is written again flat.</summary>
    public HashSet<long> TreeNodes(ContentNode? tree)
    {
        var nodes = new HashSet<long>();
        Gather(Resolved(tree), 0);
        return nodes;

        void Gather(ContentNode? node, int depth)
        {
            if (node is null || depth > Deepest) return;

            foreach (var kid in PdfValues.Items(Resolved(PdfValues.Entry(node, "Kids"))))
                if (PdfValues.Reference(kid) is { } number && nodes.Add(number))
                    Gather(Resolved(kid), depth + 1);
        }
    }

    /// <summary>What a string or a name says, as a key to look a destination up by: a string's bytes a character each, a name's text.</summary>
    public static string? Key(ContentNode? value) => value?.Kind switch
    {
        PdfKinds.String or PdfKinds.Hex => Encoding.Latin1.GetString(PdfValues.Bytes(value)),
        PdfKinds.Name => PdfValues.Name(value),
        _ => null,
    };

    /// <summary>
    /// The destinations the document names, by name: its name tree of destinations, then its older dictionary of them — the first
    /// where both say a name.
    /// </summary>
    public IReadOnlyDictionary<string, ContentNode> Destinations()
    {
        if (_destinations is not null) return _destinations;

        var named = new Dictionary<string, ContentNode>(StringComparer.Ordinal);
        var catalog = objects.Catalog();

        foreach (var (key, _, value) in NameTree(Entry(Entry(catalog, "Names"), "Dests"))) named.TryAdd(key, value);
        foreach (var (key, value) in PdfValues.Entries(Entry(catalog, "Dests"))) named.TryAdd(key, value);

        return _destinations = named;
    }

    /// <summary>
    /// The object a destination (12.3.2) goes to — an explicit one's page, a named one looked up, one a dictionary holds in
    /// <c>/D</c> — or null where it goes to none.
    /// </summary>
    public long? Page(ContentNode? destination) => Explicit(destination) is { } array ? PdfValues.Reference(PdfValues.Items(array).FirstOrDefault()) : null;

    /// <summary>The explicit destination — <c>[page /XYZ …]</c> — a destination comes to, or null.</summary>
    public ContentNode? Explicit(ContentNode? destination)
    {
        for (var hops = 0; hops < MostHops && destination is not null; hops++)
        {
            destination = Resolved(destination);
            switch (destination?.Kind)
            {
                case PdfKinds.Array:
                    return PdfValues.Items(destination).Any() ? destination : null;
                case PdfKinds.Name or PdfKinds.String or PdfKinds.Hex:
                    destination = Key(destination) is { } name ? Destinations().GetValueOrDefault(name) : null;
                    break;
                case PdfKinds.Dictionary:
                    destination = PdfValues.Entry(destination, "D");
                    break;
                default:
                    return null;
            }
        }

        return null;
    }

    /// <summary>The object a go-to action (12.6.4.2) goes to; any other action goes nowhere in the document.</summary>
    public long? ActionPage(ContentNode? action)
    {
        var said = Resolved(action);
        return PdfValues.Name(Resolved(PdfValues.Entry(said, "S"))) == "GoTo" ? Page(PdfValues.Entry(said, "D")) : null;
    }

    /// <summary>A tree's leaves, each key and value of its <paramref name="leaves"/> arrays, its kids read in order and each once.</summary>
    private void Walk(ContentNode? node, string leaves, int depth, HashSet<long> seen, Action<ContentNode, ContentNode> each)
    {
        var resolved = Resolved(node);
        if (resolved is null || depth > Deepest) return;

        var pairs = PdfValues.Items(Resolved(PdfValues.Entry(resolved, leaves))).ToList();
        for (var at = 0; at + 1 < pairs.Count; at += 2) each(pairs[at], pairs[at + 1]);

        foreach (var kid in PdfValues.Items(Resolved(PdfValues.Entry(resolved, "Kids"))))
            if (PdfValues.Reference(kid) is not { } number || seen.Add(number))
                Walk(kid, leaves, depth + 1, seen, each);
    }
}
