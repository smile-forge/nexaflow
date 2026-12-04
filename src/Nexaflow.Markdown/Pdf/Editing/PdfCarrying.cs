using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// One part of a PDF beyond its pages that names them — its page labels, its outline, its form, its structure — kept true by a page
/// edit: told what the pages are to be, it gathers what of the text that changes (<see cref="PdfCarrying.Edit"/>).
/// </summary>
internal interface IPdfCarrier
{
    /// <summary>Gathers what <paramref name="carrying"/>'s edit changes of this part of the document.</summary>
    void Carry(PdfCarrying carrying);
}

/// <summary>
/// Where content of a page before the edit lands: the page it is on now, counted from nought, and that page's object; the area of the
/// page before that lands there, as that page was shown (points from its top left, y down); how that page as shown is carried onto
/// the new one as shown; and whether the page is kept as it is — the same object, nothing on it moved.
/// </summary>
internal readonly record struct PdfPageHome(int At, long Page, LayoutRect Area, LayoutMatrix ToShown, bool Kept);

/// <summary>
/// A page as the edit makes it: where it stands, its object, and either the page of the document it is kept as or the sheet it shows.
/// </summary>
internal sealed class PdfNewPage(int at, long number, int? index, PdfImposition? sheet, LayoutMatrix fromUser)
{
    /// <summary>Where it stands once the edit is made, counted from nought.</summary>
    public int At { get; } = at;

    /// <summary>Its object: the page's own, for a page kept, or one numbered for it.</summary>
    public long Number { get; } = number;

    /// <summary>The page of the document it is kept as, counted from nought; null for a page written anew.</summary>
    public int? Index { get; } = index;

    /// <summary>The sheet it shows, for a page written anew; null for a page kept.</summary>
    public PdfImposition? Sheet { get; } = sheet;

    /// <summary>From its user space to it as shown.</summary>
    public LayoutMatrix FromUser { get; } = fromUser;

    /// <summary>For a page written anew, its entries as it is written: those of its sheet, then those the carriers add.</summary>
    public Dictionary<string, string> Entries { get; } = new(StringComparer.Ordinal);

    /// <summary>For a page written anew, the objects written after it in its own stretch.</summary>
    public string Objects { get; set; } = string.Empty;

    /// <summary>For a page of a document inserted, that document; null otherwise.</summary>
    public PdfInsertedDocument? Source { get; init; }

    /// <summary>For a page of a document inserted, which of its pages it is, counted from nought.</summary>
    public int SourceIndex { get; init; }

    /// <summary>For a picture made a page of its own, the picture; null otherwise.</summary>
    public PdfPicturePage? Picture { get; init; }

    /// <summary>For a sheet placing forms, the form each drawing it places is drawn from.</summary>
    public Dictionary<PdfImposedDrawing, long> Forms { get; } = [];
}

/// <summary>
/// A page edit as each part of the document carried through it reads it: the pages before and the pages made, where every page's
/// content lands (<see cref="Homes"/>), where each annotation goes, and the edit gathering what is written.
/// </summary>
internal sealed class PdfCarrying
{
    private readonly Dictionary<long, List<PdfPageHome>> _homes = [];
    private readonly HashSet<long> _pages = [];
    private readonly Dictionary<long, LayoutMatrix> _shown = [];
    private readonly Lazy<Annotations> _annotations;

    /// <exception cref="ArgumentException">
    /// A page is made of neither a page the document has, a page of a document inserted, a sheet nor a picture; or pages are inserted other than
    /// among every page the document has, each kept as it is and in its order.
    /// </exception>
    public PdfCarrying(PdfTextEdit edit, IReadOnlyList<PdfPageMade> made, IReadOnlyList<PdfInsertedDocument> inserted, IPdfResources? resources = null)
    {
        Edit = edit;
        Inserted = inserted;
        Lookup = new PdfLookup(edit.Objects);
        Made = made;
        Resources = resources;

        var before = new long?[edit.Objects.PageCount];
        for (var index = 0; index < before.Length; index++)
            if ((before[index] = edit.Objects.PageObject(index)) is { } page)
                _pages.Add(page);
        Before = before;

        var pages = new List<PdfNewPage>(made.Count);
        var last = -1;
        var inOrder = true;
        for (var at = 0; at < made.Count; at++)
        {
            switch (made[at])
            {
                case PdfPageMade.Kept { Index: var index } when index >= 0 && index < before.Length && before[index] is { } page:
                pages.Add(new PdfNewPage(at, page, index, null, OldFromUser(page)));
                Home(page, new PdfPageHome(at, page, Whole(page), LayoutMatrix.Identity, Kept: true));
                inOrder &= index > last;
                last = index;
                break;

                case PdfPageMade.Kept kept:
                throw new ArgumentException($"The document has no page {kept.Index} to keep.", nameof(made));

                case PdfPageMade.Inserted { Document: var document, Index: var index } when document >= 0 && document < inserted.Count && index >= 0 && index < inserted[document].Pages.Count:
                var source = inserted[document];
                var own = source.Pages[index];
                var box = PdfPageBox.Of(source.Body(own), new PdfReach(new Dictionary<long, ContentNode>(), source.Objects));
                _shown[own] = PdfImposition.Rounded(box.FromUser);
                pages.Add(new PdfNewPage(at, own, null, null, _shown[own]) { Source = source, SourceIndex = index });
                Home(own, new PdfPageHome(at, own, new LayoutRect(box.Size), LayoutMatrix.Identity, Kept: true));
                break;

                case PdfPageMade.Picture { Page: var picture }:
                    pages.Add(new PdfNewPage(at, edit.Number(), null, null, new LayoutMatrix(1, 0, 0, -1, 0, picture.Page.Height)) { Picture = picture });
                    break;

                case PdfPageMade.Sheet { Imposition: var sheet }:
                var number = edit.Number();
                pages.Add(new PdfNewPage(at, number, null, sheet, PdfImpositions.FromUser(sheet)));
                foreach (var origin in sheet.Pieces.SelectMany(static piece => piece.Origins))
                {
                    if (origin.Page < 0 || origin.Page >= before.Length || before[origin.Page] is not { } from) continue;

                    Home(from, new PdfPageHome(at, number, origin.Area, origin.ToSheet, Kept: false));
                    inOrder &= origin.Page >= last;
                    last = Math.Max(last, origin.Page);
                }

                break;

                default:
                throw new ArgumentException($"A page is made of a page the document has, a page of a document inserted, a sheet or a picture; {made[at]} is none of them.", nameof(made));
            }
        }

        var keptInOrder = pages.Where(static page => page.Index is not null).Select(static page => page.Index!.Value).SequenceEqual(Enumerable.Range(0, before.Length));
        if (inserted.Count > 0 && (!keptInOrder || pages.Any(static page => page.Sheet is not null)))
            throw new ArgumentException("Pages are inserted among every page the document has, each kept as it is and in its order.", nameof(made));

        Pages = pages;
        PreservesOrder = inOrder;
        Root = edit.Objects.Root;
        Catalog = edit.Objects.Catalog();
        _annotations = new Lazy<Annotations>(ReadAnnotations);
    }

    /// <summary>What the edit writes.</summary>
    public PdfTextEdit Edit { get; }

    /// <summary>The text read beyond one value.</summary>
    public PdfLookup Lookup { get; }

    /// <summary>What each page is to be, in order.</summary>
    public IReadOnlyList<PdfPageMade> Made { get; }

    /// <summary>The documents the edit inserts pages of, numbered past this one, in order.</summary>
    public IReadOnlyList<PdfInsertedDocument> Inserted { get; }

    /// <summary>The pages made, in order.</summary>
    public IReadOnlyList<PdfNewPage> Pages { get; }

    /// <summary>What the pages draw with, where it was given: what finds where on a page its marked content is drawn.</summary>
    public IPdfResources? Resources { get; }

    /// <summary>The object each page is before the edit, in order — null for a stretch holding none.</summary>
    public IReadOnlyList<long?> Before { get; }

    /// <summary>Whether every page's content stays in the order it had, whatever is taken out from among it.</summary>
    public bool PreservesOrder { get; }

    /// <summary>The number of the document's catalog, or null.</summary>
    public long? Root { get; }

    /// <summary>The catalog's dictionary, or null.</summary>
    public ContentNode? Catalog { get; }

    /// <summary>Whether the document is tagged once the edit is made: it, or a document whose pages it inserts, has a logical structure.</summary>
    public bool Tagged => HasStructure(Body, Catalog) || Inserted.Any(static source => HasStructure(source.Body, source.Catalog));

    private static bool HasStructure(Func<long?, ContentNode?> body, ContentNode? catalog) =>
        body(PdfValues.Reference(PdfValues.Entry(catalog, "StructTreeRoot"))) is { Kind: PdfKinds.Dictionary };

    /// <summary>Where the content of page object <paramref name="page"/> lands, in the order of the pages made — none where it goes, or it is no page.</summary>
    public IReadOnlyList<PdfPageHome> Homes(long? page) => page is { } number && _homes.TryGetValue(number, out var homes) ? homes : [];

    /// <summary>Where page object <paramref name="page"/>'s content first stands once the edit is made, counted from nought — null where it goes, or is no page.</summary>
    public int? Now(long? page) => Homes(page) is [var first, ..] ? first.At : null;

    /// <summary>The object of the page page object <paramref name="page"/>'s content first stands on once the edit is made — null where it goes, or is no page.</summary>
    public long? PageNow(long? page) => Homes(page) is [var first, ..] ? first.Page : null;

    /// <summary>Whether object <paramref name="page"/> is a page of the document none of whose content stays.</summary>
    public bool Gone(long? page) => page is { } number && _pages.Contains(number) && !_homes.ContainsKey(number);

    /// <summary>Whether object <paramref name="page"/> is a page kept as it is: the same object, nothing on it moved.</summary>
    public bool KeptAsIs(long? page) => Homes(page).Any(static home => home.Kept);

    /// <summary>Whether object <paramref name="page"/> is a page of the document whose content now stands on pages written anew, and on no page kept as it is.</summary>
    public bool Carried(long? page) => Homes(page) is { Count: > 0 } homes && !homes.Any(static home => home.Kept);

    /// <summary>The dictionary of object <paramref name="number"/> — of this document, or of one inserted — or null.</summary>
    public ContentNode? Body(long? number) =>
        number is { } said ? Edit.Objects.Object(said)?.Part(Roles.Body) ?? SourceOf(said)?.Body(said) : null;

    /// <summary>The document inserted object <paramref name="number"/> is one of, or null for one of this document's.</summary>
    public PdfInsertedDocument? SourceOf(long number) => Inserted.FirstOrDefault(source => source.Holds(number));

    /// <summary>How page object <paramref name="page"/> was shown: from its user space to it as shown.</summary>
    public LayoutMatrix OldFromUser(long page)
    {
        if (!_shown.TryGetValue(page, out var shown)) _shown[page] = shown = PdfImpositions.FromUser(Lookup, page);
        return shown;
    }

    /// <summary>From page object <paramref name="page"/>'s user space to that of the page <paramref name="home"/> is on.</summary>
    public LayoutMatrix UserToUser(long page, PdfPageHome home) =>
        home.Kept ? LayoutMatrix.Identity : PdfImposition.Rounded(OldFromUser(page) * home.ToShown * Pages[home.At].FromUser.Inverted());

    /// <summary>The home of page object <paramref name="page"/> holding <paramref name="user"/>, a point in its user space — the first where none does; null where its content goes.</summary>
    public PdfPageHome? HomeOf(long page, LayoutPoint user)
    {
        var homes = Homes(page);
        if (homes.Count == 0) return null;

        var shown = OldFromUser(page).Transform(user);
        foreach (var home in homes)
            if (home.Area.Contains(shown))
                return home;

        return homes[0];
    }

    /// <summary>The homes of page object <paramref name="page"/> holding <paramref name="user"/>, a point in its user space.</summary>
    public List<PdfPageHome> HomesHolding(long page, LayoutPoint user)
    {
        var shown = OldFromUser(page).Transform(user);
        return [.. Homes(page).Where(home => home.Area.Contains(shown))];
    }

    // ── Annotations ─────────────────────────────────────────────────────────

    /// <summary>The page object <paramref name="annotation"/> was listed on, or null where no page listed it.</summary>
    public long? PageOf(long? annotation) => annotation is { } number && _annotations.Value.PageOf.TryGetValue(number, out var page) ? page : null;

    /// <summary>Where annotation <paramref name="annotation"/> is placed: the homes of its page holding its centre — none where it goes.</summary>
    public IReadOnlyList<PdfPageHome> Placed(long? annotation) =>
        annotation is { } number && _annotations.Value.Placed.TryGetValue(number, out var homes) ? homes : [];

    /// <summary>Whether annotation <paramref name="annotation"/>, listed on a page, goes with the edit: no page holds it, or it links to a page that goes.</summary>
    public bool AnnotationGone(long? annotation) => annotation is { } number && _annotations.Value.PageOf.ContainsKey(number) && Placed(number).Count == 0;

    /// <summary>Every annotation that goes with the edit.</summary>
    public IEnumerable<long> AnnotationsGone => _annotations.Value.PageOf.Keys.Where(annotation => Placed(annotation).Count == 0);

    /// <summary>The page object annotation <paramref name="annotation"/> is on once the edit is made, or null where it goes or no page listed it.</summary>
    public long? AnnotationPageNow(long? annotation) => Placed(annotation) is [var first, ..] ? first.Page : null;

    /// <summary>Where annotation <paramref name="annotation"/> first stands once the edit is made, counted from nought, or null.</summary>
    public int? AnnotationNow(long? annotation) => Placed(annotation) is [var first, ..] ? first.At : null;

    /// <summary>Whether <paramref name="annotation"/> is a link going to a page that goes.</summary>
    public bool LinksAway(ContentNode? annotation)
    {
        var said = Lookup.Resolved(annotation);
        if (PdfValues.Name(Lookup.Resolved(PdfValues.Entry(said, "Subtype"))) != "Link") return false;

        return Gone(PdfValues.Entry(said, "Dest") is { } destination ? Lookup.Page(destination) : Lookup.ActionPage(PdfValues.Entry(said, "A")));
    }

    /// <summary>Whether <paramref name="annotation"/> is a popup.</summary>
    public bool Popup(ContentNode? annotation) => Subtype(annotation) == "Popup";

    /// <summary>Whether <paramref name="annotation"/> is a form's widget.</summary>
    public bool Widget(ContentNode? annotation) => Subtype(annotation) == "Widget";

    private string? Subtype(ContentNode? annotation) => PdfValues.Name(Lookup.Resolved(PdfValues.Entry(Lookup.Resolved(annotation), "Subtype")));

    /// <summary>The annotations each page listed, and where each is placed.</summary>
    private sealed record Annotations(Dictionary<long, long> PageOf, Dictionary<long, List<PdfPageHome>> Placed);

    private Annotations ReadAnnotations()
    {
        var pageOf = new Dictionary<long, long>();
        var placed = new Dictionary<long, List<PdfPageHome>>();
        var popups = new List<(long Popup, long Parent)>();

        foreach (var page in Before)
        {
            if (page is not { } number) continue;

            foreach (var item in Lookup.Items(Lookup.Entry(Body(number), "Annots")))
            {
                if (PdfValues.Reference(item) is not { } annotation || !pageOf.TryAdd(annotation, number) || LinksAway(item)) continue;

                var said = Body(annotation);
                if (Popup(said) && PdfValues.Reference(PdfValues.Entry(said, "Parent")) is { } parent)
                {
                    popups.Add((annotation, parent));
                    continue;
                }

                if (Holding(number, said) is { Count: > 0 } homes) placed[annotation] = homes;
            }
        }

        // A popup goes where the annotation it belongs to goes; one whose annotation no page lists goes where its own centre does.
        foreach (var (popup, parent) in popups)
        {
            var homes = pageOf.ContainsKey(parent) ? placed.GetValueOrDefault(parent) ?? [] : Holding(pageOf[popup], Body(popup));
            if (homes.Count > 0) placed[popup] = homes;
        }

        return new Annotations(pageOf, placed);
    }

    /// <summary>
    /// Where an annotation <paramref name="said"/> of page object <paramref name="page"/> is placed: on the page as it is, where that is
    /// kept; otherwise on each home holding its centre — or on the first, where it has no rectangle.
    /// </summary>
    public List<PdfPageHome> Holding(long page, ContentNode? said)
    {
        var homes = Homes(page);
        if (homes.Any(static home => home.Kept)) return [.. homes.Where(static home => home.Kept)];
        if (PdfSheetGeometry.Rectangle(PdfValues.Entry(Lookup.Resolved(said), "Rect"), Lookup) is not { } box) return [.. homes.Take(1)];

        return HomesHolding(page, new LayoutPoint(box.X + (box.Width / 2), box.Y + (box.Height / 2)));
    }

    // ── Destinations ────────────────────────────────────────────────────────

    /// <summary>
    /// The text <paramref name="written"/> — an explicit destination, a go-to action, or a dictionary holding one as its <c>/D</c> — is
    /// written as now that its page's content was carried onto another page; null where it reads as it did: its page is kept as it is,
    /// goes, or is no page — or where it is held in an object of its own, which is written again in its place.
    /// </summary>
    public string? Retargeted(ContentNode? written) => Retargeted(written, 0);

    private string? Retargeted(ContentNode? written, int depth)
    {
        if (written is null || depth > 4) return null;

        if (PdfValues.Reference(written) is { } number)
        {
            if (Body(number) is { } held && Retargeted(held, depth + 1) is { } text) Edit.Replace(number, text);
            return null;
        }

        if (written.Kind == PdfKinds.Array) return Explicit(written);
        if (written.Kind != PdfKinds.Dictionary) return null;
        if (PdfValues.Name(Lookup.Resolved(PdfValues.Entry(written, "S"))) is not (null or "GoTo")) return null;

        return Retargeted(PdfValues.Entry(written, "D"), depth + 1) is { } inner
            ? PdfDictionaryText.With(written, new Dictionary<string, string?> { ["D"] = inner })
            : null;
    }

    /// <summary>The explicit destination <paramref name="array"/> carried to where its point now lies, or null where it reads as it did.</summary>
    private string? Explicit(ContentNode array)
    {
        if (PdfValues.Reference(PdfValues.Items(array).FirstOrDefault()) is not { } page || !Carried(page)) return null;

        var shown = PdfImpositions.Crop(Lookup, page);
        if (HomeOf(page, PdfSheetGeometry.Point(array, shown, Lookup)) is not { } home) return null;

        return PdfSheetGeometry.Destination(array, home.Page, shown, UserToUser(page, home), Lookup);
    }

    /// <summary>
    /// The page a destination or action now goes to, counted from nought — where its point lies, for a page whose content was carried
    /// onto others; null where it goes nowhere in the document.
    /// </summary>
    public int? Landing(ContentNode? destination)
    {
        if (Lookup.Explicit(destination) is not { } array || PdfValues.Reference(PdfValues.Items(array).FirstOrDefault()) is not { } page) return null;
        if (!Carried(page)) return Now(page);

        return HomeOf(page, PdfSheetGeometry.Point(array, PdfImpositions.Crop(Lookup, page), Lookup))?.At;
    }

    /// <summary>
    /// The text a destination or go-to action of document <paramref name="source"/>, inserted, is written as where it names its page by a
    /// name only that document knows — going to the page directly, its names being given apart from this one's; null where it reads as it
    /// did, or is held in an object of its own, which is written again in its place.
    /// </summary>
    public string? Explicitly(PdfInsertedDocument source, ContentNode? written) => Explicitly(source, written, 0);

    private string? Explicitly(PdfInsertedDocument source, ContentNode? written, int depth)
    {
        if (written is null || depth > 4) return null;

        if (PdfValues.Reference(written) is { } number)
        {
            if (source.Body(number) is { } held && Explicitly(source, held, depth + 1) is { } text) Edit.Replace(number, text);
            return null;
        }

        if (written.Kind is PdfKinds.String or PdfKinds.Hex or PdfKinds.Name) return source.Lookup.Explicit(written)?.Print();
        if (written.Kind != PdfKinds.Dictionary || PdfValues.Name(source.Lookup.Resolved(PdfValues.Entry(written, "S"))) is not (null or "GoTo")) return null;

        return Explicitly(source, PdfValues.Entry(written, "D"), depth + 1) is { } inner
            ? PdfDictionaryText.With(written, new Dictionary<string, string?> { ["D"] = inner })
            : null;
    }

    /// <summary>Points the destination or action object <paramref name="owner"/> of inserted <paramref name="source"/> holds as <paramref name="key"/> at its page directly.</summary>
    public void Explicitly(PdfInsertedDocument source, long owner, string key)
    {
        if (Explicitly(source, PdfValues.Entry(source.Body(owner), key)) is { } value) Edit.Set(owner, key, value);
    }

    // ── Writing ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Takes out of the text what held <paramref name="written"/> — a value inserted <paramref name="source"/>'s catalog, or a part of it,
    /// says, which this document now says in its own way: the object it names, and the nodes under it, where it is a tree.
    /// </summary>
    public void LetGo(PdfInsertedDocument source, ContentNode? written)
    {
        if (written is null) return;

        foreach (var node in source.Lookup.TreeNodes(written)) Edit.Remove(node);
        if (PdfValues.Reference(written) is { } number) Edit.Remove(number);
    }

    /// <summary>
    /// Gives <paramref name="key"/> of object <paramref name="owner"/> <paramref name="value"/> — written as the object it names, where
    /// the object says the key by reference, so whatever else names that object reads the value too; taken out, for null.
    /// </summary>
    public void Rewrite(long owner, string key, string? value)
    {
        var said = PdfValues.Entry(Body(owner), key);
        if (value is not null && PdfValues.Reference(said) is { } number && Body(number) is not null) Edit.Replace(number, value);
        else Edit.Set(owner, key, value);
    }

    /// <summary>
    /// Gives the dictionary <paramref name="key"/> of object <paramref name="owner"/> holds the values <paramref name="sets"/> says — in
    /// the object it names, where it names one, or written again where <paramref name="owner"/> holds it.
    /// </summary>
    public void RewriteIn(long owner, string key, IReadOnlyDictionary<string, string?> sets)
    {
        var said = PdfValues.Entry(Body(owner), key);
        if (PdfValues.Reference(said) is { } number && Body(number) is { Kind: PdfKinds.Dictionary })
        {
            foreach (var (inner, value) in sets) Edit.Set(number, inner, value);
            return;
        }

        if (said is { Kind: PdfKinds.Dictionary }) Edit.Set(owner, key, PdfDictionaryText.With(said, sets));
    }

    /// <summary>Retargets the destination or action object <paramref name="owner"/> holds as <paramref name="key"/>, written in place or in the object it names.</summary>
    public void Retarget(long owner, string key)
    {
        if (Retargeted(PdfValues.Entry(Body(owner), key)) is { } value) Edit.Set(owner, key, value);
    }

    private void Home(long page, PdfPageHome home)
    {
        if (!_homes.TryGetValue(page, out var homes)) _homes[page] = homes = [];
        homes.Add(home);
    }

    /// <summary>All of page object <paramref name="page"/> as shown.</summary>
    private LayoutRect Whole(long page) =>
        new(PdfPageBox.Of(Body(page), new PdfReach(new Dictionary<long, ContentNode>(), Edit.Objects)).Size);
}

/// <summary>Ordering what a part of the document carries by the pages it goes with.</summary>
internal static class PdfByPage
{
    /// <summary>
    /// <paramref name="items"/> in the order their pages now have, those on one page in the order they were — an item on no page
    /// staying after the one before it.
    /// </summary>
    public static List<T> Ordered<T>(IReadOnlyList<T> items, Func<T, int?> page)
    {
        var keys = new int[items.Count];
        var last = int.MinValue;
        for (var at = 0; at < items.Count; at++)
        {
            last = page(items[at]) ?? last;
            keys[at] = last;
        }

        return [.. items.Select(static (item, at) => (item, at)).OrderBy(pair => keys[pair.at]).Select(static pair => pair.item)];
    }

    /// <summary>The earlier of two pages, where null is no page.</summary>
    public static int? Earliest(int? first, int? second) =>
        first is null ? second : second is null ? first : Math.Min(first.Value, second.Value);

    /// <summary>
    /// <paramref name="kept"/> with <paramref name="joined"/> put among them by page: each, in the order of its page, before the first of
    /// those already placed that is on a later page — after the last, where none is, or it is on no page.
    /// </summary>
    public static List<T> Interleaved<T>(IReadOnlyList<T> kept, IReadOnlyList<T> joined, Func<T, int?> page)
    {
        var placed = kept.ToList();
        foreach (var item in Ordered(joined, page))
        {
            var at = page(item) is { } on ? placed.FindIndex(other => page(other) > on) : -1;
            placed.Insert(at < 0 ? placed.Count : at, item);
        }

        return placed;
    }
}
