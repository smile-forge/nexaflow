using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// The pages of one version of a PDF written as text, each drawn alone as it is asked for (<see cref="PdfPainted.Page"/>): for what
/// looks at a page by itself rather than at the document laid whole — a page's picture in a list of them, a page printed, the pictures
/// a page draws, where on a page a link goes. What a page is drawn as is kept while it is among the last asked for, so a page several
/// things want is drawn once; the document written in is another version, whose pages are drawn again.
/// </summary>
public sealed class PdfDrawnPages
{
    /// <summary>How many pages drawn are kept: the last asked for.</summary>
    private const int Kept = 24;

    private readonly PdfPainted _painting;
    private readonly LinkedList<(int Index, PdfDrawnPage Page)> _drawn = new();
    private readonly Lock _keeping = new();

    /// <param name="document">The version whose pages these are.</param>
    /// <param name="resources">Whoever read the document, for what its pages name and its text does not carry; null draws only what the text says.</param>
    public PdfDrawnPages(ContentDocument document, IPdfResources? resources)
    {
        Document = document;
        Objects = PdfObjects.Of(document);
        _painting = new PdfPainted(resources, Objects);
    }

    /// <summary>The version whose pages these are.</summary>
    public ContentDocument Document { get; }

    /// <summary>Every object of the version.</summary>
    public PdfObjects Objects { get; }

    /// <summary>How many pages the version has.</summary>
    public int Count => Objects.PageCount;

    /// <summary>Where page <paramref name="index"/>, counted from nought, starts in the text: the line opening it.</summary>
    public int Start(int index) => Objects.PageStretch(index).Start;

    /// <summary>
    /// The page, counted from nought, the character at <paramref name="offset"/> is written on — the first, for one written before every
    /// page; null where the version has none.
    /// </summary>
    public int? IndexAt(int offset)
    {
        if (Count == 0) return null;

        var (low, high) = (0, Count - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (Start(middle) <= offset) low = middle;
            else high = middle - 1;
        }

        return low;
    }

    /// <summary>The object that is page <paramref name="index"/> — the same object for as long as the page is the same page, however it moves.</summary>
    public long? PageObject(int index) => Objects.PageObject(index);

    /// <summary>The size page <paramref name="index"/> is shown at, in points — read from its dictionary alone, nothing it draws.</summary>
    public LayoutSize Size(int index) => Box(index).Size;

    /// <summary>
    /// How far down page <paramref name="index"/> as it is shown, in points, the height <paramref name="top"/> in the page's own space
    /// stands — where a link naming that height takes the reader.
    /// </summary>
    public double Below(int index, double top) => Box(index).FromUser.Transform(new LayoutPoint(0, top)).Y;

    /// <summary>Page <paramref name="index"/> as it is drawn — kept, while it is among the last asked for.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The version has no page <paramref name="index"/>.</exception>
    public PdfDrawnPage Drawn(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);

        lock (_keeping)
        {
            for (var node = _drawn.First; node is not null; node = node.Next)
            {
                if (node.Value.Index != index) continue;

                _drawn.Remove(node);
                _drawn.AddFirst(node);
                return node.Value.Page;
            }
        }

        var (start, end) = Objects.PageStretch(index);
        // A page's stretch opens with the line that opens it, so it always reads as a page.
        var drawn = _painting.Page(PdfParser.Page(Document.Slice(start, end - start)));

        lock (_keeping)
        {
            _drawn.AddFirst((index, drawn));
            while (_drawn.Count > Kept) _drawn.RemoveLast();
        }

        return drawn;
    }

    /// <summary>
    /// The pictures page <paramref name="index"/> draws that are objects of the document — not those written inline in its content, nor
    /// those only used as masks — in the order it draws them, each where it draws it, in points on the page as shown.
    /// </summary>
    public IReadOnlyList<PdfPlacedPicture> Pictures(int index)
    {
        var placed = new List<PdfPlacedPicture>();
        Gather(Drawn(index).Drawing.Content, placed);
        return placed;

        static void Gather(PdfDrawing drawing, List<PdfPlacedPicture> into)
        {
            foreach (var drawn in drawing.Children)
            {
                if (drawn is PdfDrawing inner) Gather(inner, into);
                else if (drawn is PdfDrawnPicture { Named: { } image, Stencil: null } picture) into.Add(new PdfPlacedPicture(image, picture.Bounds, picture.Picture));
            }
        }
    }

    /// <summary>How page <paramref name="index"/> is shown, from its dictionary and what that names.</summary>
    private PdfPageBox Box(int index) => PdfPageBox.Of(Objects, index);
}

/// <summary>A picture a page draws that is an object of its document (<see cref="PdfDrawnPages.Pictures"/>).</summary>
/// <param name="Image">The image object it is.</param>
/// <param name="Bounds">Where the page draws it, in points on the page as shown.</param>
/// <param name="Picture">The picture, decoded as the page draws it.</param>
public readonly record struct PdfPlacedPicture(long Image, LayoutRect Bounds, PdfRaster Picture);
