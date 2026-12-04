using System.Globalization;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// The logical structure of a tagged document (14.7). Each structure element keeps the content on the pages kept — what its marked
/// content is, the annotations it holds — and goes when none of what it had is left; where the pages were put in another order its
/// elements follow their pages. The parent tree lets go of the pages and annotations that went and of the elements that went with
/// them, and the tree of IDs of those elements. The structure of a document whose pages are inserted joins this one's
/// (<see cref="PdfStructureJoin"/>).
/// <para>
/// <strong>Content carried onto pages written anew is named where it is now drawn from.</strong> Each place a page's content is drawn
/// from — each part of it made a page, the one form every placement of it on a sheet draws — names its marked content with a key of
/// its own in the parent tree, the first keeping the page's. Each marked content is named with the place it lies in — found by where
/// its page draws it, where what the page draws with was given — as a marked-content reference of its own, saying the page it is on
/// and, for a form, the form.
/// </para>
/// </summary>
internal sealed class PdfStructureCarrier : IPdfCarrier
{
    /// <summary>How deep elements are read under one another: past any real document's structure.</summary>
    private const int Deepest = 256;

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (PdfValues.Reference(PdfValues.Entry(carrying.Catalog, "StructTreeRoot")) is { } treeRoot
            && carrying.Body(treeRoot) is { Kind: PdfKinds.Dictionary } tree)
        {
            var holders = new PdfContentHolders(carrying, tree);
            var removed = new HashSet<long>();
            var (kids, changed, _) = Kids(carrying, holders, tree, null, 0, removed, []);
            if (changed) carrying.Rewrite(treeRoot, "K", Written(kids));

            foreach (var element in removed) carrying.Edit.Remove(element);

            ParentTree(carrying, holders, treeRoot, tree, removed);
            IdTree(carrying, treeRoot, tree, removed);
        }

        PdfStructureJoin.Join(carrying);
    }

    /// <summary>One thing an element holds, as it is to be written, and the earliest page its content now stands on.</summary>
    private readonly record struct Kept(string Text, int? Page);

    /// <summary>
    /// What <paramref name="element"/> keeps of what it holds, on the page it says or <paramref name="page"/> it takes from above —
    /// whether that is other than it was, and whether it held anything at all.
    /// </summary>
    private static (List<Kept> Kids, bool Changed, bool Held) Kids(PdfCarrying carrying, PdfContentHolders holders, ContentNode element, long? page, int depth, HashSet<long> removed, HashSet<long> seen)
    {
        var listed = carrying.Lookup.Items(PdfValues.Entry(element, "K"));
        var own = PdfValues.Reference(PdfValues.Entry(element, "Pg")) ?? page;

        var kept = new List<Kept>(listed.Count);
        var changed = false;
        foreach (var kid in listed)
        {
            if (Kid(carrying, holders, kid, own, depth, removed, seen) is { } held)
            {
                kept.Add(held);
                changed |= held.Text != kid.Print();
            }
            else
            {
                changed = true;
            }
        }

        if (!carrying.PreservesOrder)
        {
            var ordered = PdfByPage.Ordered(kept, static kid => kid.Page);
            changed |= !ordered.SequenceEqual(kept);
            kept = ordered;
        }

        return (kept, changed, listed.Count > 0);
    }

    /// <summary>
    /// One thing an element holds, as it is kept — marked content on a page kept or carried, an annotation kept, an element keeping some
    /// of what it held — or null where it goes.
    /// </summary>
    private static Kept? Kid(PdfCarrying carrying, PdfContentHolders holders, ContentNode kid, long? page, int depth, HashSet<long> removed, HashSet<long> seen)
    {
        if (PdfValues.Number(kid) is { } mcid)
        {
            if (carrying.Gone(page)) return null;
            if (!carrying.Carried(page)) return new Kept(kid.Print(), carrying.Now(page));

            var holder = holders.Of(page!.Value, (int)mcid);
            return new Kept(holder.Reference((int)mcid), holder.At);
        }

        var said = carrying.Lookup.Resolved(kid);
        if (said is not { Kind: PdfKinds.Dictionary }) return new Kept(kid.Print(), null);

        var on = PdfValues.Reference(PdfValues.Entry(said, "Pg")) ?? page;
        var number = PdfValues.Reference(kid);
        switch (PdfValues.Name(carrying.Lookup.Resolved(PdfValues.Entry(said, "Type"))))
        {
            case "MCR":
                if (carrying.Gone(on)) return null;
                if (!carrying.Carried(on)) return new Kept(kid.Print(), carrying.Now(on));

                var sets = new Dictionary<string, string?>(StringComparer.Ordinal);
                int? at;
                if (PdfValues.Reference(PdfValues.Entry(said, "Stm")) is { } form)
                {
                    // Content in a form the page draws keeps its form; only its page moves, with the page.
                    var drawing = holders.Placing(form) ?? (carrying.Homes(on)[0].At, carrying.Homes(on)[0].Page);
                    sets["Pg"] = PdfWritten.Reference(drawing.Page);
                    at = drawing.At;
                }
                else
                {
                    var holder = holders.Of(on!.Value, (int)(PdfValues.Number(carrying.Lookup.Resolved(PdfValues.Entry(said, "MCID"))) ?? -1));
                    sets["Pg"] = PdfWritten.Reference(holder.Page);
                    if (holder.Form is { } drawn) sets["Stm"] = PdfWritten.Reference(drawn);
                    at = holder.At;
                }

                return Rewritten(carrying, kid, said, number, sets, at);

            case "OBJR":
                var annotation = PdfValues.Reference(PdfValues.Entry(said, "Obj"));
                if (carrying.Gone(on) || carrying.AnnotationGone(annotation)) return null;

                var now = carrying.AnnotationNow(annotation) ?? carrying.Now(on);
                if (!carrying.Carried(on) || carrying.AnnotationPageNow(annotation) is not { } placed) return new Kept(kid.Print(), now);

                return Rewritten(carrying, kid, said, number, new Dictionary<string, string?> { ["Pg"] = PdfWritten.Reference(placed) }, now);
        }

        if ((number is { } once && !seen.Add(once)) || depth > Deepest) return new Kept(kid.Print(), null);

        var (kids, changed, held) = Kids(carrying, holders, said, on, depth + 1, removed, seen);
        if (held && kids.Count == 0)
        {
            if (number is { } gone) removed.Add(gone);
            return null;
        }

        // An element says the page its content is on where it names none of its own; once that page's content is carried, the first page it is carried onto.
        var element = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (PdfValues.Reference(PdfValues.Entry(said, "Pg")) is { } pg && carrying.Carried(pg)) element["Pg"] = PdfWritten.Reference(carrying.PageNow(pg)!.Value);
        if (changed) element["K"] = Written(kids);

        var earliest = kids.Aggregate((int?)null, static (earliest, held) => PdfByPage.Earliest(earliest, held.Page));
        if (element.Count == 0) return new Kept(kid.Print(), earliest);
        if (number is { } owner)
        {
            if (element.Remove("K", out var k)) carrying.Rewrite(owner, "K", k);
            foreach (var (key, value) in element) carrying.Edit.Set(owner, key, value);
            return new Kept(kid.Print(), earliest);
        }

        return new Kept(PdfDictionaryText.With(said, element), earliest);
    }

    /// <summary>A reference an element holds with <paramref name="sets"/> given it: in its own object, where it is one, or written again in place.</summary>
    private static Kept Rewritten(PdfCarrying carrying, ContentNode kid, ContentNode said, long? number, Dictionary<string, string?> sets, int? at)
    {
        if (number is not { } owner) return new Kept(PdfDictionaryText.With(said, sets), at);

        foreach (var (key, value) in sets) carrying.Edit.Set(owner, key, value);
        return new Kept(kid.Print(), at);
    }

    /// <summary>What an element holds, written: one thing as itself, several as an array of them, nothing as no entry.</summary>
    private static string? Written(List<Kept> kids) => kids.Count switch
    {
        0 => null,
        1 => kids[0].Text,
        _ => PdfWritten.Array(kids.Select(static kid => kid.Text)),
    };

    /// <summary>
    /// The parent tree (14.7.5.4) without the keys of the pages and annotations that went, with every element that went let go of, and
    /// with the keys of the places content is now drawn from — written again flat where anything of it changes.
    /// </summary>
    private static void ParentTree(PdfCarrying carrying, PdfContentHolders holders, long treeRoot, ContentNode tree, HashSet<long> removed)
    {
        if (PdfValues.Entry(tree, "ParentTree") is not { } written) return;

        var goneKeys = new HashSet<int>();
        foreach (var page in carrying.Before)
            if (carrying.Gone(page) && PdfValues.Number(carrying.Lookup.Entry(carrying.Body(page), "StructParents")) is { } key)
                goneKeys.Add((int)key);
        goneKeys.UnionWith(holders.Dropped);
        foreach (var annotation in carrying.AnnotationsGone)
            if (PdfValues.Number(carrying.Lookup.Entry(carrying.Body(annotation), "StructParent")) is { } key)
                goneKeys.Add((int)key);

        var numbers = new List<string>();
        var values = new Dictionary<int, string>();
        var changed = false;
        foreach (var (key, value) in holders.Tree)
        {
            if (goneKeys.Contains(key))
            {
                changed = true;
                continue;
            }

            var said = carrying.Lookup.Resolved(value);
            string text;
            if (said is { Kind: PdfKinds.Array })
            {
                var letGo = PdfValues.Items(said).Any(item => PdfValues.Reference(item) is { } element && removed.Contains(element));
                text = letGo
                    ? PdfWritten.Array(PdfValues.Items(said).Select(item => PdfValues.Reference(item) is { } element && removed.Contains(element) ? "null" : item.Print()))
                    : value.Print();
                changed |= letGo;
            }
            else if (PdfValues.Reference(value) is { } element && removed.Contains(element))
            {
                changed = true;
                continue;
            }
            else
            {
                text = value.Print();
            }

            values[key] = text;
            numbers.Add(key.ToString(CultureInfo.InvariantCulture));
            numbers.Add(text);
        }

        foreach (var (key, of) in holders.Added)
        {
            if (!values.TryGetValue(of, out var text)) continue;

            numbers.Add(key.ToString(CultureInfo.InvariantCulture));
            numbers.Add(text);
            changed = true;
        }

        if (holders.Added.Count > 0) carrying.Edit.Set(treeRoot, "ParentTreeNextKey", holders.Next.ToString(CultureInfo.InvariantCulture));
        if (!changed) return;

        foreach (var node in carrying.Lookup.TreeNodes(written)) carrying.Edit.Remove(node);
        carrying.Rewrite(treeRoot, "ParentTree", PdfWritten.Dictionary([("Nums", PdfWritten.Array(numbers))]));
    }

    /// <summary>The tree of IDs (14.7.2) without the elements that went — written again flat where any did.</summary>
    private static void IdTree(PdfCarrying carrying, long treeRoot, ContentNode tree, HashSet<long> removed)
    {
        if (removed.Count == 0 || PdfValues.Entry(tree, "IDTree") is not { } written) return;

        var entries = carrying.Lookup.NameTree(written);
        var kept = entries.Where(entry => PdfValues.Reference(entry.Value) is not { } element || !removed.Contains(element)).ToList();
        if (kept.Count == entries.Count) return;

        foreach (var node in carrying.Lookup.TreeNodes(written)) carrying.Edit.Remove(node);
        carrying.Rewrite(treeRoot, "IDTree", PdfWritten.Dictionary([("Names", PdfWritten.Array(kept.SelectMany(static entry => new[] { entry.Written.Print(), entry.Value.Print() })))]));
    }
}

/// <summary>
/// Where the marked content of each page carried onto pages written anew is drawn from now: the places its content is — each part of it
/// made a page, the one form every placement of it on a sheet draws — each with its key in the parent tree; and, for a page drawn from
/// more than one, which its marked content lies in, found by where the page draws it.
/// <para>
/// A place is one page, or one form, whatever pages before the edit its content came from — the parts of a page split and put back
/// together are one page again — and is keyed once: with the key of the first page drawn from it whose key no place has yet, or a key
/// of its own. A page's key no place takes is let go of.
/// </para>
/// </summary>
internal sealed class PdfContentHolders
{
    private readonly PdfCarrying _carrying;
    private readonly Dictionary<long, List<Holder>> _holders = [];
    private readonly Dictionary<long, Dictionary<PdfPageHome, Holder>> _byHome = [];
    private readonly Dictionary<(long? Form, int At), Holder> _places = [];
    private readonly Dictionary<long, IReadOnlyDictionary<int, LayoutRect>> _marked = [];
    private readonly Dictionary<long, (int At, long Page)> _placing = [];
    private readonly HashSet<int> _given = [];
    private readonly List<int> _owned = [];

    public PdfContentHolders(PdfCarrying carrying, ContentNode tree)
    {
        _carrying = carrying;
        Tree = carrying.Lookup.NumberTree(PdfValues.Entry(tree, "ParentTree"));

        var declared = PdfValues.Number(carrying.Lookup.Resolved(PdfValues.Entry(tree, "ParentTreeNextKey"))) is { } next ? (int)next : 0;
        Next = Math.Max(declared, Tree.Count > 0 ? Tree.Max(static entry => entry.Key) + 1 : 0);

        foreach (var made in carrying.Pages)
            foreach (var form in made.Forms.Values)
                _placing.TryAdd(form, (made.At, made.Number));

        foreach (var page in carrying.Before)
            if (page is { } number && carrying.Carried(number))
                Hold(number);

        Dropped = [.. _owned.Where(key => !_given.Contains(key))];
    }

    /// <summary>The parent tree as it was read: each key and what it names.</summary>
    public List<(int Key, ContentNode Value)> Tree { get; }

    /// <summary>The keys given places content is now drawn from that no page had, each with the key of the page its content came from.</summary>
    public List<(int Key, int Of)> Added { get; } = [];

    /// <summary>The keys of pages carried onto others that no place now has.</summary>
    public IReadOnlyList<int> Dropped { get; }

    /// <summary>The next key the parent tree has not given.</summary>
    public int Next { get; private set; }

    /// <summary>Where marked content <paramref name="mcid"/> of page object <paramref name="page"/>, carried, is now drawn from.</summary>
    public Holder Of(long page, int mcid)
    {
        var holders = _holders[page];
        if (holders.Count == 1) return holders[0];

        if (!_marked.TryGetValue(page, out var marked)) _marked[page] = marked = PdfMarkedPlaces.Of(_carrying.Lookup.Objects, page, _carrying.Resources);
        if (!marked.TryGetValue(mcid, out var bounds) || bounds.IsEmpty) return holders[0];

        var centre = new LayoutPoint(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2));
        foreach (var (home, holder) in _byHome[page])
            if (home.Area.Contains(centre))
                return holder;

        return holders[0];
    }

    /// <summary>The page form <paramref name="form"/> is first placed on, where a page written anew places it; null otherwise.</summary>
    public (int At, long Page)? Placing(long form) => _placing.TryGetValue(form, out var placing) ? placing : null;

    /// <summary>The places page object <paramref name="page"/>'s content is drawn from, each keyed.</summary>
    private void Hold(long page)
    {
        var holders = new List<Holder>();
        var byHome = new Dictionary<PdfPageHome, Holder>();
        foreach (var home in _carrying.Homes(page))
        {
            var made = _carrying.Pages[home.At];
            long? form = made.Forms.FirstOrDefault(pair => pair.Key.Page == page) is { Key: not null, Value: var drawn } ? drawn : null;
            var place = form is { } one ? (one, -1) : ((long?)null, home.At);

            if (!_places.TryGetValue(place, out var holder)) _places[place] = holder = new Holder(home.At, home.Page, form);
            if (!holders.Contains(holder)) holders.Add(holder);
            byHome[home] = holder;
        }

        _holders[page] = holders;
        _byHome[page] = byHome;

        if (PdfValues.Number(_carrying.Lookup.Entry(_carrying.Body(page), "StructParents")) is not { } written) return;

        var key = (int)written;
        _owned.Add(key);
        foreach (var holder in holders)
        {
            if (holder.Key is not null) continue;

            var given = _given.Contains(key) ? Next++ : key;
            if (given != key) Added.Add((given, key));
            _given.Add(given);
            holder.Key = given;

            var said = given.ToString(CultureInfo.InvariantCulture);
            if (holder.Form is { } drawn) _carrying.Edit.Set(drawn, "StructParents", said);
            else _carrying.Pages[holder.At].Entries["StructParents"] = said;
        }
    }

    /// <summary>A place content is now drawn from: the page it is on, the form it is drawn in there if any, and its key in the parent tree.</summary>
    internal sealed class Holder(int at, long page, long? form)
    {
        public int At { get; } = at;

        public long Page { get; } = page;

        public long? Form { get; } = form;

        public int? Key { get; set; }

        /// <summary>Marked content <paramref name="mcid"/> drawn from here, as an element names it.</summary>
        public string Reference(int mcid)
        {
            var entries = new List<(string Key, string Value)> { ("Type", "/MCR"), ("Pg", PdfWritten.Reference(Page)) };
            if (Form is { } drawn) entries.Add(("Stm", PdfWritten.Reference(drawn)));
            entries.Add(("MCID", mcid.ToString(CultureInfo.InvariantCulture)));
            return PdfWritten.Dictionary(entries);
        }
    }
}
