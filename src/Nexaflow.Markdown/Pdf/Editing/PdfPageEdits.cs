using Nexaflow.Markdown.Editing;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// What a page of a PDF is made of once a page edit is made (<see cref="PdfPageEdits.Arranged"/>).
/// </summary>
public abstract record PdfPageMade
{
    private protected PdfPageMade()
    {
    }

    /// <summary>Page <paramref name="Index"/> of the document as it stands, counted from nought, kept as it is.</summary>
    public sealed record Kept(int Index) : PdfPageMade;
}

/// <summary>
/// The edits of a PDF's pages, said as changes to its text (<see cref="PdfParser"/>) — which pages it has and in what order — and
/// with them, by the same change, whatever else of the document names its pages kept true: its page labels, its outline, the
/// annotations and links on its pages, its form, its named destinations, its threads and its logical structure.
/// <para>
/// <strong>An edit is a change like any other.</strong> Whatever shows the text writes it as it writes any change, so it is undone
/// with the rest, and every reader of the text — the pages drawn, the thumbnails, the file saved — reads the document it makes.
/// </para>
/// </summary>
public static class PdfPageEdits
{
    /// <summary>Each part of the document beyond its pages that names them, carried through every edit.</summary>
    private static readonly IPdfCarrier[] Carriers =
    [
        new PdfLabelCarrier(), new PdfOutlineCarrier(), new PdfAnnotationCarrier(), new PdfFormCarrier(), new PdfNameCarrier(),
        new PdfThreadCarrier(), new PdfStructureCarrier(),
    ];

    /// <summary>
    /// <paramref name="document"/> with the pages <paramref name="pages"/> says, in order, and everything that names them kept true — or
    /// null where that changes nothing, or would leave the document no page.
    /// </summary>
    /// <exception cref="ArgumentException">A page is kept twice, or one the document does not have.</exception>
    public static ContentChange? Arranged(ContentDocument document, IReadOnlyList<PdfPageMade> pages)
    {
        if (pages.Count == 0) return null;

        var edit = new PdfTextEdit(document, PdfObjects.Of(document));
        var carrying = new PdfCarrying(edit, pages);
        foreach (var carrier in Carriers) carrier.Carry(carrying);

        edit.Arrange([.. pages.Select(static page => page switch
        {
            PdfPageMade.Kept kept => (PdfPageText)new PdfPageText.Kept(kept.Index),
            _ => throw new ArgumentException($"A page is made of a page kept; {page} is not.", nameof(pages)),
        })]);

        return edit.Change();
    }

    /// <summary>
    /// The pages <paramref name="pages"/> — counted from nought — moved together, in the order they have, to stand before the page now
    /// at <paramref name="before"/>, or after the last where that is the count of pages; null where they are there already.
    /// </summary>
    public static ContentChange? Moved(ContentDocument document, IReadOnlyCollection<int> pages, int before)
    {
        var count = PdfObjects.Of(document).PageCount;
        var moving = pages.Where(page => page >= 0 && page < count).Distinct().Order().ToList();
        if (moving.Count == 0) return null;

        var rest = Enumerable.Range(0, count).Except(moving).ToList();
        var at = rest.Count(page => page < Math.Clamp(before, 0, count));
        var order = rest.Take(at).Concat(moving).Concat(rest.Skip(at));

        return Arranged(document, [.. order.Select(static page => new PdfPageMade.Kept(page))]);
    }

    /// <summary>The pages <paramref name="pages"/>, counted from nought, taken out — or null where that would leave none.</summary>
    public static ContentChange? Deleted(ContentDocument document, IReadOnlyCollection<int> pages)
    {
        var count = PdfObjects.Of(document).PageCount;
        var kept = Enumerable.Range(0, count).Except(pages).ToList();

        return kept.Count == count || kept.Count == 0 ? null : Arranged(document, [.. kept.Select(static page => new PdfPageMade.Kept(page))]);
    }
}
