using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// What the catalog names by name and where the document opens (7.7.4, 12.3.2.3). An entry of the name trees that go to pages — named
/// destinations, named pages, templates — and of the older dictionary of destinations goes when its page goes; a tree that loses one
/// is written again flat. The opening action goes when it goes to a page taken out.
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

            var entries = carrying.Lookup.NameTree(tree);
            var kept = entries.Where(entry => !carrying.Gone(key == "Dests" ? carrying.Lookup.Page(entry.Value) : PdfValues.Reference(entry.Value))).ToList();
            if (kept.Count == entries.Count) continue;

            foreach (var node in carrying.Lookup.TreeNodes(tree)) carrying.Edit.Remove(node);

            var flat = PdfWritten.Dictionary([("Names", PdfWritten.Array(kept.SelectMany(static entry => new[] { entry.Written.Print(), entry.Value.Print() })))]);
            if (PdfValues.Reference(tree) is { } number) carrying.Edit.Replace(number, flat);
            else sets[key] = flat;
        }

        if (sets.Count > 0) carrying.RewriteIn(root, "Names", sets);

        if (carrying.Lookup.Entry(carrying.Catalog, "Dests") is { } dests)
        {
            var going = PdfValues.Entries(dests).Where(entry => carrying.Gone(carrying.Lookup.Page(entry.Value)))
                .ToDictionary(static entry => entry.Key, static _ => (string?)null, StringComparer.Ordinal);
            if (going.Count > 0) carrying.RewriteIn(root, "Dests", going);
        }

        var opening = PdfValues.Entry(carrying.Catalog, "OpenAction");
        var goesTo = carrying.Lookup.Resolved(opening) is { Kind: PdfKinds.Array } ? carrying.Lookup.Page(opening) : carrying.Lookup.ActionPage(opening);
        if (carrying.Gone(goesTo)) carrying.Edit.Set(root, "OpenAction", null);
    }
}
