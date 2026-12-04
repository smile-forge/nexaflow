using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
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

    /// <summary>A page drawing a picture: object 30, a pixel stretched over a square.</summary>
    private static readonly string Pictured = Shared
        + Page(1, 10, "/MediaBox [0 0 300 200] /Resources << /XObject << /Im 30 0 R >> >>", "q 100 0 0 100 0 0 cm /Im Do Q")
        + "30 0 obj\n<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Length 3 >>\nstream\nabc\nendstream\nendobj\n";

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

    [TestMethod]
    public void APageMoved_IsDrawnFromWhatItWas_OneChanged_OrDrawnWithWhatChangedInWhatThePagesShare_FromSomethingElse()
    {
        var first = Page(1, 10, "/MediaBox [0 0 300 200]", "0 0 1 rg 10 10 50 20 re f");
        var second = Page(2, 20, "/MediaBox [0 0 300 200]", "");
        var before = new PdfDrawnPages(ContentDocument.Of(Shared + first + second), null);
        var moved = new PdfDrawnPages(ContentDocument.Of(Shared + Renumbered(second, 1) + Renumbered(first, 2)), null);

        Assert.AreEqual(before.Look(0), moved.Look(1), "the page moved is drawn from what it was");
        Assert.AreEqual(before.Look(1), moved.Look(0));
        Assert.AreEqual(1, moved.IndexOfPage(10));
        Assert.AreEqual(0, moved.IndexOfPage(20));
        Assert.IsNull(moved.IndexOfPage(11), "an object that is no page");
        Assert.IsNull(moved.IndexOfPage(99), "no object at all");

        var changed = new PdfDrawnPages(ContentDocument.Of(Shared + Page(1, 10, "/MediaBox [0 0 300 200]", "1 0 0 rg 10 10 50 20 re f") + second), null);
        Assert.AreNotEqual(before.Look(0), changed.Look(0), "its content changed");
        Assert.AreEqual(before.Look(1), changed.Look(1), "the page beside it did not");

        var shared = new PdfDrawnPages(ContentDocument.Of(Shared.Replace("<< /Type /Catalog >>", "<< /Type /Catalog /Lang (en) >>") + first + second), null);
        Assert.AreNotEqual(before.Look(0), shared.Look(0), "what every page shares changed");
    }

    [TestMethod]
    public void WhatAPageIsDrawnFrom_IsTheSameHoweverTheTextIsHeld()
    {
        // Long enough to be held as a rope, whose leaves fall elsewhere along a page once it is moved.
        var drawn = Page(1, 10, "/MediaBox [0 0 300 200]", string.Concat(Enumerable.Repeat("0 0 m 1 1 l S\n", 20_000)));
        var other = Page(2, 20, "/MediaBox [0 0 300 200]", "");
        var before = new PdfDrawnPages(ContentDocument.Of(Shared + drawn + other), null);
        var moved = new PdfDrawnPages(ContentDocument.Of(Shared + Renumbered(other, 1) + Renumbered(drawn, 2)), null);

        Assert.AreEqual(before.Look(0), moved.Look(1));
    }

    [TestMethod]
    public async Task APageDrawnWhole_WaitsForThePicturesItDraws_AndIsDrawnAgainWithThem()
    {
        var resources = new ArrivingPictures();
        var pages = new PdfDrawnPages(ContentDocument.Of(Pictured), resources);

        Assert.IsTrue(pages.Drawn(0).Drawing.Waiting, "drawn before its picture arrived, the page says it waits for one");
        Assert.AreEqual(0, pages.Pictures(0).Count);

        var whole = pages.PicturesAsync(0, CancellationToken.None);
        Assert.IsFalse(whole.IsCompleted, "drawn whole, it waits");
        resources.LetThrough();

        var pictures = await whole.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(1, pictures.Count, "and is drawn again with the picture");
        Assert.AreEqual(30L, pictures[0].Image);
        Assert.IsFalse(pages.Drawn(0).Drawing.Waiting, "which it then waits for no longer");
    }

    [TestMethod]
    public async Task WaitingForAPagesPictures_StopsWhenItIsCancelled()
    {
        var pages = new PdfDrawnPages(ContentDocument.Of(Pictured), new ArrivingPictures());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => pages.DrawnAsync(0, cancelled.Token));
    }

    [TestMethod]
    public async Task APageWaitingForNothing_IsTheDrawingAlreadyMade()
    {
        var pages = new PdfDrawnPages(ContentDocument.Of(Two), new ArrivingPictures());

        Assert.AreSame(pages.Drawn(0), await pages.DrawnAsync(0, CancellationToken.None));
    }

    [TestMethod]
    public async Task APageDrawnWhole_IsDrawnAgainForAsLongAsAPictureItLacksArrives()
    {
        var pages = new PdfDrawnPages(ContentDocument.Of(Pictured), new LostPictures(lost: 2));

        var drawn = await pages.DrawnAsync(0, CancellationToken.None);

        Assert.IsFalse(drawn.Drawing.Waiting, "let go of twice before the page was drawn again, it was asked for and waited for each time");
        Assert.AreEqual(1, pages.Pictures(0).Count);
    }

    [TestMethod]
    public async Task APageDrawnWhole_StopsWaitingWhereNothingItLacksCanArrive()
    {
        var pages = new PdfDrawnPages(ContentDocument.Of(Pictured), new LostPictures(lost: int.MaxValue, arrives: false));

        var drawn = await pages.DrawnAsync(0, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.IsTrue(drawn.Drawing.Waiting, "drawn without the picture, which cannot be read");
    }

    /// <summary><paramref name="page"/> as the page numbered <paramref name="number"/>.</summary>
    private static string Renumbered(string page, int number) => $"%%Page {number}" + page[page.IndexOf('\n', StringComparison.Ordinal)..];

    private static string Page(int number, int @object, string entries, string content) =>
        $"%%Page {number}\n{@object} 0 obj\n<< /Type /Page {entries} /Contents {@object + 1} 0 R >>\nendobj\n"
        + $"{@object + 1} 0 obj\n<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n";

    /// <summary>Whoever read the document: a picture is on its way until it is let through, and is then a pixel of red.</summary>
    private sealed class ArrivingPictures : IPdfResources
    {
        private readonly TaskCompletionSource _settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private PdfRaster? _picture;

        public event EventHandler? Arrived;

        public long PicturesArrived => _picture is null ? 0 : 1;

        public Task SettledAsync(CancellationToken ct) => _settled.Task.WaitAsync(ct);

        /// <summary>The picture decoded: asked for again, it is there.</summary>
        public void LetThrough()
        {
            _picture = new PdfRaster(new LayoutPixels([0, 0, 255, 255], 1, 1), stencil: false, smooth: false);
            Arrived?.Invoke(this, EventArgs.Empty);
            _settled.TrySetResult();
        }

        public IPdfFont? Font(string font) => null;

        public PdfRaster? Picture(string picture, long begun) => _picture;

        public PdfRaster? Inline(string dictionary, string data, string? colourSpace, long begun) => null;

        public LayoutColor Colour(string space, ReadOnlySpan<double> components) => LayoutColor.Of(0, 0, 0);

        public PdfSmooth? Shading(string shading) => null;

        public byte[]? Transfer(string function) => null;

        public void Reading(PdfObjects objects)
        {
        }
    }

    /// <summary>
    /// Whoever read the document, where the picture is let go of — by another page drawn meanwhile — before this one is drawn again: answered
    /// null the first <paramref name="lost"/> times it is asked for, arriving after each where <paramref name="arrives"/>, and then a pixel of red.
    /// </summary>
    private sealed class LostPictures(int lost, bool arrives = true) : IPdfResources
    {
        private int _asked;

        public event EventHandler? Arrived { add { } remove { } }

        public long PicturesArrived { get; private set; }

        public Task SettledAsync(CancellationToken ct) => Task.CompletedTask;

        public PdfRaster? Picture(string picture, long begun)
        {
            if (_asked++ >= lost) return new PdfRaster(new LayoutPixels([0, 0, 255, 255], 1, 1), stencil: false, smooth: false);

            if (arrives) PicturesArrived++;
            return null;
        }

        public IPdfFont? Font(string font) => null;

        public PdfRaster? Inline(string dictionary, string data, string? colourSpace, long begun) => null;

        public LayoutColor Colour(string space, ReadOnlySpan<double> components) => LayoutColor.Of(0, 0, 0);

        public PdfSmooth? Shading(string shading) => null;

        public byte[]? Transfer(string function) => null;

        public void Reading(PdfObjects objects)
        {
        }
    }
}
