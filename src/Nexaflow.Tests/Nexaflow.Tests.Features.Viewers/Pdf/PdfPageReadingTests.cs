using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Nexaflow.Features.Pdf.Rendering;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Pdf;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Printing;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using SkiaSharp;

namespace Nexaflow.Tests.Features.Pdf;

/// <summary>
/// A page as the reader reads and draws it, from content streams written here so each test says exactly what the page draws: the
/// document written as a real file, opened as its tab opens it, drawn by the engine with whatever read it and painted one pixel a
/// point. A clip keeps what its content draws inside it, painting order survives into the picture, the graphics state's alpha reaches
/// the paint, a hidden layer draws nothing, the page's words are where its strings set them, and every blend, mask, picture, shading
/// and colour space draws as the PDF formulas say.
/// </summary>
[TestClass]
public class PdfPageReadingTests
{
    /// <summary>The page every test draws on: 200 points square, so a pixel's row is the PDF's y turned over at 200.</summary>
    private const double Side = 200;

    [TestMethod]
    [CoversNode("pdf-document-ast")]
    public async Task AClip_KeepsWhatItsContentDrawsInsideIt_AndWhatComesAfterItsRestoreIsOutsideIt()
    {
        // 10..60 up from the bottom of a 200-point page is 140..190 down from its top.
        var page = await ReadAsync("q 10 10 50 50 re W n 1 0 0 rg 0 0 200 200 re f Q 0 0 1 rg 0 0 20 20 re f");

        Assert.AreEqual(Colors.Red, page.Pixel(35, 165), "inside the clip, its content draws");
        Assert.AreEqual(Colors.White, page.Pixel(100, 100), "outside it, nothing");
        Assert.AreEqual(Colors.White, page.Pixel(65, 165), "just past its edge, nothing");
        Assert.AreEqual(Colors.Blue, page.Pixel(5, 195), "what comes after its restore is drawn outside it");
        Assert.AreEqual(Colors.Blue, page.Pixel(15, 185), "and over what it drew");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task ThePaintingOrder_SurvivesIntoThePicture()
    {
        // A fill before a clipped group and one after it: the page is painted in that order.
        var page = await ReadAsync("0 1 0 rg 0 0 200 200 re f q 0 0 100 100 re W n 1 0 0 rg 0 0 200 200 re f Q 0 0 1 rg 0 0 20 20 re f");

        Assert.AreEqual(Colors.Blue, page.Pixel(5, 195), "the last fill is on top");
        Assert.AreEqual(Colors.Red, page.Pixel(50, 150), "the clipped fill is over the first");
        Assert.AreEqual(Colors.Lime, page.Pixel(150, 50), "outside the clip, the first fill shows");
    }

    [TestMethod]
    [CoversNode("pdf-document-ast")]
    public async Task TheGraphicsStatesAlpha_ReachesThePaint()
    {
        var page = await ReadAsync("/A gs 1 0 0 rg 0 0 100 100 re f", resources: "/ExtGState << /A << /ca 0.5 >> >>");

        AssertNear(Color.FromRgb(255, 128, 128), page.Pixel(50, 150), "red at half its alpha over white paper");
    }

    [TestMethod]
    [CoversNode("pdf-document-ast")]
    public async Task AHiddenLayer_DrawsNothing()
    {
        var page = await ReadAsync("/OC /hidden BDC 1 0 0 rg 0 0 100 100 re f EMC 0 0 1 rg 0 0 20 20 re f",
            resources: "/Properties << /hidden 8 0 R >>",
            catalog: "/OCProperties << /OCGs [8 0 R] /D << /OFF [8 0 R] >> >>",
            extra: [(8, "<< /Type /OCG /Name (Hidden) >>")]);

        Assert.AreEqual(Colors.White, page.Pixel(50, 150), "the hidden layer's fill is not drawn");
        Assert.AreEqual(Colors.Blue, page.Pixel(10, 190), "what no layer holds is");
    }

    [TestMethod]
    [CoversNode("pdf-document-ast")]
    [CoversNode("pdf-render")]
    public async Task TwoLayersWithTheSameDictionary_AreShownAndHiddenApart()
    {
        // Objects 8 and 9 are the same dictionary, as a layout program's duplicated layer is; the configuration turns 9
        // off and leaves 8 on, so what is marked with 8 shows.
        var page = await ReadAsync("/OC /shown BDC 1 0 0 rg 0 0 100 100 re f EMC /OC /hidden BDC 0 0 1 rg 0 0 20 20 re f EMC",
            resources: "/Properties << /shown 8 0 R /hidden 9 0 R >>",
            catalog: "/OCProperties << /OCGs [8 0 R 9 0 R] /D << /ON [8 0 R] /OFF [9 0 R] >> >>",
            extra: [(8, "<< /Type /OCG /Name (Layer) >>"), (9, "<< /Type /OCG /Name (Layer) >>")]);

        Assert.AreEqual(Colors.Red, page.Pixel(50, 150), "the layer left on is drawn");
        Assert.AreEqual(Colors.Red, page.Pixel(10, 190), "the layer turned off is not, so nothing covers the first");
    }

    [TestMethod]
    [CoversNode("pdf-document-ast")]
    public async Task ThePagesWords_AreWhereItsStringsSetThem_ALineToALine()
    {
        var page = await ReadAsync("BT /F 12 Tf 20 150 Td (falcon) Tj 0 -30 Td (kestrel) Tj ET",
            resources: "/Font << /F << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >>");

        var lines = page.Drawn.Lines.ToList();
        CollectionAssert.AreEqual(new[] { "falcon", "kestrel" }, lines.Select(static line => string.Concat(line.Select(static piece => piece.Says))).ToArray());
        foreach (var piece in lines.SelectMany(static line => line))
            Assert.AreEqual(piece.Says, page.Source(piece.From), "each piece stands for the characters of the string that set it");

        // "falcon", 12 points tall, its baseline 50 down from the top.
        var inked = Enumerable.Range(20, 40).SelectMany(x => Enumerable.Range(38, 14).Select(y => page.Pixel(x, y))).Count(static c => c.R < 128);
        Assert.IsTrue(inked > 0, "a font the page only names is drawn in an installed face");
    }

    /// <summary>
    /// A font the page names but neither carries nor finds installed — a house face — is drawn in an installed face of the
    /// kind its descriptor asks for: a serif as Times is, a fixed-pitch face as Courier is, anything else as Helvetica is.
    /// The page gives its letters the widths those fonts' own metrics do, as a document set in them would.
    /// </summary>
    [TestMethod]
    [CoversNode("pdf-document-ast")]
    [CoversNode("pdf-render")]
    public async Task AFontFoundNowhere_IsDrawnInAFaceOfTheKindItsDescriptorAsksFor()
    {
        var kinds = new[]
        {
            (Flags: 34, Like: "Times-Roman", Widths: new[] { 722, 444, 778, 500, 500, 333, 500 }),
            (Flags: 33, Like: "Courier", Widths: new[] { 600, 600, 600, 600, 600, 600, 600 }),
            (Flags: 32, Like: "Helvetica", Widths: new[] { 722, 556, 833, 556, 556, 333, 556 }),
        };
        foreach (var (flags, like, widths) in kinds)
            CollectionAssert.AreEqual(Pixels((await Named(like, null, widths)).Picture), Pixels((await Named("HouseFace", flags, widths)).Picture),
                $"a house face of flags {flags} is drawn as {like} is");
    }

    /// <summary>A page saying <c>Hamburg</c> in a Type 1 font of <paramref name="name"/> it does not carry, its letters as wide
    /// as <paramref name="widths"/> say in turn, with a descriptor of <paramref name="flags"/> or none.</summary>
    private static Task<ReadPage> Named(string name, int? flags, int[] widths)
    {
        const string word = "Hamburg";
        var each = Enumerable.Range(32, 95).Select(code => word.IndexOf((char)code) is var at and >= 0 ? widths[at] : 500);
        var descriptor = flags is null ? "" : " /FontDescriptor 11 0 R";
        return ReadAsync($"BT /F 24 Tf 20 100 Td ({word}) Tj ET", resources: "/Font << /F 10 0 R >>",
            extra: [(10, $"<< /Type /Font /Subtype /Type1 /BaseFont /{name} /FirstChar 32 /LastChar 126 /Widths [{string.Join(' ', each)}]{descriptor} >>"),
                    (11, $"<< /Type /FontDescriptor /FontName /{name} /Flags {flags ?? 32} /FontBBox [0 -200 1000 900] /ItalicAngle 0 "
                         + "/Ascent 900 /Descent -200 /CapHeight 700 /StemV 80 >>")]);
    }

    [TestMethod]
    [CoversNode("pdf-document-ast")]
    [CoversNode("pdf-text-selection")]
    public async Task AWord_IsSelectableWhereItsGlyphsAre()
    {
        var page = await ReadAsync("BT /F 24 Tf 20 100 Td (peregrine) Tj ET",
            resources: "/Font << /F << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >>");

        // Helvetica's "pere" is 2001 thousandths of an em wide, its "g" 556: at 24 points the fifth letter's middle is 74.7 points
        // in, and its body about 6 points above the baseline, 100 down from the top.
        var dips = PdfPageMeasure.DipsPerPoint;
        var offset = page.Laid.OffsetAt(page.Laying(new LayoutPoint(74.7 * dips, 94 * dips))) - page.Offset("(peregrine)") - 1;

        Assert.IsTrue(offset is >= 3 and <= 5, $"a press on the fifth letter lands at {offset}, not on it");
    }

    [TestMethod]
    [CoversNode("pdf-links")]
    public async Task ALinkAnnotation_IsAnAreaThatFollowsItsTarget()
    {
        var page = await ReadAsync("0 0 1 rg 20 20 60 20 re f",
            page: "/Annots [5 0 R 6 0 R]",
            extra:
            [
                (5, "<< /Type /Annot /Subtype /Link /Rect [20 20 80 40] /A << /S /URI /URI (https://example.org/falcons) >> >>"),
                (6, "<< /Type /Annot /Subtype /Link /Rect [20 100 80 120] /Dest [3 0 R /XYZ 0 150 0] >>"),
            ]);

        var links = page.Drawn.Drawing.Links;
        Assert.AreEqual(2, links.Count);
        Assert.AreEqual("https://example.org/falcons", links[0].Address);
        Assert.AreEqual(160, links[0].Area.Y, 0.01, "its rectangle, 20..40 up from the bottom, is 160..180 down from the top of the page");
        Assert.AreEqual(1, links[1].Page, "a link within the document names the page it goes to");
        Assert.AreEqual(150, links[1].Top);

        // A press means what the pieces placed under it answer to, as every host of a layout tree reads it.
        var dips = PdfPageMeasure.DipsPerPoint;
        Assert.AreEqual("https://example.org/falcons", Pressed(page.Sheet, new LayoutPoint(50 * dips, 170 * dips)), "a press on the link follows it");
        Assert.AreEqual(new PdfPageLink(1, 150).Href, Pressed(page.Sheet, new LayoutPoint(50 * dips, 90 * dips)), "and on a link to a page, goes there");
    }

    /// <summary>What the one piece placed under <paramref name="at"/> that answers a click goes to.</summary>
    private static string? Pressed(LayoutPiece sheet, LayoutPoint at)
    {
        var answers = sheet.Placed().Where(placed => placed.Where.Contains(at) && placed.Piece.Acts?.Click is not null).ToList();
        Assert.AreEqual(1, answers.Count, $"one piece answers a press at {at}");
        return answers[0].Piece.Acts!.Click!.Target;
    }

    [TestMethod]
    [CoversNode("pdf-print")]
    public async Task APrintedPage_IsDrawnWholeOnTheSheet_AsLargeAsFits()
    {
        var path = TestTemp.CreateFile(".pdf");
        File.WriteAllBytes(path, Write("1 0 0 rg 0 0 200 200 re f", "", "", [], ""));
        try
        {
            using var session = await PdfSessions.OpenedAsync(path);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var sheet = new LayoutSize(400, 600);
                var surface = new NexaTextSurface { WrittenIn = "pdf", PdfResources = session.Resources, Document = session.Text };
                using var sheets = surface.Printable("square.pdf").LayAsync(new PrintSheet(sheet, 600), AvaloniaMedium.OnThisThread, CancellationToken.None)
                                          .GetAwaiter().GetResult()!;

                Assert.AreEqual(1, sheets.Count);
                // Painted as the printer paints it: the laid sheet, the whole of it, on white paper.
                var laid = sheets.SheetAsync(0, CancellationToken.None).AsTask().GetAwaiter().GetResult();
                using var painted = AvaloniaPainter.Painted(laid, new LayoutRect(0, 0, sheet.Width, sheet.Height), 1, Brushes.Black, Brushes.White)!;
                using var picture = SkiaPictures.Of(painted);

                // A square page on a tall sheet: as wide as the sheet, centred down it.
                var bounds = Inked(picture);
                Assert.AreEqual(400, bounds.Width, 1);
                Assert.AreEqual(100, bounds.Top, 1);
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>The box around every pixel of <paramref name="picture"/> that is not the white of the paper.</summary>
    private static LayoutRect Inked(SKBitmap picture)
    {
        var (left, top, right, bottom) = (picture.Width, picture.Height, 0, 0);
        for (var y = 0; y < picture.Height; y++)
        for (var x = 0; x < picture.Width; x++)
        {
            if (picture.GetPixel(x, y) == SKColors.White) continue;
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x + 1), Math.Max(bottom, y + 1));
        }

        return right <= left ? LayoutRect.Empty : new LayoutRect(left, top, right - left, bottom - top);
    }

    [TestMethod]
    [CoversNode("pdf-blend")]
    public async Task AMultipliedFill_DarkensWhatIsUnderIt_AndLeavesTheRestOfThePageAlone()
    {
        // Grey across the left half, then red multiplied across the bottom half: where they meet the red is darkened by
        // the grey; over white paper multiplying changes nothing, so the red there is red.
        var page = await ReadAsync("0.5 g 0 0 100 200 re f /M gs 1 0 0 rg 0 0 200 100 re f",
            resources: "/ExtGState << /M << /BM /Multiply >> >>");
        Assert.IsFalse(page.Omissions.Any(static omission => omission.Kind == PdfOmissionKind.BlendMode),
            "a blend on a page is composited, not reported");

        var multiplied = page.Pixel(50, 150);
        Assert.AreEqual(128, multiplied.R, 3, "red times grey");
        Assert.AreEqual(0, multiplied.G, 3);
        Assert.AreEqual(0, multiplied.B, 3);
        Assert.AreEqual(Colors.Red, page.Pixel(150, 150), "red times white is red");

        var grey = page.Pixel(50, 50);
        Assert.AreEqual(128, grey.R, 3, "above the red the grey is untouched");
        Assert.AreEqual(128, grey.G, 3);
    }

    [TestMethod]
    [CoversNode("pdf-blend")]
    public async Task AMultipliedFillOverAnother_IsTheProductOfBoth()
    {
        // Red multiplied across the bottom half, then grey multiplied across the left: where both lie, the grey's backdrop
        // is the red as it was composited, so the red is halved.
        var page = await ReadAsync("/M gs 1 0 0 rg 0 0 200 100 re f 0.5 g 0 0 100 200 re f",
            resources: "/ExtGState << /M << /BM /Multiply >> >>");

        var both = page.Pixel(50, 150);
        Assert.AreEqual(128, both.R, 3, "red times grey");
        Assert.AreEqual(0, both.G, 3);
        Assert.AreEqual(0, both.B, 3);
        Assert.AreEqual(Colors.Red, page.Pixel(150, 150), "the grey does not reach the right");

        var grey = page.Pixel(50, 50);
        Assert.AreEqual(128, grey.R, 3, "grey times white, above the red");
        Assert.AreEqual(128, grey.G, 3);
    }

    [TestMethod]
    [CoversNode("pdf-blend")]
    public async Task ABlendInsideABlendedGroup_IsCompositedOverWhatTheGroupHasPainted()
    {
        // A form multiplied onto the white page paints green, then multiplies grey across its left half: the grey's
        // backdrop is the green the form has painted, so the left half is a darker green, not grey.
        var page = await ReadAsync("/M gs /F Do",
            resources: "/ExtGState << /M << /BM /Multiply >> >> /XObject << /F 5 0 R >>",
            extra:
            [
                (5, "<< /Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency >> "
                    + "/Resources << /ExtGState << /M << /BM /Multiply >> >> >> /Length 54 >>\nstream\n"
                    + "0 1 0 rg 0 0 200 200 re f /M gs 0.5 g 0 0 100 200 re f\nendstream"),
            ]);

        var both = page.Pixel(50, 100);
        Assert.AreEqual(0, both.R, 3, "green times grey");
        Assert.AreEqual(128, both.G, 3);
        Assert.AreEqual(0, both.B, 3);
        Assert.AreEqual(Colors.Lime, page.Pixel(150, 100), "the grey does not reach the right");
    }

    [TestMethod]
    [CoversNode("pdf-blend")]
    [Timeout(60_000)]
    public async Task BlendsOverBlends_AreEachCompositedOnce()
    {
        // Thirty Multiply fills, each over all the others. Each is composited against a backdrop holding the ones before
        // it; composited again inside every later backdrop that would be 2^30 composites, drawn as they were made it is 30.
        var fills = string.Concat(Enumerable.Repeat("0.98 g 0 0 200 200 re f ", 30));
        var page = await ReadAsync("/M gs " + fills, resources: "/ExtGState << /M << /BM /Multiply >> >>");

        // 0.98 is 250 of 255, and each composite rounds to a byte: 141 where the exact product is 139.
        var grey = page.Pixel(100, 100);
        Assert.AreEqual(141, grey.R, 4, "white multiplied by 0.98 thirty times");
        Assert.AreEqual(grey.R, grey.G);
        Assert.AreEqual(grey.R, grey.B);
    }

    [TestMethod]
    [CoversNode("pdf-blend")]
    public async Task ABlend_SeesWhatThePageHasPainted_AndNotItsPaper()
    {
        // The page is a group of its own, laid on its paper only once it is whole: Color keeps the lightness of what is
        // beneath, so over the white the left half paints it stays white, and over bare paper the fill is its own colour.
        var page = await ReadAsync("1 g 0 0 100 200 re f /C gs 0.2 0.1 0.3 rg 0 0 200 200 re f",
            resources: "/ExtGState << /C << /BM /Color >> >>");

        Assert.AreEqual(Colors.White, page.Pixel(50, 100), "over painted white, Color keeps white's lightness");

        var bare = page.Pixel(150, 100);
        Assert.AreEqual(51, bare.R, 3, "over the paper, nothing lies beneath the blend");
        Assert.AreEqual(26, bare.G, 3);
        Assert.AreEqual(77, bare.B, 3);
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task AnImagesOwnSoftMask_TakesThePlaceOfTheGraphicsStatesMask()
    {
        // The graphics state's soft mask is a group that paints nothing, so it hides whatever it masks; the image carries a
        // soft mask of its own, wholly opaque, which masks it instead. A path painted under the same state stays hidden.
        var page = await ReadAsync("/M gs q 200 0 0 200 0 0 cm /Im Do Q 0 0 1 rg 0 0 50 50 re f",
            resources: "/XObject << /Im 5 0 R >> /ExtGState << /M << /SMask << /Type /Mask /S /Luminosity /G 7 0 R >> >> >>",
            extra:
            [
                (5, Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceRGB /BitsPerComponent 8 /SMask 6 0 R",
                    "FF0000FF0000FF0000FF0000>")),
                (6, Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8",
                    "FFFFFFFF>")),
                (7, "<< /Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency /CS /DeviceGray >> /Length 0 >>\nstream\n\nendstream"),
            ]);

        Assert.AreEqual(Colors.Red, page.Pixel(100, 100), "the image is masked by its own soft mask alone");
        Assert.AreEqual(Colors.Red, page.Pixel(25, 175), "the path under the state's mask is hidden");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task ASoftMaskFinerThanItsImage_IsDrawnAtItsOwnResolution()
    {
        // One red sample masked by two: the left one shows, the right one does not. Both are stretched over the same square,
        // so the left half of the page is red and the right half bare.
        var page = await ReadAsync("q 200 0 0 200 0 0 cm /Im Do Q",
            resources: "/XObject << /Im 5 0 R >>",
            extra:
            [
                (5, Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 /SMask 6 0 R",
                    "FF0000>")),
                (6, Stream("/Type /XObject /Subtype /Image /Width 2 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8",
                    "FF00>")),
            ]);

        // Drawn larger, the picture is smoothed a little either side of the mask's edge; well inside each half it is plain.
        var shown = page.Pixel(50, 100);
        Assert.IsTrue(shown is { R: > 250, G: < 6, B: < 6 }, $"where the mask shows the sample: {shown}");
        var hidden = page.Pixel(150, 100);
        Assert.IsTrue(hidden is { R: > 249, G: > 249, B: > 249 }, $"where the mask hides it: {hidden}");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    [DataRow("/DeviceRGB", "[0 0 0]", "000080" + "0000FF", 127, 127, 255, DisplayName = "blue, preblended with black")]
    [DataRow("/DeviceRGB", "[1 0 0]", "7F0080" + "0000FF", 127, 127, 255, DisplayName = "blue, preblended with red")]
    [DataRow("/DeviceGray", "[1]", "7F" + "00", 127, 127, 127, DisplayName = "black, preblended with white")]
    public async Task AnImagePreblendedWithItsMatte_DrawsItsTrueColourAtItsOpacity(string colourSpace, string matte, string hex, int r, int g, int b)
    {
        // The left sample is half opaque and was written mixed with the soft mask's matte by that half; the right is opaque.
        // Drawn as written over white paper, the left half would carry the matte as a fringe — blue over black, (127, 127, 191).
        var page = await ReadAsync("q 200 0 0 200 0 0 cm /Im Do Q",
            resources: "/XObject << /Im 5 0 R >>",
            extra:
            [
                (5, Stream($"/Type /XObject /Subtype /Image /Width 2 /Height 1 /ColorSpace {colourSpace} /BitsPerComponent 8 /SMask 6 0 R",
                    hex + ">")),
                (6, Stream($"/Type /XObject /Subtype /Image /Width 2 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 /Matte {matte}",
                    "80FF>")),
            ]);

        AssertNear(Color.FromRgb((byte)r, (byte)g, (byte)b), page.Pixel(40, 100), "the half-opaque sample, its matte taken out");
        var opaque = colourSpace == "/DeviceGray" ? Colors.Black : Color.FromRgb(0, 0, 255);
        AssertNear(opaque, page.Pixel(160, 100), "the opaque sample, which no matte is mixed into");
    }

    private const string JpxImage = "/Type /XObject /Subtype /Image /Width 2 /Height 2";

    [TestMethod]
    [CoversNode("pdf-render")]
    [DataRow(1, 1, 177, DisplayName = "opacity, /SMaskInData 1")]
    [DataRow(2, 1, 227, DisplayName = "premultiplied opacity, /SMaskInData 1")]
    [DataRow(1, 2, 227, DisplayName = "opacity, /SMaskInData 2: the colour preblended")]
    public async Task AJpegTwoThousandImagesOwnOpacity_IsItsSoftMask(int opacityType, int mode, int halfShownGreen)
    {
        // The sample's four pixels over the page's quadrants, on white paper: red opaque, blue wholly transparent, green half
        // opaque — lighter where its colour was preblended and is divided back up — and grey opaque.
        var page = await ReadAsync("q 200 0 0 200 0 0 cm /Im Do Q",
            resources: "/XObject << /Im 5 0 R >>",
            extra: [(5, JpxStream($"{JpxImage} /SMaskInData {mode}", Jpeg2000OpacitySample.Jp2((ushort)opacityType)))]);

        AssertNear(Color.FromRgb(255, 0, 0), page.Pixel(50, 50), "the opaque red");
        AssertNear(Colors.White, page.Pixel(150, 50), "the transparent blue shows the paper");
        AssertNear(Color.FromRgb(127, (byte)halfShownGreen, 127), page.Pixel(50, 150), "the half-opaque green");
        AssertNear(Color.FromRgb(64, 64, 64), page.Pixel(150, 150), "the opaque grey");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task WithoutSMaskInData_AJpegTwoThousandImagesOpacityIsLeftUnread_AndItsColourReadWhole()
    {
        // The opacity channel is neither the image's mask nor read as a fourth colour sample, which would put every pixel
        // after the first a sample out.
        var page = await ReadAsync("q 200 0 0 200 0 0 cm /Im Do Q",
            resources: "/XObject << /Im 5 0 R >>",
            extra: [(5, JpxStream(JpxImage, Jpeg2000OpacitySample.Jp2(1)))]);

        AssertNear(Color.FromRgb(255, 0, 0), page.Pixel(50, 50), "the red");
        AssertNear(Color.FromRgb(0, 0, 255), page.Pixel(150, 50), "the blue, opaque");
        AssertNear(Color.FromRgb(0, 100, 0), page.Pixel(50, 150), "the green, opaque");
        AssertNear(Color.FromRgb(64, 64, 64), page.Pixel(150, 150), "the grey");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task ABareCodestreamsOpacity_IsTheComponentPastItsColourSpace()
    {
        // A codestream marks none of its components: under /DeviceRGB, the fourth is the one past the colour.
        var page = await ReadAsync("q 200 0 0 200 0 0 cm /Im Do Q",
            resources: "/XObject << /Im 5 0 R >>",
            extra: [(5, JpxStream($"{JpxImage} /ColorSpace /DeviceRGB /BitsPerComponent 8 /SMaskInData 1", Jpeg2000OpacitySample.Codestream()))]);

        AssertNear(Color.FromRgb(255, 0, 0), page.Pixel(50, 50), "the opaque red");
        AssertNear(Colors.White, page.Pixel(150, 50), "the transparent blue shows the paper");
        AssertNear(Color.FromRgb(127, 177, 127), page.Pixel(50, 150), "the half-opaque green");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    [DataRow("", DisplayName = "colour space from the codestream")]
    [DataRow(" /ColorSpace /DeviceRGB", DisplayName = "/DeviceRGB")]
    public async Task ATwelveBitJpegTwoThousandImage_IsDrawnInItsColours(string colourSpace)
    {
        // Its depth is the codestream's, 12 bits, which no PDF image's own data is packed at: each pixel over a quadrant.
        var page = await ReadAsync("q 200 0 0 200 0 0 cm /Im Do Q",
            resources: "/XObject << /Im 5 0 R >>",
            extra: [(5, JpxStream(JpxImage + colourSpace, Jpeg2000TwelveBitSample.Codestream()))]);

        var colour = Jpeg2000TwelveBitSample.Colour;
        (int X, int Y, string Name)[] pixels = [(50, 50, "the red"), (150, 50, "the blue"), (50, 150, "the green"), (150, 150, "the grey")];
        for (var i = 0; i < pixels.Length; i++)
            AssertNear(Color.FromRgb(colour[i * 3], colour[i * 3 + 1], colour[i * 3 + 2]), page.Pixel(pixels[i].X, pixels[i].Y), pixels[i].Name);
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task AnSMask_TakesThePlaceOfTheOpacityInTheImagesData()
    {
        var page = await ReadAsync("q 200 0 0 200 0 0 cm /Im Do Q",
            resources: "/XObject << /Im 5 0 R >>",
            extra:
            [
                (5, JpxStream($"{JpxImage} /SMaskInData 1 /SMask 6 0 R", Jpeg2000OpacitySample.Jp2(1))),
                (6, Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8", "FFFFFFFF>")),
            ]);

        AssertNear(Color.FromRgb(0, 0, 255), page.Pixel(150, 50), "the blue, shown by the wholly opaque /SMask");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task TheOpacityInAnImagesData_TakesThePlaceOfTheGraphicsStatesMask()
    {
        // The graphics state's soft mask hides whatever it masks; the image's own opacity masks it instead. A path painted
        // under the same state stays hidden, over the image's half-opaque green.
        var page = await ReadAsync("/M gs q 200 0 0 200 0 0 cm /Im Do Q 0 0 1 rg 0 0 50 50 re f",
            resources: "/XObject << /Im 5 0 R >> /ExtGState << /M << /SMask << /Type /Mask /S /Luminosity /G 7 0 R >> >> >>",
            extra:
            [
                (5, JpxStream($"{JpxImage} /SMaskInData 1", Jpeg2000OpacitySample.Jp2(1))),
                (7, "<< /Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency /CS /DeviceGray >> /Length 0 >>\nstream\n\nendstream"),
            ]);

        AssertNear(Color.FromRgb(255, 0, 0), page.Pixel(50, 50), "the image is masked by its own opacity alone");
        AssertNear(Colors.White, page.Pixel(150, 50), "where its opacity is none");
        AssertNear(Color.FromRgb(127, 177, 127), page.Pixel(25, 175), "the path under the state's mask is hidden");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task AShadingThatStopsAtItsEnds_ReachesAcrossThePage_HoweverSmallItsUnits()
    {
        // A red-to-blue axis up the middle of the page, said in units of a hundred-thousandth of a point (as a document laid
        // out in EMUs says it): the band between its ends runs right across the page, not just near the axis.
        var page = await ReadAsync("q 0.00001 0 0 0.00001 0 0 cm /Sh sh Q",
            resources: "/Shading << /Sh << /ShadingType 2 /ColorSpace /DeviceRGB /Coords [10000000 0 10000000 20000000] "
                       + "/Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> /Extend [false false] >> >>");

        foreach (var x in new[] { 5, 100, 195 })
        {
            var halfway = page.Pixel(x, 100);
            Assert.AreEqual(128, halfway.R, 6, $"halfway up, at {x}, the shading is half red");
            Assert.AreEqual(0, halfway.G, 6);
            Assert.AreEqual(128, halfway.B, 6, "and half blue");
        }
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task AJoinPastTheMiterLimit_IsBevelled_AndOneWithinIt_KeepsItsMiter()
    {
        // One stroke 20 wide: up the left side, along the top, then back the way it came. Turning back at (170, 170) is a
        // join past any miter limit, which PDF bevels; cutting its miter off at the limit, as WPF would, leaves a spike
        // ten half-widths long running on to the right. The square corner at (30, 170) is within the limit: its miter
        // fills the corner out to (20, 180).
        var page = await ReadAsync("20 w 0 J 0 j 10 M 30 30 m 30 170 l 170 170 l 30 170 l S");

        Assert.AreEqual(Colors.White, page.Pixel(190, 30), "no spike runs on past where the stroke turns back");
        Assert.AreEqual(Colors.Black, page.Pixel(22, 22), "the square corner keeps its miter");
        Assert.AreEqual(Colors.Black, page.Pixel(100, 30), "the stroke itself is drawn");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task APatternSteppedToShowOnce_IsDrawnAsSharpAsItsCell()
    {
        // A cell black on its left half, stepped 99999 apart so it shows once, as a picture placed as a pattern is. Drawn as
        // a tile of that step it would be squeezed into one small picture and come out a grey blur.
        var page = await ReadAsync("/Pattern cs /P scn 0 0 200 200 re f",
            resources: "/Pattern << /P 5 0 R >>",
            extra:
            [
                (5, "<< /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 200 200] /XStep 99999 /YStep 99999 "
                    + "/Resources << >> /Length 20 >>\nstream\n0 g 0 0 100 200 re f\nendstream"),
            ]);

        Assert.AreEqual(Colors.Black, page.Pixel(50, 100), "the cell's black half");
        Assert.AreEqual(Colors.Black, page.Pixel(97, 100), "right up to its edge");
        Assert.AreEqual(Colors.White, page.Pixel(103, 100), "and none past it");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task AnIccBasedColour_IsDrawnThroughItsProfile()
    {
        // ProPhoto RGB's grey is lighter than sRGB's at the same numbers, its gamma being 1.8: drawn as its alternate,
        // DeviceRGB, it would be sRGB's 128.
        var prophoto = InstalledProfile("ProPhoto.icm");
        var page = await ReadAsync("/P cs 0.5 0.5 0.5 sc 0 0 200 200 re f",
            resources: "/ColorSpace << /P [/ICCBased 5 0 R] >>",
            extra: [(5, Stream("/N 3 /Alternate /DeviceRGB", Convert.ToHexString(prophoto) + ">"))]);

        var expected = ThroughWindows("ProPhoto.icm", 128);
        var drawn = page.Pixel(100, 100);
        Assert.IsTrue(expected > 140, $"ProPhoto's grey is lighter than sRGB's, not {expected}");
        Assert.AreEqual(expected, drawn.R, 2, "drawn as its profile converts it");
        Assert.AreEqual(expected, drawn.G, 2);
        Assert.AreEqual(expected, drawn.B, 2);
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task AnIccBasedImage_IsDrawnThroughItsProfile()
    {
        var prophoto = InstalledProfile("ProPhoto.icm");
        var page = await ReadAsync("q 200 0 0 200 0 0 cm /Im Do Q",
            resources: "/XObject << /Im 6 0 R >>",
            extra:
            [
                (5, Stream("/N 3 /Alternate /DeviceRGB", Convert.ToHexString(prophoto) + ">")),
                (6, Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace [/ICCBased 5 0 R] /BitsPerComponent 8",
                    "808080>")),
            ]);

        var expected = ThroughWindows("ProPhoto.icm", 128);
        Assert.AreEqual(expected, page.Pixel(100, 100).G, 2, "the image's samples go through its profile");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task ASpotColoursLabAlternate_IsDrawnInLab()
    {
        // A spot colour as Pantone's are written: its tint a Lab colour, in an ICCBased space whose profile is Lab and which
        // gives no Range. A full tint is L* 50, a* and b* 0: sRGB's mid grey, 119.
        var page = await ReadAsync("/S cs 1 sc 0 0 200 200 re f",
            resources: "/ColorSpace << /S [/Separation /Spot [/ICCBased 5 0 R] << /FunctionType 2 /Domain [0 1] "
                       + "/C0 [100 0 0] /C1 [50 0 0] /N 1 /Range [0 100 -128 127 -128 127] >>] >>",
            extra: [(5, Stream("/N 3", Convert.ToHexString(LabProfile()) + ">"))]);

        var drawn = page.Pixel(100, 100);
        Assert.AreEqual(119, drawn.R, 2, "L* 50 is sRGB's 119");
        Assert.AreEqual(119, drawn.G, 2);
        Assert.AreEqual(119, drawn.B, 2);
    }

    /// <summary>
    /// A triangle mesh (type 4) — two triangles making the page, red along its foot and blue along its head — is drawn with
    /// each triangle's colour varying between its corners: red at the foot, blue at the head, purple between.
    /// </summary>
    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task ATriangleMesh_IsShadedBetweenItsCorners()
    {
        var data = new List<byte>();
        void Vertex(int flag, double x, double y, byte r, byte b)
        {
            data.Add((byte)flag);
            data.AddRange(Coordinate(x));
            data.AddRange(Coordinate(y));
            data.AddRange([r, 0, b]);
        }

        Vertex(0, 0, 0, 255, 0);
        Vertex(0, Side, 0, 255, 0);
        Vertex(0, 0, Side, 0, 255);
        Vertex(1, Side, Side, 0, 255);

        AssertShadedFootToHead(await Meshed($"/ShadingType 4 /BitsPerFlag 8 {MeshFormat}", data));
    }

    /// <summary>
    /// A Coons patch mesh (type 6) — one patch the page's square, red at its two foot corners and blue at its two head
    /// corners — is drawn as the gradient between them, as the triangle mesh of the same corners is.
    /// </summary>
    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task ACoonsPatch_IsShadedBetweenItsCorners()
    {
        var data = new List<byte> { 0 };
        // The boundary from the first corner, up its left edge, along its head, down its right edge and back along its foot.
        (double X, double Y)[] boundary =
        [
            (0, 0), (0, Side / 3), (0, Side * 2 / 3), (0, Side), (Side / 3, Side), (Side * 2 / 3, Side),
            (Side, Side), (Side, Side * 2 / 3), (Side, Side / 3), (Side, 0), (Side * 2 / 3, 0), (Side / 3, 0),
        ];
        foreach (var (x, y) in boundary)
        {
            data.AddRange(Coordinate(x));
            data.AddRange(Coordinate(y));
        }

        data.AddRange([255, 0, 0, 0, 0, 255, 0, 0, 255, 255, 0, 0]);   // the corners at (0, 0), (0, 1), (1, 1) and (1, 0)

        AssertShadedFootToHead(await Meshed($"/ShadingType 6 /BitsPerFlag 8 {MeshFormat}", data));
    }

    /// <summary>A line drawn far thinner than a pixel — a diagram scaled down to fit its page, its lines a hundredth of a point
    /// wide — is drawn no thinner than a device-independent pixel, as renderers draw a hairline, rather than fading to white.</summary>
    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task ALineThinnerThanAPixel_IsDrawnAPixelWide()
    {
        var page = await ReadAsync("q 0.01 0 0 0.01 0 0 cm 1 w 0 0 0 RG 1000 10000 m 19000 10000 l S Q");

        var darkest = Enumerable.Range(97, 6).Min(y => (int)page.Pixel(100, y).R);
        Assert.IsTrue(darkest < 160, $"the line shows: its darkest is {darkest}, not near white");
    }

    /// <summary>An uncoloured tiling pattern (<c>/PaintType 2</c>) gives only shapes: it is painted in the colour the
    /// operands beside its name choose, here green, whatever its cell was drawn in.</summary>
    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task AnUncolouredPattern_IsPaintedInTheColourItsOperandsChoose()
    {
        const string cell = "0 0 20 20 re f";
        var page = await ReadAsync("/Cs cs 0 1 0 /P scn 0 0 200 200 re f",
            resources: "/ColorSpace << /Cs [/Pattern /DeviceRGB] >> /Pattern << /P 5 0 R >>",
            extra: [(5, $"<< /PatternType 1 /PaintType 2 /TilingType 1 /BBox [0 0 20 20] /XStep 40 /YStep 40 /Resources << >> "
                        + $"/Length {cell.Length} >>\nstream\n{cell}\nendstream")]);

        Assert.AreEqual(0, page.Omissions.Count, "an uncoloured pattern is drawn, not reported");
        var inCell = page.Pixel(10, 189);
        var between = page.Pixel(30, 169);
        Assert.IsTrue(inCell.G > 240 && inCell.R < 15 && inCell.B < 15, $"the cell is green, not {inCell}");
        Assert.IsTrue(between.R > 240 && between.G > 240 && between.B > 240, $"between cells the page shows, not {between}");
    }

    /// <summary>Pictures laid edge to edge — a formula exported as strips of pictures a pixel tall, set between pixels — meet
    /// with no seam: their edges are their pixels', and the paper does not show through between them.</summary>
    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task PicturesLaidEdgeToEdge_MeetWithNoSeam()
    {
        var strips = string.Concat(Enumerable.Range(0, 10).Select(i =>
            FormattableString.Invariant($"q 100 0 0 1 50 {100.5 + i} cm /Im Do Q ")));
        var page = await ReadAsync(strips, resources: "/XObject << /Im 5 0 R >>",
            extra: [(5, Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8", "00>"))]);

        for (var y = 92; y <= 97; y++)
            Assert.IsTrue(page.Pixel(100, y).R < 20, $"row {y} is the strips' black, not {page.Pixel(100, y)}");
    }

    /// <summary>How the test meshes write their vertices: 16-bit coordinates across the page, 8-bit RGB.</summary>
    private static readonly string MeshFormat =
        $"/ColorSpace /DeviceRGB /BitsPerCoordinate 16 /BitsPerComponent 8 /Decode [0 {Side} 0 {Side} 0 1 0 1 0 1]";

    private static byte[] Coordinate(double value)
    {
        var raw = (ushort)Math.Round(value / Side * ushort.MaxValue);
        return [(byte)(raw >> 8), (byte)raw];
    }

    /// <summary>A page that is nothing but the mesh shading of <paramref name="dictionary"/> and <paramref name="data"/>.</summary>
    private static Task<ReadPage> Meshed(string dictionary, List<byte> data) =>
        ReadAsync("/Sh sh", resources: "/Shading << /Sh 5 0 R >>",
            extra: [(5, Stream(dictionary, Convert.ToHexString([.. data]) + ">"))]);

    private static void AssertShadedFootToHead(ReadPage page)
    {
        Assert.AreEqual(0, page.Omissions.Count, "a mesh is drawn, not reported");

        var foot = page.Pixel(100, 197);
        var middle = page.Pixel(100, 100);
        var head = page.Pixel(100, 2);
        Assert.IsTrue(foot.R > 240 && foot.B < 15, $"red at the foot, not {foot}");
        Assert.IsTrue(head.B > 240 && head.R < 15, $"blue at the head, not {head}");
        Assert.AreEqual(128, middle.R, 6, $"half red half way, not {middle}");
        Assert.AreEqual(128, middle.B, 6, $"half blue half way, not {middle}");
        Assert.AreEqual(0, middle.G, 2);
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task ALuminosityMasksBackdrop_IsInItsGroupsColourSpace()
    {
        // The mask's group paints nothing, so the mask is the luminosity of its backdrop alone: ProPhoto's mid grey, lighter
        // than the 128 the same numbers make in DeviceRGB. Red at that alpha over the white page leaves green and blue at
        // what the alpha does not cover.
        var prophoto = InstalledProfile("ProPhoto.icm");
        var page = await ReadAsync("/M gs 1 0 0 rg 0 0 200 200 re f",
            resources: "/ExtGState << /M << /SMask << /Type /Mask /S /Luminosity /G 6 0 R /BC [0.5 0.5 0.5] >> >> >>",
            extra:
            [
                (5, Stream("/N 3 /Alternate /DeviceRGB", Convert.ToHexString(prophoto) + ">")),
                (6, "<< /Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency /CS [/ICCBased 5 0 R] >> "
                    + "/Length 0 >>\nstream\n\nendstream"),
            ]);

        var luminosity = ThroughWindows("ProPhoto.icm", 128);
        Assert.AreEqual(255 - luminosity, page.Pixel(100, 100).G, 3, "the backdrop is ProPhoto's grey");
    }

    [TestMethod]
    [CoversNode("pdf-render")]
    public async Task AMasksTransferFunction_RemapsItsLevels_WhereItsGroupPaintsAndWhereItDoesNot()
    {
        // The mask's group paints its left half white, and its transfer function inverts: white masks out, and the black
        // backdrop everywhere the group paints nothing masks in. Red over the page shows on the right only.
        var page = await ReadAsync("/M gs 1 0 0 rg 0 0 200 200 re f",
            resources: "/ExtGState << /M << /SMask << /Type /Mask /S /Luminosity /G 6 0 R /TR 7 0 R >> >> >>",
            extra:
            [
                (6, "<< /Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency /CS /DeviceGray >> /Length 22 >>\nstream\n1 g 0 0 100 200 re f\nendstream"),
                (7, "<< /FunctionType 4 /Domain [0 1] /Range [0 1] /Length 13 >>\nstream\n{1 exch sub}\nendstream"),
            ]);

        Assert.AreEqual(Colors.White, page.Pixel(50, 100), "the group's white, inverted, hides the red");
        Assert.AreEqual(Colors.Red, page.Pixel(150, 100), "the black backdrop, inverted, shows it");
        Assert.AreEqual(0, page.Omissions.Count, "a transfer function is drawn, not reported");
    }

    /// <summary>An image stream whose samples are written as hex, so the document stays text.</summary>
    private static string Stream(string dictionary, string hex) =>
        $"<< {dictionary} /Filter /ASCIIHexDecode /Length {hex.Length} >>\nstream\n{hex}\nendstream";

    /// <summary>A JPEG 2000 image stream: its data as it is, a byte a character, as <see cref="Write"/> writes the file.</summary>
    private static string JpxStream(string dictionary, byte[] data) =>
        $"<< {dictionary} /Filter /JPXDecode /Length {data.Length} >>\nstream\n{Encoding.Latin1.GetString(data)}\nendstream";

    /// <summary>Within a few levels of <paramref name="expected"/> in each channel, as a picture drawn larger and smoothed is.</summary>
    private static void AssertNear(Color expected, Color actual, string what) =>
        Assert.IsTrue(Math.Abs(expected.R - actual.R) <= 4 && Math.Abs(expected.G - actual.G) <= 4 && Math.Abs(expected.B - actual.B) <= 4,
            $"{what}: {actual}, not {expected}");

    /// <summary>A profile Windows installs, which a test of colour management converts through.</summary>
    private static byte[] InstalledProfile(string name)
    {
        var path = Path.Combine(Environment.SystemDirectory, "spool", "drivers", "color", name);
        if (!File.Exists(path)) Assert.Inconclusive($"Windows has no {name} here");
        return File.ReadAllBytes(path);
    }

    /// <summary>
    /// A grey of <paramref name="level"/> in the RGB of the profile Windows installs as <paramref name="name"/>, in sRGB as Skia's colour
    /// management converts it: one channel, the three being equal.
    /// </summary>
    private static byte ThroughWindows(string name, byte level)
    {
        using var profile = SKColorSpace.CreateIcc(File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "spool", "drivers", "color", name)))
                            ?? throw new InvalidDataException($"{name} is no profile Skia reads");
        using var grey = new SKBitmap(new SKImageInfo(1, 1, SKColorType.Bgra8888, SKAlphaType.Opaque, profile));
        Marshal.Copy(new[] { level, level, level, (byte)255 }, 0, grey.GetPixels(), 4);

        var bgra = new byte[4];
        var pinned = GCHandle.Alloc(bgra, GCHandleType.Pinned);
        try
        {
            using var pixels = grey.PeekPixels();
            pixels.ReadPixels(new SKImageInfo(1, 1, SKColorType.Bgra8888, SKAlphaType.Opaque, SKColorSpace.CreateSrgb()), pinned.AddrOfPinnedObject(), 4);
        }
        finally
        {
            pinned.Free();
        }

        return bgra[1];
    }

    /// <summary>
    /// A Lab profile that leaves Lab as it is, as a Lab spot colour's alternate carries one: its header, a copyright, a
    /// description, the D50 white point, and one eight-bit table from Lab to Lab that serves both ways (ICC.1:2001, 6.5.7).
    /// </summary>
    private static byte[] LabProfile()
    {
        var lut = new byte[48 + 3 * 256 + 8 * 3 + 3 * 256];
        Encoding.ASCII.GetBytes("mft1").CopyTo(lut, 0);
        lut[8] = 3;
        lut[9] = 3;
        lut[10] = 2;
        for (var i = 0; i < 3; i++) BinaryPrimitives.WriteInt32BigEndian(lut.AsSpan(12 + 16 * i), 0x10000);
        for (var c = 0; c < 3; c++)
        for (var s = 0; s < 256; s++)
        {
            lut[48 + c * 256 + s] = (byte)s;
            lut[48 + 3 * 256 + 8 * 3 + c * 256 + s] = (byte)s;
        }
        for (var corner = 0; corner < 8; corner++)
        for (var c = 0; c < 3; c++)
            lut[48 + 3 * 256 + corner * 3 + c] = (byte)((corner >> (2 - c) & 1) * 255);

        var copyright = new byte[8 + 5];
        Encoding.ASCII.GetBytes("text").CopyTo(copyright, 0);
        Encoding.ASCII.GetBytes("none").CopyTo(copyright, 8);

        var description = new byte[12 + 4 + 4 + 4 + 2 + 1 + 67];
        Encoding.ASCII.GetBytes("desc").CopyTo(description, 0);
        BinaryPrimitives.WriteUInt32BigEndian(description.AsSpan(8), 4);
        Encoding.ASCII.GetBytes("Lab").CopyTo(description, 12);

        var white = new byte[20];
        Encoding.ASCII.GetBytes("XYZ ").CopyTo(white, 0);
        D50(white.AsSpan(8));

        (string Tag, byte[] Data)[] data = [("cprt", copyright), ("desc", description), ("wtpt", white), ("A2B0", lut)];
        var tags = new[] { "cprt", "desc", "wtpt", "A2B0", "B2A0" };
        var places = new Dictionary<string, (int Offset, int Length)>();
        var at = 128 + 4 + 12 * tags.Length;
        foreach (var (tag, bytes) in data)
        {
            places[tag] = (at, bytes.Length);
            at += (bytes.Length + 3) & ~3;
        }
        places["B2A0"] = places["A2B0"];

        var profile = new byte[at];
        BinaryPrimitives.WriteUInt32BigEndian(profile, (uint)at);
        profile[8] = 2;
        profile[9] = 0x10;
        Encoding.ASCII.GetBytes("spacLab Lab ").CopyTo(profile, 12);
        Encoding.ASCII.GetBytes("acsp").CopyTo(profile, 36);
        D50(profile.AsSpan(68));
        BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(128), (uint)tags.Length);
        for (var i = 0; i < tags.Length; i++)
        {
            var entry = profile.AsSpan(132 + 12 * i);
            Encoding.ASCII.GetBytes(tags[i]).CopyTo(entry);
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], (uint)places[tags[i]].Offset);
            BinaryPrimitives.WriteUInt32BigEndian(entry[8..], (uint)places[tags[i]].Length);
        }
        foreach (var (tag, bytes) in data) bytes.CopyTo(profile, places[tag].Offset);
        return profile;

        static void D50(Span<byte> xyz)
        {
            BinaryPrimitives.WriteInt32BigEndian(xyz, 63190);
            BinaryPrimitives.WriteInt32BigEndian(xyz[4..], 65536);
            BinaryPrimitives.WriteInt32BigEndian(xyz[8..], 54061);
        }
    }

    // ── Writing, reading and drawing a one-page document ────────────────────────────

    /// <summary>
    /// A page as the reader reads and draws it: drawn by the engine with every picture it draws, laid as the reader shows it,
    /// painted one pixel a point, and its text as the document writes it from <see cref="Start"/>.
    /// </summary>
    private sealed record ReadPage(PdfDrawnPage Drawn, LayoutPiece Sheet, Laid Laid, LayoutPoint Standing, SKBitmap Picture, string Written, int Start)
    {
        /// <summary>Where <paramref name="onPage"/>, a point on the page, stands in what was laid, where the page stands where its builder put it.</summary>
        public LayoutPoint Laying(LayoutPoint onPage) => new(Standing.X + onPage.X, Standing.Y + onPage.Y);
        public IReadOnlyList<PdfOmission> Omissions => Drawn.Drawing.Omissions;

        /// <summary>The pixel at <paramref name="x"/>, <paramref name="y"/> — the page's own point, counted down from its top.</summary>
        public Color Pixel(int x, int y)
        {
            var pixel = Picture.GetPixel(x, y);
            return Color.FromRgb(pixel.Red, pixel.Green, pixel.Blue);
        }

        /// <summary>The text written at <paramref name="place"/> of the page drawn alone, which counts from where the page starts.</summary>
        public string Source(SourcePlace place) => Written.Substring(place.Start, place.Length);

        /// <summary>Where in the document the page first writes <paramref name="text"/>.</summary>
        public int Offset(string text) => Start + Written.IndexOf(text, StringComparison.Ordinal);
    }

    private static async Task<ReadPage> ReadAsync(string content, string resources = "", string catalog = "",
        (int Number, string Body)[]? extra = null, string page = "")
    {
        var path = TestTemp.CreateFile(".pdf");
        File.WriteAllBytes(path, Write(content, resources, catalog, extra ?? [], page));
        try
        {
            using var session = await PdfSessions.OpenedAsync(path);
            var pages = session.Pages;
            var drawn = await PdfSessions.DrawnAsync(session, 0, CancellationToken.None);
            var picture = await PdfPagePainter.PaintedAsync(session, pages, 0, (int)Side, CancellationToken.None);
            Assert.IsNotNull(picture, "the page draws");

            var (start, _) = pages.Objects.PageStretch(0);
            // The page's own sheet, as large as the page: where its pieces stand is where they stand on the page.
            var points = pages.Size(0);
            var area = new LayoutSize(points.Width * PdfPageMeasure.DipsPerPoint, points.Height * PdfPageMeasure.DipsPerPoint);
            var print = new ContentPrint("page", pages.Document, AvaloniaStyles.Light, new ContentInputs(PdfResources: session.Resources), PdfParser.Language);
            using var sheets = print.Lay(area, AvaloniaMedium.OnThisThread);
            var sheet = await sheets.SheetAsync(0, CancellationToken.None);

            // And the page laid alone, as the engine lays it for that sheet, for what asks its layout where a press lands.
            var laid = print.LaidPage(0, area.Width, AvaloniaMedium.OnThisThread, CancellationToken.None);
            var standing = laid.Root.Placed().Single(static placed => placed.Piece.PageOn is not null).Where.Location;

            return new ReadPage(drawn, sheet, laid, standing, SkiaPictures.Of(picture!), PdfSessions.Written(pages, 0), start);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>One page of <paramref name="content"/>, with a cross-reference table that says where every object is.</summary>
    private static byte[] Write(string content, string resources, string catalog, (int Number, string Body)[] extra, string page)
    {
        var objects = new List<(int Number, string Body)>
        {
            (1, $"<< /Type /Catalog /Pages 2 0 R {catalog} >>"),
            (2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            (3, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Side} {Side}] /Resources << {resources} >> /Contents 4 0 R {page} >>"),
            (4, $"<< /Length {Encoding.Latin1.GetByteCount(content)} >>\nstream\n{content}\nendstream"),
        };
        objects.AddRange(extra);
        objects.Sort(static (a, b) => a.Number.CompareTo(b.Number));

        var pdf = new StringBuilder("%PDF-1.7\n");
        var offsets = new SortedDictionary<int, int>();
        foreach (var (number, body) in objects)
        {
            offsets[number] = Encoding.Latin1.GetByteCount(pdf.ToString());
            pdf.Append($"{number} 0 obj\n{body}\nendobj\n");
        }

        var xref = Encoding.Latin1.GetByteCount(pdf.ToString());
        var size = offsets.Keys.Max() + 1;
        pdf.Append($"xref\n0 {size}\n0000000000 65535 f \n");
        for (var n = 1; n < size; n++)
            pdf.Append(offsets.TryGetValue(n, out var at) ? $"{at:D10} 00000 n \n" : "0000000000 65535 f \n");
        pdf.Append($"trailer\n<< /Size {size} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }

    /// <summary>Every pixel of <paramref name="picture"/>, so two pictures are compared whole.</summary>
    private static byte[] Pixels(SKBitmap picture) => SkiaPictures.Bgra(picture, picture.Width, picture.Height);
}
