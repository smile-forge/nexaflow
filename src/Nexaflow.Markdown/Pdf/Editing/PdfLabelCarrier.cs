using Nexaflow.Markdown.Ast;
using System.Globalization;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// Page labels (12.4.2) follow their pages: each page kept keeps the label it had — its style, prefix and number — and a page with
/// none of its own is labelled with its plain number where it now stands; the ranges are written again wherever one page's label does
/// not run on from the one before. A document without labels is left without.
/// </summary>
internal sealed class PdfLabelCarrier : IPdfCarrier
{
    /// <inheritdoc/>
    public void Carry(PdfCarrying carrying)
    {
        if (carrying.Root is not { } root || carrying.Lookup.Entry(carrying.Catalog, "PageLabels") is not { } labels) return;

        var ranges = carrying.Lookup.NumberTree(labels);
        var before = Enumerable.Range(0, carrying.Before.Count).Select(index => Of(carrying, ranges, index)).ToList();
        var after = carrying.Made.Select((made, at) => made is PdfPageMade.Kept { Index: var index } && index < before.Count
            ? before[index]
            : new Label("/D", null, at + 1)).ToList();

        if (after.SequenceEqual(before)) return;

        carrying.Edit.Set(root, "PageLabels", Written(after));
    }

    /// <summary>The label page <paramref name="index"/> has: the range it falls in, counted on from where that range starts.</summary>
    private static Label Of(PdfCarrying carrying, List<(int Key, ContentNode Value)> ranges, int index)
    {
        var range = ranges.LastOrDefault(range => range.Key <= index);
        if (range.Value is null || carrying.Lookup.Resolved(range.Value) is not { Kind: PdfKinds.Dictionary } said) return new Label("/D", null, index + 1);

        var style = carrying.Lookup.Resolved(PdfValues.Entry(said, "S")) is { Kind: PdfKinds.Name } name ? name.Print() : null;
        var prefix = carrying.Lookup.Resolved(PdfValues.Entry(said, "P")) is { Kind: PdfKinds.String or PdfKinds.Hex } text ? text.Print() : null;
        var start = PdfValues.Number(carrying.Lookup.Resolved(PdfValues.Entry(said, "St"))) is { } first ? (int)first : 1;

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
