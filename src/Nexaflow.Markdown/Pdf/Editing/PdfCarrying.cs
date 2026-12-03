using Nexaflow.Markdown.Ast;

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
/// A page edit as each part of the document carried through it reads it: the pages before and what each page is to be, where every
/// page that was now stands, and the edit gathering what is written.
/// </summary>
internal sealed class PdfCarrying
{
    private readonly Dictionary<long, int> _now = [];
    private readonly HashSet<long> _pages = [];
    private readonly Lazy<Annotations> _annotations;

    public PdfCarrying(PdfTextEdit edit, IReadOnlyList<PdfPageMade> made)
    {
        Edit = edit;
        Lookup = new PdfLookup(edit.Objects);
        Made = made;

        var before = new long?[edit.Objects.PageCount];
        for (var index = 0; index < before.Length; index++)
            if ((before[index] = edit.Objects.PageObject(index)) is { } page)
                _pages.Add(page);
        Before = before;

        var last = -1;
        var inOrder = true;
        for (var at = 0; at < made.Count; at++)
        {
            if (made[at] is not PdfPageMade.Kept { Index: var index }) continue;

            if (index >= 0 && index < before.Length && before[index] is { } page) _now.TryAdd(page, at);
            inOrder &= index > last;
            last = index;
        }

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

    /// <summary>The object each page is now, in order — null for a stretch holding none.</summary>
    public IReadOnlyList<long?> Before { get; }

    /// <summary>Whether every page kept stays in the order it had, whatever is taken out from among them.</summary>
    public bool PreservesOrder { get; }

    /// <summary>The number of the document's catalog, or null.</summary>
    public long? Root { get; }

    /// <summary>The catalog's dictionary, or null.</summary>
    public ContentNode? Catalog { get; }

    /// <summary>Where the page that is object <paramref name="page"/> stands once the edit is made, counted from nought — null where it is not kept, or is no page.</summary>
    public int? Now(long? page) => page is { } number && _now.TryGetValue(number, out var at) ? at : null;

    /// <summary>Whether object <paramref name="page"/> is a page of the document that the edit takes out.</summary>
    public bool Gone(long? page) => page is { } number && _pages.Contains(number) && !_now.ContainsKey(number);

    /// <summary>The dictionary of object <paramref name="number"/>, or null.</summary>
    public ContentNode? Body(long? number) => number is { } said ? Edit.Objects.Object(said)?.Part(Roles.Body) : null;

    /// <summary>The page object <paramref name="annotation"/> is listed on, or null where no page lists it.</summary>
    public long? PageOf(long? annotation) => annotation is { } number && _annotations.Value.PageOf.TryGetValue(number, out var page) ? page : null;

    /// <summary>
    /// Whether annotation <paramref name="annotation"/> goes with the edit: it is on a page taken out, or links to one.
    /// </summary>
    public bool AnnotationGone(long? annotation) => annotation is { } number && _annotations.Value.Gone.Contains(number);

    /// <summary>Every annotation that goes with the edit.</summary>
    public IEnumerable<long> AnnotationsGone => _annotations.Value.Gone;

    /// <summary>Whether <paramref name="annotation"/> is a link going to a page taken out.</summary>
    public bool LinksAway(ContentNode? annotation)
    {
        var said = Lookup.Resolved(annotation);
        if (PdfValues.Name(Lookup.Resolved(PdfValues.Entry(said, "Subtype"))) != "Link") return false;

        return Gone(PdfValues.Entry(said, "Dest") is { } destination ? Lookup.Page(destination) : Lookup.ActionPage(PdfValues.Entry(said, "A")));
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

    /// <summary>The annotations each page listed, and those that go.</summary>
    private sealed record Annotations(Dictionary<long, long> PageOf, HashSet<long> Gone);

    private Annotations ReadAnnotations()
    {
        var pageOf = new Dictionary<long, long>();
        var gone = new HashSet<long>();

        foreach (var page in Before)
        {
            if (page is not { } number) continue;

            foreach (var item in Lookup.Items(Lookup.Entry(Body(number), "Annots")))
            {
                if (PdfValues.Reference(item) is not { } annotation) continue;

                pageOf.TryAdd(annotation, number);
                if (Gone(number) || LinksAway(item)) gone.Add(annotation);
            }
        }

        return new Annotations(pageOf, gone);
    }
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
}
