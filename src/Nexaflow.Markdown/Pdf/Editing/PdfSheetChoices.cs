using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>Which way a page is cut into parts.</summary>
public enum PdfSplitDirection
{
    /// <summary>Across its longer side: a page wider than it is tall side by side, a taller one one above another.</summary>
    Auto = 0,

    /// <summary>Into parts side by side, cut from top to bottom.</summary>
    Across = 1,

    /// <summary>Into parts one above another, cut from side to side.</summary>
    Down = 2,

    /// <summary>Into a grid as many parts down as across: four parts, two by two.</summary>
    Grid = 3,
}

/// <summary>What order the pages split off sheets are put in.</summary>
public enum PdfSplitOrder
{
    /// <summary>As they lie on each sheet, left to right and top to bottom, sheet after sheet.</summary>
    AsTheyLie = 0,

    /// <summary>The sheets are a folded booklet's, printed for a stapler: their halves put into reading order.</summary>
    FoldedBooklet = 1,

    /// <summary>The sheets were printed on both sides and cut into leaves: each leaf's front, then its back (<see cref="PdfCutLeaves"/>).</summary>
    DoubleSidedCut = 2,
}

/// <summary>
/// How a booklet's sheets are printed: each on a paper of its own, or two to a paper, one above the other, for a booklet half the
/// paper's size — the pile printed then cut across.
/// </summary>
public enum PdfBookletCut
{
    /// <summary>Each booklet sheet printed on a paper of its own.</summary>
    Uncut = 0,

    /// <summary>
    /// Two booklet sheets to a paper, put so that once the pile is cut across and its top halves laid on its bottom halves, the sheets lie
    /// in the order an uncut booklet's print in: one booklet.
    /// </summary>
    Stacked = 1,

    /// <summary>Each booklet sheet printed twice to a paper: cut across, two booklets.</summary>
    Copies = 2,
}

/// <summary>Which way up a page is set on its paper.</summary>
public enum PdfOrientation
{
    /// <summary>Whichever way the page fits larger.</summary>
    Auto,

    /// <summary>Taller than it is wide.</summary>
    Portrait,

    /// <summary>Wider than it is tall.</summary>
    Landscape,
}

/// <summary>What happens to a page's content when it is set on paper of another size.</summary>
public enum PdfContentFit
{
    /// <summary>Made as large as fits the paper, kept in proportion, and centred.</summary>
    Scale,

    /// <summary>Kept its size and centred: a margin round it on larger paper, its edges cut off on smaller.</summary>
    Keep,
}

/// <summary>A page set on paper: the paper, in points, which way up, and what its content does.</summary>
public readonly record struct PdfPageSizing(LayoutSize Paper, PdfOrientation Orientation, PdfContentFit Fit)
{
    /// <summary>
    /// How a page <paramref name="content"/> large in points is set on the paper: the transform that puts it there, and the paper turned
    /// the way it is used.
    /// </summary>
    public (LayoutMatrix Place, LayoutSize Paper) SetOnPaper(LayoutSize content)
    {
        var portrait = new LayoutSize(Math.Min(Paper.Width, Paper.Height), Math.Max(Paper.Width, Paper.Height));
        var landscape = new LayoutSize(portrait.Height, portrait.Width);
        var paper = Orientation switch
        {
            PdfOrientation.Portrait => portrait,
            PdfOrientation.Landscape => landscape,
            _ => ScaleOn(content, landscape) > ScaleOn(content, portrait) ? landscape : portrait,
        };

        var scale = Fit == PdfContentFit.Scale ? ScaleOn(content, paper) : 1;
        var place = LayoutMatrix.Scaling(scale, scale) * LayoutMatrix.Translation((paper.Width - (content.Width * scale)) / 2, (paper.Height - (content.Height * scale)) / 2);
        return (PdfImposition.Rounded(place), paper);
    }

    private static double ScaleOn(LayoutSize content, LayoutSize paper) => Math.Min(paper.Width / content.Width, paper.Height / content.Height);
}

/// <summary>
/// What a sheet of pages merged is made as large as: its pages put side by side, nothing scaled; the paper its pages are printed on,
/// the largest of them, the pages scaled down to share it; or <see cref="Paper"/>.
/// </summary>
/// <param name="Paper">The paper, in points, for a sheet made as large as a paper chosen.</param>
/// <param name="OfThePages">Whether the paper is the pages' own.</param>
public readonly record struct PdfMergePaper(LayoutSize? Paper, bool OfThePages = false)
{
    /// <summary>As large as its pages put side by side.</summary>
    public static PdfMergePaper None => default;

    /// <summary>The paper its pages are printed on.</summary>
    public static PdfMergePaper ThePagesOwn => new(null, OfThePages: true);

    /// <summary>As large as <paramref name="paper"/>.</summary>
    public static PdfMergePaper Of(LayoutSize paper) => new(paper);
}

/// <summary>A paper size by name, in points.</summary>
/// <param name="Key">What it is called, as the end of its string's key: <c>Pdf.Paper.{Key}</c>.</param>
public sealed record PdfPaper(string Key, LayoutSize Size)
{
    private const double PointsPerMillimetre = 72 / 25.4;

    public static PdfPaper A3 { get; } = Millimetres("A3", 297, 420);

    public static PdfPaper A4 { get; } = Millimetres("A4", 210, 297);

    public static PdfPaper A5 { get; } = Millimetres("A5", 148, 210);

    public static PdfPaper Letter { get; } = new("Letter", new LayoutSize(612, 792));

    public static PdfPaper Legal { get; } = new("Legal", new LayoutSize(612, 1008));

    public static PdfPaper Tabloid { get; } = new("Tabloid", new LayoutSize(792, 1224));

    /// <summary>The papers offered, ISO's then North America's.</summary>
    public static IReadOnlyList<PdfPaper> Named { get; } = [A3, A4, A5, Letter, Legal, Tabloid];

    private static PdfPaper Millimetres(string key, double width, double height) =>
        new(key, new LayoutSize(width * PointsPerMillimetre, height * PointsPerMillimetre));
}

/// <summary>Where a page's content sits across the room its margins leave.</summary>
public enum PdfMarginAcross
{
    /// <summary>Centred between the left and right margins.</summary>
    Centre,

    /// <summary>Against the left margin.</summary>
    Left,
}

/// <summary>Where a page's content sits down the room its margins leave.</summary>
public enum PdfMarginDown
{
    /// <summary>Against the top margin, so a short page's content starts where every other page's does.</summary>
    Top,

    /// <summary>Centred between the top and bottom margins.</summary>
    Centre,
}

/// <summary>
/// Margins set on a page: how much room, in points, its content leaves at each edge of its paper, and where in the room between them
/// the content sits. The content is moved as one block — never reflowed — and made smaller only where it would not otherwise fit;
/// the paper keeps its size.
/// </summary>
public readonly record struct PdfMargins(double Left, double Top, double Right, double Bottom, PdfMarginAcross Across, PdfMarginDown Down)
{
    /// <summary>The narrowest a content box is taken to be: a single hairline still has a size to scale by.</summary>
    private const double Epsilon = 0.01;

    /// <summary>The margin each edge is given until another is chosen, in millimetres.</summary>
    public const double DefaultMillimetres = 20;

    /// <summary>Points to the millimetre.</summary>
    public const double PointsPerMillimetre = 72 / 25.4;

    /// <summary>The room the margins leave on <paramref name="paper"/>; null where they leave none.</summary>
    public LayoutRect? Room(LayoutSize paper)
    {
        var width = paper.Width - Left - Right;
        var height = paper.Height - Top - Bottom;
        return width > 0 && height > 0 ? new LayoutRect(Left, Top, width, height) : null;
    }

    /// <summary>
    /// How much <paramref name="content"/> must be made smaller to fit the room on <paramref name="paper"/>: 1 where it already fits,
    /// never more; null where the margins leave no room.
    /// </summary>
    public double? Shrink(LayoutRect content, LayoutSize paper) =>
        Room(paper) is { } room
            ? Math.Min(1, Math.Min(room.Width / Math.Max(content.Width, Epsilon), room.Height / Math.Max(content.Height, Epsilon)))
            : null;

    /// <summary>
    /// The transform that moves <paramref name="content"/>, scaled by <paramref name="scale"/>, to its place in the room on
    /// <paramref name="paper"/>; null where the margins leave no room.
    /// </summary>
    public LayoutMatrix? Place(LayoutRect content, LayoutSize paper, double scale)
    {
        if (Room(paper) is not { } room) return null;

        var width = content.Width * scale;
        var height = content.Height * scale;
        var x = Across == PdfMarginAcross.Centre ? room.X + ((room.Width - width) / 2) : room.X;
        var y = Down == PdfMarginDown.Centre ? room.Y + ((room.Height - height) / 2) : room.Y;

        return PdfImposition.Rounded(LayoutMatrix.Translation(-content.X, -content.Y) * LayoutMatrix.Scaling(scale, scale) * LayoutMatrix.Translation(x, y));
    }

    /// <summary>
    /// Where each page's content goes: each of <paramref name="pages"/> — its content's box and its paper, in points as the page is
    /// shown — given the transform that puts it in its room, or null where the margins leave it none. With <paramref name="sameScale"/>,
    /// every page is made as small as the one made smallest, so the text is one size throughout; otherwise each only as small as it
    /// must be.
    /// </summary>
    public IReadOnlyList<LayoutMatrix?> Placements(IReadOnlyList<(LayoutRect Content, LayoutSize Paper)> pages, bool sameScale)
    {
        var margins = this;
        var shrinks = pages.Select(page => margins.Shrink(page.Content, page.Paper)).ToList();
        var common = shrinks.OfType<double>().DefaultIfEmpty(1).Min();

        return [.. pages.Select((page, at) => shrinks[at] is { } own ? margins.Place(page.Content, page.Paper, sameScale ? common : own) : null)];
    }
}

/// <summary>
/// A booklet printed as spreads, unfolded into reading order. A saddle-stitched booklet of <c>n</c> pages is printed two to a side,
/// the sheets nested and folded: the first side holds the last page and the first, the second the second and the second-last, and so
/// on in to the centre spread, where the pages meet in order — a twelve-page booklet's six sides are 12|1, 2|11, 10|3, 4|9, 8|5, 6|7.
/// </summary>
public static class PdfBooklet
{
    /// <summary><paramref name="halves"/> — each side's first half then its second, side after side — in the order they are read.</summary>
    /// <exception cref="ArgumentException">The halves are not pairs.</exception>
    public static IReadOnlyList<T> Unfold<T>(IReadOnlyList<T> halves)
    {
        if (halves.Count % 2 != 0) throw new ArgumentException("A booklet's sides are each two halves.", nameof(halves));

        var pages = halves.Count;
        var read = new T[pages];
        for (var side = 0; side < pages / 2; side++)
        {
            var (first, second) = side % 2 == 0 ? (pages - side, side + 1) : (side + 1, pages - side);
            read[first - 1] = halves[2 * side];
            read[second - 1] = halves[(2 * side) + 1];
        }

        return read;
    }

    /// <summary>
    /// <paramref name="read"/> — a booklet's pages in reading order — folded into its sides, each side's first half then its second:
    /// <see cref="Unfold{T}"/> undone, padded to a multiple of four with blank halves — null — at the end, before the back cover.
    /// </summary>
    public static IReadOnlyList<T?> Fold<T>(IReadOnlyList<T> read) where T : class
    {
        var pages = (read.Count + 3) / 4 * 4;
        var halves = new T?[pages];
        for (var side = 0; side < pages / 2; side++)
        {
            var (first, second) = side % 2 == 0 ? (pages - side, side + 1) : (side + 1, pages - side);
            halves[2 * side] = first <= read.Count ? read[first - 1] : null;
            halves[(2 * side) + 1] = second <= read.Count ? read[second - 1] : null;
        }

        return halves;
    }

    /// <summary>
    /// <paramref name="sides"/> — a booklet's sheets' sides, each sheet's front then its back — put on the sides of the papers they
    /// print on as <paramref name="cut"/> says: each paper side's booklet sides, top to bottom, a paper's front then its back. Stacked,
    /// paper <c>j</c> carries booklet sheet <c>j</c> above and sheet <c>j</c> plus half the papers below; a last paper short of a sheet
    /// leaves its lower half blank — null.
    /// </summary>
    /// <exception cref="ArgumentException">The sides are not pairs.</exception>
    public static IReadOnlyList<IReadOnlyList<T?>> OnPapers<T>(IReadOnlyList<T> sides, PdfBookletCut cut) where T : class
    {
        if (sides.Count % 2 != 0) throw new ArgumentException("A booklet's sheets each have two sides.", nameof(sides));

        switch (cut)
        {
            case PdfBookletCut.Copies:
                return [.. sides.Select(static side => (IReadOnlyList<T?>)[side, side])];
            case PdfBookletCut.Stacked:
                var sheets = sides.Count / 2;
                var papers = (sheets + 1) / 2;
                var printed = new List<IReadOnlyList<T?>>(papers * 2);
                for (var paper = 0; paper < papers; paper++)
                {
                    var below = paper + papers;
                    for (var face = 0; face < 2; face++) printed.Add([sides[(2 * paper) + face], below < sheets ? sides[(2 * below) + face] : null]);
                }

                return printed;
            default:
                return [.. sides.Select(static side => (IReadOnlyList<T?>)[side])];
        }
    }
}

/// <summary>
/// Sheets printed on both sides and cut into leaves, put into reading order. Each sheet's front is followed by its back — the next
/// sheet — turned over its long edge, so the part of the back behind a part of the front lies mirrored left to right: a sheet cut two
/// by two whose front holds pages 1, 3, 5 and 7 holds 4, 2, 8 and 6 on its back. Each leaf is read front then back, the leaves in the
/// order they lie on the front.
/// </summary>
public static class PdfCutLeaves
{
    /// <summary>
    /// <paramref name="sheets"/> — each sheet's parts as they lie, and how many columns it is cut into; fronts and backs taking turns —
    /// in the order they are read. A last front with no back after it is read as it lies.
    /// </summary>
    public static IReadOnlyList<T> Order<T>(IReadOnlyList<(IReadOnlyList<T> Parts, int Columns)> sheets)
    {
        var read = new List<T>();
        for (var at = 0; at < sheets.Count; at += 2)
        {
            var (front, columns) = sheets[at];
            if (at + 1 >= sheets.Count)
            {
                read.AddRange(front);
                break;
            }

            var back = sheets[at + 1].Parts;
            for (var part = 0; part < front.Count; part++)
            {
                read.Add(front[part]);
                var behind = (part / columns * columns) + (columns - 1 - (part % columns));
                if (behind < back.Count) read.Add(back[behind]);
            }
        }

        return read;
    }
}
