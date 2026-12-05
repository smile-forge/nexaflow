using System.Windows.Media;
using System.Windows.Media.Imaging;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Pdf;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Painting;
using Nexaflow.Visuals.Text.Printing;

namespace Nexaflow.Tests.Visuals.Markdown.Printing;

/// <summary>
/// A document's paper, laid, painted and worked over on a thread of its own: a page pictured is the page, painted at the width asked; a
/// picture asked for while the page waits for one it draws comes with it; what a page draws is the page as the engine works it over; and a
/// request given up before its turn is never begun.
/// </summary>
[TestClass]
[CoversNode("pdf-panel-pages")]
public class PaperThreadTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [TestMethod]
    public async Task APictureOfAPage_IsThePagePaintedAtTheWidthAsked()
    {
        using var paper = new PaperThread("pictures");

        var picture = await paper.PictureAsync(Print(PdfPaperTests.Two, inputs: null), 0, Page(300, 150), 180 / Page(300, 150).Width, CancellationToken.None)
                                 .WaitAsync(Patience);

        Assert.IsNotNull(picture);
        Assert.AreEqual(180, picture.PixelWidth, "as wide as asked");
        Assert.AreEqual(90, picture.PixelHeight, "and as tall as the page is for that width");
        Assert.IsTrue(Colours(picture).Any(colour => colour.B > 200 && colour.R < 60 && colour.G < 60), "with what the page draws on it");
    }

    [TestMethod]
    public async Task APictureAskedForWhileItsPageWaitsForAPicture_ComesWithIt()
    {
        var resources = new ArrivingPictures();
        using var paper = new PaperThread("pictures");

        var asked = paper.PictureAsync(Print(PdfPaperTests.Pictured, new ContentInputs(PdfResources: resources)), 0, Page(300, 200), 0.5, CancellationToken.None);
        await Task.Delay(200);
        Assert.IsFalse(asked.IsCompleted, "the page waits for the picture it draws");

        resources.LetThrough();
        var picture = await asked.WaitAsync(Patience);

        Assert.IsNotNull(picture);
        Assert.IsTrue(Colours(picture).Any(colour => colour.R > 200 && colour.G < 60 && colour.B < 60), "and is painted with it");
    }

    [TestMethod]
    public async Task WhatAPageDraws_IsThePageAsTheEngineWorksItOver()
    {
        var resources = new ArrivingPictures();
        resources.LetThrough();
        using var paper = new PaperThread("pictures");

        var page = await paper.WorkedOverAsync(Print(PdfPaperTests.Pictured, new ContentInputs(PdfResources: resources)), 0, CancellationToken.None)
                              .WaitAsync(Patience);
        var pictures = PdfPlacedPicture.On(page.Root);

        Assert.AreEqual(1, pictures.Count, "the one image the page draws");
        Assert.AreEqual(30L, pictures[0].Image);
        Assert.AreEqual(new LayoutRect(0, 100, 100, 100), pictures[0].Bounds, "a hundred points square, at the foot of a page two hundred tall");
    }

    [TestMethod]
    public async Task APage_IsWorkedOverAgainForAsLongAsAPictureItLacksArrives()
    {
        using var paper = new PaperThread("pictures");

        // Let go of twice before the page was worked over again, it is asked for and waited for each time.
        var page = await paper.WorkedOverAsync(Print(PdfPaperTests.Pictured, new ContentInputs(PdfResources: new LostPictures(lost: 2))), 0, CancellationToken.None)
                              .WaitAsync(Patience);

        Assert.AreEqual(1, PdfPlacedPicture.On(page.Root).Count, "worked over with the picture in the end");
    }

    [TestMethod]
    public async Task APageWhosePictureCannotArrive_IsNotWaitedOnForever()
    {
        using var paper = new PaperThread("pictures");

        var page = await paper.WorkedOverAsync(Print(PdfPaperTests.Pictured, new ContentInputs(PdfResources: new LostPictures(lost: int.MaxValue, arrives: false))), 0,
                                               CancellationToken.None)
                              .WaitAsync(Patience);

        Assert.AreEqual(0, PdfPlacedPicture.On(page.Root).Count, "worked over without the picture, which cannot be read");
    }

    [TestMethod]
    public async Task WaitingForAPagesPictures_StopsWhenItIsGivenUp()
    {
        using var paper = new PaperThread("pictures");
        using var givenUp = new CancellationTokenSource();

        var asked = paper.WorkedOverAsync(Print(PdfPaperTests.Pictured, new ContentInputs(PdfResources: new ArrivingPictures())), 0, givenUp.Token);
        await Task.Delay(200);
        givenUp.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => asked.WaitAsync(Patience));
    }

    [TestMethod]
    public void TheImageUnderAPress_IsFoundOnThePageAsTheScreenWorkedItOver() => UiThread.Run(() =>
    {
        var resources = new ArrivingPictures();
        resources.LetThrough();

        // Laid as the reader's surface lays it: the page pressed is the part its piece was laid from.
        var laid = new ContentEngine(WpfMedium.OnThisThread, WpfStyles.Light, new ContentInputs(PdfResources: resources))
                       .Lay(PdfParser.Language, EditState.For(PdfPaperTests.Pictured), WpfStyles.Light, 900, readOnly: true);
        var page = laid.Root.Placed().Single(placed => placed.Piece.Kind == PdfPieceKinds.Page).Piece.Part as ContentPart;

        Assert.IsNotNull(page);
        Assert.AreEqual(30L, PdfPlacedPicture.On(page).Single().Image, "what the page draws is read off the page the screen worked over, drawing nothing again");
    });

    [TestMethod]
    public async Task ARequestGivenUpBeforeItsTurn_IsNeverBegun()
    {
        var resources = new ArrivingPictures();
        using var paper = new PaperThread("pictures");
        using var givenUp = new CancellationTokenSource();

        // The first waits on the thread for its picture; the second is given up while it waits its turn.
        var first = paper.PictureAsync(Print(PdfPaperTests.Pictured, new ContentInputs(PdfResources: resources)), 0, Page(300, 200), 0.5, CancellationToken.None);
        var second = paper.PictureAsync(Print(PdfPaperTests.Two, inputs: null), 0, Page(300, 150), 0.5, givenUp.Token);
        givenUp.Cancel();
        resources.LetThrough();

        Assert.IsNotNull(await first.WaitAsync(Patience));
        await Assert.ThrowsAsync<OperationCanceledException>(() => second.WaitAsync(Patience));
    }

    /// <summary><paramref name="text"/>, a PDF as its reader writes it out, to be laid for paper — the last few pages kept, as pictures keep them.</summary>
    private static ContentPrint Print(string text, ContentInputs? inputs) =>
        new("Pages", ContentDocument.Of(text), WpfStyles.Light, inputs, PdfParser.Language) { PagesKept = 8 };

    /// <summary>A page <paramref name="width"/> by <paramref name="height"/> points, laid.</summary>
    private static LayoutSize Page(double width, double height) =>
        new(width * PdfPageMeasure.DipsPerPoint, height * PdfPageMeasure.DipsPerPoint);

    private static List<Color> Colours(BitmapSource picture)
    {
        var converted = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);

        var colours = new List<Color>(pixels.Length / 4);
        for (var at = 0; at < pixels.Length; at += 4) colours.Add(Color.FromArgb(pixels[at + 3], pixels[at + 2], pixels[at + 1], pixels[at]));

        return colours;
    }
}
