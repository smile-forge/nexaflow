using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// The pages of one version of a PDF written as text, as its object index tells them, drawing nothing: how many there are, where each
/// is written, which object each is, how large each is shown, where a height on one stands, and what each is drawn from (<see cref="Look"/>)
/// — for what looks at a page by itself rather than at the document laid whole. A page drawn, pictured or printed is the engine's, from the
/// document's printable; the document written in is another version, with facts of its own.
/// </summary>
public sealed class PdfPageFacts
{
    /// <summary>What the looks worked out so far are kept under, since what asks for them may ask from any thread.</summary>
    private readonly Lock _keeping = new();

    /// <summary>What the pages share, as one number (<see cref="Look"/>).</summary>
    private readonly Lazy<int> _shared;

    /// <summary>What each page is drawn from, by index, as far as it has been asked (<see cref="Look"/>).</summary>
    private int?[]? _looks;

    /// <param name="document">The version whose pages these are.</param>
    public PdfPageFacts(ContentDocument document)
    {
        Document = document;
        // The version's one index, wherever it was worked out first — the screen showing it, paper laying it, or here.
        Objects = ContentEngine.ReadingSyntaxOf(PdfParser.Language, document) as PdfObjects ?? PdfObjects.Of(document);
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
