using Nexaflow.IO.Documents.Pdf.Resources;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.IO.Documents.Pdf;

/// <summary>
/// A document's pictures decoded in the background and kept within a budget: what a drawing waited for is there when it is drawn
/// again, however many bytes the page's pictures come to, and what has been drawn is let go, least lately drawn first.
/// </summary>
[TestClass]
[CoversNode("pdf-document-ast")]
public class PdfDecodedPicturesTests
{
    /// <summary>A 4 by 4 picture: 64 bytes.</summary>
    private static PdfRaster? Square(PdfPictureKey key, object? state) => new(new LayoutPixels(new byte[64], 4, 4), stencil: false, smooth: true);

    private static PdfPictureKey Key(string name) => new(name, null, null);

    [TestMethod]
    public async Task APagesPicturesThatOutgrowTheBudget_AreEachThereWhenThePageIsDrawnAgain()
    {
        var pictures = new PdfDecodedPictures(budget: 100);
        string[] page = ["1 0 R", "2 0 R", "3 0 R"];

        foreach (var picture in page) Assert.IsNull(pictures.Kept<object?>(Key(picture), Square, null), "asked first, it is decoded in the background");
        await pictures.SettledAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        foreach (var picture in page)
            Assert.IsNotNull(pictures.Kept<object?>(Key(picture), Square, null), $"{picture} arrived for the page waiting on it, and is kept for it");
    }

    [TestMethod]
    public async Task WhatHasBeenDrawn_IsLetGoForAPictureDecodedPastTheBudget_LeastLatelyDrawnFirst()
    {
        var pictures = new PdfDecodedPictures(budget: 100);
        string[] drawn = ["1 0 R", "2 0 R"];

        foreach (var picture in drawn) pictures.Kept<object?>(Key(picture), Square, null);
        await pictures.SettledAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        foreach (var picture in drawn) pictures.Kept<object?>(Key(picture), Square, null);

        pictures.Kept<object?>(Key("3 0 R"), Square, null);
        await pictures.SettledAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.IsNotNull(pictures.Kept<object?>(Key("3 0 R"), Square, null), "the picture awaited stays");
        Assert.IsNull(pictures.Kept<object?>(Key("1 0 R"), Square, null), "the least lately drawn goes to bring the rest within the budget");
    }
}
