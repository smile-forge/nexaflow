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
