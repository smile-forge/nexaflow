using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// One row of a table as laid: where it stands among the table's own children (-1 for one held by something inside the table), the row as the reading
/// it was laid from had it and the table holding it there, its cells, how tall it is, and the row drawn — each part it names found again in the row as
/// it now reads only when it is put down (<see cref="MountIn"/>).
/// </summary>
internal sealed record DocxRowLaid(int At, ContentPart Part, ContentPart LaidIn, IReadOnlyList<DocxBlockLaying.LaidCell> Cells, double Height, DocxRowDrawing Drawing)
{
    /// <summary>The row drawn where a page's whole pixels start.</summary>
    public LayoutTree Tree => this.Drawing.Tree;

    /// <summary><paramref name="drawn"/>, the row as drawn, put down in <paramref name="table"/> — the table as it now reads — its parts found again there when asked after.</summary>
    public LayoutMount MountIn(ContentPart table, LayoutTree drawn) =>
        ReferenceEquals(this.LaidIn, table) ? new LayoutMount(drawn)
        : this.At >= 0 ? new LayoutMount(drawn, this.Part, table.ChildAt(this.At))
        : new LayoutMount(drawn, this.LaidIn, table);
}

/// <summary>
/// A row settled but for where on a page it falls: its cells and how tall each stands, and where the table's columns run. It is drawn for each place it
/// is put down, since which pixels its words and its rules stand on turns on what fraction of one it falls at — and each drawing is kept, so a row put
/// down where it was is the very tree it was.
/// </summary>
internal sealed class DocxRowDrawing(ContentPart row, IReadOnlyList<DocxBlockLaying.LaidCell> cells, double height, double[] tall, double[] begins, double x0)
{
    /// <summary>How many places a row is kept drawn for: more than a page poured twice asks of any but a heading row.</summary>
    private const int Most = 8;

    private readonly Dictionary<LayoutPoint, LayoutTree> _drawn = [];
    private LayoutTree? _tree;

    /// <summary>The row, in the reading it was laid from.</summary>
    public ContentPart Row => row;

    /// <summary>Its cells, but for those merged into one above.</summary>
    public IReadOnlyList<DocxBlockLaying.LaidCell> Cells => cells;

    /// <summary>How tall it is.</summary>
    public double Height => height;

    /// <summary>How tall the cell at <paramref name="at"/> stands, over every row it reaches.</summary>
    public double Tall(int at) => tall[at];

    /// <summary>The row drawn where a page's whole pixels start.</summary>
    public LayoutTree Tree => _tree ?? throw new InvalidOperationException("A row is drawn as it is laid.");

    /// <summary>Where the edge of the table's columns before column <paramref name="column"/> runs, across the room the table stands in.</summary>
    public double Edge(int column, bool rightToLeft)
    {
        var along = begins[Math.Min(column, begins.Length - 1)];
        return x0 + (rightToLeft ? begins[^1] - along : along);
    }

    /// <summary>
    /// The row drawn where it is put down at <paramref name="at"/> on its page, as <paramref name="draw"/> draws it at the fraction of a pixel that is — or as it
    /// was drawn there before.
    /// </summary>
    public LayoutTree At(LayoutPoint at, Func<DocxRowDrawing, LayoutPoint, LayoutTree> draw)
    {
        var fraction = new LayoutPoint(Fraction(at.X), Fraction(at.Y));
        if (_drawn.TryGetValue(fraction, out var known)) return known;

        if (_drawn.Count >= Most) _drawn.Clear();
        var drawn = _drawn[fraction] = draw(this, fraction);
        _tree ??= drawn;
        return drawn;
    }

    /// <summary>How far past a whole pixel <paramref name="length"/> is — rounded far below what shows, so the same place worked out another way is the same.</summary>
    private static double Fraction(double length) => Math.Round(length - Math.Floor(length), 4);
}
