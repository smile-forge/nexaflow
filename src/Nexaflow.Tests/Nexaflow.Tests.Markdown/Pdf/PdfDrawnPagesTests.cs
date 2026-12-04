using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// A version of a PDF's text, its pages each drawn alone as they are asked for: how large each is shown, read from its dictionary
/// without drawing it; which page a place in the text is written on; and where a height on a page, named by a link, stands down it.
/// </summary>
[TestClass]
[CoversNode("pdf-document-ast")]
public class PdfDrawnPagesTests
{
    private const string Shared = "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n1 0 obj\n<< /Type /Catalog >>\nendobj\n";

    private static readonly string Two = Shared
        + Page(1, 10, "/MediaBox [0 0 300 200]", "0 0 1 rg 10 10 50 20 re f")
        + Page(2, 20, "/MediaBox [0 0 300 200] /Rotate 90", "");

    [TestMethod]
    public void APageIsAsLargeAsItsDictionarySays_TurnedByItsRotation()
    {
        var pages = new PdfDrawnPages(ContentDocument.Of(Two), null);

        Assert.AreEqual(2, pages.Count);
        Assert.AreEqual(new LayoutSize(300, 200), pages.Size(0));
        Assert.AreEqual(new LayoutSize(200, 300), pages.Size(1));
    }

    [TestMethod]
    public void APlaceInTheText_IsOnThePageItIsWrittenOn_WhatThePagesShareBeforeTheFirst()
    {
        var pages = new PdfDrawnPages(ContentDocument.Of(Two), null);
        var second = Two.IndexOf("%%Page 2", StringComparison.Ordinal);

        Assert.AreEqual(second, pages.Start(1));
        Assert.AreEqual(0, pages.IndexAt(0));
        Assert.AreEqual(0, pages.IndexAt(second - 1));
        Assert.AreEqual(1, pages.IndexAt(second));
        Assert.AreEqual(1, pages.IndexAt(Two.Length));
        Assert.AreEqual(20L, pages.PageObject(1));
    }

    [TestMethod]
    public void APageDrawnAlone_DrawsWhatItsContentSays_AndIsDrawnOnce()
    {
        var pages = new PdfDrawnPages(ContentDocument.Of(Two), null);

        var drawn = pages.Drawn(0);

        Assert.AreEqual(new LayoutSize(300, 200), drawn.Drawing.Size);
        Assert.IsTrue(drawn.Drawing.Content.Children.Any(), "its content drawn");
        Assert.AreSame(drawn, pages.Drawn(0), "drawn once, whatever asks");
    }

    [TestMethod]
    public void AHeightOnAPage_StandsAsFarDownItAsThePageIsShown()
    {
        var pages = new PdfDrawnPages(ContentDocument.Of(Two), null);

        Assert.AreEqual(120, pages.Below(0, 80), 1e-9, "80 up a page 200 high is 120 down it");
    }

    [TestMethod]
    public void ALinkToAPage_LeadsToTheStartOfIt_TheHeightItNamesBelowItsTop()
    {
        var place = PdfPageLink.Place(new PdfPageLink(1, 80).Href, ContentDocument.Of(Two));

        Assert.IsNotNull(place);
        Assert.AreEqual(Two.IndexOf("%%Page 1", StringComparison.Ordinal), place.Value.Start);
        Assert.AreEqual(120 * 96.0 / 72.0, place.Value.Below, 1e-9);
        Assert.IsNull(PdfPageLink.Place(new PdfPageLink(3, null).Href, ContentDocument.Of(Two)), "a page the document does not have");
        Assert.IsNull(PdfPageLink.Place("https://example.org/", ContentDocument.Of(Two)), "a link out of the document");
    }

    private static string Page(int number, int @object, string entries, string content) =>
        $"%%Page {number}\n{@object} 0 obj\n<< /Type /Page {entries} /Contents {@object + 1} 0 R >>\nendobj\n"
        + $"{@object + 1} 0 obj\n<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n";
}
