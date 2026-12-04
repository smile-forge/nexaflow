using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Printing;

/// <summary>
/// A PDF on paper, printed as everything is: laid by the engine through the language's own builder, a page to a sheet, each drawn whole and as
/// large as the sheet holds it, centred — and a page drawn before a picture on it had arrived, printed once it has.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("pdf-print")]
public class PdfPaperTests
{
    private const string Shared = "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n1 0 obj\n<< /Type /Catalog >>\nendobj\n";

    /// <summary>A page as wide as it is tall twice over, and one turned on its side.</summary>
    private static readonly string Two = Shared
        + Page(1, 10, "/MediaBox [0 0 300 150]", "0 0 1 rg 10 10 50 20 re f")
        + Page(2, 20, "/MediaBox [0 0 300 150] /Rotate 90", "");

    /// <summary>A page drawing a picture: object 30, a pixel stretched over a square.</summary>
    private static readonly string Pictured = Shared
        + Page(1, 10, "/MediaBox [0 0 300 200] /Resources << /XObject << /Im 30 0 R >> >>", "q 100 0 0 100 0 0 cm /Im Do Q")
        + "30 0 obj\n<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Length 3 >>\nstream\nabc\nendstream\nendobj\n";

    /// <summary>The printable area of a sheet: as wide as the first page, laid, and twice as tall.</summary>
    private static readonly LayoutSize Area = new(400, 400);

    [TestMethod]
    public void EachPageIsASheetOfItsOwn_WholeAndAsLargeAsTheSheetHoldsIt_Centred() => UiThread.Run(() =>
    {
        using var sheets = Printed(Two, inputs: null);

        Assert.AreEqual(2, sheets.Count, "a sheet to each page");

        // 300 by 150 points is 400 by 200 laid: as wide as the sheet, and halfway down it.
        var wide = Page(sheets, 0);
        Assert.AreEqual(1.0, wide.Piece.Painting?.Scale ?? 1, 1e-9);
        Assert.AreEqual(new LayoutPoint(0, 100), wide.Where.Location);

        // Turned, it is 200 by 400: as tall as the sheet, and halfway across it.
        var turned = Page(sheets, 1);
        Assert.AreEqual(1.0, turned.Piece.Painting?.Scale ?? 1, 1e-9);
        Assert.AreEqual(new LayoutPoint(100, 0), turned.Where.Location);
    });

    [TestMethod]
    public void APageDrawnBeforeAPictureOnItArrived_IsPrintedOnceItHas() => UiThread.Run(() =>
    {
        var resources = new ArrivingPictures();
        using var sheets = Printed(Pictured, new ContentInputs(PdfResources: resources));

        // The printer asks for a sheet on its own thread and waits; the picture arrives without it.
        _ = Task.Run(async () =>
        {
            await Task.Delay(200);
            resources.LetThrough();
        });

        var sheet = sheets.SheetAsync(0, CancellationToken.None).AsTask().GetAwaiter().GetResult();

        Assert.IsTrue(sheet.Placed().Any(placed => placed.Piece.Marks.ToArray().OfType<PictureMark>().Any()), "the sheet draws the picture");
    });

    /// <summary><paramref name="text"/>, a PDF as its reader writes it out, laid for sheets of <see cref="Area"/>.</summary>
    private static IPrintedSheets Printed(string text, ContentInputs? inputs) =>
        new ContentPrint("Pages", ContentDocument.Of(text), WpfStyles.Light, inputs, PdfParser.Language).Lay(Area, WpfMedium.OnThisThread);

    /// <summary>The page set on sheet <paramref name="index"/>, and where it stands on it.</summary>
    private static (LayoutPiece Piece, LayoutRect Where) Page(IPrintedSheets sheets, int index) =>
        sheets.SheetAsync(index, CancellationToken.None).AsTask().GetAwaiter().GetResult().Placed()
              .Single(placed => placed.Piece.Kind == PrintPieces.Page);

    private static string Page(int number, int @object, string entries, string content) =>
        $"%%Page {number}\n{@object} 0 obj\n<< /Type /Page {entries} /Contents {@object + 1} 0 R >>\nendobj\n"
        + $"{@object + 1} 0 obj\n<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n";

    /// <summary>Whoever read the document: a picture is on its way until it is let through, and is then a pixel of red.</summary>
    private sealed class ArrivingPictures : IPdfResources
    {
        private readonly TaskCompletionSource _settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile PdfRaster? _picture;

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
}
