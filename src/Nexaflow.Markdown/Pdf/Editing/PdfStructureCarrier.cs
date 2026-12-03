using System.Globalization;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// The logical structure of a tagged document (14.7). Each structure element keeps the content on the pages kept — what its marked
/// content is, the annotations it holds — and goes when none of what it had is left; where the pages were put in another order its
/// elements follow their pages. The parent tree lets go of the pages and annotations that went and of the elements that went with
/// them, and the tree of IDs of those elements.
/// </summary>
internal sealed class PdfStructureCarrier : IPdfCarrier
{
    /// <summary>How deep elements are read under one another: past any real document's structure.</summary>
    private const int Deepest = 256;

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (PdfValues.Reference(PdfValues.Entry(carrying.Catalog, "StructTreeRoot")) is not { } treeRoot
            || carrying.Body(treeRoot) is not { Kind: PdfKinds.Dictionary } tree)
        {
            return;
        }

        var removed = new HashSet<long>();
        var (kids, changed, _) = Kids(carrying, tree, null, 0, removed, []);
        if (changed) carrying.Rewrite(treeRoot, "K", Written(kids));

        foreach (var element in removed) carrying.Edit.Remove(element);

        ParentTree(carrying, treeRoot, tree, removed);
        IdTree(carrying, treeRoot, tree, removed);
    }

    /// <summary>One thing an element holds, as it is to be written, and the earliest page its content now stands on.</summary>
    private readonly record struct Kept(string Text, int? Page);

    /// <summary>
    /// What <paramref name="element"/> keeps of what it holds, on the page it says or <paramref name="page"/> it takes from above —
    /// whether that is other than it was, and whether it held anything at all.
    /// </summary>
    private static (List<Kept> Kids, bool Changed, bool Held) Kids(PdfCarrying carrying, ContentNode element, long? page, int depth, HashSet<long> removed, HashSet<long> seen)
    {
        var listed = carrying.Lookup.Items(PdfValues.Entry(element, "K"));
        var own = PdfValues.Reference(PdfValues.Entry(element, "Pg")) ?? page;

        var kept = new List<Kept>(listed.Count);
        var changed = false;
        foreach (var kid in listed)
        {
            if (Kid(carrying, kid, own, depth, removed, seen) is { } held)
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
    /// One thing an element holds, as it is kept — marked content on a page kept, an annotation kept, an element keeping some of what it
    /// held — or null where it goes.
    /// </summary>
    private static Kept? Kid(PdfCarrying carrying, ContentNode kid, long? page, int depth, HashSet<long> removed, HashSet<long> seen)
    {
        if (PdfValues.Number(kid) is not null) return carrying.Gone(page) ? null : new Kept(kid.Print(), carrying.Now(page));

        var said = carrying.Lookup.Resolved(kid);
        if (said is not { Kind: PdfKinds.Dictionary }) return new Kept(kid.Print(), null);

        var on = PdfValues.Reference(PdfValues.Entry(said, "Pg")) ?? page;
        switch (PdfValues.Name(carrying.Lookup.Resolved(PdfValues.Entry(said, "Type"))))
        {
            case "MCR":
                return carrying.Gone(on) ? null : new Kept(kid.Print(), carrying.Now(on));
            case "OBJR":
                var annotation = PdfValues.Reference(PdfValues.Entry(said, "Obj"));
                return carrying.Gone(on) || carrying.AnnotationGone(annotation)
                    ? null
                    : new Kept(kid.Print(), carrying.Now(on) ?? carrying.Now(carrying.PageOf(annotation)));
        }

        var number = PdfValues.Reference(kid);
        if ((number is { } once && !seen.Add(once)) || depth > Deepest) return new Kept(kid.Print(), null);

        var (kids, changed, held) = Kids(carrying, said, on, depth + 1, removed, seen);
        if (held && kids.Count == 0)
        {
            if (number is { } gone) removed.Add(gone);
            return null;
        }

        var text = kid.Print();
        if (changed)
        {
            if (number is { } owner) carrying.Rewrite(owner, "K", Written(kids));
            else text = PdfDictionaryText.With(said, new Dictionary<string, string?> { ["K"] = Written(kids) });
        }

        return new Kept(text, kids.Aggregate((int?)null, static (earliest, held) => PdfByPage.Earliest(earliest, held.Page)));
    }

    /// <summary>What an element holds, written: one thing as itself, several as an array of them, nothing as no entry.</summary>
    private static string? Written(List<Kept> kids) => kids.Count switch
    {
        0 => null,
        1 => kids[0].Text,
        _ => PdfWritten.Array(kids.Select(static kid => kid.Text)),
    };

    /// <summary>
    /// The parent tree (14.7.5.4) without the keys of the pages and annotations that went, and with every element that went let go of —
    /// written again flat where anything of it changes.
    /// </summary>
    private static void ParentTree(PdfCarrying carrying, long treeRoot, ContentNode tree, HashSet<long> removed)
    {
        if (PdfValues.Entry(tree, "ParentTree") is not { } written) return;

        var goneKeys = new HashSet<int>();
        foreach (var page in carrying.Before)
            if (carrying.Gone(page) && PdfValues.Number(carrying.Lookup.Entry(carrying.Body(page), "StructParents")) is { } key)
                goneKeys.Add((int)key);
        foreach (var annotation in carrying.AnnotationsGone)
            if (PdfValues.Number(carrying.Lookup.Entry(carrying.Body(annotation), "StructParent")) is { } key)
                goneKeys.Add((int)key);

        var numbers = new List<string>();
        var changed = false;
        foreach (var (key, value) in carrying.Lookup.NumberTree(written))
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

            numbers.Add(key.ToString(CultureInfo.InvariantCulture));
            numbers.Add(text);
        }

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
