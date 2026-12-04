using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// What the catalog names by name and where the document opens (7.7.4, 12.3.2.3). An entry of the name trees that go to pages — named
/// destinations, named pages, templates — and of the older dictionary of destinations goes when its page goes; one going to a page
/// whose content was carried onto others goes where its point now lies, a page named naming the page its content first stands on. A
/// tree that changes is written again flat. The opening action goes when it goes to a page taken out, and follows its page otherwise.
/// </summary>
internal sealed class PdfNameCarrier : IPdfCarrier
{
    /// <summary>The name trees whose values go to pages: destinations, then the pages and templates named.</summary>
    private static readonly string[] Trees = ["Dests", "Pages", "Templates"];

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (carrying.Root is not { } root) return;

        var names = carrying.Lookup.Entry(carrying.Catalog, "Names");
        var sets = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var key in Trees)
        {
            if (PdfValues.Entry(names, key) is not { } tree) continue;

            var destinations = key == "Dests";
            var entries = carrying.Lookup.NameTree(tree);
            var kept = new List<string>();
            var changed = false;

            foreach (var (_, written, value) in entries)
            {
                var page = destinations ? carrying.Lookup.Page(value) : PdfValues.Reference(value);
                if (carrying.Gone(page))
                {
                    changed = true;
                    continue;
                }

                var now = destinations ? carrying.Retargeted(value) : carrying.Carried(page) ? PdfWritten.Reference(carrying.PageNow(page)!.Value) : null;
                changed |= now is not null;
                kept.Add(written.Print());
                kept.Add(now ?? value.Print());
            }

            if (!changed) continue;

            foreach (var node in carrying.Lookup.TreeNodes(tree)) carrying.Edit.Remove(node);

            var flat = PdfWritten.Dictionary([("Names", PdfWritten.Array(kept))]);
            if (PdfValues.Reference(tree) is { } number) carrying.Edit.Replace(number, flat);
            else sets[key] = flat;
        }

        if (sets.Count > 0) carrying.RewriteIn(root, "Names", sets);

        if (carrying.Lookup.Entry(carrying.Catalog, "Dests") is { } dests)
        {
            var changes = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var (name, value) in PdfValues.Entries(dests))
            {
                if (carrying.Gone(carrying.Lookup.Page(value))) changes[name] = null;
                else if (carrying.Retargeted(value) is { } now) changes[name] = now;
            }

            if (changes.Count > 0) carrying.RewriteIn(root, "Dests", changes);
        }

        var opening = PdfValues.Entry(carrying.Catalog, "OpenAction");
        var goesTo = carrying.Lookup.Resolved(opening) is { Kind: PdfKinds.Array } ? carrying.Lookup.Page(opening) : carrying.Lookup.ActionPage(opening);
        if (carrying.Gone(goesTo)) carrying.Edit.Set(root, "OpenAction", null);
        else carrying.Retarget(root, "OpenAction");
    }
}
