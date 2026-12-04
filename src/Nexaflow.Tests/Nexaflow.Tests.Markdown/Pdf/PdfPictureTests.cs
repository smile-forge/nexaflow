using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// Pictures made pages of their own, and an image drawn as another picture, as changes to a PDF's text: the image said without its
/// bytes, the page drawing it as large as it fits — a figure, in a tagged document — and an image replaced where it stands, so whatever
/// draws it draws the picture.
/// </summary>
[TestClass]
[CoversNode("pdf-page-edits")]
public class PdfPictureTests
{
    /// <summary>One page, 10, 100 by 200, drawing image 30. Its highest object is 30.</summary>
    private static readonly string Plain =
        "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n"
        + "1 0 obj\n<< /Type /Catalog >>\nendobj\n"
        + "30 0 obj\n<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 /Held true >>\nendobj\n"
        + "%%Page 1\n10 0 obj\n<< /Type /Page /MediaBox [0 0 100 200] /Resources << /XObject << /I 30 0 R >> >> /Contents 11 0 R >>\nendobj\n"
        + Stream(11, "q 10 0 0 10 0 0 cm /I Do Q");

    /// <summary>The same page in a tagged document: a document holding a paragraph on it. Its highest object is 62.</summary>
    private static readonly string Tagged =
        "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n"
        + "1 0 obj\n<< /Type /Catalog /StructTreeRoot 60 0 R /MarkInfo << /Marked true >> >>\nendobj\n"
        + "60 0 obj\n<< /Type /StructTreeRoot /K 61 0 R /ParentTree << /Nums [0 [62 0 R]] >> /ParentTreeNextKey 1 >>\nendobj\n"
        + "61 0 obj\n<< /Type /StructElem /S /Document /P 60 0 R /K [62 0 R] >>\nendobj\n"
        + "62 0 obj\n<< /Type /StructElem /S /P /P 61 0 R /Pg 10 0 R /K 0 >>\nendobj\n"
        + "%%Page 1\n10 0 obj\n<< /Type /Page /MediaBox [0 0 100 200] /Resources << >> /Contents 11 0 R /StructParents 0 >>\nendobj\n"
        + Stream(11, "/P << /MCID 0 >> BDC 0 0 10 10 re f EMC");

    /// <summary>A JPEG 40 by 20, held as 3.</summary>
    private static readonly PdfHeldImage Photo = new(40, 20, "DeviceRGB", 8, "DCTDecode", 3);

    [TestMethod]
    public void APicture_IsAPageOfItsOwn_DrawingItsImageAsLargeAsItFits_Centred()
    {
        var (after, objects) = Inserted(Plain, 0, new PdfPicturePage(Photo, new LayoutSize(100, 200)));

        Assert.AreEqual(2, objects.PageCount);
        Assert.AreEqual(31, objects.PageObject(0), "the picture's page, before the first");
        Assert.AreEqual("[0 0 100 200]", Value(objects, 31, "MediaBox"));
        Assert.AreEqual("<< /XObject << /Im0 32 0 R >> >>", Value(objects, 31, "Resources"));
        Assert.AreEqual(
            "<< /Type /XObject /Subtype /Image /Width 40 /Height 20 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Held 3 >>",
            objects.Object(32)?.Part(Roles.Body)?.Print(), "the image said without its bytes");
        StringAssert.Contains(after, "33 0 obj\n<< /Length 30 >>\nstream\nq 100 0 0 50 0 75 cm /Im0 Do Q\nendstream", "as wide as the page, halfway up it, and not marked");
        Assert.IsFalse(PdfParser.Parse(after).SelfAndDescendants().Any(static part => part.Trouble is not null), "the text still reads as PDF:\n" + after);
    }

    [TestMethod]
    public void APictureTakenOnItsSide_IsTurnedUpright()
    {
        var (after, _) = Inserted(Plain, 1, new PdfPicturePage(Photo, new LayoutSize(100, 200), Orientation: 6));

        StringAssert.Contains(after, "q 0 -200 100 0 0 200 cm /Im0 Do Q", "40 by 20 taken turned is 20 by 40 seen, as tall as the page");
    }

    [TestMethod]
    public void APictureNotOpaqueThroughout_IsDrawnThroughItsMask()
    {
        var masked = Photo with { Filter = "FlateDecode", Held = 4, SoftMask = new PdfHeldImage(40, 20, "DeviceGray", 8, "FlateDecode", 5) };
        var (_, objects) = Inserted(Plain, 1, new PdfPicturePage(masked, new LayoutSize(100, 200)));

        Assert.AreEqual("32 0 R", Value(objects, 33, "SMask"));
        Assert.AreEqual("5", Value(objects, 32, "Held"));
        Assert.AreEqual("/DeviceGray", Value(objects, 32, "ColorSpace"));
    }

    [TestMethod]
    public void InATaggedDocument_APictureIsAFigure_DescribedAsItIs_PlacedInTheDocumentByPage()
    {
        var (after, objects) = Inserted(Tagged, 1, new PdfPicturePage(Photo, new LayoutSize(100, 200), Description: "A cat"));

        Assert.AreEqual(63, objects.PageObject(1));
        StringAssert.Contains(after, "/Figure << /MCID 0 >> BDC q 100 0 0 50 0 75 cm /Im0 Do Q EMC", "its content marked as the figure it is");
        Assert.AreEqual("<< /Type /StructElem /S /Figure /P 61 0 R /Pg 63 0 R /K 0 /Alt (A cat) >>", objects.Object(66)?.Part(Roles.Body)?.Print());
        Assert.AreEqual("[62 0 R 66 0 R]", Value(objects, 61, "K"), "after the paragraph on the page before it");
        Assert.AreEqual("1", Value(objects, 63, "StructParents"));
        Assert.AreEqual("<< /Nums [0 [62 0 R] 1 [66 0 R]] >>", Value(objects, 60, "ParentTree"));
        Assert.AreEqual("2", Value(objects, 60, "ParentTreeNextKey"));
    }

    [TestMethod]
    public void PicturesInserted_TakenBack_TheTextIsWhatItWas()
    {
        var document = ContentDocument.Of(Tagged);
        var change = PdfPageEdits.PicturesInserted(document, 0, [new PdfPicturePage(Photo, new LayoutSize(100, 200), Description: "A cat")]);
        Assert.IsNotNull(change);

        var inserted = document.Apply(change);
        Assert.AreEqual(Tagged, inserted.Apply(inserted.Inverse!).ToString());
    }

    [TestMethod]
    public void AnImageReplaced_IsThePictureWhereItStands_SoWhateverDrawsItDrawsThePicture()
    {
        var change = PdfPageEdits.ImageReplaced(ContentDocument.Of(Plain), 30, Photo);
        Assert.IsNotNull(change);

        var objects = PdfObjects.Of(ContentDocument.Of(Plain).Apply(change));
        Assert.AreEqual(
            "<< /Type /XObject /Subtype /Image /Width 40 /Height 20 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Held 3 >>",
            objects.Object(30)?.Part(Roles.Body)?.Print());
        Assert.AreEqual("<< /XObject << /I 30 0 R >> >>", Value(objects, 10, "Resources"), "the page still names it");
    }

    [TestMethod]
    public void WhatIsNoImage_IsNotReplaced()
    {
        Assert.ThrowsExactly<ArgumentException>(() => PdfPageEdits.ImageReplaced(ContentDocument.Of(Plain), 10, Photo));
    }

    // ── Reading ─────────────────────────────────────────────────────────────

    private static (string After, PdfObjects Objects) Inserted(string text, int before, PdfPicturePage picture)
    {
        var change = PdfPageEdits.PicturesInserted(ContentDocument.Of(text), before, [picture]);
        Assert.IsNotNull(change, "the edit changes the text");

        var after = ContentDocument.Of(text).Apply(change).ToString();
        return (after, PdfObjects.Of(ContentDocument.Of(after)));
    }

    private static string Stream(long number, string operators) =>
        $"{number} 0 obj\n<< /Length {operators.Length} >>\nstream\n{operators}\nendstream\nendobj\n";

    private static string? Value(PdfObjects objects, long number, string key) => PdfValues.Entry(objects.Object(number)?.Part(Roles.Body), key)?.Print();
}
