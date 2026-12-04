using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// Pages of a PDF written as text split into parts, merged onto sheets and set on paper as changes to the text: a part is its page
/// through a crop box, a sheet places its pages as forms, and parts put back together are the page again — with the annotations,
/// the outline and the marked content of each page going where its content now lies.
/// </summary>
[TestClass]
[CoversNode("pdf-page-edits")]
public class PdfPageSheetsTests
{
    /// <summary>
    /// Two pages, 10 and 20, each 100 by 200. The first draws marked content 0 across its top and 1 across its bottom, element 62 and 63
    /// of its structure, and holds note 40 low on it; the outline goes low on it too. The second holds note 41 low on it.
    /// </summary>
    private static readonly string Pair =
        "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n"
        + "1 0 obj\n<< /Type /Catalog /Outlines 2 0 R /StructTreeRoot 60 0 R >>\nendobj\n"
        + "2 0 obj\n<< /Type /Outlines /First 3 0 R /Last 3 0 R /Count 1 >>\nendobj\n"
        + "3 0 obj\n<< /Title (Low) /Parent 2 0 R /Dest [10 0 R /XYZ 0 40 0] >>\nendobj\n"
        + "40 0 obj\n<< /Type /Annot /Subtype /Text /Rect [10 10 20 20] /P 10 0 R >>\nendobj\n"
        + "41 0 obj\n<< /Type /Annot /Subtype /Text /Rect [10 10 20 20] /P 20 0 R >>\nendobj\n"
        + "60 0 obj\n<< /Type /StructTreeRoot /K 61 0 R /ParentTree << /Nums [0 [62 0 R 63 0 R]] >> /ParentTreeNextKey 1 >>\nendobj\n"
        + "61 0 obj\n<< /Type /StructElem /S /Document /P 60 0 R /K [62 0 R 63 0 R] >>\nendobj\n"
        + "62 0 obj\n<< /Type /StructElem /S /P /P 61 0 R /Pg 10 0 R /K 0 >>\nendobj\n"
        + "63 0 obj\n<< /Type /StructElem /S /P /P 61 0 R /Pg 10 0 R /K 1 >>\nendobj\n"
        + "%%Page 1\n10 0 obj\n<< /Type /Page /MediaBox [0 0 100 200] /Resources << >> /Contents 11 0 R /StructParents 0 /Annots [40 0 R] >>\nendobj\n"
        + Stream(11, "/P << /MCID 0 >> BDC 0 150 100 50 re f EMC /P << /MCID 1 >> BDC 0 0 100 50 re f EMC")
        + "%%Page 2\n20 0 obj\n<< /Type /Page /MediaBox [0 0 100 200] /Resources << >> /Contents 21 0 R /Annots [41 0 R] >>\nendobj\n"
        + Stream(21, "2 g");

    [TestMethod]
    public void APageSplit_IsItsPartsThroughCropBoxes_TheirDrawingShared()
    {
        var after = Split(Pair);
        var objects = PdfObjects.Of(ContentDocument.Of(after));
        var (top, bottom) = (objects.PageObject(0)!.Value, objects.PageObject(1)!.Value);

        Assert.AreEqual(3, objects.PageCount);
        Assert.AreEqual(20, objects.PageObject(2), "the page not split stays the page it was");
        Assert.AreEqual("[0 100 100 200]", Value(objects, top, "CropBox"));
        Assert.AreEqual("[0 0 100 100]", Value(objects, bottom, "CropBox"));
        Assert.AreEqual("11 0 R", Value(objects, top, "Contents"));
        Assert.AreEqual("11 0 R", Value(objects, bottom, "Contents"), "both parts draw the one stream");
        Assert.IsTrue(after.IndexOf("\n11 0 obj", StringComparison.Ordinal) < after.IndexOf("%%Page 1", StringComparison.Ordinal), "which the pages now share");
        Assert.IsNull(objects.Object(10), "the page split is its parts");
        Assert.IsFalse(PdfParser.Parse(after).SelfAndDescendants().Any(static part => part.Trouble is not null), "the text still reads as PDF:\n" + after);
    }

    [TestMethod]
    public void AnAnnotation_GoesToThePartItLiesIn_AndTheOutlineToThePartItsPointLiesIn()
    {
        var objects = PdfObjects.Of(ContentDocument.Of(Split(Pair)));
        var bottom = objects.PageObject(1)!.Value;

        Assert.AreEqual(Reference(bottom), Value(objects, 40, "P"));
        Assert.AreEqual("[40 0 R]", Value(objects, bottom, "Annots"));
        Assert.IsNull(Value(objects, objects.PageObject(0)!.Value, "Annots"));
        Assert.AreEqual("[10 10 20 20]", Value(objects, 40, "Rect"), "a part is its page's own space");
        Assert.AreEqual($"[{Reference(bottom)} /XYZ 0 40 0]", Value(objects, 3, "Dest"));
    }

    [TestMethod]
    public void MarkedContent_IsNamedWithThePartItIsDrawnIn_EachPartKeyedInTheParentTree()
    {
        var objects = PdfObjects.Of(ContentDocument.Of(Split(Pair)));
        var (top, bottom) = (objects.PageObject(0)!.Value, objects.PageObject(1)!.Value);

        Assert.AreEqual($"<< /Type /MCR /Pg {Reference(top)} /MCID 0 >>", Value(objects, 62, "K"));
        Assert.AreEqual($"<< /Type /MCR /Pg {Reference(bottom)} /MCID 1 >>", Value(objects, 63, "K"));
        Assert.AreEqual("0", Value(objects, top, "StructParents"));
        Assert.AreEqual("1", Value(objects, bottom, "StructParents"));
        Assert.AreEqual("<< /Nums [0 [62 0 R 63 0 R] 1 [62 0 R 63 0 R]] >>", Value(objects, 60, "ParentTree"));
        Assert.AreEqual("2", Value(objects, 60, "ParentTreeNextKey"));
    }

    [TestMethod]
    [CoversNode("pdf-page-transform")]
    public void PartsPutBackTogether_AreThePageAgain()
    {
        var split = Split(Pair);
        var change = PdfPageEdits.Merged(ContentDocument.Of(split), [0, 1], 2, PdfSplitDirection.Down, booklet: false, PdfMergePaper.None);
        Assert.IsNotNull(change);

        var after = ContentDocument.Of(split).Apply(change).ToString();
        var objects = PdfObjects.Of(ContentDocument.Of(after));
        var page = objects.PageObject(0)!.Value;

        Assert.AreEqual(2, objects.PageCount);
        Assert.IsNull(Value(objects, page, "CropBox"), "the whole page, through no form, saying no more of its box than it did");
        Assert.AreEqual("11 0 R", Value(objects, page, "Contents"));
        Assert.AreEqual(Reference(page), Value(objects, 40, "P"));
        Assert.AreEqual($"<< /Type /MCR /Pg {Reference(page)} /MCID 1 >>", Value(objects, 63, "K"));
        Assert.AreEqual("0", Value(objects, page, "StructParents"));
        Assert.AreEqual("<< /Nums [0 [62 0 R 63 0 R]] >>", Value(objects, 60, "ParentTree"), "the second part's key goes with it");
    }

    [TestMethod]
    public void PagesMerged_AreASheetPlacingEachAsAForm_TheirAnnotationsMovedWithThem()
    {
        var change = PdfPageEdits.Merged(ContentDocument.Of(Pair), [0, 1], 2, PdfSplitDirection.Across, booklet: false, PdfMergePaper.None);
        Assert.IsNotNull(change);

        var after = ContentDocument.Of(Pair).Apply(change).ToString();
        var objects = PdfObjects.Of(ContentDocument.Of(after));
        var sheet = objects.PageObject(0)!.Value;

        Assert.AreEqual(1, objects.PageCount);
        Assert.AreEqual("[0 0 200 200]", Value(objects, sheet, "MediaBox"));
        Assert.AreEqual("<< /XObject << /P0 11 0 R /P1 21 0 R >> >>", Value(objects, sheet, "Resources"));
        Assert.AreEqual("/Form", Value(objects, 11, "Subtype"), "a page's one stream is made its form");
        Assert.AreEqual("[0 0 100 200]", Value(objects, 11, "BBox"));
        StringAssert.Contains(after, "q 1 0 0 1 0 0 cm 0 0 100 200 re W n /P0 Do Q\nq 1 0 0 1 100 0 cm 0 0 100 200 re W n /P1 Do Q");

        Assert.AreEqual("[10 10 20 20]", Value(objects, 40, "Rect"));
        Assert.AreEqual("[110 10 120 20]", Value(objects, 41, "Rect"), "the second page's note moves with it");
        Assert.AreEqual("[40 0 R 41 0 R]", Value(objects, sheet, "Annots"));
        Assert.AreEqual($"<< /Type /MCR /Pg {Reference(sheet)} /Stm 11 0 R /MCID 0 >>", Value(objects, 62, "K"));
        Assert.AreEqual("0", Value(objects, 11, "StructParents"), "the form names its marked content");
        Assert.IsFalse(PdfParser.Parse(after).SelfAndDescendants().Any(static part => part.Trouble is not null), "the text still reads as PDF:\n" + after);
    }

    [TestMethod]
    public void APageSetOnPaper_IsScaledOntoIt()
    {
        var change = PdfPageEdits.OnPaper(ContentDocument.Of(Pair), [1], new PdfPageSizing(new LayoutSize(200, 400), PdfOrientation.Portrait, PdfContentFit.Scale));
        Assert.IsNotNull(change);

        var after = ContentDocument.Of(Pair).Apply(change).ToString();
        var objects = PdfObjects.Of(ContentDocument.Of(after));
        var page = objects.PageObject(1)!.Value;

        Assert.AreEqual(10, objects.PageObject(0), "the page not set on paper stays as it is");
        Assert.AreEqual("[0 0 200 400]", Value(objects, page, "MediaBox"));
        StringAssert.Contains(after, "q 2 0 0 2 0 0 cm 0 0 100 200 re W n /P0 Do Q");
        Assert.AreEqual("[20 20 40 40]", Value(objects, 41, "Rect"));
    }

    [TestMethod]
    public void APageSetOnPaperItFillsAsItIs_IsNoChange()
    {
        Assert.IsNull(PdfPageEdits.OnPaper(ContentDocument.Of(Pair), [0, 1], new PdfPageSizing(new LayoutSize(100, 200), PdfOrientation.Portrait, PdfContentFit.Keep)));
    }

    [TestMethod]
    public void APageWithinMargins_IsMadeSmallerIntoTheRoomTheyLeave_OnPaperOfItsSize()
    {
        var margins = new PdfMargins(20, 20, 20, 20, PdfMarginAcross.Centre, PdfMarginDown.Top);
        var change = PdfPageEdits.WithinMargins(ContentDocument.Of(Pair), new Dictionary<int, LayoutRect> { [1] = new(0, 0, 100, 200) }, margins, sameScale: false);
        Assert.IsNotNull(change);

        var after = ContentDocument.Of(Pair).Apply(change).ToString();
        var objects = PdfObjects.Of(ContentDocument.Of(after));

        Assert.AreEqual("[0 0 100 200]", Value(objects, objects.PageObject(1)!.Value, "MediaBox"));
        StringAssert.Contains(after, "q 0.6 0 0 0.6 20 60 cm 0 0 100 200 re W n /P0 Do Q", "as wide as the room, against its top");
    }

    [TestMethod]
    public void TakenBack_TheTextIsWhatItWas()
    {
        var document = ContentDocument.Of(Pair);
        var change = PdfPageEdits.Split(document, [0], 2, PdfSplitDirection.Down, PdfSplitOrder.AsTheyLie);
        Assert.IsNotNull(change);

        var split = document.Apply(change);
        Assert.AreEqual(Pair, split.Apply(split.Inverse!).ToString());
    }

    // ── Reading ─────────────────────────────────────────────────────────────

    private static string Split(string text)
    {
        var change = PdfPageEdits.Split(ContentDocument.Of(text), [0], 2, PdfSplitDirection.Down, PdfSplitOrder.AsTheyLie);
        Assert.IsNotNull(change, "the edit changes the text");
        return ContentDocument.Of(text).Apply(change).ToString();
    }

    private static string Stream(long number, string operators) =>
        $"{number} 0 obj\n<< /Length {operators.Length} >>\nstream\n{operators}\nendstream\nendobj\n";

    private static string Reference(long number) => $"{number} 0 R";

    private static string? Value(PdfObjects objects, long number, string key) => PdfValues.Entry(objects.Object(number)?.Part(Roles.Body), key)?.Print();
}
