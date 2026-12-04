using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;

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

    /// <summary>A page written anew, showing <paramref name="Imposition"/>: parts of the document's pages, placed on a sheet.</summary>
    internal sealed record Sheet(PdfImposition Imposition) : PdfPageMade;

    /// <summary>Page <paramref name="Index"/>, counted from nought, of document <paramref name="Document"/> of those an edit inserts.</summary>
    internal sealed record Inserted(int Document, int Index) : PdfPageMade;

    /// <summary>A page written anew showing <paramref name="Page"/>: a picture made a page of its own.</summary>
    internal sealed record Picture(PdfPicturePage Page) : PdfPageMade;
}

/// <summary>
/// The edits of a PDF's pages, said as changes to its text (<see cref="PdfParser"/>) — which pages it has, in what order, and what each
/// shows: a page split into parts, pages merged onto a sheet, a page set on paper of another size or within margins — and with them, by
/// the same change, whatever else of the document names its pages kept true: its page labels, its outline, the annotations and links
/// on its pages, its form, its named destinations, its threads and its logical structure.
/// <para>
/// <strong>An edit is a change like any other.</strong> Whatever shows the text writes it as it writes any change, so it is undone
/// with the rest, and every reader of the text — the pages drawn, the thumbnails, the file saved — reads the document it makes.
/// </para>
/// <para>
/// <strong>A page is read as the sheet it is.</strong> A page of the document is a sheet showing its own drawing, or — one an edit
/// made — the parts of drawings it places; an edit works on those, so a page split and merged back is the page it was, and one set on
/// paper twice is set once. What an edit leaves as it was stays the page it was.
/// </para>
/// </summary>
public static class PdfPageEdits
{
    /// <summary>A page whose content would move less than this, in points or in scale, stays where it is.</summary>
    private const double InPlace = 0.05;

    /// <summary>Each part of the document beyond its pages that names them, carried through every edit.</summary>
    private static readonly IPdfCarrier[] Carriers =
    [
        new PdfLabelCarrier(), new PdfOutlineCarrier(), new PdfAnnotationCarrier(), new PdfFormCarrier(), new PdfNameCarrier(),
        new PdfThreadCarrier(), new PdfStructureCarrier(), new PdfCatalogCarrier(),
    ];

    /// <summary>
    /// <paramref name="document"/> with the pages <paramref name="pages"/> says, in order, and everything that names them kept true — or
    /// null where that changes nothing, or would leave the document no page. Where <paramref name="resources"/> answers for what the
    /// pages draw with, marked content of a page split is named with the part it is drawn in.
    /// </summary>
    /// <exception cref="ArgumentException">A page is kept twice, or one the document does not have.</exception>
    public static ContentChange? Arranged(ContentDocument document, IReadOnlyList<PdfPageMade> pages, IPdfResources? resources = null) =>
        Arranged(document, pages, [], resources);

    /// <summary>
    /// <paramref name="document"/> with the pages <paramref name="pages"/> says, among them pages of the documents
    /// <paramref name="inserted"/> — each one's text — and everything that names them kept true, what those documents bring joined in.
    /// </summary>
    private static ContentChange? Arranged(ContentDocument document, IReadOnlyList<PdfPageMade> pages, IReadOnlyList<string> inserted, IPdfResources? resources)
    {
        if (pages.Count == 0) return null;

        var edit = new PdfTextEdit(document, PdfObjects.Of(document));
        var sources = inserted.Select(edit.Insert).ToList();
        var carrying = new PdfCarrying(edit, pages, sources, resources);
        foreach (var page in carrying.Pages)
            if (page.Sheet is not null) PdfImpositions.Write(edit, carrying.Lookup, page);
            else if (page.Picture is not null) PdfPictures.Write(edit, page, carrying.Tagged);

        foreach (var carrier in Carriers) carrier.Carry(carrying);

        edit.Arrange([.. carrying.Pages.Select(page => page switch
        {
            { Index: { } index } => (PdfPageText)new PdfPageText.Kept(index),
            { Source: { } source } => new PdfPageText.Written(edit.PageText(source, page.SourceIndex)),
            _ => new PdfPageText.Written(PdfWritten.Object(page.Number, PdfWritten.Dictionary(page.Entries.Select(static entry => (entry.Key, entry.Value))), null) + page.Objects),
        })]);

        return edit.Change();
    }

    /// <summary>
    /// Every page of each of <paramref name="documents"/> — each another PDF's text, as <see cref="PdfParser"/> reads one, a stream of
    /// it held naming its data as this document holds it — in order, put before page <paramref name="before"/>, or after the last where
    /// that is the count of pages; and what each brings beyond its pages joined into this one: its outline among this one's by page,
    /// its named destinations and other names, its form's fields, its threads, its logical structure, its optional content. A name it
    /// gives that this document gives too is given apart. Null where no page is inserted.
    /// </summary>
    /// <exception cref="PdfInsertRefusedException">A document has an XFA form, which cannot follow its pages.</exception>
    public static ContentChange? Inserted(ContentDocument document, int before, IReadOnlyList<string> documents, IPdfResources? resources = null)
    {
        var objects = PdfObjects.Of(document);
        var theirs = documents.Select(static text => PdfObjects.Of(ContentDocument.Of(text))).ToList();
        var inserted = theirs.SelectMany(static (other, source) => Enumerable.Range(0, other.PageCount).Select(index => (PdfPageMade)new PdfPageMade.Inserted(source, index))).ToList();
        if (inserted.Count == 0) return null;

        const string laidOut = "The document has an XFA form, which lays out the whole document itself and cannot follow its pages.";
        if (HasXfa(objects)) throw new PdfInsertRefusedException(PdfInsertRefusal.XfaForm, null, laidOut);
        for (var source = 0; source < theirs.Count; source++)
            if (HasXfa(theirs[source]))
                throw new PdfInsertRefusedException(PdfInsertRefusal.XfaForm, source, laidOut);

        var count = objects.PageCount;
        var at = Math.Clamp(before, 0, count);
        var pages = Enumerable.Range(0, at).Select(static index => (PdfPageMade)new PdfPageMade.Kept(index))
            .Concat(inserted).Concat(Enumerable.Range(at, count - at).Select(static index => new PdfPageMade.Kept(index))).ToList();
        return Arranged(document, pages, documents, resources);
    }

    /// <summary>Whether a document's form is laid out by XFA (12.7.9).</summary>
    private static bool HasXfa(PdfObjects objects)
    {
        var lookup = new PdfLookup(objects);
        return PdfValues.Entry(lookup.Entry(objects.Catalog(), "AcroForm"), "XFA") is not null;
    }

    /// <summary>
    /// Each of <paramref name="pictures"/> made a page of its own, in order, put before page <paramref name="before"/>, or after the last
    /// where that is the count of pages — in a tagged document, each a figure among its structure, placed by page. Null where none is given.
    /// </summary>
    public static ContentChange? PicturesInserted(ContentDocument document, int before, IReadOnlyList<PdfPicturePage> pictures)
    {
        if (pictures.Count == 0) return null;

        var count = PdfObjects.Of(document).PageCount;
        var at = Math.Clamp(before, 0, count);
        var pages = Enumerable.Range(0, at).Select(static index => (PdfPageMade)new PdfPageMade.Kept(index))
            .Concat(pictures.Select(static picture => new PdfPageMade.Picture(picture)))
            .Concat(Enumerable.Range(at, count - at).Select(static index => new PdfPageMade.Kept(index))).ToList();
        return Arranged(document, pages);
    }

    /// <summary>
    /// Image <paramref name="image"/> — an object of the document — drawn as <paramref name="picture"/> wherever it is drawn: its object
    /// written as the picture, so every page and form naming it, on a page of its own or placed on a sheet, draws the picture. Null where
    /// that changes nothing.
    /// </summary>
    /// <exception cref="ArgumentException">The document has no image <paramref name="image"/>.</exception>
    public static ContentChange? ImageReplaced(ContentDocument document, long image, PdfHeldImage picture)
    {
        var objects = PdfObjects.Of(document);
        var lookup = new PdfLookup(objects);
        if (PdfValues.Name(lookup.Entry(objects.Object(image)?.Part(Roles.Body), "Subtype")) != "Image")
            throw new ArgumentException($"The document has no image {image}.", nameof(image));

        var edit = new PdfTextEdit(document, objects);
        edit.Replace(image, picture.Written(edit));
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

    /// <summary>The size, in points, page <paramref name="page"/> of <paramref name="document"/> is shown at — counted from nought.</summary>
    public static LayoutSize Size(ContentDocument document, int page) => new PdfSheets(document).Sheet(page).Size;

    /// <summary>
    /// How page <paramref name="page"/> is cut into <paramref name="count"/> parts the way <paramref name="direction"/> says: in a row, or
    /// for <see cref="PdfSplitDirection.Grid"/> a grid as many down as across.
    /// </summary>
    /// <exception cref="ArgumentException">A grid is asked of a count that makes none.</exception>
    public static PdfSplitLayout Layout(LayoutSize page, int count, PdfSplitDirection direction) => direction == PdfSplitDirection.Grid
        ? PdfSplitLayout.Square(count) ?? throw new ArgumentException($"{count} parts make no grid as many down as across.", nameof(direction))
        : PdfSplitLayout.Strip(count, SplitsAcross(page, direction));

    /// <summary>
    /// Whether a page <paramref name="page"/> large is cut <paramref name="direction"/> into parts side by side — for
    /// <see cref="PdfSplitDirection.Auto"/>, when it is wider than it is tall — rather than one above another.
    /// </summary>
    public static bool SplitsAcross(LayoutSize page, PdfSplitDirection direction) => direction switch
    {
        PdfSplitDirection.Across => true,
        PdfSplitDirection.Down => false,
        _ => page.Width >= page.Height,
    };

    /// <summary>
    /// Whether pages in cells <paramref name="cell"/> large are merged <paramref name="direction"/> side by side — for
    /// <see cref="PdfSplitDirection.Auto"/>, when they are taller than they are wide, so a sheet of them splits back the way they were
    /// put — rather than one above another.
    /// </summary>
    public static bool PutsSideBySide(LayoutSize cell, PdfSplitDirection direction) => direction switch
    {
        PdfSplitDirection.Across => true,
        PdfSplitDirection.Down => false,
        _ => cell.Height >= cell.Width,
    };

    /// <summary>
    /// The pages <paramref name="pages"/> each cut into <paramref name="count"/> equal parts the way <paramref name="direction"/> says — a
    /// part of a page cut into parts of itself — put in the order <paramref name="order"/> says: each page's parts in its place, as they
    /// lie; or, for a folded booklet's sheets printed two to a side, unfolded into reading order; or, for sheets printed on both sides
    /// and cut into leaves, each leaf's front then its back — those two where the first of the pages was. Null where it changes nothing.
    /// </summary>
    /// <exception cref="ArgumentException">A booklet is unfolded from parts other than halves, or a grid asked of a count that makes none.</exception>
    public static ContentChange? Split(ContentDocument document, IReadOnlyCollection<int> pages, int count, PdfSplitDirection direction, PdfSplitOrder order, IPdfResources? resources = null)
    {
        var sheets = new PdfSheets(document);
        var chosen = sheets.Chosen(pages);
        if (chosen.Count == 0) return null;

        var layouts = chosen.ToDictionary(index => index, index => Layout(sheets.Sheet(index).Size, count, direction));
        IReadOnlyList<PdfImposition?> PartsOf(int index) => sheets.Sheet(index).Split(layouts[index]);

        var arranged = sheets.Arrangement();
        switch (order)
        {
            case PdfSplitOrder.FoldedBooklet:
                if (layouts.Values.Any(static layout => layout.Count != 2))
                    throw new ArgumentException("A booklet is unfolded from sheets of two pages.", nameof(order));

                // A blank half — of a booklet's last sheet, padded out — stays in its place until the halves are in reading order, and is no page after.
                arranged = Replaced(arranged, chosen, PdfBooklet.Unfold(chosen.SelectMany(PartsOf).ToList()));
                break;

            case PdfSplitOrder.DoubleSidedCut:
                arranged = Replaced(arranged, chosen, PdfCutLeaves.Order(chosen.Select(index => (PartsOf(index), layouts[index].Columns)).ToList()));
                break;

            default:
                // Last first, so the pages before each one replaced are still where the indices say.
                for (var at = chosen.Count - 1; at >= 0; at--)
                    arranged = Replaced(arranged, [chosen[at]], PartsOf(chosen[at]));
                break;
        }

        return sheets.Arranged(arranged, resources);
    }

    /// <summary>
    /// The pages <paramref name="pages"/>, in order, put <paramref name="count"/> to a sheet — each sheet where the first of its pages
    /// was, a last one short of pages leaving its cells empty; or, with <paramref name="booklet"/>, taken as a booklet's pages in reading
    /// order and folded into its sides, two to a sheet, printed as <paramref name="cut"/> says, where the first of them was. Each page is
    /// centred in a cell the size of the largest; the sheet is then set on <paramref name="paper"/>. Null where it changes nothing.
    /// </summary>
    /// <exception cref="ArgumentException">Fewer than two pages to a sheet are asked for, a booklet of other than two, or a booklet's cut of pages that are none.</exception>
    public static ContentChange? Merged(ContentDocument document, IReadOnlyCollection<int> pages, int count, PdfSplitDirection direction, bool booklet,
        PdfMergePaper paper, PdfBookletCut cut = PdfBookletCut.Uncut, IPdfResources? resources = null)
    {
        if (count < 2) throw new ArgumentOutOfRangeException(nameof(count), count, "Pages are merged two to a sheet or more.");
        if (booklet && count != 2) throw new ArgumentException("A booklet is folded into sheets of two pages.", nameof(booklet));
        if (!booklet && cut != PdfBookletCut.Uncut) throw new ArgumentException("Only a booklet's sheets are printed two to a paper and cut.", nameof(cut));

        var sheets = new PdfSheets(document);
        var chosen = sheets.Chosen(pages);
        if (chosen.Count == 0) return null;

        var arranged = sheets.Arrangement();
        if (booklet)
        {
            var halves = PdfBooklet.Fold(chosen.Select(sheets.Sheet).ToList());
            var cell = Largest(halves);
            var across = PutsSideBySide(cell, direction);
            var sides = halves.Chunk(2).Select(side => PdfImposition.Merged(side, across, cell)).ToList();

            // Two booklet sheets to a paper go across its longer side, so the cut between them runs along it.
            var spread = Largest(sides);
            var printed = PdfBooklet.OnPapers(sides, cut)
                .Select(face => face.Count == 1 ? face[0]! : PdfImposition.Merged(face, PutsSideBySide(spread, PdfSplitDirection.Auto), spread))
                .Select(sheet => (PdfImposition?)OnPaper(sheet, paper, cell))
                .ToList();
            return sheets.Arranged(Replaced(arranged, chosen, printed), resources);
        }

        // Last first, so the pages before each group replaced are still where the indices say.
        var groups = chosen.Chunk(count).ToList();
        for (var at = groups.Count - 1; at >= 0; at--)
        {
            var group = groups[at].Select(index => (PdfImposition?)sheets.Sheet(index)).Concat(Enumerable.Repeat<PdfImposition?>(null, count - groups[at].Length)).ToList();
            var cell = Largest(group);
            var sheet = OnPaper(PdfImposition.Merged(group, PutsSideBySide(cell, direction), cell), paper, cell);
            arranged = Replaced(arranged, groups[at], [sheet]);
        }

        return sheets.Arranged(arranged, resources);
    }

    /// <summary>The pages <paramref name="pages"/> each set on paper as <paramref name="sizing"/> says; null where it changes nothing.</summary>
    public static ContentChange? OnPaper(ContentDocument document, IReadOnlyCollection<int> pages, PdfPageSizing sizing, IPdfResources? resources = null)
    {
        var sheets = new PdfSheets(document);
        var arranged = sheets.Arrangement();
        foreach (var index in sheets.Chosen(pages))
        {
            var sheet = sheets.Sheet(index);
            var (place, paper) = sizing.SetOnPaper(sheet.Size);
            arranged[index] = new Placed(null, sheet.Transformed(place, paper));
        }

        return sheets.Arranged(arranged, resources);
    }

    /// <summary>
    /// The pages <paramref name="content"/> names each with its content — the box given for it, in points as the page is shown, and
    /// nothing outside it — moved, and made smaller where it must be, into the room <paramref name="margins"/> leave on its paper, which
    /// keeps its size; with <paramref name="sameScale"/> every page made as small as the smallest must be. A page the margins leave no
    /// room on, or whose content is already in place, stays as it is; null where every page does.
    /// </summary>
    public static ContentChange? WithinMargins(ContentDocument document, IReadOnlyDictionary<int, LayoutRect> content, PdfMargins margins, bool sameScale, IPdfResources? resources = null)
    {
        var sheets = new PdfSheets(document);
        var pages = sheets.Chosen(content.Keys);
        var placements = margins.Placements([.. pages.Select(index => (content[index], sheets.Sheet(index).Size))], sameScale);

        var arranged = sheets.Arrangement();
        for (var at = 0; at < pages.Count; at++)
        {
            if (placements[at] is not { } place || Near(place, LayoutMatrix.Identity)) continue;

            // Only the content is moved: what lies outside it — the ends of the marks a sheet was cut by, kept at a page's edges — goes, rather than coming along into the page.
            var index = pages[at];
            var box = content[index];
            var sheet = sheets.Sheet(index);
            if (sheet.Cropped(box) is not { } cropped) continue;

            arranged[index] = new Placed(null, cropped.Transformed(PdfImposition.Rounded(LayoutMatrix.Translation(box.X, box.Y) * place), sheet.Size));
        }

        return sheets.Arranged(arranged, resources);
    }

    /// <summary>The cell every one of <paramref name="sheets"/> fits in: the widest one's width, the tallest one's height.</summary>
    private static LayoutSize Largest(IEnumerable<PdfImposition?> sheets)
    {
        var sizes = sheets.OfType<PdfImposition>().Select(static sheet => sheet.Size).ToList();
        return new LayoutSize(sizes.Max(static size => size.Width), sizes.Max(static size => size.Height));
    }

    /// <summary><paramref name="sheet"/> set on the paper asked for — the pages' own being one <paramref name="cell"/> large.</summary>
    private static PdfImposition OnPaper(PdfImposition sheet, PdfMergePaper paper, LayoutSize cell)
    {
        if ((paper.OfThePages ? cell : paper.Paper) is not { } on) return sheet;

        var (place, size) = new PdfPageSizing(on, PdfOrientation.Auto, PdfContentFit.Scale).SetOnPaper(sheet.Size);
        return sheet.Transformed(place, size);
    }

    /// <summary>Whether <paramref name="a"/> places as <paramref name="b"/> does, to <see cref="InPlace"/>.</summary>
    private static bool Near(LayoutMatrix a, LayoutMatrix b) =>
        Math.Abs(a.M11 - b.M11) <= InPlace && Math.Abs(a.M12 - b.M12) <= InPlace && Math.Abs(a.M21 - b.M21) <= InPlace
        && Math.Abs(a.M22 - b.M22) <= InPlace && Math.Abs(a.OffsetX - b.OffsetX) <= InPlace && Math.Abs(a.OffsetY - b.OffsetY) <= InPlace;

    /// <summary>
    /// <paramref name="arranged"/> with the pages at <paramref name="indices"/> taken out and <paramref name="sheets"/> — those that hold
    /// anything — put where the first of them was.
    /// </summary>
    private static List<Placed> Replaced(List<Placed> arranged, IReadOnlyCollection<int> indices, IEnumerable<PdfImposition?> sheets)
    {
        var first = indices.Min();
        var result = new List<Placed>(arranged.Count);
        for (var at = 0; at < arranged.Count; at++)
        {
            if (at == first) result.AddRange(sheets.OfType<PdfImposition>().Select(static sheet => new Placed(null, sheet)));
            if (!indices.Contains(at)) result.Add(arranged[at]);
        }

        return result;
    }

    /// <summary>A page as an edit arranges it: page <see cref="Index"/> of the document as it is, or a sheet.</summary>
    private readonly record struct Placed(int? Index, PdfImposition? Sheet);

    /// <summary>The document's pages read as sheets, each once, as an edit asks for them.</summary>
    private sealed class PdfSheets(ContentDocument document)
    {
        private readonly PdfObjects _objects = PdfObjects.Of(document);
        private readonly Dictionary<int, PdfImposition> _read = [];
        private PdfLookup? _lookup;

        /// <summary>Page <paramref name="index"/>, counted from nought, as the sheet it is.</summary>
        public PdfImposition Sheet(int index)
        {
            if (_read.TryGetValue(index, out var sheet)) return sheet;

            _lookup ??= new PdfLookup(_objects);
            return _read[index] = PdfImpositions.Read(_lookup, index, _objects.PageObject(index) ?? throw new ArgumentOutOfRangeException(nameof(index), index, "The document holds no page there."));
        }

        /// <summary>The pages of <paramref name="pages"/> the document has, each once, in order.</summary>
        public List<int> Chosen(IEnumerable<int> pages) => [.. pages.Where(page => page >= 0 && page < _objects.PageCount && _objects.PageObject(page) is not null).Distinct().Order()];

        /// <summary>The pages as they stand, each kept.</summary>
        public List<Placed> Arrangement() => [.. Enumerable.Range(0, _objects.PageCount).Select(static index => new Placed(index, null))];

        /// <summary>
        /// The change <paramref name="arranged"/> makes — each sheet that shows a page as it is kept as that page, once — or null where it
        /// changes nothing.
        /// </summary>
        public ContentChange? Arranged(List<Placed> arranged, IPdfResources? resources)
        {
            var kept = new HashSet<int>(arranged.Where(static placed => placed.Index is not null).Select(static placed => placed.Index!.Value));
            var made = new List<PdfPageMade>(arranged.Count);
            foreach (var placed in arranged)
            {
                if (placed.Index is { } index)
                {
                    made.Add(new PdfPageMade.Kept(index));
                    continue;
                }

                var sheet = placed.Sheet!;
                made.Add(Itself(sheet) is { } page && kept.Add(page) ? new PdfPageMade.Kept(page) : new PdfPageMade.Sheet(sheet));
            }

            if (made.Count == _objects.PageCount && made.Select(static (page, at) => page is PdfPageMade.Kept { Index: var index } && index == at).All(static same => same)) return null;

            return PdfPageEdits.Arranged(document, made, [], resources);
        }

        /// <summary>The page <paramref name="sheet"/> shows as it is — whose drawing it is, placed as that page places it; null for any other sheet.</summary>
        private int? Itself(PdfImposition sheet)
        {
            var origins = sheet.Pieces.SelectMany(static piece => piece.Origins).Select(static origin => origin.Page).Distinct().ToList();
            return origins is [var only] && Sheet(only).Shows(sheet) ? only : null;
        }
    }
}
