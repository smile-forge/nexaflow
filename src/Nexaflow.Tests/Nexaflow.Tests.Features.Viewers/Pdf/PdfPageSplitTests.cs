using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Tests.Fixtures;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;

namespace Nexaflow.Tests.Features.Pdf;

/// <summary>
/// Pages printed several to a sheet, split into pages of their own as one edit of the document's text: each part the sheet through a
/// crop box of its own, drawing what the sheet drew, put in the order the parts are read. The sample is a four-page booklet on two
/// landscape sheets, 792 by 612 points — 4|1 and 2|3.
/// </summary>
[TestClass]
[CoversNode("pdf-page-split")]
public class PdfPageSplitTests
{
    private const string Sample = "two-up.pdf";

    private static readonly string[] Read = ["page one", "page two", "page three", "page four"];

    [TestMethod]
    [TestCategory("Unit")]
    public async Task EachPage_IsSplitInItsOwnPlace_TheWayItIsLonger_AsOneEdit()
    {
        using var session = await Opened();

        await session.SplitAsync([0, 1], 2, PdfSplitDirection.Auto, PdfSplitOrder.AsTheyLie);

        CollectionAssert.AreEqual(new[] { "page four", "page one", "page two", "page three" }, PdfSessions.Said(session));
        PdfSessions.AssertSize(396, 612, session.PageSize(0));

        session.Undo();
        Assert.AreEqual(2, session.PageCount);
        Assert.IsFalse(session.IsDirty);
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task APage_IsSplitTheWayAsked_AndAPartSplitAgain()
    {
        using var session = await Opened();

        await session.SplitAsync([0], 3, PdfSplitDirection.Down, PdfSplitOrder.AsTheyLie);
        Assert.AreEqual(4, session.PageCount);
        PdfSessions.AssertSize(792, 204, session.PageSize(0));

        await session.SplitAsync([1], 2, PdfSplitDirection.Auto, PdfSplitOrder.AsTheyLie);
        PdfSessions.AssertSize(396, 204, session.PageSize(1), "a part wider than it is tall is cut side by side");
        PdfSessions.AssertSize(792, 204, session.PageSize(3), "the parts after it are where they were");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task SheetsPrintedDoubleSided_AreCutTwoByTwo_AndPutInReadingOrder_AsOneEdit()
    {
        using var session = await Opened();
        var (front, back) = (PdfSessions.Entry(session.Pages, 0, "Contents"), PdfSessions.Entry(session.Pages, 1, "Contents"));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => session.SplitAsync([0], 3, PdfSplitDirection.Grid, PdfSplitOrder.AsTheyLie),
            "three parts make no grid");
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => session.SplitAsync([0, 1], 4, PdfSplitDirection.Grid, PdfSplitOrder.FoldedBooklet),
            "a booklet unfolds from halves only");

        await session.SplitAsync([0, 1], 4, PdfSplitDirection.Grid, PdfSplitOrder.DoubleSidedCut);

        // Each leaf's front, then the part of the back behind it — mirrored left to right, as the sheet turned over its long edge lies.
        var (topLeft, topRight) = ("[0 306 396 612]", "[396 306 792 612]");
        var (bottomLeft, bottomRight) = ("[0 0 396 306]", "[396 0 792 306]");
        var pages = session.Pages;
        var read = Enumerable.Range(0, pages.Count).Select(index => (PdfSessions.Entry(pages, index, "Contents"), PdfSessions.Entry(pages, index, "CropBox"))).ToList();
        CollectionAssert.AreEqual(new[]
        {
            (front, topLeft), (back, topRight), (front, topRight), (back, topLeft),
            (front, bottomLeft), (back, bottomRight), (front, bottomRight), (back, bottomLeft),
        }, read);
        PdfSessions.AssertSize(396, 306, session.PageSize(0));

        session.Undo();
        Assert.AreEqual(2, session.PageCount, "one edit");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public async Task ABooklet_IsUnfoldedIntoReadingOrder_AndOnlyFromHalves()
    {
        using var session = await Opened();

        await Assert.ThrowsExactlyAsync<ArgumentException>(() => session.SplitAsync([0, 1], 3, PdfSplitDirection.Auto, PdfSplitOrder.FoldedBooklet));
        await session.SplitAsync([0, 1], 2, PdfSplitDirection.Auto, PdfSplitOrder.FoldedBooklet);

        CollectionAssert.AreEqual(Read, PdfSessions.Said(session));
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-document-assembly")]
    public async Task ASplitPage_IsSaved_AsPagesCroppedToTheirParts()
    {
        var path = PdfSessions.Copy(Sample);
        using (var session = await PdfSessions.OpenedAsync(path))
        {
            await session.SplitAsync([0, 1], 2, PdfSplitDirection.Auto, PdfSplitOrder.FoldedBooklet);
            await session.SaveAsync(null, CancellationToken.None);
        }

        using (var saved = PdfDocument.Open(path))
        {
            Assert.AreEqual(4, saved.NumberOfPages);
            Assert.AreEqual(new PdfRectangle(396, 0, 792, 612), saved.GetPage(1).CropBox.Bounds);
            Assert.AreEqual(new PdfRectangle(0, 0, 396, 612), saved.GetPage(4).CropBox.Bounds);
        }

        using var reopened = await PdfSessions.OpenedAsync(path);
        CollectionAssert.AreEqual(Read, PdfSessions.Said(reopened));
    }

    private static Task<PdfDocumentSession> Opened() => PdfSessions.OpenedAsync(PdfSessions.Copy(Sample));
}
