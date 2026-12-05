using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nexaflow.Features.Pdf.Rendering;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Pdf;

/// <summary>
/// What a picture of a page says about its artwork: where its content lies — whatever is not the paper's colour — and whether a line
/// the page would be cut along crosses it. The marks a sheet is cut by, hairlines reaching in from its edges, are not artwork.
/// </summary>
[TestClass]
public class PdfInkTests
{
    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-margins")]
    public void APagesContent_IsWhatIsNotThePapersColour_ABackgroundFilledWithThatColourNotCounted()
    {
        // A cream page, as a generated document fills its background, with a block of dark text on it.
        var ink = PdfInk.Of(Page(100, 200, Color.FromRgb(250, 244, 226), Colors.Black, new Int32Rect(20, 30, 40, 60)));

        var extent = ink.Extent()!.Value;

        Assert.AreEqual(0.20, extent.X, 1e-9);
        Assert.AreEqual(0.15, extent.Y, 1e-9);
        Assert.AreEqual(0.40, extent.Width, 1e-9);
        Assert.AreEqual(0.30, extent.Height, 1e-9);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-margins")]
    public void APageWithNothingOnIt_HasNoContent()
    {
        Assert.IsNull(PdfInk.Of(Page(50, 80, Colors.White, Colors.Black)).Extent());
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-margins")]
    public void TheMarksAPageWasCutBy_AtItsEdges_AreNotItsContent_WhileArtworkToTheEdgeIs()
    {
        // A page cut from a sheet keeps the ends of the marks it was cut by: hairlines running in from its edges.
        var cut = PdfInk.Of(Page(200, 400, Colors.White, Colors.Black,
            new Int32Rect(40, 60, 120, 200), new Int32Rect(199, 0, 1, 20), new Int32Rect(0, 399, 25, 1)));
        var bleeding = PdfInk.Of(Page(200, 400, Colors.White, Colors.Black, new Int32Rect(40, 60, 120, 200), new Int32Rect(0, 0, 200, 40)));

        var content = cut.Extent()!.Value;
        Assert.AreEqual(0.20, content.X, 1e-9, "the marks are left out");
        Assert.AreEqual(0.15, content.Y, 1e-9);
        Assert.AreEqual(0.60, content.Width, 1e-9);
        Assert.AreEqual(0.50, content.Height, 1e-9);
        Assert.AreEqual(0, bleeding.Extent()!.Value.Y, 1e-9, "a band of artwork to the edge is content");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-split")]
    public void ACut_CrossesArtwork_WhereItsLineMeetsAnotherColourThanItsOwn()
    {
        var cream = Color.FromRgb(245, 230, 200);
        var dark = Color.FromRgb(30, 30, 30);
        var clear = PdfInk.Of(Page(100, 60, cream, dark, Block(10, 40, 10, 50), Block(60, 90, 10, 50)));
        var crossed = PdfInk.Of(Page(100, 60, cream, dark, Block(10, 40, 10, 50), Block(45, 90, 10, 50)));

        Assert.IsFalse(clear.Crosses(new PdfPageCut(0.5, Vertical: true)), "a gutter of the sheet's own colour, whatever that is");
        Assert.IsTrue(crossed.Crosses(new PdfPageCut(0.5, Vertical: true)));
        Assert.IsFalse(crossed.Crosses(new PdfPageCut(0.9, Vertical: false)), "below the artwork");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-split")]
    public void TheMarksASheetIsCutBy_AtTheEndsOfTheLine_AreNotArtworkCrossingIt()
    {
        var dark = Color.FromRgb(30, 30, 30);
        // Hairlines on the cut line, reaching in from the top and bottom edges as crop marks do; the pages either side clear of it.
        var marked = PdfInk.Of(Page(200, 400, Colors.White, dark, Block(99, 101, 0, 12), Block(99, 101, 388, 400), Block(10, 90, 30, 370), Block(110, 190, 30, 370)));
        var crossed = PdfInk.Of(Page(200, 400, Colors.White, dark, Block(99, 101, 0, 12), Block(99, 101, 388, 400), Block(10, 150, 150, 250)));
        var bleeding = PdfInk.Of(Page(200, 400, Colors.White, dark, Block(60, 140, 0, 60)));

        Assert.IsFalse(marked.Crosses(new PdfPageCut(0.5, Vertical: true)), "the marks to cut by are not artwork");
        Assert.IsTrue(crossed.Crosses(new PdfPageCut(0.5, Vertical: true)), "artwork across the middle still is");
        Assert.IsTrue(bleeding.Crosses(new PdfPageCut(0.5, Vertical: true)), "and a picture running in from the edge past where a mark would reach");
    }

    /// <summary>A block given as its columns and rows, ends excluded.</summary>
    private static Int32Rect Block(int left, int right, int top, int bottom) => new(left, top, right - left, bottom - top);

    /// <summary>A picture of a page <paramref name="paper"/> coloured, with each of <paramref name="blocks"/> filled <paramref name="ink"/>.</summary>
    private static BitmapSource Page(int width, int height, Color paper, Color ink, params Int32Rect[] blocks)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var inked = blocks.Any(block => x >= block.X && x < block.X + block.Width && y >= block.Y && y < block.Y + block.Height);
            var colour = inked ? ink : paper;
            var at = (y * width + x) * 4;
            (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (colour.B, colour.G, colour.R, 255);
        }

        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        picture.Freeze();
        return picture;
    }
}
