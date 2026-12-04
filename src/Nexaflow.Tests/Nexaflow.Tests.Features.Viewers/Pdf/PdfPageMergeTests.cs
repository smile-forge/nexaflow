using System.IO;
using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Features.Pdf.Reading;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Pdf;

/// <summary>
/// Pages as sheets, each one edit of the document's text: pages put several to a sheet, a booklet folded from its pages in reading
/// order, a page set on paper of another size, content moved into the room margins leave — and parts of a page that lie on a sheet as
/// they lie on the page joined back into it. The sample is a four-page booklet on two landscape sheets, 792 by 612 points — 4|1 and 2|3.
/// </summary>
[TestClass]
public class PdfPageMergeTests
{
    private const string Sample = "two-up.pdf";

    private static readonly string[] Read = ["page one", "page two", "page three", "page four"];

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-merge")]
    public async Task ABookletUnfolded_FoldsBack_IntoTheSheetsItWasPrintedOn()
    {
        using var session = await Opened();
        var sheets = Sheets(session);
        await session.SplitAsync([0, 1], 2, PdfSplitDirection.Auto, PdfSplitOrder.FoldedBooklet);
        CollectionAssert.AreEqual(Read, PdfSessions.Said(session));

        await session.MergeAsync([0, 1, 2, 3], 2, PdfSplitDirection.Auto, booklet: true, PdfMergePaper.None);

        CollectionAssert.AreEqual(new[] { "page four page one", "page two page three" }, PdfSessions.Said(session));
        CollectionAssert.AreEqual(sheets, Sheets(session), "each side is its sheet again, drawing what it drew, nothing imposed");

        session.Undo();
        CollectionAssert.AreEqual(Read, PdfSessions.Said(session), "one edit");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-merge")]
    public async Task PagesMerged_AreCentredInCellsOfTheLargest_ALastShortOfPagesLeavingCellsEmpty()
    {
        using var session = await Opened();
        await session.SplitAsync([0, 1], 2, PdfSplitDirection.Auto, PdfSplitOrder.AsTheyLie);

        await session.MergeAsync([1, 2, 3], 2, PdfSplitDirection.Across, booklet: false, PdfMergePaper.None);

        CollectionAssert.AreEqual(new[] { "page four", "page one page two", "page three" }, PdfSessions.Said(session), "page one beside page two, then page three alone");
        PdfSessions.AssertSize(792, 612, session.PageSize(1));
        PdfSessions.AssertSize(792, 612, session.PageSize(2), "the last sheet keeps its empty cell");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-merge")]
    public async Task PagesMerged_OntoTheirOwnPaper_AreScaledDownToShareIt()
    {
        using var session = await Opened();
        await session.SplitAsync([0, 1], 2, PdfSplitDirection.Auto, PdfSplitOrder.AsTheyLie);

        await session.MergeAsync([1, 2], 2, PdfSplitDirection.Auto, booklet: false, PdfMergePaper.ThePagesOwn);

        PdfSessions.AssertSize(612, 396, session.PageSize(1), "two upright halves, side by side, on one half turned");
        CollectionAssert.AreEqual(new[] { "page four", "page one page two", "page three" }, PdfSessions.Said(session));
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-merge")]
    public async Task ABookletCutAcross_PutsTwoOfItsSheetsOnEachPaper_OfThePagesOwnSize_AsOneEdit()
    {
        using var session = await Opened();
        await session.SplitAsync([0, 1], 2, PdfSplitDirection.Auto, PdfSplitOrder.FoldedBooklet);
        var page = session.PageSize(0);

        await session.MergeAsync([0, 1, 2, 3], 2, PdfSplitDirection.Auto, booklet: true, PdfMergePaper.ThePagesOwn, PdfBookletCut.Copies);

        CollectionAssert.AreEqual(new[] { "page four page one page four page one", "page two page three page two page three" }, PdfSessions.Said(session),
            "each side of the one booklet sheet twice, one above the other");
        PdfSessions.AssertSize(page.Width, page.Height, session.PageSize(0), "on a paper the size of one page");

        session.Undo();
        await session.MergeAsync([0, 1, 2, 3], 2, PdfSplitDirection.Auto, booklet: true, PdfMergePaper.ThePagesOwn, PdfBookletCut.Stacked);
        CollectionAssert.AreEqual(new[] { "page four page one", "page two page three" }, PdfSessions.Said(session),
            "one booklet sheet: the top half of one paper, its lower half blank");
        PdfSessions.AssertSize(page.Width, page.Height, session.PageSize(0));

        session.Undo();
        CollectionAssert.AreEqual(Read, PdfSessions.Said(session), "one edit");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-size")]
    public async Task APage_IsSetOnPaperOfAnotherSize_AsOneEdit()
    {
        using var session = await Opened();
        var before = PdfSessions.Said(session);

        await session.ResizeAsync([0, 1], new PdfPageSizing(PdfPaper.A5.Size, PdfOrientation.Auto, PdfContentFit.Scale));

        PdfSessions.AssertSize(PdfPaper.A5.Size.Height, PdfPaper.A5.Size.Width, session.PageSize(0));
        CollectionAssert.AreEqual(before, PdfSessions.Said(session), "nothing on the pages lost");
        session.Undo();
        PdfSessions.AssertSize(792, 612, session.PageSize(0));
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-margins")]
    public async Task APageGivenMargins_HasItsContentMovedIntoTheRoom_OnItsOwnPaper_AsOneEdit()
    {
        using var session = await Opened();
        var paper = session.PageSize(0);
        var (given, other) = (PdfSessions.Written(session.Pages, 0), PdfSessions.Written(session.Pages, 1));
        var margins = new PdfMargins(72, 72, 72, 72, PdfMarginAcross.Centre, PdfMarginDown.Top);

        await session.SetMarginsAsync(new Dictionary<int, LayoutRect> { [0] = new(30, 40, 300, 200) }, margins, sameScale: true);

        Assert.IsTrue(session.CanUndo);
        PdfSessions.AssertSize(paper.Width, paper.Height, session.PageSize(0), "the paper keeps its size");
        Assert.AreNotEqual(given, PdfSessions.Written(session.Pages, 0), "the page's content was moved");
        Assert.AreEqual(other, PdfSessions.Written(session.Pages, 1), "a page given no margins was not");

        session.Undo();
        Assert.AreEqual(given, PdfSessions.Written(session.Pages, 0), "one undo puts the page back");
        Assert.IsFalse(session.CanUndo);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-document-assembly")]
    public async Task SheetsSaved_ShowTheirPages_AndTheirTextIsOnlyWhatTheyShow()
    {
        var path = PdfSessions.Copy(Sample);
        using (var session = await PdfSessions.OpenedAsync(path))
        {
            // Page two before page one, side by side: each half is its sheet through a crop box, so the rest of each sheet lies under
            // the other half — drawn over, and its text no part of the page.
            await session.SplitAsync([0, 1], 2, PdfSplitDirection.Auto, PdfSplitOrder.AsTheyLie);
            await session.MoveAsync([2], 1);
            await session.MergeAsync([1, 2], 2, PdfSplitDirection.Across, booklet: false, PdfMergePaper.None);
            await session.ResizeAsync([0], new PdfPageSizing(PdfPaper.A5.Size, PdfOrientation.Auto, PdfContentFit.Scale));
            await session.SaveAsync(null, CancellationToken.None);
        }

        using (var scope = PdfDocumentScope.TryOpen(File.OpenRead(path), CancellationToken.None))
        {
            Assert.IsNotNull(scope);
            Assert.AreEqual(3, scope.Document.NumberOfPages);
            Assert.AreEqual(PdfPaper.A5.Size.Width, scope.Document.GetPage(1).Width, 0.01, "page four, an upright half, on upright A5");
            Assert.AreEqual(PdfPaper.A5.Size.Height, scope.Document.GetPage(1).Height, 0.01);
            Assert.AreEqual(792, scope.Document.GetPage(2).Width, 0.01);
            Assert.AreEqual("pagetwopageone", Letters(scope.Document.GetPage(2).Text), "what the assistant reads is what the sheet shows");
            Assert.AreEqual("pagethree", Letters(scope.Document.GetPage(3).Text), "and of a part, only the part");
        }

        using var reopened = await PdfSessions.OpenedAsync(path);
        CollectionAssert.AreEqual(new[] { "page four", "page two page one", "page three" }, PdfSessions.Said(reopened));
    }

    private static Task<PdfDocumentSession> Opened() => PdfSessions.OpenedAsync(PdfSessions.Copy(Sample));

    /// <summary>What each page draws and through what crop box, as the text writes them.</summary>
    private static List<(string?, string?)> Sheets(PdfDocumentSession session)
    {
        var pages = session.Pages;
        return [.. Enumerable.Range(0, pages.Count).Select(index => (PdfSessions.Entry(pages, index, "Contents"), PdfSessions.Entry(pages, index, "CropBox")))];
    }

    private static string Letters(string text) => string.Concat(text.Where(char.IsLetter));
}
