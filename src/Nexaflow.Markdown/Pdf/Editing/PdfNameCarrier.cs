using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// What the catalog names by name and where the document opens (7.7.4, 12.3.2.3). An entry of the name trees that go to pages — named
/// destinations, named pages, templates — and of the older dictionary of destinations goes when its page goes; one going to a page
/// whose content was carried onto others goes where its point now lies, a page named naming the page its content first stands on. A
/// tree that changes is written again flat. The opening action goes when it goes to a page taken out, and follows its page otherwise.
/// <para>
/// What a document whose pages are inserted names joins what this one does: each entry of each of its name trees — destinations,
/// files, scripts and the rest — under its own name, or one given apart where this document gives that name already; each of its
/// older named destinations where this document names none so. Where it opens stays where this one does.
/// </para>
/// </summary>
internal sealed class PdfNameCarrier : IPdfCarrier
{
    /// <summary>The name trees whose values go to pages: destinations, then the pages and templates named.</summary>
    private static readonly string[] Paging = ["Dests", "Pages", "Templates"];

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (carrying.Root is not { } root) return;

        NameTrees(carrying, root);
        Destinations(carrying, root);

        var opening = PdfValues.Entry(carrying.Catalog, "OpenAction");
        var goesTo = carrying.Lookup.Resolved(opening) is { Kind: PdfKinds.Array } ? carrying.Lookup.Page(opening) : carrying.Lookup.ActionPage(opening);
        if (carrying.Gone(goesTo)) carrying.Edit.Set(root, "OpenAction", null);
        else carrying.Retarget(root, "OpenAction");
    }

    /// <summary>Each name tree kept true, and what the documents inserted name joined into it — written again flat where any of it changes.</summary>
    private static void NameTrees(PdfCarrying carrying, long root)
    {
        var names = carrying.Lookup.Entry(carrying.Catalog, "Names");
        var joined = carrying.Inserted
            .Select(static source => (Source: source, Names: source.Lookup.Entry(source.Catalog, "Names")))
            .Where(static pair => pair.Names is not null)
            .ToList();

        var trees = PdfValues.Entries(names).Select(static entry => entry.Key)
            .Concat(joined.SelectMany(static pair => PdfValues.Entries(pair.Names).Select(static entry => entry.Key)))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var sets = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var key in trees)
        {
            var tree = PdfValues.Entry(names, key);
            var (entries, changed) = Kept(carrying, key, tree);

            var taken = new HashSet<string>(entries.Select(static entry => entry.Key), StringComparer.Ordinal);
            foreach (var (source, theirs) in joined)
            {
                if (PdfValues.Entry(theirs, key) is not { } their) continue;

                foreach (var (name, written, value) in source.Lookup.NameTree(their))
                {
                    var apart = PdfWritten.Apart(name, taken);
                    entries.Add(new Entry(apart, apart == name ? written.Print() : PdfWritten.Text(apart), value.Print()));
                    changed = true;
                }

                carrying.LetGo(source, their);
            }

            if (!changed) continue;

            foreach (var node in carrying.Lookup.TreeNodes(tree)) carrying.Edit.Remove(node);

            var flat = PdfWritten.Dictionary([("Names", PdfWritten.Array(entries.OrderBy(static entry => entry.Key, StringComparer.Ordinal).SelectMany(static entry => new[] { entry.Written, entry.Value })))]);
            if (PdfValues.Reference(tree) is { } number && carrying.Body(number) is not null) carrying.Edit.Replace(number, flat);
            else sets[key] = flat;
        }

        foreach (var (source, _) in joined)
            if (PdfValues.Reference(PdfValues.Entry(source.Catalog, "Names")) is { } held)
                carrying.Edit.Remove(held);

        if (sets.Count == 0) return;

        if (names is null) carrying.Edit.Set(root, "Names", PdfWritten.Dictionary(sets.Select(static set => (set.Key, set.Value!))));
        else carrying.RewriteIn(root, "Names", sets);
    }

    /// <summary>
    /// The entries of this document's name tree <paramref name="key"/> kept — those going to a page that goes left out, those going to a
    /// page whose content was carried going where it now lies — and whether that is other than they were.
    /// </summary>
    private static (List<Entry> Entries, bool Changed) Kept(PdfCarrying carrying, string key, ContentNode? tree)
    {
        var entries = new List<Entry>();
        if (tree is null) return (entries, false);

        var paging = Paging.Contains(key, StringComparer.Ordinal);
        var destinations = key == "Dests";
        var changed = false;

        foreach (var (name, written, value) in carrying.Lookup.NameTree(tree))
        {
            var page = !paging ? null : destinations ? carrying.Lookup.Page(value) : PdfValues.Reference(value);
            if (carrying.Gone(page))
            {
                changed = true;
                continue;
            }

            var now = !paging ? null : destinations ? carrying.Retargeted(value) : carrying.Carried(page) ? PdfWritten.Reference(carrying.PageNow(page)!.Value) : null;
            changed |= now is not null;
            entries.Add(new Entry(name, written.Print(), now ?? value.Print()));
        }

        return (entries, changed);
    }

    /// <summary>The older dictionary of named destinations kept true, and those of the documents inserted it does not name joined into it.</summary>
    private static void Destinations(PdfCarrying carrying, long root)
    {
        var dests = carrying.Lookup.Entry(carrying.Catalog, "Dests");
        var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
        var named = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (name, value) in PdfValues.Entries(dests))
        {
            named.Add(name);
            if (carrying.Gone(carrying.Lookup.Page(value))) changes[name] = null;
            else if (carrying.Retargeted(value) is { } now) changes[name] = now;
        }

        foreach (var source in carrying.Inserted)
        {
            var theirs = PdfValues.Entry(source.Catalog, "Dests");
            foreach (var (name, value) in PdfValues.Entries(source.Lookup.Resolved(theirs)))
                if (named.Add(name))
                    changes[name] = value.Print();

            carrying.LetGo(source, theirs);
        }

        if (changes.Count == 0) return;

        if (dests is null) carrying.Edit.Set(root, "Dests", PdfWritten.Dictionary(changes.Where(static change => change.Value is not null).Select(static change => (change.Key, change.Value!))));
        else carrying.RewriteIn(root, "Dests", changes);
    }

    /// <summary>An entry of a name tree: what its key says, the key as written, and its value as written.</summary>
    private sealed record Entry(string Key, string Written, string Value);
}
