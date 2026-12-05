using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// A version of a PDF's text, its pages as its object index tells them, drawing nothing: how large each is shown, read from its
/// dictionary; which page a place in the text is written on; where a height on a page, named by a link, stands down it; and what a
/// page is drawn from, so a page moved is the page it was.
/// </summary>
[TestClass]
[CoversNode("pdf-document-ast")]
public class PdfPageFactsTests
{
    private const string Shared = "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n1 0 obj\n<< /Type /Catalog >>\nendobj\n";

    private static readonly string Two = Shared
        + Page(1, 10, "/MediaBox [0 0 300 200]", "0 0 1 rg 10 10 50 20 re f")
        + Page(2, 20, "/MediaBox [0 0 300 200] /Rotate 90", "");

    [TestMethod]
    public void APageIsAsLargeAsItsDictionarySays_TurnedByItsRotation()
    {
        var pages = new PdfPageFacts(ContentDocument.Of(Two));

        Assert.AreEqual(2, pages.Count);
        Assert.AreEqual(new LayoutSize(300, 200), pages.Size(0));
        Assert.AreEqual(new LayoutSize(200, 300), pages.Size(1));
    }

    [TestMethod]
    public void APlaceInTheText_IsOnThePageItIsWrittenOn_WhatThePagesShareBeforeTheFirst()
    {
        var pages = new PdfPageFacts(ContentDocument.Of(Two));
        var second = Two.IndexOf("%%Page 2", StringComparison.Ordinal);

        Assert.AreEqual(second, pages.Start(1));
        Assert.AreEqual(0, pages.IndexAt(0));
        Assert.AreEqual(0, pages.IndexAt(second - 1));
        Assert.AreEqual(1, pages.IndexAt(second));
        Assert.AreEqual(1, pages.IndexAt(Two.Length));
        Assert.AreEqual(20L, pages.PageObject(1));
    }

    [TestMethod]
    public void AHeightOnAPage_StandsAsFarDownItAsThePageIsShown()
    {
        var pages = new PdfPageFacts(ContentDocument.Of(Two));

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

    [TestMethod]
    public void APageMoved_IsDrawnFromWhatItWas_OneChanged_OrDrawnWithWhatChangedInWhatThePagesShare_FromSomethingElse()
    {
        var first = Page(1, 10, "/MediaBox [0 0 300 200]", "0 0 1 rg 10 10 50 20 re f");
        var second = Page(2, 20, "/MediaBox [0 0 300 200]", "");
        var before = new PdfPageFacts(ContentDocument.Of(Shared + first + second));
        var moved = new PdfPageFacts(ContentDocument.Of(Shared + Renumbered(second, 1) + Renumbered(first, 2)));

        Assert.AreEqual(before.Look(0), moved.Look(1), "the page moved is drawn from what it was");
        Assert.AreEqual(before.Look(1), moved.Look(0));
        Assert.AreEqual(1, moved.IndexOfPage(10));
        Assert.AreEqual(0, moved.IndexOfPage(20));
        Assert.IsNull(moved.IndexOfPage(11), "an object that is no page");
        Assert.IsNull(moved.IndexOfPage(99), "no object at all");

        var changed = new PdfPageFacts(ContentDocument.Of(Shared + Page(1, 10, "/MediaBox [0 0 300 200]", "1 0 0 rg 10 10 50 20 re f") + second));
        Assert.AreNotEqual(before.Look(0), changed.Look(0), "its content changed");
        Assert.AreEqual(before.Look(1), changed.Look(1), "the page beside it did not");

        var shared = new PdfPageFacts(ContentDocument.Of(Shared.Replace("<< /Type /Catalog >>", "<< /Type /Catalog /Lang (en) >>") + first + second));
        Assert.AreNotEqual(before.Look(0), shared.Look(0), "what every page shares changed");
    }

    [TestMethod]
    public void WhatAPageIsDrawnFrom_IsTheSameHoweverTheTextIsHeld()
    {
        // Long enough to be held as a rope, whose leaves fall elsewhere along a page once it is moved.
        var drawn = Page(1, 10, "/MediaBox [0 0 300 200]", string.Concat(Enumerable.Repeat("0 0 m 1 1 l S\n", 20_000)));
        var other = Page(2, 20, "/MediaBox [0 0 300 200]", "");
        var before = new PdfPageFacts(ContentDocument.Of(Shared + drawn + other));
        var moved = new PdfPageFacts(ContentDocument.Of(Shared + Renumbered(other, 1) + Renumbered(drawn, 2)));

        Assert.AreEqual(before.Look(0), moved.Look(1));
    }

    /// <summary><paramref name="page"/> as the page numbered <paramref name="number"/>.</summary>
    private static string Renumbered(string page, int number) => $"%%Page {number}" + page[page.IndexOf('\n', StringComparison.Ordinal)..];

    private static string Page(int number, int @object, string entries, string content) =>
        $"%%Page {number}\n{@object} 0 obj\n<< /Type /Page {entries} /Contents {@object + 1} 0 R >>\nendobj\n"
        + $"{@object + 1} 0 obj\n<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n";
}
