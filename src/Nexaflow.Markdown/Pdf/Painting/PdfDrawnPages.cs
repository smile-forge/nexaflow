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
    private readonly IPdfResources? _resources;

    /// <summary>The pages drawn, the last asked for first, each with how many pictures had arrived when it was drawn.</summary>
    private readonly LinkedList<(int Index, PdfDrawnPage Page, long Arrived)> _drawn = new();
    private readonly Lock _keeping = new();

    /// <summary>What the pages share, as one number (<see cref="Look"/>).</summary>
    private readonly Lazy<int> _shared;

    /// <summary>What each page is drawn from, by index, as far as it has been asked (<see cref="Look"/>).</summary>
    private int?[]? _looks;

    /// <param name="document">The version whose pages these are.</param>
    /// <param name="resources">Whoever read the document, for what its pages name and its text does not carry; null draws only what the text says.</param>
    public PdfDrawnPages(ContentDocument document, IPdfResources? resources)
    {
        Document = document;
        Objects = PdfObjects.Of(document);
        _resources = resources;
        _painting = new PdfPainted(resources, Objects);
        _shared = new Lazy<int>(() => Hash(0, Objects.SharedEnd));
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

    /// <summary>The page, counted from nought, that is the object <paramref name="page"/> — null where no page of the version is.</summary>
    public int? IndexOfPage(long page) =>
        Objects.Start(page) is { } at && IndexAt(at) is { } index && PageObject(index) == page ? index : null;

    /// <summary>
    /// What page <paramref name="index"/> is drawn from, as one number: the same wherever the page stands for as long as it, and what the
    /// pages share, say the same — so whatever keeps a picture of a page knows a page moved is the page it was, and one changed, or drawn
    /// with something shared that changed, is to be drawn again. Pages that say the same are drawn alike, and have the same.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The version has no page <paramref name="index"/>.</exception>
    public int Look(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);

        lock (_keeping)
        {
            _looks ??= new int?[Count];
            if (_looks[index] is { } known) return known;
        }

        // The line opening the page says where it stands, which is nothing it draws.
        var (start, end) = Objects.PageStretch(index);
        var opened = Document.IndexOf("\n", start, end);
        var look = HashCode.Combine(_shared.Value, Hash(opened < 0 ? end : opened + 1, end));

        lock (_keeping) _looks[index] = look;
        return look;
    }

    /// <summary>The size page <paramref name="index"/> is shown at, in points — read from its dictionary alone, nothing it draws.</summary>
    public LayoutSize Size(int index) => Box(index).Size;

    /// <summary>
    /// How far down page <paramref name="index"/> as it is shown, in points, the height <paramref name="top"/> in the page's own space
    /// stands — where a link naming that height takes the reader.
    /// </summary>
    public double Below(int index, double top) => Box(index).FromUser.Transform(new LayoutPoint(0, top)).Y;

    /// <summary>
    /// Page <paramref name="index"/> as it is drawn now — kept while it is among the last asked for, and drawn again once a picture has
    /// arrived where one it draws was on its way when it was drawn.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The version has no page <paramref name="index"/>.</exception>
    public PdfDrawnPage Drawn(int index) => Current(index).Page;

    /// <summary>Page <paramref name="index"/> as <see cref="Drawn"/> gives it, and how many pictures had arrived when it was drawn.</summary>
    private (PdfDrawnPage Page, long Arrived) Current(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);

        lock (_keeping)
        {
            for (var node = _drawn.First; node is not null; node = node.Next)
            {
                if (node.Value.Index != index) continue;

                _drawn.Remove(node);
                if (node.Value.Page.Drawing.Waiting && node.Value.Arrived != Arrived) break;

                _drawn.AddFirst(node);
                return (node.Value.Page, node.Value.Arrived);
            }
        }

        // Counted before drawing, so a picture arriving while the page is drawn has it drawn again.
        var arrived = Arrived;
        var (start, end) = Objects.PageStretch(index);
        // A page's stretch opens with the line that opens it, so it always reads as a page.
        var drawn = _painting.Page(PdfParser.Page(Document.Slice(start, end - start)));

        lock (_keeping)
        {
            _drawn.AddFirst((index, drawn, arrived));
            while (_drawn.Count > Kept) _drawn.RemoveLast();
        }

        return (drawn, arrived);
    }

    /// <summary>
    /// Page <paramref name="index"/> drawn whole: drawn, and — where a picture it draws was on its way — drawn again once every picture
    /// asked for has arrived or been found unreadable, for as long as one it was drawn without arrives: a picture another page let go of
    /// before this one was drawn again is asked for again by drawing it, and waited for in turn. What a picture of a page and a page
    /// printed are made from.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The version has no page <paramref name="index"/>.</exception>
    public async Task<PdfDrawnPage> DrawnAsync(int index, CancellationToken ct)
    {
        var (drawn, arrived) = Current(index);

        while (drawn.Drawing.Waiting && _resources is not null)
        {
            await _resources.SettledAsync(ct).ConfigureAwait(false);

            // Nothing has arrived since it was drawn: what it lacks cannot be read, and drawing it again draws the same.
            if (Arrived == arrived) break;

            (drawn, arrived) = Current(index);
        }

        return drawn;
    }

    /// <summary>How many pictures had arrived from whoever read the document.</summary>
    private long Arrived => _resources?.PicturesArrived ?? 0;

    /// <summary>
    /// The pictures page <paramref name="index"/> draws that are objects of the document — not those written inline in its content, nor
    /// those only used as masks — in the order it draws them, each where it draws it, in points on the page as shown; those on their way
    /// are not among them yet (<see cref="PicturesAsync"/> waits for them).
    /// </summary>
    public IReadOnlyList<PdfPlacedPicture> Pictures(int index) => Placed(Drawn(index));

    /// <summary>The pictures page <paramref name="index"/> draws, as <see cref="Pictures"/> gives them, once every one has arrived.</summary>
    public async Task<IReadOnlyList<PdfPlacedPicture>> PicturesAsync(int index, CancellationToken ct) =>
        Placed(await DrawnAsync(index, ct).ConfigureAwait(false));

    private static List<PdfPlacedPicture> Placed(PdfDrawnPage page)
    {
        var placed = new List<PdfPlacedPicture>();
        Gather(page.Drawing.Content, placed);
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

    /// <summary>
    /// The characters from <paramref name="start"/> to <paramref name="end"/> as one number — the same however the version holds them, in
    /// one string or in a rope's leaves.
    /// </summary>
    private int Hash(int start, int end)
    {
        var hash = new HashCode();
        var pending = -1;
        foreach (var chunk in Document.Chunks(start, end))
        {
            foreach (var character in chunk.Span)
            {
                if (pending < 0)
                {
                    pending = character;
                    continue;
                }

                hash.Add(pending | (character << 16));
                pending = -1;
            }
        }

        if (pending >= 0) hash.Add(pending);
        return hash.ToHashCode();
    }
}

/// <summary>A picture a page draws that is an object of its document (<see cref="PdfDrawnPages.Pictures"/>).</summary>
/// <param name="Image">The image object it is.</param>
/// <param name="Bounds">Where the page draws it, in points on the page as shown.</param>
/// <param name="Picture">The picture, decoded as the page draws it.</param>
public readonly record struct PdfPlacedPicture(long Image, LayoutRect Bounds, PdfRaster Picture);
