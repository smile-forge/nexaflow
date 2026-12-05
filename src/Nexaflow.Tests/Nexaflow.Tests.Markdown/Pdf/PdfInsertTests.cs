using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// The pages of another PDF, written as text, inserted into one as a change to its text: numbered past every object it has, and what
/// the other brings — its outline, names, form, structure, labels, catalog — joined into this one's, what clashes given apart.
/// </summary>
[TestClass]
[CoversNode("pdf-page-edits")]
public class PdfInsertTests
{
    /// <summary>
    /// Two pages, 10 and 20. Its outline goes to the second; it names "Intro" as the first; its form has the field "Name" on the first,
    /// written in font F1; its pages are labelled i, ii; its structure is a document holding a heading, which maps to a paragraph, on
    /// the first page. Its highest object is 62.
    /// </summary>
    private static readonly string Host =
        "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n"
        + "1 0 obj\n<< /Type /Catalog /Outlines 2 0 R /Names << /Dests 4 0 R >> /AcroForm << /Fields [40 0 R] /DR << /Font << /F1 50 0 R >> >> /DA (/F1 0 Tf 0 g) >>"
        + " /PageLabels << /Nums [0 << /S /r >>] >> /StructTreeRoot 60 0 R /Lang (en) >>\nendobj\n"
        + "2 0 obj\n<< /Type /Outlines /First 3 0 R /Last 3 0 R /Count 1 >>\nendobj\n"
        + "3 0 obj\n<< /Title (Second) /Parent 2 0 R /Dest [20 0 R /Fit] >>\nendobj\n"
        + "4 0 obj\n<< /Names [(Intro) [10 0 R /Fit]] >>\nendobj\n"
        + "40 0 obj\n<< /FT /Tx /T (Name) /Type /Annot /Subtype /Widget /Rect [0 0 10 10] /P 10 0 R >>\nendobj\n"
        + "50 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n"
        + "60 0 obj\n<< /Type /StructTreeRoot /K 61 0 R /RoleMap << /Heading /P >> /ParentTree << /Nums [0 [62 0 R]] >> /ParentTreeNextKey 1 >>\nendobj\n"
        + "61 0 obj\n<< /Type /StructElem /S /Document /P 60 0 R /K [62 0 R] >>\nendobj\n"
        + "62 0 obj\n<< /Type /StructElem /S /Heading /P 61 0 R /Pg 10 0 R /K 0 >>\nendobj\n"
        + "%%Page 1\n10 0 obj\n<< /Type /Page /MediaBox [0 0 100 200] /Resources << >> /Contents 11 0 R /StructParents 0 /Annots [40 0 R] >>\nendobj\n"
        + Stream(11, "/P << /MCID 0 >> BDC 0 0 10 10 re f EMC")
        + "%%Page 2\n20 0 obj\n<< /Type /Page /MediaBox [0 0 100 200] /Resources << >> /Contents 21 0 R >>\nendobj\n"
        + Stream(21, "2 g");

    /// <summary>
    /// One page, 5. Its outline goes to "Intro", which it names as its page, as does a link on it; its form has a field "Name" too,
    /// written in a font F1 of its own; its page is labelled A-1; its structure maps its heading to a heading, in French; and it prefers
    /// its title shown. Numbered past the host, each of its objects is 62 on.
    /// </summary>
    private static readonly string Guest =
        "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n"
        + "1 0 obj\n<< /Type /Catalog /Outlines 2 0 R /Names << /Dests << /Names [(Intro) 4 0 R] >> >> /AcroForm << /Fields [7 0 R] /DR << /Font << /F1 8 0 R >> >> /DA (/F1 12 Tf 1 g) >>"
        + " /PageLabels << /Nums [0 << /P (A-) >>] >> /StructTreeRoot 9 0 R /Lang (fr) /ViewerPreferences << /DisplayDocTitle true >> >>\nendobj\n"
        + "2 0 obj\n<< /Type /Outlines /First 3 0 R /Last 3 0 R /Count 1 >>\nendobj\n"
        + "3 0 obj\n<< /Title (Guest) /Parent 2 0 R /Dest (Intro) >>\nendobj\n"
        + "4 0 obj\n[5 0 R /XYZ 0 100 0]\nendobj\n"
        + "6 0 obj\n<< /Type /Annot /Subtype /Link /Rect [0 0 10 10] /P 5 0 R /Dest (Intro) >>\nendobj\n"
        + "7 0 obj\n<< /FT /Tx /T (Name) /Type /Annot /Subtype /Widget /Rect [0 0 10 10] /P 5 0 R >>\nendobj\n"
        + "8 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>\nendobj\n"
        + "9 0 obj\n<< /Type /StructTreeRoot /K 12 0 R /RoleMap << /Heading /H1 >> /ParentTree << /Nums [0 [12 0 R]] >> /ParentTreeNextKey 1 >>\nendobj\n"
        + "12 0 obj\n<< /Type /StructElem /S /Heading /P 9 0 R /Pg 5 0 R /K 0 >>\nendobj\n"
        + "%%Page 1\n5 0 obj\n<< /Type /Page /MediaBox [0 0 100 200] /Resources << >> /Contents 13 0 R /StructParents 0 /Annots [6 0 R 7 0 R] >>\nendobj\n"
        + Stream(13, "/H1 << /MCID 0 >> BDC 0 0 10 10 re f EMC");

    [TestMethod]
    public void InsertedPages_StandWhereAsked_NumberedPastEveryObjectTheDocumentHas()
    {
        var (after, objects) = Inserted();

        Assert.AreEqual(3, objects.PageCount);
        Assert.AreEqual(10, objects.PageObject(0));
        Assert.AreEqual(67, objects.PageObject(1), "page 5, numbered 62 on");
        Assert.AreEqual(20, objects.PageObject(2));
        Assert.AreEqual("75 0 R", Value(objects, 67, "Contents"));
        Assert.IsFalse(PdfParser.Parse(after).SelfAndDescendants().Any(static part => part.Trouble is not null), "the text still reads as PDF:\n" + after);
    }

    [TestMethod]
    public void TheOutlines_AreOne_ItemsPlacedByPage_EachGoingToItsPageDirectly()
    {
        var (_, objects) = Inserted();

        Assert.AreEqual("65 0 R", Value(objects, 2, "First"), "the guest's item goes to the second page, before the host's to the third");
        Assert.AreEqual("3 0 R", Value(objects, 2, "Last"));
        Assert.AreEqual("2", Value(objects, 2, "Count"));
        Assert.AreEqual("2 0 R", Value(objects, 65, "Parent"));
        Assert.AreEqual("3 0 R", Value(objects, 65, "Next"));
        Assert.AreEqual("65 0 R", Value(objects, 3, "Prev"));
        Assert.AreEqual("[67 0 R /XYZ 0 100 0]", Value(objects, 65, "Dest"), "a name only the guest knew");
        Assert.IsNull(objects.Object(64), "the guest's own outline dictionary goes");
    }

    [TestMethod]
    public void ANameBothGive_IsGivenApart_AndALinkByItGoesToItsPageDirectly()
    {
        var (_, objects) = Inserted();

        Assert.AreEqual("[(Intro) [10 0 R /Fit] (Intro_2) 66 0 R]", Value(objects, 4, "Names"));
        Assert.AreEqual("[67 0 R /XYZ 0 100 0]", Value(objects, 68, "Dest"));
    }

    [TestMethod]
    public void TheForms_AreOne_ARootFieldAndAFontBothName_GivenApart()
    {
        var (_, objects) = Inserted();
        var form = PdfValues.Entry(objects.Catalog(), "AcroForm");

        Assert.AreEqual("[40 0 R 69 0 R]", PdfValues.Entry(form, "Fields")?.Print());
        Assert.AreEqual("<< /Font << /F1 50 0 R /F1_2 70 0 R >> >>", PdfValues.Entry(form, "DR")?.Print());
        Assert.AreEqual("(/F1 0 Tf 0 g)", PdfValues.Entry(form, "DA")?.Print(), "the host's appearance stays the form's");
        Assert.AreEqual("(Name_2)", Value(objects, 69, "T"));
        Assert.AreEqual("(/F1_2 12 Tf 1 g)", Value(objects, 69, "DA"), "the guest's field keeps its own form's appearance, in its own font");
    }

    [TestMethod]
    public void TheStructures_AreOne_TheGuestsElementsInsideTheDocument_KeysMovedOn_ARoleMappedOtherwiseGivenApart()
    {
        var (_, objects) = Inserted();

        Assert.AreEqual("[62 0 R 74 0 R]", Value(objects, 61, "K"), "inside the host's document, after its heading on an earlier page");
        Assert.AreEqual("61 0 R", Value(objects, 74, "P"));
        Assert.AreEqual("/Heading_2", Value(objects, 74, "S"));
        Assert.AreEqual("(fr)", Value(objects, 74, "Lang"));
        Assert.AreEqual("<< /Heading /P /Heading_2 /H1 >>", Value(objects, 60, "RoleMap"));
        Assert.AreEqual("<< /Nums [0 [62 0 R] 1 [74 0 R]] >>", Value(objects, 60, "ParentTree"));
        Assert.AreEqual("2", Value(objects, 60, "ParentTreeNextKey"));
        Assert.AreEqual("1", Value(objects, 67, "StructParents"));
        Assert.IsNull(objects.Object(71), "the guest's own tree root goes");
        Assert.AreEqual("<< /Marked true >>", PdfValues.Entry(objects.Catalog(), "MarkInfo")?.Print());
    }

    [TestMethod]
    public void EachPage_KeepsItsOwnDocumentsLabel_AndTheCatalogTakesWhatOnlyTheGuestSays()
    {
        var (_, objects) = Inserted();
        var catalog = objects.Catalog();

        Assert.AreEqual(
            "<< /Nums [0 << /Type /PageLabel /S /r >> 1 << /Type /PageLabel /P (A-) >> 2 << /Type /PageLabel /S /r /St 2 >>] >>",
            PdfValues.Entry(catalog, "PageLabels")?.Print());
        Assert.AreEqual("<< /DisplayDocTitle true >>", PdfValues.Entry(catalog, "ViewerPreferences")?.Print());
        Assert.AreEqual("(en)", PdfValues.Entry(catalog, "Lang")?.Print(), "the host's language stays");
    }

    [TestMethod]
    public void TakenBack_TheTextIsWhatItWas()
    {
        var document = ContentDocument.Of(Host);
        var change = PdfPageEdits.Inserted(document, 1, [Guest]);
        Assert.IsNotNull(change);

        var inserted = document.Apply(change);
        Assert.AreEqual(Host, inserted.Apply(inserted.Inverse!).ToString());
    }

    [TestMethod]
    public void ADocumentWithAnXfaForm_IsRefused()
    {
        var laidOut = Guest.Replace("/DA (/F1 12 Tf 1 g) >>", "/DA (/F1 12 Tf 1 g) /XFA 8 0 R >>", StringComparison.Ordinal);

        var refused = Assert.ThrowsExactly<PdfInsertRefusedException>(() => PdfPageEdits.Inserted(ContentDocument.Of(Host), 1, [laidOut]));
        Assert.AreEqual(PdfInsertRefusal.XfaForm, refused.Reason);
        Assert.AreEqual(0, refused.Document);
    }

    [TestMethod]
    public void ADocumentNumberedOnByNothing_IsItsTextAsWritten()
    {
        Assert.AreEqual(Guest, new PdfInsertedDocument(Guest, 0).Text);
    }

    // ── Reading ─────────────────────────────────────────────────────────────

    private static (string After, PdfObjects Objects) Inserted()
    {
        var change = PdfPageEdits.Inserted(ContentDocument.Of(Host), 1, [Guest]);
        Assert.IsNotNull(change, "the edit changes the text");

        var after = ContentDocument.Of(Host).Apply(change).ToString();
        return (after, PdfObjects.Of(ContentDocument.Of(after)));
    }

    private static string Stream(long number, string operators) =>
        $"{number} 0 obj\n<< /Length {operators.Length} >>\nstream\n{operators}\nendstream\nendobj\n";

    private static string? Value(PdfObjects objects, long number, string key) => PdfValues.Entry(objects.Object(number)?.Part(Roles.Body), key)?.Print();
}
