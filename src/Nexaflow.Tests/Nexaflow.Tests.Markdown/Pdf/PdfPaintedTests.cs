using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Pdf;

/// <summary>
/// What a page of a PDF written as text draws: its size as shown, every glyph where its text puts it and saying what its font says,
/// every path in its paint — worked out from the page's operations and what whoever read the document answers of its fonts.
/// </summary>
[TestClass]
[CoversNode("pdf-document-ast")]
public class PdfPaintedTests
{
    [TestMethod]
    public void TextIsSetWhereThePageSays_AndSaysWhatItsFontSays()
    {
        var page = Painted(PdfParserTests.OnePage, new Resources());
        var text = Everything(page.Content).OfType<PdfDrawnText>().Single();

        Assert.AreEqual("the peregrine stoops on prey", text.Text);

        // 20 150 in the page's own space, 200 high, is 20 50 down from its top; each glyph half its 14 point size wide.
        var first = text.Glyphs[0].ToPage.Transform(new LayoutPoint(0, 0));
        var second = text.Glyphs[1].ToPage.Transform(new LayoutPoint(0, 0));
        Assert.AreEqual(20, first.X, 1e-9);
        Assert.AreEqual(50, first.Y, 1e-9);
        Assert.AreEqual(27, second.X, 1e-9);
        Assert.AreEqual(50, second.Y, 1e-9);
    }

    [TestMethod]
    public void EachGlyphSaysWhichCharactersOfItsStringWroteIt()
    {
        var page = Painted(PdfParserTests.OnePage, new Resources());
        var glyphs = Everything(page.Content).OfType<PdfDrawnText>().Single().Glyphs;

        var written = glyphs[4].Written!.Print();
        Assert.AreEqual("p", written.Substring(glyphs[4].Spelled.Start, glyphs[4].Spelled.Length));
    }

    [TestMethod]
    public void APageIsItsMediaBox_TurnedByItsRotation()
    {
        var upright = Painted(Page("/MediaBox [0 0 300 200]", "0 0 1 rg 10 10 50 20 re f"), null);
        var turned = Painted(Page("/MediaBox [0 0 300 200] /Rotate 90", "0 0 1 rg 10 10 50 20 re f"), null);

        Assert.AreEqual(new LayoutSize(300, 200), upright.Size);
        Assert.AreEqual(new LayoutSize(200, 300), turned.Size);
    }

    [TestMethod]
    public void APathIsFilledInItsColour_WhereThePageSays()
    {
        var page = Painted(Page("/MediaBox [0 0 300 200]", "0 0 1 rg 10 10 50 20 re f"), null);
        var path = Everything(page.Content).OfType<PdfDrawnPath>().Single();

        Assert.AreEqual(new PdfFillColour(LayoutColor.Of(0, 0, 255)), path.Fill);
        Assert.IsNull(path.Stroke);
        Assert.AreEqual(new LayoutRect(10, 170, 50, 20), path.Bounds);
    }

    [TestMethod]
    public void TextOffThePage_IsNoPartOfIt()
    {
        var page = Painted(Page("/MediaBox [0 0 300 200] /Resources << /Font << /F1 5 0 R >> >>", "BT /F1 14 Tf 900 900 Td (far away) Tj ET"),
                           new Resources());

        Assert.IsFalse(Everything(page.Content).OfType<PdfDrawnText>().Any());
    }

    [TestMethod]
    public void AFontNobodyReads_IsSaidToBeMissing()
    {
        var page = Painted(Page("/MediaBox [0 0 300 200]", "BT /F9 14 Tf 20 150 Td (lost) Tj ET"), new Resources());

        Assert.IsTrue(page.Omissions.Any(static omission => omission.Kind == PdfOmissionKind.MissingResource));
    }

    [TestMethod]
    public void TextOpeningWithASpace_IsFilledAsItsRenderingModeSays()
    {
        var page = Painted(Page("/MediaBox [0 0 300 200] /Resources << /Font << /F1 5 0 R >> >>", "BT /F1 14 Tf 20 150 Td [( ) -3400 (word)] TJ ET"),
                           new Resources());
        var texts = Everything(page.Content).OfType<PdfDrawnText>().ToList();

        StringAssert.Contains(string.Concat(texts.Select(static text => text.Text)), "word");
        Assert.IsTrue(texts.All(static text => text.Fill == new PdfFillColour(LayoutColor.Of(0, 0, 0))), "a space that leaves no ink, and what follows it, filled");
    }

    [TestMethod]
    public void AType3GlyphShowingTextInAFontOfItsOwn_LeavesTheShowingAsItWas()
    {
        const string source =
            "%NFPDF-1\n%%Shared\n5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n"
            + "6 0 obj\n<< /Type /Font /Subtype /Type3 /FontMatrix [0.001 0 0 0.001 0 0] /CharProcs << /a 7 0 R /b 8 0 R >> "
            + "/Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n"
            + "7 0 obj\n<< /Length 23 >>\nstream\nBT /F1 1000 Tf (x) Tj ET\nendstream\nendobj\n"
            + "8 0 obj\n<< /Length 23 >>\nstream\nBT /F1 1000 Tf (y) Tj ET\nendstream\nendobj\n"
            + "%%Page 1\n3 0 obj\n<< /Type /Page /MediaBox [0 0 300 200] /Resources << /Font << /T3 6 0 R >> >> /Contents 4 0 R >>\nendobj\n"
            + "4 0 obj\n<< /Length 33 >>\nstream\nBT /T3 10 Tf 20 150 Td (ab) Tj ET\nendstream\nendobj\n";

        var texts = Everything(Painted(source, new Resources()).Content).OfType<PdfDrawnText>().Select(static text => text.Text).ToList();

        CollectionAssert.AreEquivalent(new[] { "x", "y", "ab" }, texts, "each glyph's own text, and the showing one run of the glyphs it set");
    }

    /// <summary>One page, its dictionary's entries and its content as given, over a shared Helvetica numbered 5.</summary>
    private static string Page(string entries, string content) =>
        "%NFPDF-1\n%%Shared\n5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n%%Page 1\n"
        + $"3 0 obj\n<< /Type /Page {entries} /Contents 4 0 R >>\nendobj\n"
        + $"4 0 obj\n<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n";

    private static PdfPageDrawing Painted(string source, IPdfResources? resources)
    {
        var tree = PdfParser.Parse(source);
        var painted = new PdfPainted(resources, PdfObjects.Of(ContentDocument.Of(source))).Run(tree);

        return painted.Children.OfType<PdfDrawnPage>().Single().Drawing;
    }

    private static IEnumerable<PdfDrawn> Everything(PdfDrawn drawn) =>
        drawn is PdfDrawing group ? group.Children.SelectMany(Everything).Prepend(group) : [drawn];

    /// <summary>Whoever read the document: every font a square glyph half an em wide, each byte a letter.</summary>
    private sealed class Resources : IPdfResources
    {
        public event EventHandler? Arrived { add { } remove { } }

        public long PicturesArrived => 0;

        public Task SettledAsync(CancellationToken ct) => Task.CompletedTask;

        public IPdfFont? Font(string font) => font switch
        {
            "5 0 R" => new SquareFont(),
            "6 0 R" => new ProcedureFont(),
            _ => null,
        };

        public PdfRaster? Picture(string picture, long begun) => null;

        public PdfRaster? Inline(string dictionary, string data, string? colourSpace, long begun) => null;

        public LayoutColor Colour(string space, ReadOnlySpan<double> components) => LayoutColor.Of(0, 0, 0);

        public PdfSmooth? Shading(string shading) => null;

        public byte[]? Transfer(string function) => null;

        public void Reading(PdfObjects objects)
        {
        }
    }

    private sealed class SquareFont : IPdfFont
    {
        public string Name => "Square";

        public bool Vertical => false;

        public LayoutMatrix FontMatrix => new(0.001, 0, 0, 0.001, 0, 0);

        public double Ascent => 0.8;

        public double Descent => -0.2;

        public int Code(ReadOnlySpan<byte> bytes, out int code)
        {
            code = bytes[0];
            return 1;
        }

        public PdfGlyphShape Glyph(int code)
        {
        if (code == ' ') return new PdfGlyphShape(null, " ", 0.5);

            var square = new PdfContour.Writer();
            square.Rectangle(0, 0, 0.5, 0.5);

            return new PdfGlyphShape(square.Take(), ((char)code).ToString(), 0.5);
        }

        public string? Procedure(int code) => null;
    }

    /// <summary>A Type 3 font: every glyph drawn by the procedure its letter names, half an em wide.</summary>
    private sealed class ProcedureFont : IPdfFont
    {
        public string Name => "Procedures";

        public bool Vertical => false;

        public LayoutMatrix FontMatrix => new(0.001, 0, 0, 0.001, 0, 0);

        public double Ascent => 0.8;

        public double Descent => -0.2;

        public int Code(ReadOnlySpan<byte> bytes, out int code)
        {
            code = bytes[0];
            return 1;
        }

        public PdfGlyphShape Glyph(int code) => new(null, ((char)code).ToString(), 0.5);

        public string? Procedure(int code) => ((char)code).ToString();
    }
}
