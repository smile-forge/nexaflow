using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// What a piece of a sheet draws: a page's drawing — its contents and the resources they name — or a form drawing the same, read in
/// its own user space (y up). Two pieces draw the same thing where their contents and resources are written alike, whatever page or
/// form they were read from, so pieces of one page cut apart and put back are known to be the one page.
/// </summary>
/// <param name="Contents">Its contents as the page writes them — <c>7 0 R</c>, an array of them — or the form, as a reference.</param>
/// <param name="Resources">Its resources as written.</param>
/// <param name="Media">Everything it can draw, in its user space: the page's media box, the form's bounding box.</param>
internal sealed record PdfImposedDrawing(string Contents, string Resources, LayoutRect Media)
{
    /// <summary>The page it was read from — whose other entries a page written of it takes — or null for a form.</summary>
    public long? Page { get; init; }

    /// <summary>The form it is, where it is one; null for a page's drawing not yet made one.</summary>
    public long? Form { get; init; }

    /// <summary>The page's transparency group as written, which a form made of it takes too.</summary>
    public string? Group { get; init; }

    public bool Equals(PdfImposedDrawing? other) => other is not null && Contents == other.Contents && Resources == other.Resources;

    public override int GetHashCode() => HashCode.Combine(Contents, Resources);
}

/// <summary>
/// Where a piece lay on a page of the document before the edit: that page, counted from nought, the area of it the piece is, as the
/// page is shown (points from its top left, y down), and how that page as shown is carried onto the sheet — what moves its annotations
/// and the destinations into it with it.
/// </summary>
internal readonly record struct PdfImposedOrigin(int Page, LayoutRect Area, LayoutMatrix ToSheet);

/// <summary>
/// Part of a drawing put on a sheet: the drawing, the part of it shown — a box in its user space — and how its user space is carried
/// onto the sheet as shown (points from the sheet's top left, y down), by a move, a scale and quarter turns; and where on the pages
/// before the edit it lay.
/// </summary>
internal sealed record PdfImposedPiece(PdfImposedDrawing Drawing, LayoutRect Clip, LayoutMatrix ToSheet, IReadOnlyList<PdfImposedOrigin> Origins)
{
    /// <summary>Where the piece lies on its sheet.</summary>
    public LayoutRect Bounds => LayoutRect.Transform(Clip, ToSheet);

    /// <summary>The piece carried further by <paramref name="then"/>, its origins with it.</summary>
    public PdfImposedPiece Then(LayoutMatrix then) => this with
    {
        ToSheet = PdfImposition.Rounded(ToSheet * then),
        Origins = [.. Origins.Select(origin => origin with { ToSheet = PdfImposition.Rounded(origin.ToSheet * then) })],
    };
}

/// <summary>
/// A sheet of pieces — what a page of the edited document shows: a page as it is, a part of one, pages merged several to a sheet, a
/// page set on paper of another size. Every sheet is made in its one form: what runs off it is cut away, and pieces of one drawing
/// lying on the sheet as they lie on the drawing are joined back into one, so a page split and merged back is the page it was.
/// </summary>
internal sealed class PdfImposition
{
    /// <summary>Less of a piece than this, in points across or down, is no piece.</summary>
    private const double Sliver = 0.01;

    /// <summary>Places this close, in points, are the same place.</summary>
    private const double Near = 0.01;

    private PdfImposition(LayoutSize size, IReadOnlyList<PdfImposedPiece> pieces)
    {
        Size = size;
        Pieces = pieces;
    }

    /// <summary>The sheet's size, in points, as it is shown.</summary>
    public LayoutSize Size { get; }

    /// <summary>What the sheet shows, in the order it is read.</summary>
    public IReadOnlyList<PdfImposedPiece> Pieces { get; }

    /// <summary>A sheet <paramref name="size"/> large of <paramref name="pieces"/>, in its one form.</summary>
    public static PdfImposition Of(LayoutSize size, IEnumerable<PdfImposedPiece> pieces)
    {
        size = Rounded(size);
        var sheet = new LayoutRect(size);
        var kept = pieces.Select(piece => Within(piece, sheet)).OfType<PdfImposedPiece>().ToList();

        while (JoinOnce(kept)) { }

        return new PdfImposition(size, kept);
    }

    /// <summary>
    /// <paramref name="sheets"/> side by side <paramref name="across"/>, or one above another, each centred in a cell
    /// <paramref name="cell"/> large; a null leaves its cell empty.
    /// </summary>
    public static PdfImposition Merged(IReadOnlyList<PdfImposition?> sheets, bool across, LayoutSize cell)
    {
        var pieces = new List<PdfImposedPiece>();
        for (var at = 0; at < sheets.Count; at++)
        {
            if (sheets[at] is not { } sheet) continue;

            var x = (across ? at * cell.Width : 0) + ((cell.Width - sheet.Size.Width) / 2);
            var y = (across ? 0 : at * cell.Height) + ((cell.Height - sheet.Size.Height) / 2);
            pieces.AddRange(sheet.Pieces.Select(piece => piece.Then(LayoutMatrix.Translation(x, y))));
        }

        var size = across ? new LayoutSize(cell.Width * sheets.Count, cell.Height) : new LayoutSize(cell.Width, cell.Height * sheets.Count);
        return Of(size, pieces);
    }

    /// <summary>Everything on the sheet carried by <paramref name="transform"/> onto a sheet <paramref name="size"/> large.</summary>
    public PdfImposition Transformed(LayoutMatrix transform, LayoutSize size) => Of(size, Pieces.Select(piece => piece.Then(transform)));

    /// <summary>The sheet cut as <paramref name="layout"/> says, read left to right, top to bottom — each part a sheet, or null where nothing lies.</summary>
    public IReadOnlyList<PdfImposition?> Split(PdfSplitLayout layout) =>
        [.. layout.Parts().Select(part => Cropped(new LayoutRect(part.X * Size.Width, part.Y * Size.Height, part.Width * Size.Width, part.Height * Size.Height)))];

    /// <summary>
    /// The part of the sheet within <paramref name="area"/> — in points on the sheet as shown — as a sheet of its own, that part at its top
    /// left and what lies outside it gone; null where nothing on the sheet lies within it.
    /// </summary>
    public PdfImposition? Cropped(LayoutRect area)
    {
        var toArea = LayoutMatrix.Translation(-area.X, -area.Y);
        var pieces = Pieces.Select(piece => Within(piece, area)).OfType<PdfImposedPiece>().Select(piece => piece.Then(toArea)).ToList();

        return pieces.Count > 0 ? Of(area.Size, pieces) : null;
    }

    /// <summary>Whether this sheet shows what <paramref name="other"/> does: as large, the same parts of the same drawings, placed alike.</summary>
    public bool Shows(PdfImposition other) =>
        Math.Abs(Size.Width - other.Size.Width) <= Near && Math.Abs(Size.Height - other.Size.Height) <= Near && Pieces.Count == other.Pieces.Count
        && Pieces.Zip(other.Pieces).All(static pair => pair.First.Drawing.Equals(pair.Second.Drawing) && Close(pair.First.ToSheet, pair.Second.ToSheet)
                                                       && Rounded(pair.First.Clip) == Rounded(pair.Second.Clip));

    /// <summary>
    /// The page this sheet is where it is one drawing's part shown as a page shows it — upright or turned by quarter turns, filling the
    /// sheet: its crop box and how far it is turned; null for any other sheet.
    /// </summary>
    public (PdfImposedPiece Piece, int Rotate)? Plain()
    {
        if (Pieces.Count != 1) return null;

        var piece = Pieces[0];
        for (var turns = 0; turns < 4; turns++)
        {
            var shown = turns % 2 == 1 ? new LayoutSize(piece.Clip.Height, piece.Clip.Width) : piece.Clip.Size;
            if (Close(Shown(piece.Clip, turns), piece.ToSheet) && Math.Abs(shown.Width - Size.Width) <= Near && Math.Abs(shown.Height - Size.Height) <= Near)
                return (piece, turns * 90);
        }

        return null;
    }

    /// <summary>
    /// From a page's user space to the page as shown — its crop box <paramref name="crop"/>'s corner at the origin, y down — turned
    /// clockwise by <paramref name="turns"/> quarters (14.11.2).
    /// </summary>
    public static LayoutMatrix Shown(LayoutRect crop, int turns)
    {
        var flat = new LayoutMatrix(1, 0, 0, -1, -crop.X, crop.Bottom);
        var (width, height) = (crop.Width, crop.Height);

        return Rounded(flat * ((((turns % 4) + 4) % 4) switch
        {
            1 => new LayoutMatrix(0, 1, -1, 0, height, 0),
            2 => new LayoutMatrix(-1, 0, 0, -1, width, height),
            3 => new LayoutMatrix(0, -1, 1, 0, 0, width),
            _ => LayoutMatrix.Identity,
        }));
    }

    /// <summary><paramref name="matrix"/> rounded to a millionth, so places reached by different edits are equal.</summary>
    public static LayoutMatrix Rounded(LayoutMatrix matrix) =>
        new(Round(matrix.M11), Round(matrix.M12), Round(matrix.M21), Round(matrix.M22), Round(matrix.OffsetX), Round(matrix.OffsetY));

    /// <summary><paramref name="size"/> rounded to a millionth of a point.</summary>
    public static LayoutSize Rounded(LayoutSize size) => new(Round(size.Width), Round(size.Height));

    /// <summary><paramref name="rect"/> rounded to a millionth of a point.</summary>
    public static LayoutRect Rounded(LayoutRect rect) => new(Round(rect.X), Round(rect.Y), Round(rect.Width), Round(rect.Height));

    /// <summary>Whether two transforms place alike, to <see cref="Near"/>.</summary>
    public static bool Close(LayoutMatrix a, LayoutMatrix b) =>
        Math.Abs(a.M11 - b.M11) <= 1e-6 && Math.Abs(a.M12 - b.M12) <= 1e-6 && Math.Abs(a.M21 - b.M21) <= 1e-6 && Math.Abs(a.M22 - b.M22) <= 1e-6
        && Math.Abs(a.OffsetX - b.OffsetX) <= Near && Math.Abs(a.OffsetY - b.OffsetY) <= Near;

    // Adding nothing turns a negative zero into zero, which hashes as zero does.
    private static double Round(double value) => Math.Round(value, 6) + 0.0;

    /// <summary>What of <paramref name="piece"/> lies in <paramref name="area"/> of the sheet, where it lay — null where nothing does, or a sliver.</summary>
    private static PdfImposedPiece? Within(PdfImposedPiece piece, LayoutRect area)
    {
        var bounds = piece.Bounds;
        var common = LayoutRect.Intersect(bounds, area);
        if (common.IsEmpty || common.Width < Sliver || common.Height < Sliver) return null;
        if (Math.Abs(common.Left - bounds.Left) <= Near && Math.Abs(common.Top - bounds.Top) <= Near
            && Math.Abs(common.Right - bounds.Right) <= Near && Math.Abs(common.Bottom - bounds.Bottom) <= Near)
        {
            return piece with { Clip = Rounded(piece.Clip) };
        }

        var fromSheet = piece.ToSheet.Inverted();
        return piece with
        {
            Clip = Rounded(LayoutRect.Transform(common, fromSheet)),
            Origins = [.. piece.Origins.Select(origin => origin with { Area = Rounded(LayoutRect.Intersect(origin.Area, LayoutRect.Transform(common, origin.ToSheet.Inverted()))) })
                                       .Where(origin => !origin.Area.IsEmpty)],
        };
    }

    /// <summary>
    /// Joins the first two pieces of one drawing that lie on the sheet as they lie on the drawing, their parts meeting along a whole
    /// edge; false when no two do.
    /// </summary>
    private static bool JoinOnce(List<PdfImposedPiece> pieces)
    {
        for (var first = 0; first < pieces.Count; first++)
        {
            for (var second = first + 1; second < pieces.Count; second++)
            {
                var (a, b) = (pieces[first], pieces[second]);
                if (!a.Drawing.Equals(b.Drawing) || !Close(a.ToSheet, b.ToSheet) || Adjoining(a.Clip, b.Clip) is not { } union) continue;

                pieces[first] = a with { Clip = union, Origins = [.. a.Origins, .. b.Origins] };
                pieces.RemoveAt(second);
                return true;
            }
        }

        return false;
    }

    /// <summary>The one box <paramref name="a"/> and <paramref name="b"/> make where they meet along a whole edge; null otherwise.</summary>
    private static LayoutRect? Adjoining(LayoutRect a, LayoutRect b)
    {
        var side = Same(a.Top, b.Top) && Same(a.Height, b.Height) && (Same(a.Right, b.Left) || Same(b.Right, a.Left));
        var stacked = Same(a.Left, b.Left) && Same(a.Width, b.Width) && (Same(a.Bottom, b.Top) || Same(b.Bottom, a.Top));

        return side || stacked ? Rounded(LayoutRect.Union(a, b)) : null;

        static bool Same(double x, double y) => Math.Abs(x - y) <= 1e-6;
    }
}

/// <summary>
/// How a page is cut into parts: <paramref name="Columns"/> side by side and <paramref name="Rows"/> one above another, the parts read
/// left to right, top to bottom.
/// </summary>
public readonly record struct PdfSplitLayout(int Columns, int Rows)
{
    /// <summary>How many parts it makes.</summary>
    public int Count => Columns * Rows;

    /// <summary><paramref name="count"/> parts in a row: side by side when cut <paramref name="across"/>, otherwise one above another.</summary>
    public static PdfSplitLayout Strip(int count, bool across) => across ? new(count, 1) : new(1, count);

    /// <summary><paramref name="count"/> parts as a grid as many down as across — four, two by two; null where there is none.</summary>
    public static PdfSplitLayout? Square(int count)
    {
        var side = (int)Math.Round(Math.Sqrt(count));
        return side > 1 && side * side == count ? new PdfSplitLayout(side, side) : null;
    }

    /// <summary>Each part, as fractions of the page as shown from its top left, read left to right, top to bottom.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It makes fewer than two parts.</exception>
    public IReadOnlyList<LayoutRect> Parts()
    {
        if (Columns < 1 || Rows < 1 || Count < 2) throw new ArgumentOutOfRangeException(nameof(Count), Count, "A page is split into two parts or more.");

        var columns = Columns;
        var across = 1.0 / Columns;
        var down = 1.0 / Rows;
        return [.. Enumerable.Range(0, Count).Select(at => new LayoutRect(at % columns * across, at / columns * down, across, down))];
    }

    /// <summary>The lines the page is cut along, as fractions of it: down between columns (<c>Vertical</c>), across between rows.</summary>
    public IReadOnlyList<(double At, bool Vertical)> Cuts()
    {
        var (columns, rows) = (Columns, Rows);
        return [.. Enumerable.Range(1, columns - 1).Select(at => ((double)at / columns, true)).Concat(Enumerable.Range(1, rows - 1).Select(at => ((double)at / rows, false)))];
    }
}
