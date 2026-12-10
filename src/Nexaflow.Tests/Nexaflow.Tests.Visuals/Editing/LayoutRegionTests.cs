using System.Linq;
using Avalonia;
using Avalonia.Media;
using Nexaflow.Markdown.Editing;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using SkiaSharp;

namespace Nexaflow.Tests.Visuals.Editing;

/// <summary>
/// Pieces that stand in a shape rather than a box (<see cref="LayoutBuilder.Occupies"/>): a press means the shape it
/// lands in, a press between shapes means the nearer one, a marquee takes what its shapes reach, and a selection is
/// washed as the shapes it holds.
///
/// <para>
/// The trees are two triangles filling the same square from opposite corners, with a gap along the diagonal — the worst
/// case for boxes, since both pieces have the very same box and every press anywhere in it lands in both.
/// </para>
/// </summary>
[TestClass]
[CoversNode("layout-regions")]
public class LayoutRegionTests
{
    //  offsets   upper 0..5, lower 6..11, the whole thing 0..11
    private static readonly TestPart UpperPart = new(0, 5);
    private static readonly TestPart LowerPart = new(6, 5);

    /// <summary>The upper-left triangle, short of the diagonal.</summary>
    private static readonly SKPath Upper = SKPath.ParseSvgPathData("M0,0 L90,0 L0,90 Z");

    /// <summary>The lower-right triangle, short of the diagonal from the other side.</summary>
    private static readonly SKPath Lower = SKPath.ParseSvgPathData("M100,10 L100,100 L10,100 Z");

    private static LayoutTree Wedges(bool shaped = true, TestPart? label = null)
    {
        var build = new LayoutBuilder(AvaloniaMedium.OnThisThread);
        build.Open("pie", new TestPart(0, 11));

        foreach (var (part, shape) in new[] { (UpperPart, Upper), (LowerPart, Lower) })
        {
            build.Open("wedge", part);
            var region = shape.Shape();
            build.Draw(new GeometryMark(region, null, null));
            if (shaped) build.Occupies(region);
            build.Close();
        }

        if (label is not null) build.Leaf(new LayoutRect(110, 0, 30, 10), label, "label");

        build.Close();
        return build.Seal();
    }

    [TestMethod]
    public void TwoPiecesWithOneBoxAreTheSameBoxToEachOther()
    {
        // What the rest of this is about: without a shape, their boxes cannot tell them apart.
        var wedges = Wedges(shaped: false).Root.Children.ToList();
        Assert.AreEqual(wedges[0].Bounds, new LayoutRect(0, 0, 90, 90));
        Assert.IsTrue(wedges[1].Bounds.Contains(new LayoutPoint(20, 20)), "the lower wedge's box reaches right into the upper wedge");
    }

    [TestMethod]
    public void APressMeansTheShapeItLandsIn()
    {
        var root = Wedges().Root;

        Assert.AreEqual(LowerPart.Start, root.PieceAt(new LayoutPoint(80, 80)).Sits().Start);
        Assert.AreEqual(UpperPart.Start, root.PieceAt(new LayoutPoint(20, 20)).Sits().Start);
        Assert.AreEqual(UpperPart.Start, root.PieceAt(new LayoutPoint(60, 25)).Sits().Start, "inside both boxes, and in the upper wedge");
    }

    [TestMethod]
    public void APressBetweenShapesMeansTheNearerShape()
    {
        var root = Wedges().Root;

        Assert.AreEqual(UpperPart.Start, root.PieceAt(new LayoutPoint(47, 47)).Sits().Start, "just past the upper wedge's edge");
        Assert.AreEqual(LowerPart.Start, root.PieceAt(new LayoutPoint(53, 53)).Sits().Start, "just short of the lower wedge's edge");
    }

    [TestMethod]
    public void AMarqueeTakesOnlyTheShapesItReaches()
    {
        var root = Wedges().Root;

        var taken = root.PiecesIn(new LayoutRect(75, 75, 10, 10));
        Assert.AreEqual(LowerPart.Start, taken.Single().Sits().Start);
    }

    [TestMethod]
    public void ASelectedShapeIsWashedAsItself()
    {
        var root = Wedges().Root;
        var wash = root.Wash([new EditRange(UpperPart.Start, UpperPart.Length)], pad: 2)!;

        Assert.IsTrue(wash.Contains(new LayoutPoint(20, 20)), "the wedge chosen is washed");
        Assert.IsTrue(wash.Contains(new LayoutPoint(45, 46)), "and the pad around its edge");
        Assert.IsFalse(wash.Contains(new LayoutPoint(80, 80)), "and its neighbour, which shares its box, is not");
        Assert.AreEqual(0, root.RangeRects(UpperPart.Start, UpperPart.Length).Count, "a shape is no rectangle's business");
    }

    [TestMethod]
    public void AShapeAndABoxChosenTogetherAreWashedTogether()
    {
        // A label written inside the upper wedge's stretch, drawn off to the side of the pie.
        var root = Wedges(label: new TestPart(1, 2)).Root;
        var wash = root.Wash([new EditRange(UpperPart.Start, UpperPart.Length)], pad: 2)!;

        Assert.IsTrue(wash.Contains(new LayoutPoint(20, 20)));
        Assert.IsTrue(wash.Contains(new LayoutPoint(125, 5)), "the label belonging to it");
        Assert.IsFalse(wash.Contains(new LayoutPoint(80, 80)));
    }

    [TestMethod]
    public void AShapeGoesWhereverItsTreeIsPutDown()
    {
        var build = new LayoutBuilder(AvaloniaMedium.OnThisThread);
        build.Open("page");
        build.Graft(Wedges(), new LayoutPoint(200, 40));
        build.Close();
        var root = build.Seal().Root;

        Assert.AreEqual(LowerPart.Start, root.PieceAt(new LayoutPoint(280, 120)).Sits().Start);
        Assert.AreEqual(UpperPart.Start, root.PieceAt(new LayoutPoint(220, 60)).Sits().Start);

        var wash = root.Wash([new EditRange(LowerPart.Start, LowerPart.Length)], pad: 0)!;
        Assert.IsTrue(wash.Contains(new LayoutPoint(280, 120)), "washed where it landed");
        Assert.IsFalse(wash.Contains(new LayoutPoint(80, 80)), "not where it was built");
    }

    [TestMethod]
    public void TheShapeAPieceStandsInIsAnsweredWhereItSitsOnThePage()
    {
        // What a wash is drawn over, and the reason it is not the box: the corner of the lower wedge's box is in the
        // upper wedge, so washing the box would paint over a piece the reader did not pick.
        var wedges = Wedges().Root.Children.ToList();

        Assert.IsNull(wedges[0].Parent.OnPage(), "a piece that stands in its box answers with no shape at all");

        foreach (var wedge in wedges)
        {
            var standing = wedge.OnPage();

            Assert.IsNotNull(standing, "a wedge stands in its own shape");
            Assert.IsTrue(standing.Contains(Middle(wedge.Region!.Bounds, wedge.Anchor)),
                          "answered where the piece sits, not in the shape's own frame");
            Assert.IsTrue(standing.Bounds.Width <= wedge.Bounds.Width + 1 && standing.Bounds.Height <= wedge.Bounds.Height + 1,
                          "and never wider than the box it was cut from");
        }

        Assert.IsFalse(wedges[1].OnPage()!.Contains(new LayoutPoint(20, 20)),
                       "the corner of the lower wedge's box is no part of the lower wedge");
    }

    /// <summary>The middle of a shape's own bounds, said where the piece carrying it sits.</summary>
    private static LayoutPoint Middle(LayoutRect bounds, LayoutVector anchor) =>
        new(bounds.X + (bounds.Width / 2) + anchor.X, bounds.Y + (bounds.Height / 2) + anchor.Y);
}
