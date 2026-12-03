using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// The pages of a PDF written as text moved and taken out as changes to the text: the pages standing in their new order, each opened
/// by its number, and what names them — the page labels, the outline — kept true by the same change, which taken back is the text it
/// was.
/// </summary>
[TestClass]
[CoversNode("pdf-page-edits")]
public class PdfPageEditsTests
{
    /// <summary>
    /// Three pages — objects 10, 20 and 30 — labelled i, ii and 1; an outline going to each, the third by a named destination reached
    /// through a go-to action.
    /// </summary>
    private const string Three =
        "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n"
        + "1 0 obj\n<< /Type /Catalog /PageLabels << /Nums [0 << /S /r >> 2 << /S /D >>] >> /Outlines 2 0 R /Names << /Dests 6 0 R >> >>\nendobj\n"
        + "2 0 obj\n<< /Type /Outlines /First 3 0 R /Last 5 0 R /Count 3 >>\nendobj\n"
        + "3 0 obj\n<< /Title (One) /Parent 2 0 R /Next 4 0 R /Dest [10 0 R /Fit] >>\nendobj\n"
        + "4 0 obj\n<< /Title (Two) /Parent 2 0 R /Prev 3 0 R /Next 5 0 R /Dest [20 0 R /Fit] >>\nendobj\n"
        + "5 0 obj\n<< /Title (Three) /Parent 2 0 R /Prev 4 0 R /A << /S /GoTo /D (third) >> >>\nendobj\n"
        + "6 0 obj\n<< /Names [(third) [30 0 R /XYZ 0 0 0]] >>\nendobj\n"
        + "%%Page 1\n10 0 obj\n<< /Type /Page /MediaBox [0 0 100 100] /Contents 11 0 R >>\nendobj\n11 0 obj\n<< /Length 3 >>\nstream\n1 g\nendstream\nendobj\n"
        + "%%Page 2\n20 0 obj\n<< /Type /Page /MediaBox [0 0 100 100] /Contents 21 0 R >>\nendobj\n21 0 obj\n<< /Length 3 >>\nstream\n2 g\nendstream\nendobj\n"
        + "%%Page 3\n30 0 obj\n<< /Type /Page /MediaBox [0 0 100 100] /Contents 31 0 R >>\nendobj\n31 0 obj\n<< /Length 3 >>\nstream\n3 g\nendstream\nendobj\n";

    [TestMethod]
    public void APageMoved_StandsWhereItWasPut_EveryPageOpenedByItsNumber()
    {
        var (_, after) = Edited(Three, document => PdfPageEdits.Moved(document, [2], 0));

        CollectionAssert.AreEqual(new long?[] { 30, 10, 20 }, Pages(after));
        CollectionAssert.AreEqual(new[] { "%%Page 1", "%%Page 2", "%%Page 3" }, Markers(after));
        Assert.IsFalse(PdfParser.Parse(after).SelfAndDescendants().Any(static part => part.Trouble is not null), "the text still reads as PDF");
    }

    [TestMethod]
    public void PagesMovedTogether_KeepTheirOrder()
    {
        var (_, after) = Edited(Three, document => PdfPageEdits.Moved(document, [0, 1], 3));

        CollectionAssert.AreEqual(new long?[] { 30, 10, 20 }, Pages(after));
    }

    [TestMethod]
    public void ALabelFollowsItsPage()
    {
        var (_, after) = Edited(Three, document => PdfPageEdits.Moved(document, [2], 0));

        Assert.AreEqual("<< /Nums [0 << /Type /PageLabel /S /D >> 1 << /Type /PageLabel /S /r >>] >>", Catalog(after, "PageLabels"),
            "the page labelled 1 goes first, and i and ii run on after it");
    }

    [TestMethod]
    public void TheOutlineFollowsItsPages_ANamedDestinationAmongThem()
    {
        var (_, after) = Edited(Three, document => PdfPageEdits.Moved(document, [2], 0));
        var objects = PdfObjects.Of(ContentDocument.Of(after));

        Assert.AreEqual("5 0 R", Value(objects, 2, "First"), "Three goes to the page now first");
        Assert.AreEqual("4 0 R", Value(objects, 2, "Last"));
        Assert.AreEqual("3 0 R", Value(objects, 5, "Next"));
        Assert.IsNull(Value(objects, 5, "Prev"));
        Assert.AreEqual("5 0 R", Value(objects, 3, "Prev"));
        Assert.IsNull(Value(objects, 4, "Next"));
    }

    [TestMethod]
    public void APageTakenOut_TakesItsOutlineItem_AndItsLabelsRange()
    {
        var (_, after) = Edited(Three, document => PdfPageEdits.Deleted(document, [1]));
        var objects = PdfObjects.Of(ContentDocument.Of(after));

        CollectionAssert.AreEqual(new long?[] { 10, 30 }, Pages(after));
        CollectionAssert.AreEqual(new[] { "%%Page 1", "%%Page 2" }, Markers(after));
        Assert.IsNull(objects.Object(4), "Two went to the page taken out, and goes with it");
        Assert.IsNull(objects.Object(21), "and so do the streams the page was drawn from");
        Assert.AreEqual("5 0 R", Value(objects, 3, "Next"));
        Assert.AreEqual("3 0 R", Value(objects, 5, "Prev"));
        Assert.AreEqual("2", Value(objects, 2, "Count"));
        Assert.AreEqual("<< /Nums [0 << /Type /PageLabel /S /r >> 1 << /Type /PageLabel /S /D >>] >>", Catalog(after, "PageLabels"));
    }

    [TestMethod]
    public void AnItemWithItemsUnderIt_StaysWhenItsPageGoes_AsAHeadingGoingNowhere()
    {
        var nested = Three
            .Replace("/First 3 0 R /Last 5 0 R /Count 3", "/First 4 0 R /Last 4 0 R /Count 3", StringComparison.Ordinal)
            .Replace("/Title (One) /Parent 2 0 R /Next 4 0 R", "/Title (One) /Parent 4 0 R /Next 5 0 R", StringComparison.Ordinal)
            .Replace("/Title (Two) /Parent 2 0 R /Prev 3 0 R /Next 5 0 R", "/Title (Two) /Parent 2 0 R /First 3 0 R /Last 5 0 R /Count 2", StringComparison.Ordinal)
            .Replace("/Title (Three) /Parent 2 0 R /Prev 4 0 R", "/Title (Three) /Parent 4 0 R /Prev 3 0 R", StringComparison.Ordinal);

        var (_, after) = Edited(nested, document => PdfPageEdits.Deleted(document, [1]));
        var objects = PdfObjects.Of(ContentDocument.Of(after));

        Assert.IsNotNull(objects.Object(4), "Two has One and Three under it");
        Assert.IsNull(Value(objects, 4, "Dest"), "and goes nowhere now");
        Assert.AreEqual("3 0 R", Value(objects, 4, "First"));
    }

    [TestMethod]
    public void TakenBack_TheTextIsWhatItWas()
    {
        var (change, after) = Edited(Three, document => PdfPageEdits.Moved(document, [0], 3));
        var document = ContentDocument.Of(Three).Apply(change);

        Assert.AreEqual(after, document.ToString());
        Assert.AreEqual(Three, document.Apply(document.Inverse!).ToString());
    }

    [TestMethod]
    public void NothingMoved_IsNoChange_AndNoPageLeft_IsNoEdit()
    {
        var document = ContentDocument.Of(Three);

        Assert.IsNull(PdfPageEdits.Moved(document, [1], 1), "the page is where it is put already");
        Assert.IsNull(PdfPageEdits.Deleted(document, [0, 1, 2]), "a document keeps a page");
    }

    [TestMethod]
    public void ADocumentWithoutLabels_GetsNone()
    {
        var plain = Three.Replace("/PageLabels << /Nums [0 << /S /r >> 2 << /S /D >>] >> ", "", StringComparison.Ordinal);
        var (_, after) = Edited(plain, document => PdfPageEdits.Moved(document, [2], 0));

        Assert.IsNull(Catalog(after, "PageLabels"));
    }

    // ── Reading ─────────────────────────────────────────────────────────────

    private static (ContentChange Change, string After) Edited(string text, Func<ContentDocument, ContentChange?> edit)
    {
        var change = edit(ContentDocument.Of(text));
        Assert.IsNotNull(change, "the edit changes the text");
        return (change, ContentDocument.Of(text).Apply(change).ToString());
    }

    private static List<long?> Pages(string text)
    {
        var objects = PdfObjects.Of(ContentDocument.Of(text));
        return [.. Enumerable.Range(0, objects.PageCount).Select(objects.PageObject)];
    }

    private static List<string> Markers(string text) =>
        [.. text.Split('\n').Where(static line => line.StartsWith("%%Page", StringComparison.Ordinal))];

    private static string? Catalog(string text, string key) => PdfValues.Entry(PdfObjects.Of(ContentDocument.Of(text)).Catalog(), key)?.Print();

    private static string? Value(PdfObjects objects, long number, string key) => PdfValues.Entry(objects.Object(number)?.Part(Roles.Body), key)?.Print();
}
