using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// What a page edit is worked out from before the text is written: the parts a page is cut into and the lines between them, the order
/// leaves cut from sheets printed double-sided are read in, a booklet folded onto its sheets and unfolded from them, a page set on
/// paper, and content moved into the room margins leave.
/// </summary>
[TestClass]
public class PdfSheetChoicesTests
{
    private static readonly LayoutSize A4 = PdfPaper.A4.Size;

    [TestMethod]
    [CoversNode("pdf-page-split")]
    public void APage_IsCutIntoEqualParts_ReadLeftToRightThenDown_AlongACutEachWay()
    {
        CollectionAssert.AreEqual(
            new[] { new LayoutRect(0, 0, 0.25, 1), new LayoutRect(0.25, 0, 0.25, 1), new LayoutRect(0.5, 0, 0.25, 1), new LayoutRect(0.75, 0, 0.25, 1) },
            PdfSplitLayout.Strip(4, across: true).Parts().ToArray());
        CollectionAssert.AreEqual(new[] { new LayoutRect(0, 0, 1, 0.5), new LayoutRect(0, 0.5, 1, 0.5) }, PdfSplitLayout.Strip(2, across: false).Parts().ToArray());
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => PdfSplitLayout.Strip(1, across: true).Parts());

        var grid = PdfSplitLayout.Square(4)!.Value;
        CollectionAssert.AreEqual(
            new[] { new LayoutRect(0, 0, 0.5, 0.5), new LayoutRect(0.5, 0, 0.5, 0.5), new LayoutRect(0, 0.5, 0.5, 0.5), new LayoutRect(0.5, 0.5, 0.5, 0.5) },
            grid.Parts().ToArray());
        CollectionAssert.AreEquivalent(new[] { (0.5, true), (0.5, false) }, grid.Cuts().ToArray());
        Assert.IsNull(PdfSplitLayout.Square(3), "three parts make no grid");
    }

    [TestMethod]
    [CoversNode("pdf-page-split")]
    public void ABooklet_IsUnfoldedFromItsSpreads_IntoReadingOrder()
    {
        int[] spreads = [12, 1, 2, 11, 10, 3, 4, 9, 8, 5, 6, 7];

        CollectionAssert.AreEqual(Enumerable.Range(1, 12).ToArray(), PdfBooklet.Unfold(spreads).ToArray());
        Assert.ThrowsExactly<ArgumentException>(() => PdfBooklet.Unfold([1, 2, 3]));
    }

    [TestMethod]
    [CoversNode("pdf-page-split")]
    public void LeavesCutFromSheetsPrintedDoubleSided_AreReadFrontThenBack_TheBackMirrored()
    {
        // A notice printed four to a sheet: the front holds 1, 3, 5, 7; turned over its long edge, the back 4, 2, 8, 6.
        (IReadOnlyList<int>, int)[] fourUp = [([1, 3, 5, 7], 2), ([4, 2, 8, 6], 2), ([9, 11, 13, 15], 2), ([12, 10, 16, 14], 2)];
        CollectionAssert.AreEqual(Enumerable.Range(1, 16).ToArray(), PdfCutLeaves.Order(fourUp).ToArray());

        (IReadOnlyList<int>, int)[] twoUp = [([1, 3], 2), ([4, 2], 2), ([5, 7], 2)];
        CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5, 7 }, PdfCutLeaves.Order(twoUp).ToArray(), "a last front with no back is read as it lies");
    }

    [TestMethod]
    [CoversNode("pdf-page-merge")]
    public void ABooklet_IsFoldedFromItsPagesInReadingOrder_OntoWholeSheets()
    {
        var pages = Enumerable.Range(1, 12).Select(number => number.ToString()).ToList();
        CollectionAssert.AreEqual(new[] { "12", "1", "2", "11", "10", "3", "4", "9", "8", "5", "6", "7" }, PdfBooklet.Fold(pages).ToArray());
        CollectionAssert.AreEqual(pages, PdfBooklet.Unfold(PdfBooklet.Fold(pages)).ToArray());

        var six = PdfBooklet.Fold(pages.Take(6).ToList());
        CollectionAssert.AreEqual(new[] { null, "1", "2", null, "6", "3", "4", "5" }, six.ToArray(), "padded to two sheets, blank at the back");
    }

    [TestMethod]
    [CoversNode("pdf-page-merge")]
    public void ABookletsSheets_CutTwoToAPaper_AreStackedIntoOneBooklet_OrPrintedTwice()
    {
        // Sixteen pages: four booklet sheets, sides s0 s1 (the first sheet's front and back) to s6 s7.
        var sides = Enumerable.Range(0, 8).Select(side => $"s{side}").ToList();
        static string Faces(IReadOnlyList<IReadOnlyList<string?>> papers) => string.Join(" ", papers.Select(face => string.Join("/", face.Select(half => half ?? "-"))));

        Assert.AreEqual("s0 s1 s2 s3 s4 s5 s6 s7", Faces(PdfBooklet.OnPapers(sides, PdfBookletCut.Uncut)));
        Assert.AreEqual("s0/s4 s1/s5 s2/s6 s3/s7", Faces(PdfBooklet.OnPapers(sides, PdfBookletCut.Stacked)),
            "two papers: the top halves are the first two sheets, the bottom halves the last two, each back behind its front");
        Assert.AreEqual("s0/s0 s1/s1 s2/s2 s3/s3 s4/s4 s5/s5 s6/s6 s7/s7", Faces(PdfBooklet.OnPapers(sides, PdfBookletCut.Copies)));
        Assert.AreEqual("s0/s4 s1/s5 s2/- s3/-", Faces(PdfBooklet.OnPapers(sides.Take(6).ToList(), PdfBookletCut.Stacked)),
            "three sheets: the last paper's lower half is blank");
    }

    [TestMethod]
    [CoversNode("pdf-page-size")]
    public void APageSetOnPaper_IsScaledToFitAndCentred_TheWayUpItFitsLarger()
    {
        var a3Landscape = new LayoutSize(PdfPaper.A3.Size.Height, PdfPaper.A3.Size.Width);

        var (place, paper) = new PdfPageSizing(A4, PdfOrientation.Auto, PdfContentFit.Scale).SetOnPaper(a3Landscape);
        Assert.AreEqual(A4.Height, paper.Width, 0.01, "a landscape page goes on landscape paper");
        var placed = LayoutRect.Transform(new LayoutRect(a3Landscape), place);
        Assert.AreEqual(paper.Height, placed.Height, 0.01, "scaled down till it fits — by about the square root of two");
        Assert.IsTrue(placed.Width <= paper.Width + 0.01);
        Assert.AreEqual((paper.Width - placed.Width) / 2, placed.X, 0.01, "and centred");

        var (kept, portrait) = new PdfPageSizing(A4, PdfOrientation.Portrait, PdfContentFit.Keep).SetOnPaper(new LayoutSize(100, 100));
        Assert.AreEqual(A4, portrait);
        var centred = LayoutRect.Transform(new LayoutRect(0, 0, 100, 100), kept);
        Assert.AreEqual((portrait.Width - 100) / 2, centred.X, 1e-3, "kept its size, centred");
        Assert.AreEqual((portrait.Height - 100) / 2, centred.Y, 1e-3);
        Assert.AreEqual(100, centred.Width, 1e-3);
    }

    [TestMethod]
    [CoversNode("pdf-page-margins")]
    public void ContentThatFits_IsMovedIntoItsRoom_CentredAcross_AgainstTheTop_KeepingItsSize()
    {
        var margins = new PdfMargins(50, 60, 50, 60, PdfMarginAcross.Centre, PdfMarginDown.Top);
        var content = new LayoutRect(10, 300, 200, 100);

        var placed = LayoutRect.Transform(content, margins.Place(content, A4, margins.Shrink(content, A4)!.Value)!.Value);

        Assert.AreEqual(200, placed.Width, 0.01, "content that fits keeps its size");
        Assert.AreEqual((A4.Width - 200) / 2, placed.X, 0.01, "centred across");
        Assert.AreEqual(60, placed.Y, 0.01, "against the top margin");
    }

    [TestMethod]
    [CoversNode("pdf-page-margins")]
    public void ContentTooLargeForItsRoom_IsMadeSmallerInProportion_AgainstTheLeft_CentredDown()
    {
        var margins = new PdfMargins(72, 72, 72, 72, PdfMarginAcross.Left, PdfMarginDown.Centre);
        var content = new LayoutRect(0, 0, A4.Width, A4.Height / 2);

        var scale = margins.Shrink(content, A4)!.Value;
        var placed = LayoutRect.Transform(content, margins.Place(content, A4, scale)!.Value);

        Assert.AreEqual((A4.Width - 144) / A4.Width, scale, 1e-6, "as small as the room's width needs");
        Assert.AreEqual(72, placed.X, 0.01, "against the left margin");
        Assert.AreEqual(A4.Width - 144, placed.Width, 0.01);
        Assert.AreEqual(content.Height * scale, placed.Height, 0.01, "kept in proportion");
        Assert.AreEqual(72 + ((A4.Height - 144 - placed.Height) / 2), placed.Y, 0.01, "centred down");
    }

    [TestMethod]
    [CoversNode("pdf-page-margins")]
    public void WithOneScale_EveryPageIsMadeAsSmallAsTheSmallest_OtherwiseEachOnlyAsSmallAsItMust()
    {
        var margins = new PdfMargins(72, 72, 72, 72, PdfMarginAcross.Centre, PdfMarginDown.Top);
        var wide = new LayoutRect(0, 0, A4.Width, 100);
        var narrow = new LayoutRect(100, 100, 200, 100);
        (LayoutRect, LayoutSize)[] pages = [(wide, A4), (narrow, A4)];

        var same = margins.Placements(pages, sameScale: true);
        var own = margins.Placements(pages, sameScale: false);

        Assert.AreEqual(LayoutRect.Transform(wide, same[0]!.Value).Width / wide.Width, LayoutRect.Transform(narrow, same[1]!.Value).Width / narrow.Width, 1e-6,
            "the text is one size on every page");
        Assert.AreEqual(200, LayoutRect.Transform(narrow, own[1]!.Value).Width, 0.01, "a page that fits keeps its size");
    }

    [TestMethod]
    [CoversNode("pdf-page-margins")]
    public void MarginsThatLeaveNoRoom_PlaceNothing()
    {
        var margins = new PdfMargins(A4.Width / 2, 10, A4.Width / 2, 10, PdfMarginAcross.Centre, PdfMarginDown.Top);

        Assert.IsNull(margins.Room(A4));
        Assert.IsNull(margins.Placements([(new LayoutRect(0, 0, 10, 10), A4)], sameScale: true)[0]);
    }
}
