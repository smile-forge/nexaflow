using System.Linq;
using System.Windows;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;

namespace Nexaflow.Tests.Visuals.Editing;

/// <summary>
/// Coverage for <see cref="ContentSelection"/> — what a drag from one piece to another means.
///
/// <para>
/// The behaviour a grid is owed was reported plainly: drag down and it should select down, across and it
/// should select across, and corner to corner it should take the block between. That is how a sheet
/// behaves and it is what a matrix looks like, so it is what a matrix should do. None of it is a question
/// about pixels, so none of it is asked with pixels: hand-built trees, no typesetter, no window.
/// </para>
/// </summary>
[TestClass]
[CoversNode("latex-selection")]
public class ContentSelectionTests
{
    /// <summary>
    /// A 3x3 grid: rows of cells, each cell wrapping its content the way a typesetter does — and each cell
    /// told which run it reads along and which stack it lines up in.
    ///
    /// <para>
    /// Declared rather than recognised, which is the whole change. A grid used to be a shape found in the
    /// geometry — rows clustered by vertical overlap, and a grid was a stack of rows that happened to hold
    /// the same number of things. That only ever worked for a matrix, because a matrix is the one thing
    /// whose rows are all the same length.
    /// </para>
    /// <para>
    /// The runs are declared after the tree is sealed, which is when a real one learns them too: which
    /// piece stands for a cell is a question about what was drawn.
    /// </para>
    /// </summary>
    private static LayoutPiece Matrix()
    {
        var build = new LayoutBuilder(WpfMedium.OnThisThread);
        var cells = new int[3, 3];

        build.At(new LayoutRect(0, 0, 70, 60), new TestPart(0, 9), "grid");

        for (var r = 0; r < 3; r++)
        {
            build.At(new LayoutRect(0, r * 20, 70, 13), new TestPart(r * 3, 3), "row");

            for (var c = 0; c < 3; c++)
            {
                cells[r, c] = build.At(new LayoutRect(c * 25, r * 20, 10, 13), new TestPart((r * 3) + c, 1),
                                       "cell");

                build.Leaf(new LayoutRect(c * 25, r * 20, 10, 13), new TestPart((r * 3) + c, 1), "char");
                build.Close();
            }

            build.Close();
        }

        build.Close();

        var tree = build.Seal();

        for (var r = 0; r < 3; r++)
            tree.Runs([tree.At(cells[r, 0]), tree.At(cells[r, 1]), tree.At(cells[r, 2])], vertical: false);

        for (var c = 0; c < 3; c++)
            tree.Runs([tree.At(cells[0, c]), tree.At(cells[1, c]), tree.At(cells[2, c])], vertical: true);

        return tree.Root;
    }

    /// <summary><c>\frac{x^2}{2}+y</c> — rows without columns, which is not a grid.</summary>
    private static LayoutPiece Fraction()
    {
        var build = new LayoutBuilder(WpfMedium.OnThisThread);

        build.At(new LayoutRect(0, 0, 100, 44), new TestPart(0, 15), "row");

        build.At(new LayoutRect(0, 0, 26, 44), new TestPart(0, 13), "fraction");

        build.At(new LayoutRect(2, 0, 20, 17), new TestPart(6, 3), "script");
        build.Leaf(new LayoutRect(2, 8, 11, 9), new TestPart(6, 1), "char");
        build.Leaf(new LayoutRect(14, 0, 7, 9), new TestPart(8, 1), "char");
        build.Close();

        build.Leaf(new LayoutRect(2, 20, 22, 2), null, "rule");
        build.Leaf(new LayoutRect(7, 30, 10, 13), new TestPart(11, 1), "char");
        build.Close();

        build.Leaf(new LayoutRect(28, 18, 16, 13), new TestPart(13, 1), "char");
        build.Leaf(new LayoutRect(46, 18, 11, 13), new TestPart(14, 1), "char");
        build.Close();

        return build.Seal().Root;
    }

    private static LayoutPiece Cell(LayoutPiece grid, int offset) =>
        grid.Leaves().Single(n => n.Sits().Start == offset);

    // ── A grid selects like a sheet ─────────────────────────────────────────

    [TestMethod]
    public void DraggingDownAColumnSelectsTheColumn()
    {
        var grid = Matrix();

        var selection = ContentSelection.Between(grid, Cell(grid, 1), Cell(grid, 7));

        CollectionAssert.AreEqual(new[] { (1, 1), (4, 1), (7, 1) }, selection.Ranges.ToArray(),
            "a column is three cells and three ranges — it is nowhere near contiguous in the source");
    }

    [TestMethod]
    public void DraggingAcrossARowSelectsTheRow()
    {
        var grid = Matrix();

        var selection = ContentSelection.Between(grid, Cell(grid, 3), Cell(grid, 5));

        Assert.AreEqual(1, selection.Ranges.Count, "a row is contiguous, so it is one range");
        Assert.AreEqual((3, 3), selection.Ranges[0]);
    }

    [TestMethod]
    public void DraggingCornerToCornerSelectsTheBlockBetween()
    {
        // The middle four cells: rows 0-1, columns 1-2. Two runs, because each row's pair is contiguous
        // and the rows are not.
        var grid = Matrix();

        var selection = ContentSelection.Between(grid, Cell(grid, 1), Cell(grid, 5));

        CollectionAssert.AreEqual(new[] { (1, 2), (4, 2) }, selection.Ranges.ToArray());
    }

    [TestMethod]
    public void ABlockIsTheSameWhicheverCornerYouStartFrom()
    {
        var grid = Matrix();

        var forwards = ContentSelection.Between(grid, Cell(grid, 1), Cell(grid, 5));
        var backwards = ContentSelection.Between(grid, Cell(grid, 5), Cell(grid, 1));

        CollectionAssert.AreEqual(forwards.Ranges.ToArray(), backwards.Ranges.ToArray());
    }

    [TestMethod]
    public void SelectingOneCellSelectsThatCell()
    {
        var grid = Matrix();

        var selection = ContentSelection.Between(grid, Cell(grid, 4), Cell(grid, 4));

        Assert.AreEqual(1, selection.Ranges.Count);
        Assert.AreEqual((4, 1), selection.Ranges[0]);
    }

    // ── Everything else selects like a line of text ─────────────────────────

    [TestMethod]
    public void ARunOfTermsSelectsFromOneToTheOther()
    {
        var root = Fraction();

        var selection = ContentSelection.Between(root, Cell(root, 13), Cell(root, 14));

        Assert.AreEqual(1, selection.Ranges.Count);
        Assert.AreEqual((13, 2), selection.Ranges[0]);
    }

    [TestMethod]
    public void SelectingNothingIsNotASelection()
    {
        Assert.IsTrue(ContentSelection.Between(Fraction(), default, default).IsEmpty);
        Assert.IsTrue(ContentSelection.None.IsEmpty);
    }

    // ── The grid itself ─────────────────────────────────────────────────────

    [TestMethod]
    public void ACellKnowsWhatItReadsAlongAndWhatItStacksWith()
    {
        // The two runs are the whole of what makes a sheet a sheet, and they are facts the builder wrote
        // down rather than a shape anybody found. Asked of a cell, because that is where selection asks:
        // it climbs from what was pointed at to the first thing on a run.
        var grid = Matrix();
        var middle = Cell(grid, 4).Ancestors().First(piece => piece.RunOn(vertical: false) >= 0);

        CollectionAssert.AreEqual(
            new[] { 3, 4, 5 },
            middle.Sharing(vertical: false).Select(c => c.Sits().Start).ToArray(),
            "along its row, left to right");

        CollectionAssert.AreEqual(
            new[] { 1, 4, 7 },
            middle.Sharing(vertical: true).Select(c => c.Sits().Start).ToArray(),
            "down its column, top to bottom");
    }

    [TestMethod]
    public void SomethingThatDeclaredNoRunsSelectsAsARunOfTerms()
    {
        // Rows of different widths used to be refused as a grid, because block selection would have had to
        // invent an answer for the cells that are not there. Nothing refuses anything now: a builder that
        // declared no runs gets the behaviour everything had before any of this — the stretch from one
        // piece to the other, grown out to whole constructs.
        var build = new LayoutBuilder(WpfMedium.OnThisThread);

        build.At(new LayoutRect(0, 0, 70, 40), new TestPart(0, 5), "rows");

        build.At(new LayoutRect(0, 0, 70, 13), new TestPart(0, 3), "row");
        for (var c = 0; c < 3; c++)
            build.Leaf(new LayoutRect(c * 25, 0, 10, 13), new TestPart(c, 1), "char");
        build.Close();

        build.At(new LayoutRect(0, 20, 70, 13), new TestPart(3, 2), "row");
        for (var c = 0; c < 2; c++)
            build.Leaf(new LayoutRect(c * 25, 20, 10, 13), new TestPart(3 + c, 1), "char");
        build.Close();

        build.Close();
        var root = build.Seal().Root;

        var selection = ContentSelection.Between(root, Cell(root, 1), Cell(root, 3));

        Assert.AreEqual(1, selection.Ranges.Count, "one stretch, not a block of cells that are not there");
        Assert.AreEqual((1, 3), selection.Ranges[0]);
    }
}
