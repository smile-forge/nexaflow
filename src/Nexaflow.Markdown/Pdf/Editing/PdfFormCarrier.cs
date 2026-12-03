using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// The interactive form (12.7). A field keeps the widgets on the pages kept and goes when none is left — unless it never had one,
/// when nothing of it is on a page to take out; a field whose fields under it all go, goes with them.
/// </summary>
internal sealed class PdfFormCarrier : IPdfCarrier
{
    /// <summary>How deep fields are read under one another: past any real form.</summary>
    private const int Deepest = 64;

    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (carrying.Root is not { } root || carrying.Lookup.Entry(carrying.Catalog, "AcroForm") is not { Kind: PdfKinds.Dictionary } form) return;

        var gone = new HashSet<long>();
        var seen = new HashSet<long>();
        var fields = carrying.Lookup.Items(PdfValues.Entry(form, "Fields"));
        var kept = fields.Where(field => Keeps(carrying, field, 0, gone, seen)).ToList();

        foreach (var number in gone) carrying.Edit.Remove(number);
        if (kept.Count == fields.Count) return;

        var value = PdfWritten.Array(kept.Select(static field => field.Print()));
        if (PdfValues.Reference(PdfValues.Entry(carrying.Catalog, "AcroForm")) is { } owner) carrying.Rewrite(owner, "Fields", value);
        else carrying.RewriteIn(root, "AcroForm", new Dictionary<string, string?> { ["Fields"] = value });
    }

    /// <summary>
    /// Whether <paramref name="field"/> stays: a widget on a page kept, or a field one of whose fields stays — its list of them written
    /// again where some go.
    /// </summary>
    private static bool Keeps(PdfCarrying carrying, ContentNode field, int depth, HashSet<long> gone, HashSet<long> seen)
    {
        var number = PdfValues.Reference(field);
        if (number is { } once && !seen.Add(once)) return true;

        var said = carrying.Lookup.Resolved(field);
        if (said is not { Kind: PdfKinds.Dictionary } || depth > Deepest) return true;

        var kids = carrying.Lookup.Items(PdfValues.Entry(said, "Kids"));
        bool keeps;

        if (kids.Count == 0)
        {
            var widget = PdfValues.Name(carrying.Lookup.Resolved(PdfValues.Entry(said, "Subtype"))) == "Widget";
            keeps = !widget || !(carrying.AnnotationGone(number) || carrying.Gone(PdfValues.Reference(PdfValues.Entry(said, "P"))));
        }
        else
        {
            var kept = kids.Where(kid => Keeps(carrying, kid, depth + 1, gone, seen)).ToList();
            keeps = kept.Count > 0;

            if (keeps && kept.Count != kids.Count && number is { } owner)
                carrying.Rewrite(owner, "Kids", PdfWritten.Array(kept.Select(static kid => kid.Print())));
        }

        if (!keeps && number is { } going) gone.Add(going);
        return keeps;
    }
}
