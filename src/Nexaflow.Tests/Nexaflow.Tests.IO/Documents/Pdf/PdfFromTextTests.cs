using System.Text;
using Nexaflow.IO.Documents.Pdf;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Tests.Fixtures;
using UglyToad.PdfPig;
using System.Globalization;
using System.Text.RegularExpressions;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Tests.IO.Documents.Pdf;

/// <summary>
/// A PDF's text written back out as a file: every object as the text says it, the pages in the order their stretches stand, what was
/// held handed back as the document packed it — so a document read and written again says what it said, and a page moved in its
/// text is moved in the file.
/// </summary>
[TestClass]
[CoversNode("pdf-document-ast")]
[CoversNode("pdf-document-assembly")]
public class PdfFromTextTests
{
    [TestMethod]
    public void ADocumentReadAndWrittenAgain_SaysWhatItSaid()
    {
        using var document = Opened("text.pdf");
        using var again = Again(document, PdfAsText.Read(document, default).Text);

        Assert.AreEqual(document.NumberOfPages, again.NumberOfPages);
        for (var page = 1; page <= document.NumberOfPages; page++)
            Assert.AreEqual(Words(document, page), Words(again, page), $"page {page} says what it said");
    }

    [TestMethod]
    public void APictureHeldBack_IsHandedBackAsTheDocumentPackedIt()
    {
        using var document = Opened("image-only.pdf");
        using var again = Again(document, PdfAsText.Read(document, default).Text);

        var before = document.GetPage(1).GetImages().Select(static image => image.RawMemory.ToArray()).ToList();
        var after = again.GetPage(1).GetImages().Select(static image => image.RawMemory.ToArray()).ToList();

        Assert.IsTrue(before.Count > 0, "the sample has a picture");
        Assert.AreEqual(before.Count, after.Count);
        for (var at = 0; at < before.Count; at++) CollectionAssert.AreEqual(before[at], after[at], "its bytes, as packed");
    }

    [TestMethod]
    public void APageMovedInTheText_IsMovedInTheFile()
    {
        const string shared = "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"
                              + "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n";
        var text = shared + Page(1, 20, "second") + Page(2, 10, "first");

        using var document = Opened("text.pdf");
        using var written = Again(document, text);

        Assert.AreEqual(2, written.NumberOfPages);
        Assert.AreEqual("second", Words(written, 1));
        Assert.AreEqual("first", Words(written, 2));
    }

    // ── Documents ───────────────────────────────────────────────────────────

    [TestMethod]
    public void PagesEditedInTheText_AreTheFilesPages_ItsOutlineGoingOnlyToPagesItHas()
    {
        using var document = Opened("outline.pdf");
        var count = document.NumberOfPages;
        Assert.IsTrue(count >= 3, "the sample has pages to move and take out");

        var text = ContentDocument.Of(PdfAsText.Read(document, default).Text);
        var taken = text.Apply(PdfPageEdits.Deleted(text, [0])!);
        var moved = taken.Apply(PdfPageEdits.Moved(taken, [count - 2], 0)!);

        using var written = Again(document, moved.ToString());

        Assert.AreEqual(count - 1, written.NumberOfPages);
        Assert.AreEqual(Words(document, count), Words(written, 1), "the last page was put first");
        for (var page = 2; page < count; page++)
            Assert.AreEqual(Words(document, page), Words(written, page), $"page {page} of the document is page {page} still");

        Assert.IsTrue(written.TryGetBookmarks(out var bookmarks), "the outline is carried");
        foreach (var item in bookmarks.GetNodes().OfType<UglyToad.PdfPig.Outline.DocumentBookmarkNode>())
            Assert.IsTrue(item.PageNumber >= 1 && item.PageNumber <= written.NumberOfPages, $"'{item.Title}' goes to a page the file has");
    }

    [TestMethod]
    public void PagesMergedAndSplitInTheText_AreTheFilesPages()
    {
        using var document = Opened("outline.pdf");
        var count = document.NumberOfPages;
        var (first, second) = (document.GetPage(1), document.GetPage(2));

        var text = ContentDocument.Of(PdfAsText.Read(document, default).Text);
        var merged = text.Apply(PdfPageEdits.Merged(text, [0, 1], 2, PdfSplitDirection.Across, booklet: false, PdfMergePaper.None)!);
        var split = merged.Apply(PdfPageEdits.Split(merged, [0], 2, PdfSplitDirection.Across, PdfSplitOrder.AsTheyLie)!);

        using var sheet = Again(document, merged.ToString());
        Assert.AreEqual(count - 1, sheet.NumberOfPages);
        Assert.AreEqual(2 * Math.Max(first.Width, second.Width), sheet.GetPage(1).Width, 0.01, "two pages side by side");
        var placed = Words(sheet, 1).Split(' ');
        foreach (var word in Words(document, 1).Split(' ').Concat(Words(document, 2).Split(' ')))
            CollectionAssert.Contains(placed, word, "the sheet shows both pages' words");

        using var again = Again(document, split.ToString());
        Assert.AreEqual(count, again.NumberOfPages, "split back, each page is a page of its own again");
        for (var page = 1; page <= count; page++)
            Assert.AreEqual(Words(document, page), Words(again, page), $"page {page} says what it said");
    }

    [TestMethod]
    public void PagesOfAnotherFileInsertedInTheText_AreTheFilesPages_ItsPicturesHandedBackAsItPackedThem()
    {
        using var document = Opened("text.pdf");
        var text = ContentDocument.Of(PdfAsText.Read(document, default).Text);

        string guest;
        List<byte[]> pictures;
        using (var other = Opened("image-only.pdf"))
        {
            guest = PdfAsText.Read(other, PdfHeldStreams.Of(document), default).Text;
            pictures = [.. other.GetPage(1).GetImages().Select(static image => image.RawMemory.ToArray())];
        }

        var inserted = text.Apply(PdfPageEdits.Inserted(text, 1, [guest])!);
        using var written = Again(document, inserted.ToString());

        Assert.AreEqual(document.NumberOfPages + 1, written.NumberOfPages);
        Assert.AreEqual(Words(document, 1), Words(written, 1));
        for (var page = 2; page <= document.NumberOfPages; page++)
            Assert.AreEqual(Words(document, page), Words(written, page + 1), $"page {page} stands one on");

        var placed = written.GetPage(2).GetImages().Select(static image => image.RawMemory.ToArray()).ToList();
        Assert.IsTrue(pictures.Count > 0, "the sample has a picture");
        Assert.AreEqual(pictures.Count, placed.Count);
        for (var at = 0; at < pictures.Count; at++) CollectionAssert.AreEqual(pictures[at], placed[at], "its bytes, as the other file packed them, once it is closed");
    }

    [TestMethod]
    public void APictureMadeAPageInTheText_IsTheFilesPage_ItsSamplesAndOpacityAsGiven()
    {
        using var document = Opened("text.pdf");
        var text = ContentDocument.Of(PdfAsText.Read(document, default).Text);

        byte[] colour = [255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255];
        byte[] alpha = [255, 128, 255, 0];
        var picture = PdfHeldImages.Samples(PdfHeldStreams.Of(document), 2, 2, 3, colour, alpha);
        var made = text.Apply(PdfPageEdits.PicturesInserted(text, 0, [new PdfPicturePage(picture, new LayoutSize(200, 100))])!);
        using var written = Again(document, made.ToString());

        Assert.AreEqual(document.NumberOfPages + 1, written.NumberOfPages);
        Assert.AreEqual(Words(document, 1), Words(written, 2), "the first page stands after the picture");

        var image = written.GetPage(1).GetImages().Single();
        Assert.AreEqual(2, image.WidthInSamples);
        Assert.IsTrue(image.TryGetBytesAsMemory(out var samples), "its samples unpack");
        CollectionAssert.AreEqual(colour, samples.ToArray());
        Assert.IsTrue(image.ImageDictionary.Data.ContainsKey("SMask"), "drawn through its opacity");
    }

    [TestMethod]
    public void AnImageReplacedInTheText_IsThePictureInTheFile()
    {
        using var document = Opened("image-only.pdf");
        var said = PdfAsText.Read(document, default).Text;
        var image = long.Parse(Regex.Match(said, @"(\d+) 0 obj\n<<[^\n]*/Subtype /Image").Groups[1].Value, CultureInfo.InvariantCulture);

        byte[] grey = [0, 64, 128, 255, 32, 96];
        var text = ContentDocument.Of(said);
        var replaced = text.Apply(PdfPageEdits.ImageReplaced(text, image, PdfHeldImages.Samples(PdfHeldStreams.Of(document), 3, 2, 1, grey, []))!);
        using var written = Again(document, replaced.ToString());

        var drawn = written.GetPage(1).GetImages().Single();
        Assert.AreEqual(3, drawn.WidthInSamples);
        Assert.AreEqual(2, drawn.HeightInSamples);
        Assert.IsTrue(drawn.TryGetBytesAsMemory(out var samples), "its samples unpack");
        CollectionAssert.AreEqual(grey, samples.ToArray());
    }

    /// <summary>Page <paramref name="number"/> saying <paramref name="says"/>: its dictionary numbered <paramref name="object"/>, its content the next.</summary>
    private static string Page(int number, int @object, string says)
    {
        var content = $"BT /F1 12 Tf 20 100 Td ({says}) Tj ET";
        return $"%%Page {number}\n{@object} 0 obj\n<< /Type /Page /MediaBox [0 0 200 200] /Resources << /Font << /F1 5 0 R >> >> /Contents {@object + 1} 0 R >>\nendobj\n"
               + $"{@object + 1} 0 obj\n<< >>\nstream\n{content}\nendstream\nendobj\n";
    }

    private static PdfDocument Opened(string sample)
    {
        var document = PdfOpening.TryOpen(File.OpenRead(TestSampleData.Path("pdf", sample)), default);
        Assert.IsNotNull(document, $"{sample} should open");
        return document;
    }

    /// <summary><paramref name="text"/> written out as a file, its held streams <paramref name="from"/>'s, and opened.</summary>
    private static PdfDocument Again(PdfDocument from, string text)
    {
        var file = new MemoryStream();
        PdfFromText.Write(text, PdfHeldStreams.Of(from), file, default);
        file.Position = 0;

        var opened = PdfOpening.TryOpen(file, default);
        Assert.IsNotNull(opened, "the file written opens:\n" + Encoding.Latin1.GetString(file.ToArray()[..Math.Min(4000, (int)file.Length)]));
        return opened;
    }

    private static string Words(PdfDocument document, int page) => string.Join(" ", document.GetPage(page).GetWords().Select(static word => word.Text));
}
