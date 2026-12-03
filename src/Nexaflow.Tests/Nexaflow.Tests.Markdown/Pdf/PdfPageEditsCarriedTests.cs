using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// What a page taken out of a PDF's text takes with it beyond the page: its annotations and the links going to it, its widgets from
/// the fields that had them, the names and the beads that go to it, the elements of its logical structure — and what stays lets go
/// of all of it, while a page moved has its elements follow it.
/// </summary>
[TestClass]
[CoversNode("pdf-page-edits")]
public class PdfPageEditsCarriedTests
{
    /// <summary>
    /// Two pages, 10 and 20. Field 41 has widget 42 on the first and 40 on the second; link 43 on the first goes to the second; reply
    /// 44 on the first answers note 45 on the second. Names a and b go to each page, thread 50 runs through beads 51 (first page), 52
    /// (second) and 53 (first), and the document opens at the second. Element 61 holds 62, the first page's marked content, and 63, the
    /// second's and widget 40.
    /// </summary>
    private const string Tagged =
        "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n"
        + "1 0 obj\n<< /Type /Catalog /AcroForm << /Fields [41 0 R] >> /Names << /Dests << /Names [(a) [10 0 R /Fit] (b) [20 0 R /Fit]] >> >> "
        + "/Threads [50 0 R] /StructTreeRoot 60 0 R /OpenAction [20 0 R /Fit] >>\nendobj\n"
        + "40 0 obj\n<< /Type /Annot /Subtype /Widget /Parent 41 0 R /Rect [0 0 10 10] /StructParent 2 >>\nendobj\n"
        + "41 0 obj\n<< /FT /Tx /T (name) /Kids [42 0 R 40 0 R] >>\nendobj\n"
        + "42 0 obj\n<< /Type /Annot /Subtype /Widget /Parent 41 0 R /Rect [0 0 10 10] >>\nendobj\n"
        + "43 0 obj\n<< /Type /Annot /Subtype /Link /Rect [0 0 10 10] /Dest [20 0 R /Fit] >>\nendobj\n"
        + "44 0 obj\n<< /Type /Annot /Subtype /Text /Rect [0 0 10 10] /IRT 45 0 R >>\nendobj\n"
        + "45 0 obj\n<< /Type /Annot /Subtype /Text /Rect [0 0 10 10] >>\nendobj\n"
        + "50 0 obj\n<< /Type /Thread /F 51 0 R >>\nendobj\n"
        + "51 0 obj\n<< /Type /Bead /T 50 0 R /N 52 0 R /V 53 0 R /P 10 0 R /R [0 0 10 10] >>\nendobj\n"
        + "52 0 obj\n<< /Type /Bead /N 53 0 R /V 51 0 R /P 20 0 R /R [0 0 10 10] >>\nendobj\n"
        + "53 0 obj\n<< /Type /Bead /N 51 0 R /V 52 0 R /P 10 0 R /R [0 0 10 10] >>\nendobj\n"
        + "60 0 obj\n<< /Type /StructTreeRoot /K 61 0 R /ParentTree << /Nums [0 [62 0 R] 1 [63 0 R] 2 63 0 R] >> /IDTree << /Names [(p2) 63 0 R] >> >>\nendobj\n"
        + "61 0 obj\n<< /Type /StructElem /S /Document /P 60 0 R /K [62 0 R 63 0 R] >>\nendobj\n"
        + "62 0 obj\n<< /Type /StructElem /S /P /P 61 0 R /Pg 10 0 R /K 0 >>\nendobj\n"
        + "63 0 obj\n<< /Type /StructElem /S /P /P 61 0 R /Pg 20 0 R /ID (p2) /K [0 << /Type /OBJR /Obj 40 0 R >>] >>\nendobj\n"
        + "%%Page 1\n10 0 obj\n<< /Type /Page /MediaBox [0 0 100 100] /StructParents 0 /Annots [42 0 R 43 0 R 44 0 R] /B [51 0 R 53 0 R] >>\nendobj\n"
        + "%%Page 2\n20 0 obj\n<< /Type /Page /MediaBox [0 0 100 100] /StructParents 1 /Annots [40 0 R 45 0 R] /B [52 0 R] >>\nendobj\n";

    [TestMethod]
    public void APageTakenOut_TakesItsAnnotations_AndTheLinksGoingToIt()
    {
        var objects = Deleted(1);

        Assert.AreEqual("[42 0 R 44 0 R]", Value(objects, 10, "Annots"), "the link to the page that went goes too");
        Assert.IsNull(Value(objects, 44, "IRT"), "a reply lets go of the note it answered");
        foreach (var gone in new long[] { 40, 43, 45 }) Assert.IsNull(objects.Object(gone), $"annotation {gone} goes");
    }

    [TestMethod]
    public void AFieldKeepsTheWidgetsOnThePagesKept()
    {
        var objects = Deleted(1);

        Assert.AreEqual("[42 0 R]", Value(objects, 41, "Kids"));
        Assert.AreEqual("[41 0 R]", PdfValues.Entry(PdfValues.Entry(Catalog(objects), "AcroForm"), "Fields")?.Print(), "it still has a widget, so it stays");
    }

    [TestMethod]
    public void ANameGoingToThePage_Goes_AndSoDoesOpeningThere()
    {
        var objects = Deleted(1);
        var names = PdfValues.Entry(PdfValues.Entry(Catalog(objects), "Names"), "Dests");

        Assert.AreEqual("<< /Names [(a) [10 0 R /Fit]] >>", names?.Print());
        Assert.IsNull(PdfValues.Entry(Catalog(objects), "OpenAction"));
    }

    [TestMethod]
    public void AThread_ClosesAgainRoundTheBeadsLeft()
    {
        var objects = Deleted(1);

        Assert.IsNull(objects.Object(52));
        Assert.AreEqual("53 0 R", Value(objects, 51, "N"));
        Assert.AreEqual("53 0 R", Value(objects, 51, "V"));
        Assert.AreEqual("51 0 R", Value(objects, 53, "N"));
        Assert.AreEqual("51 0 R", Value(objects, 53, "V"));
    }

    [TestMethod]
    public void AnElementWithNothingLeft_Goes_AndTheParentTreeLetsGoOfIt()
    {
        var objects = Deleted(1);

        Assert.IsNull(objects.Object(63));
        Assert.AreEqual("62 0 R", Value(objects, 61, "K"));
        Assert.AreEqual("<< /Nums [0 [62 0 R]] >>", Value(objects, 60, "ParentTree"), "the page's key and the widget's go");
        Assert.AreEqual("<< /Names [] >>", Value(objects, 60, "IDTree"));
    }

    [TestMethod]
    public void APageMoved_HasItsElementsFollowIt()
    {
        var document = ContentDocument.Of(Tagged);
        var change = PdfPageEdits.Moved(document, [1], 0);
        Assert.IsNotNull(change);

        var objects = PdfObjects.Of(document.Apply(change));

        Assert.AreEqual("[63 0 R 62 0 R]", Value(objects, 61, "K"));
        Assert.AreEqual("[42 0 R 43 0 R 44 0 R]", Value(objects, 10, "Annots"), "nothing goes where no page does");
    }

    private static PdfObjects Deleted(int page)
    {
        var document = ContentDocument.Of(Tagged);
        var change = PdfPageEdits.Deleted(document, [page]);
        Assert.IsNotNull(change);

        var after = document.Apply(change);
        Assert.IsFalse(PdfParser.Parse(after.ToString()).SelfAndDescendants().Any(static part => part.Trouble is not null), "the text still reads as PDF:\n" + after);
        return PdfObjects.Of(after);
    }

    private static ContentNode? Catalog(PdfObjects objects) => objects.Catalog();

    private static string? Value(PdfObjects objects, long number, string key) => PdfValues.Entry(objects.Object(number)?.Part(Roles.Body), key)?.Print();
}
