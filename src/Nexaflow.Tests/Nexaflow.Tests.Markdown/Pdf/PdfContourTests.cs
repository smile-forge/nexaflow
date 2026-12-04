using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// How far an outline reaches once drawn: through a matrix that only scales and moves, its own extent taken there; through one
/// that turns, every point taken through it — never the turned corners of its extent, which reach further than it does.
/// </summary>
[TestClass]
[CoversNode("pdf-document-ast")]
public class PdfContourTests
{
    /// <summary>A right triangle along both axes from the origin, its legs one long.</summary>
    private static PdfContour Triangle()
    {
        var writer = new PdfContour.Writer();
        writer.MoveTo(0, 0);
        writer.LineTo(1, 0);
        writer.LineTo(0, 1);
        writer.Close();

        return writer.Take();
    }

    [TestMethod]
    public void ThroughAScaleAndAMove_AnOutlineReachesAsItsExtentDoesThere()
    {
        var bounds = Triangle().Bounds(LayoutMatrix.Scaling(10, -20) * LayoutMatrix.Translation(5, 100));

        Assert.AreEqual(new LayoutRect(5, 80, 10, 20), bounds, "flipped upright, as a page's text space is");
    }

    [TestMethod]
    public void ThroughATurn_AnOutlineReachesOnlyAsFarAsItsPointsDo()
    {
        var bounds = Triangle().Bounds(LayoutMatrix.Rotation(45));
        var half = Math.Sqrt(0.5);

        Assert.AreEqual(-half, bounds.X, 1e-9);
        Assert.AreEqual(half, bounds.Right, 1e-9);
        Assert.AreEqual(0, bounds.Y, 1e-9);
        Assert.AreEqual(half, bounds.Bottom, 1e-9, "the corner its extent has and it has not would reach to the square root of two");
    }
}
