using Nexaflow.Markdown.Ast;
using System.Globalization;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// Page labels (12.4.2) follow their pages: each page kept keeps the label it had — its style, prefix and number — a page inserted
/// keeps the one its own document gave it, and a page with none of its own is labelled with its plain number where it now stands;
/// the ranges are written again wherever one page's label does not run on from the one before. A document none of whose pages, kept
/// or inserted, have labels is left without.
/// </summary>
internal sealed class PdfLabelCarrier : IPdfCarrier
{
    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (carrying.Root is not { } root) return;

        var ours = Ranges(carrying.Lookup, carrying.Catalog);
        var theirs = carrying.Inserted.Select(static source => Ranges(source.Lookup, source.Catalog)).ToList();
        if (ours is null && theirs.All(static ranges => ranges is null)) return;

        foreach (var source in carrying.Inserted) carrying.LetGo(source, PdfValues.Entry(source.Catalog, "PageLabels"));

        var before = Enumerable.Range(0, carrying.Before.Count).Select(index => Of(carrying.Lookup, ours, index)).ToList();
        var after = carrying.Made.Select((made, at) => made switch
        {
            PdfPageMade.Kept { Index: var index } when ours is not null && index < before.Count => before[index],
            PdfPageMade.Inserted { Document: var document, Index: var index } when theirs[document] is { } ranges => Of(carrying.Inserted[document].Lookup, ranges, index),
            _ => new Label("/D", null, at + 1),
        }).ToList();

        if (after.SequenceEqual(before)) return;

        carrying.Edit.Set(root, "PageLabels", Written(after));
    }

    /// <summary>The ranges a document's labels open, each where it starts, or null where it labels none of its pages.</summary>
    private static List<(int Key, ContentNode Value)>? Ranges(PdfLookup lookup, ContentNode? catalog) =>
        lookup.Entry(catalog, "PageLabels") is { } labels ? lookup.NumberTree(labels) : null;

    /// <summary>The label page <paramref name="index"/> has: the range it falls in, counted on from where that range starts.</summary>
    private static Label Of(PdfLookup lookup, List<(int Key, ContentNode Value)>? ranges, int index)
    {
        var range = ranges?.LastOrDefault(range => range.Key <= index) ?? default;
        if (range.Value is null || lookup.Resolved(range.Value) is not { Kind: PdfKinds.Dictionary } said) return new Label("/D", null, index + 1);

        var style = lookup.Resolved(PdfValues.Entry(said, "S")) is { Kind: PdfKinds.Name } name ? name.Print() : null;
        var prefix = lookup.Resolved(PdfValues.Entry(said, "P")) is { Kind: PdfKinds.String or PdfKinds.Hex } text ? text.Print() : null;
        var start = PdfValues.Number(lookup.Resolved(PdfValues.Entry(said, "St"))) is { } first ? (int)first : 1;

        return new Label(style, prefix, start + index - range.Key);
    }

    /// <summary>The page labels <paramref name="labels"/> make, a range opening wherever a label does not run on from the one before.</summary>
    private static string Written(List<Label> labels)
    {
        var numbers = new List<string>();
        Label? previous = null;

        for (var at = 0; at < labels.Count; at++)
        {
            var label = labels[at];
            if (previous is null || !label.RunsOn(previous))
            {
                numbers.Add(at.ToString(CultureInfo.InvariantCulture));
                numbers.Add(label.Range());
            }

            previous = label;
        }

        return PdfWritten.Dictionary([("Nums", PdfWritten.Array(numbers))]);
    }

    /// <summary>A page's label: its style and prefix as the document spells them, and its number.</summary>
    private sealed record Label(string? Style, string? Prefix, int Number)
    {
        /// <summary>Whether this label is the one after <paramref name="previous"/> in the same range.</summary>
        public bool RunsOn(Label previous) => Style == previous.Style && Prefix == previous.Prefix && Number == previous.Number + 1;

        /// <summary>The range this label opens.</summary>
        public string Range()
        {
            var entries = new List<(string Key, string Value)> { ("Type", "/PageLabel") };
            if (Style is not null) entries.Add(("S", Style));
            if (Prefix is not null) entries.Add(("P", Prefix));
            if (Number != 1) entries.Add(("St", Number.ToString(CultureInfo.InvariantCulture)));

            return PdfWritten.Dictionary(entries);
        }
    }
}
