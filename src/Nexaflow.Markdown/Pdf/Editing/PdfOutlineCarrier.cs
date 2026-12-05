using System.Globalization;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// The outline (12.3.3). An item whose page is taken out goes with it, unless it has items under it still, when it stays as a
/// heading going nowhere; where the pages were put in another order its items follow their pages; and every item kept keeps its
/// title, colour, style, element and open or closed state, its links to the items around it and its count worked out again. Items
/// stay the objects they were, so only what changes of them is written — and an outline nothing happens to is not written at all.
/// <para>
/// The outline of a document whose pages are inserted joins this one: its top items placed among this one's by the pages they go
/// to, each of its items going to its page directly, since the names its own document gave its pages are given apart from this
/// one's. A document with no outline of its own is given one where what is inserted brings one.
/// </para>
/// </summary>
internal sealed class PdfOutlineCarrier : IPdfCarrier
{
    /// <summary>How deep items are read under one another: past any real outline.</summary>
    private const int Deepest = 64;

    /// <summary>How many items are read: past any real outline.</summary>
    private const int Most = 1_000_000;

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (carrying.Root is not { } root) return;

        var written = PdfValues.Entry(carrying.Catalog, "Outlines");
        var outlines = PdfValues.Reference(written);
        var visited = new HashSet<long>();
        var read = carrying.Lookup.Resolved(written) is { Kind: PdfKinds.Dictionary } dictionary ? Read(carrying.Lookup, dictionary, 0, visited) : [];
        var kept = Kept(carrying, read);
        Retarget(carrying, kept);

        var joined = carrying.Inserted.SelectMany(source => Joined(carrying, source)).ToList();
        if (joined.Count == 0 && Same(read, kept)) return;

        var staying = new HashSet<long>();
        Gather(kept, staying);
        foreach (var number in visited)
            if (!staying.Contains(number))
                carrying.Edit.Remove(number);

        var items = PdfByPage.Interleaved(kept, joined, static item => item.Page);
        if (items.Count == 0)
        {
            carrying.Edit.Set(root, "Outlines", null);
            if (outlines is { } gone) carrying.Edit.Remove(gone);
            return;
        }

        var top = new (string Key, string Value)[]
        {
            ("First", PdfWritten.Reference(items[0].Number)),
            ("Last", PdfWritten.Reference(items[^1].Number)),
            ("Count", Visible(items).ToString(CultureInfo.InvariantCulture)),
        };

        long parent;
        if (outlines is { } existing && carrying.Body(existing) is { Kind: PdfKinds.Dictionary })
        {
            parent = existing;
            foreach (var (key, value) in top) carrying.Edit.Set(parent, key, value);
        }
        else
        {
            parent = carrying.Edit.Add(PdfWritten.Dictionary([("Type", "/Outlines"), .. top]));
            carrying.Edit.Set(root, "Outlines", PdfWritten.Reference(parent));
        }

        Link(carrying, items, parent);
    }

    /// <summary>The items under <paramref name="parent"/>, each read once, with the page each goes to, as <paramref name="lookup"/> reads its document.</summary>
    private static List<Item> Read(PdfLookup lookup, ContentNode parent, int depth, HashSet<long> visited)
    {
        var items = new List<Item>();
        if (depth > Deepest) return items;

        var next = PdfValues.Entry(parent, "First");
        while (PdfValues.Reference(next) is { } number && visited.Count < Most && visited.Add(number)
               && lookup.Resolved(next) is { Kind: PdfKinds.Dictionary } dictionary)
        {
            var destination = PdfValues.Entry(dictionary, "Dest");
            var goes = destination ?? PdfValues.Entry(dictionary, "A");
            var target = destination is not null ? lookup.Page(destination) : lookup.ActionPage(goes);

            var item = new Item(number, target)
            {
                Goes = goes,
                Key = destination is not null ? "Dest" : "A",
                Open = PdfValues.Number(lookup.Resolved(PdfValues.Entry(dictionary, "Count"))) > 0,
            };
            item.Read.AddRange(Read(lookup, dictionary, depth + 1, visited));
            items.Add(item);

            next = PdfValues.Entry(dictionary, "Next");
        }

        return items;
    }

    /// <summary>
    /// The items kept, each with its page settled and its kept items under it — in the order their pages now have where the pages were
    /// put in another order.
    /// </summary>
    private static List<Item> Kept(PdfCarrying carrying, List<Item> items)
    {
        var kept = new List<Item>(items.Count);
        foreach (var item in items)
        {
            item.Kept.AddRange(Kept(carrying, item.Read));
            item.LeftOut = carrying.Gone(item.Target);
            if (item.LeftOut && item.Kept.Count == 0) continue;

            item.Page = PdfByPage.Earliest(
                item.LeftOut ? null : carrying.Landing(Destination(carrying, item.Goes)),
                item.Kept.Aggregate((int?)null, static (earliest, child) => PdfByPage.Earliest(earliest, child.Page)));
            kept.Add(item);
        }

        return carrying.PreservesOrder ? kept : PdfByPage.Ordered(kept, static item => item.Page);
    }

    /// <summary>
    /// The top items of inserted <paramref name="source"/>'s outline, every item going to its page directly and placed by where that page
    /// now stands; the dictionary its own document held them in let go of.
    /// </summary>
    private static List<Item> Joined(PdfCarrying carrying, PdfInsertedDocument source)
    {
        var written = PdfValues.Entry(source.Catalog, "Outlines");
        if (source.Lookup.Resolved(written) is not { Kind: PdfKinds.Dictionary } dictionary) return [];

        var items = Read(source.Lookup, dictionary, 0, []);
        Settle(carrying, source, items);
        carrying.LetGo(source, written);
        return items;
    }

    /// <summary>Each of inserted <paramref name="source"/>'s <paramref name="items"/>, and those under it, kept, going to its page directly, and given the earliest page it and they go to.</summary>
    private static void Settle(PdfCarrying carrying, PdfInsertedDocument source, List<Item> items)
    {
        foreach (var item in items)
        {
            Settle(carrying, source, item.Read);
            item.Kept.AddRange(item.Read);
            carrying.Explicitly(source, item.Number, item.Key);
            item.Page = PdfByPage.Earliest(carrying.Now(item.Target), item.Kept.Aggregate((int?)null, static (earliest, child) => PdfByPage.Earliest(earliest, child.Page)));
        }
    }

    /// <summary>The destination <paramref name="goes"/> — an item's own, or its action's — brings into view.</summary>
    private static ContentNode? Destination(PdfCarrying carrying, ContentNode? goes) =>
        carrying.Lookup.Resolved(goes) is { Kind: PdfKinds.Dictionary } action ? PdfValues.Entry(action, "D") : goes;

    /// <summary>Each item kept going where it went, to where its point now lies on a page its page's content was carried onto.</summary>
    private static void Retarget(PdfCarrying carrying, List<Item> items)
    {
        foreach (var item in items)
        {
            if (!item.LeftOut) carrying.Retarget(item.Number, item.Key);
            Retarget(carrying, item.Kept);
        }
    }

    /// <summary>Whether the items kept are the items read, in their order, none of them going nowhere now.</summary>
    private static bool Same(List<Item> read, List<Item> kept) =>
        read.Count == kept.Count && read.Zip(kept).All(static pair => ReferenceEquals(pair.First, pair.Second) && !pair.Second.LeftOut && Same(pair.Second.Read, pair.Second.Kept));

    private static void Gather(List<Item> items, HashSet<long> numbers)
    {
        foreach (var item in items)
        {
            numbers.Add(item.Number);
            Gather(item.Kept, numbers);
        }
    }

    /// <summary>Links <paramref name="items"/> to one another and to <paramref name="parent"/>, and each to the items kept under it.</summary>
    private static void Link(PdfCarrying carrying, List<Item> items, long parent)
    {
        var edit = carrying.Edit;
        for (var at = 0; at < items.Count; at++)
        {
            var item = items[at];
            edit.Set(item.Number, "Parent", PdfWritten.Reference(parent));
            edit.Set(item.Number, "Prev", at > 0 ? PdfWritten.Reference(items[at - 1].Number) : null);
            edit.Set(item.Number, "Next", at + 1 < items.Count ? PdfWritten.Reference(items[at + 1].Number) : null);

            if (item.LeftOut)
            {
                edit.Set(item.Number, "Dest", null);
                edit.Set(item.Number, "A", null);
            }

            if (item.Kept.Count == 0)
            {
                edit.Set(item.Number, "First", null);
                edit.Set(item.Number, "Last", null);
                edit.Set(item.Number, "Count", null);
                continue;
            }

            Link(carrying, item.Kept, item.Number);
            var visible = Visible(item.Kept);
            edit.Set(item.Number, "First", PdfWritten.Reference(item.Kept[0].Number));
            edit.Set(item.Number, "Last", PdfWritten.Reference(item.Kept[^1].Number));
            edit.Set(item.Number, "Count", (item.Open ? visible : -visible).ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>How many items show with every open item opened: each item, and those under it where it is open.</summary>
    private static int Visible(List<Item> items) => items.Sum(static item => 1 + (item.Open ? Visible(item.Kept) : 0));

    /// <summary>An item of the outline: its object, the page it goes to, the items read under it and those kept.</summary>
    private sealed class Item(long number, long? target)
    {
        public long Number { get; } = number;

        public long? Target { get; } = target;

        public bool Open { get; init; }

        /// <summary>What it goes to: its destination, or its action.</summary>
        public ContentNode? Goes { get; init; }

        /// <summary>The entry it says where it goes in: <c>Dest</c> or <c>A</c>.</summary>
        public string Key { get; init; } = "Dest";

        public List<Item> Read { get; } = [];

        public List<Item> Kept { get; } = [];

        public bool LeftOut { get; set; }

        public int? Page { get; set; }
    }
}
