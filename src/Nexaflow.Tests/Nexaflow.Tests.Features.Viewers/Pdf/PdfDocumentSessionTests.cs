using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Tests.Fixtures;
using UglyToad.PdfPig;

namespace Nexaflow.Tests.Features.Pdf;

/// <summary>
/// The document a tab edits: its text, each edit of it undone and redone; the whole-document view following it through the working
/// copy; the file the text holds back from, held against writers; and a save writing it, after which the document is the file written.
/// Every test works on its own copy of a sample whose pages say "first page", "second page" and "third page".
/// </summary>
[TestClass]
public class PdfDocumentSessionTests
{
    private const string Sample = "outline.pdf";

    private static readonly string[] AsSaved = ["first page", "second page", "third page"];

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-edit-history")]
    public async Task Edits_AreUndoneAndRedone_AndTheDocumentIsCleanOnceBackAsSaved()
    {
        using var session = await Opened();
        var dirty = new List<bool>();
        session.DirtyChanged += dirty.Add;

        await session.MoveAsync([2], 0);
        await session.DeleteAsync([1]);
        CollectionAssert.AreEqual(new[] { "third page", "second page" }, PdfSessions.Said(session));
        Assert.IsTrue(session.IsDirty);

        session.Undo();
        session.Undo();
        CollectionAssert.AreEqual(AsSaved, PdfSessions.Said(session));
        Assert.IsFalse(session.IsDirty);
        Assert.IsTrue(session.CanRedo);

        session.Redo();
        CollectionAssert.AreEqual(new[] { "third page", "first page", "second page" }, PdfSessions.Said(session));
        CollectionAssert.AreEqual(new[] { true, false, true }, dirty);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-document-assembly")]
    public async Task TheWholeDocument_IsReadAsEdited()
    {
        using var session = await Opened();

        await session.DeleteAsync([0]);
        var texts = await session.Document.ReadAsync(scope => scope.Document.GetPages().Select(page => page.Text).ToList(), CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "second page", "third page" }, texts);

        session.Undo();
        var count = await session.Document.ReadAsync(scope => scope.Document.NumberOfPages, CancellationToken.None);
        Assert.AreEqual(3, count, "back as saved, the file itself is read");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-edits")]
    public async Task WhileEdited_TheFileIsHeldAgainstWriters_AndLetGoOnceSaved()
    {
        var path = PdfSessions.Copy(Sample);
        using var session = await PdfSessions.OpenedAsync(path);

        await session.MoveAsync([0], 3);
        Assert.ThrowsExactly<IOException>(() => new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose());

        await session.SaveAsync(null, CancellationToken.None);
        new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose();
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-save")]
    public async Task Saving_WritesTheEdits_AndTheDocumentIsThatFileFromThen()
    {
        var path = PdfSessions.Copy(Sample);
        using var session = await PdfSessions.OpenedAsync(path);
        await session.MoveAsync([2], 0);
        var pages = PageObjects(session);

        await session.SaveAsync(null, CancellationToken.None);

        Assert.IsFalse(session.IsDirty);
        Assert.IsFalse(session.CanUndo, "the history starts again from the file saved");
        CollectionAssert.AreEqual(pages, PageObjects(session), "every page is the object it was, so what follows a page follows it across the save");
        CollectionAssert.AreEqual(new[] { "third page", "first page", "second page" }, PdfSessions.Said(session));
        using var saved = PdfDocument.Open(path);
        Assert.AreEqual("third page", saved.GetPage(1).Text);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-save")]
    public async Task SavingAs_LeavesTheFileAsItWas_AndMovesTheDocumentToTheNewOne()
    {
        var path = PdfSessions.Copy(Sample);
        var target = Path.Combine(TestTemp.CreateSubdirectory().FullName, "edited.pdf");
        using var session = await PdfSessions.OpenedAsync(path);
        string? moved = null;
        session.Moved += to => moved = to;
        await session.DeleteAsync([0]);

        await session.SaveAsync(target, CancellationToken.None);

        Assert.AreEqual(target, moved);
        Assert.AreEqual(target, session.Path);
        using (var original = PdfDocument.Open(path)) Assert.AreEqual(3, original.NumberOfPages);
        using (var written = PdfDocument.Open(target)) Assert.AreEqual(2, written.NumberOfPages);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-insert-image")]
    public async Task APicture_IsInsertedAsAPageTheSizeOfItsNeighbour()
    {
        using var session = await Opened();
        var picture = TestTemp.CreateFile(".png");
        File.WriteAllBytes(picture, Png());

        await session.InsertImagesAsync(1, [picture], CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "first page", string.Empty, "second page", "third page" }, PdfSessions.Said(session));
        Assert.AreEqual(session.PageSize(0), session.PageSize(1));
        Assert.AreEqual(1, (await session.PicturesAsync(session.Pages, 1, CancellationToken.None)).Count, "the page draws the picture");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-insert-pdf")]
    public async Task AnotherPdf_IsInsertedWhole_AndOneThatCannotBeReadIsRefused()
    {
        using var session = await Opened();

        await session.InsertPdfsAsync(3, [PdfSessions.Copy("text.pdf")], CancellationToken.None);
        Assert.AreEqual(4, session.PageCount);
        CollectionAssert.AreEqual(AsSaved, PdfSessions.Said(session).Take(3).ToArray(), "after the document's own pages");

        var refused = await Assert.ThrowsExactlyAsync<PdfEditRefusedException>(
            () => session.InsertPdfsAsync(0, [PdfSessions.Copy("corrupt.pdf")], CancellationToken.None));
        Assert.AreEqual(PdfEditRefusal.Unreadable, refused.Reason);
        Assert.AreEqual(4, session.PageCount, "a refused insert changes nothing");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-insert-image")]
    public async Task AFileThatIsNoPicture_IsRefused()
    {
        using var session = await Opened();
        var notAPicture = TestTemp.CreateFile(".jpg");
        File.WriteAllText(notAPicture, "not a picture");

        var refused = await Assert.ThrowsExactlyAsync<PdfEditRefusedException>(
            () => session.InsertImagesAsync(0, [notAPicture], CancellationToken.None));

        Assert.AreEqual(PdfEditRefusal.NotAPicture, refused.Reason);
        Assert.IsFalse(session.IsDirty);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("pdf-page-edits")]
    public async Task TheDraftsOfAnEdit_AreGoneOnceSavedOrClosed()
    {
        var session = await PdfSessions.OpenedAsync(PdfSessions.Copy(Sample));
        await session.DeleteAsync([0]);
        await session.Document.ReadAsync(scope => scope.Document.NumberOfPages, CancellationToken.None);
        var drafts = session.DraftsFolder;
        Assert.IsNotNull(drafts, "the edits are read from a working copy in the drafts");
        Assert.IsTrue(Directory.EnumerateFiles(drafts).Any());

        await session.SaveAsync(null, CancellationToken.None);
        Assert.IsFalse(Directory.Exists(drafts), "saved: the edits are in the file, the drafts gone");

        await session.DeleteAsync([0]);
        await session.Document.ReadAsync(scope => scope.Document.NumberOfPages, CancellationToken.None);
        drafts = session.DraftsFolder;
        Assert.IsNotNull(drafts);
        session.Dispose();
        Assert.IsFalse(Directory.Exists(drafts), "closed: the drafts go with the tab");
    }

    private static Task<PdfDocumentSession> Opened() => PdfSessions.OpenedAsync(PdfSessions.Copy(Sample));

    /// <summary>The object each page is, in order.</summary>
    private static List<long?> PageObjects(PdfDocumentSession session) =>
        [.. Enumerable.Range(0, session.PageCount).Select(session.Pages.PageObject)];

    private static byte[] Png()
    {
        var pixels = new byte[30 * 20 * 4];
        Array.Fill(pixels, (byte)180);
        var picture = BitmapSource.Create(30, 20, 96, 96, PixelFormats.Bgra32, null, pixels, 30 * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
