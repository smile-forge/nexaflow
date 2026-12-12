using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Odt;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Odt;

/// <summary>
/// What an OpenDocument draws beside its words: a shape neither filled nor outlined drawing nothing, a shape turned by its transform standing
/// turned, a frame holding the same thing several ways drawn as the first it can be, a page's header written where its layout says nothing of
/// headers, and a picture behind a box tiled, stretched or set once as its style says.
/// </summary>
[TestClass]
[CoversNode("odt-drawing")]
public class OdtShapesTests
{
    private const string Head =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" "
        + "xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" "
        + "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" xmlns:svg=\"urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0\" "
        + "xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" office:version=\"1.3\">";

    /// <summary>A document of the sample's styles and a content part of <paramref name="automatic"/> styles and <paramref name="body"/>.</summary>
    private static string Document(string automatic, string body, string? styles = null) =>
        (styles ?? OdtTexts.Styles) + "\n" + Head + "<office:automatic-styles>" + automatic + "</office:automatic-styles><office:body><office:text>"
        + body + "</office:text></office:body></office:document-content>";

    private static Laid Lay(string source, Func<string, LayoutPicture?>? pictures = null) =>
        Laying.Lay(OdtParser.Language, source, 900, AvaloniaStyles.Light, inputs: pictures is null ? null : new Nexaflow.Markdown.Engine.ContentInputs(Pictures: pictures));

    private static IEnumerable<LayoutPiece> Pieces(Laid laid) => laid.Root.SelfAndDescendants();

    private static IEnumerable<LayoutMark> Marks(LayoutPiece piece) => piece.Marks.ToArray();

    /// <summary>A picture <paramref name="wide"/> by <paramref name="tall"/> pixels, as a document's picture is handed to the builder.</summary>
    private static LayoutPicture Picture(int wide, int tall) =>
        new AvaloniaPicture(new WriteableBitmap(new PixelSize(wide, tall), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul));

    [TestMethod]
    public void AShapeNeitherFilledNorOutlined_DrawsNothing()
    {
        var laid = Lay(Document(
            "<style:style style:name=\"gr1\" style:family=\"graphic\"><style:graphic-properties draw:fill=\"none\" draw:stroke=\"none\"/></style:style>",
            "<text:p><draw:rect draw:style-name=\"gr1\" text:anchor-type=\"paragraph\" svg:x=\"0cm\" svg:y=\"0cm\" svg:width=\"5cm\" svg:height=\"3cm\"/>Words.</text:p>"));

        var frame = Pieces(laid).Single(piece => piece.Kind == OdtPieceKinds.Frame);
        Assert.IsFalse(frame.SelfAndDescendants().SelectMany(Marks).OfType<GeometryMark>().Any(),
                       "no mark: one with neither fill nor stroke is drawn in the ink of the text");
    }

    [TestMethod]
    public void AShapeTurnedByItsTransform_StandsTurned()
    {
        var laid = Lay(Document(
            "<style:style style:name=\"gr1\" style:family=\"graphic\"><style:graphic-properties draw:fill=\"solid\" draw:fill-color=\"#969696\"/></style:style>",
            "<text:p><draw:custom-shape draw:style-name=\"gr1\" text:anchor-type=\"paragraph\" svg:width=\"7cm\" svg:height=\"0.5cm\" "
            + "draw:transform=\"rotate (-1.5707963267949) translate (10cm 1cm)\"><draw:enhanced-geometry draw:type=\"rectangle\" svg:viewBox=\"0 0 21600 21600\"/>"
            + "</draw:custom-shape>Words.</text:p>"));

        var turned = Pieces(laid).Single(piece => piece.Kind == OdtPieceKinds.Frame && piece.Painting?.Turn is { Count: > 0 });

        // Turned a quarter clockwise on the page, as ODF's negative turn is: along its length is down the page.
        var turn = turned.Painting!.Turn![0].Matrix;
        var along = turn.Transform(new LayoutPoint(100, 0)) - turn.Transform(new LayoutPoint(0, 0));

        Assert.AreEqual(0, along.X, 0.01, "nothing of its length across the page");
        Assert.AreEqual(100, along.Y, 0.01, "all of it down the page");
    }

    [TestMethod]
    public void AFrameHoldingAPictureSeveralWays_IsDrawnAsTheFirstThatCanBe()
    {
        var picture = Picture(40, 30);
        var laid = Lay(Document("",
            "<text:p><draw:frame text:anchor-type=\"as-char\" svg:width=\"4cm\" svg:height=\"3cm\"><draw:image xlink:href=\"Pictures/a.eps\"/>"
            + "<draw:image xlink:href=\"ObjectReplacements/a\"/></draw:frame></text:p>"),
            named => named == "ObjectReplacements/a" ? picture : null);

        Assert.IsTrue(Pieces(laid).SelectMany(Marks).OfType<PictureMark>().Any(mark => ReferenceEquals(mark.Picture, picture)),
                      "the picture standing for what cannot be drawn is drawn");
    }

    [TestMethod]
    public void AListLabelledWithAPicture_ShowsItBeforeEachItem()
    {
        var bullet = Picture(12, 12);
        var laid = Lay(Document(
            "<text:list-style style:name=\"L1\"><text:list-level-style-image text:level=\"1\" xlink:href=\"media/image1.gif\">"
            + "<style:list-level-properties fo:width=\"0.35cm\" fo:height=\"0.35cm\"/></text:list-level-style-image></text:list-style>",
            "<text:list text:style-name=\"L1\"><text:list-item><text:p>First.</text:p></text:list-item><text:list-item><text:p>Second.</text:p></text:list-item></text:list>"),
            named => named == "media/image1.gif" ? bullet : null);

        Assert.AreEqual(2, Pieces(laid).SelectMany(Marks).OfType<PictureMark>().Count(mark => ReferenceEquals(mark.Picture, bullet)), "one before each item");
    }

    [TestMethod]
    public void AStylesOwnColour_IsItsColour_WhateverItsParentSaysOfTheWindows()
    {
        var styles = OdtTexts.Styles.Replace("<style:text-properties style:font-name=\"Liberation Serif\" fo:font-size=\"12pt\"/>",
                                             "<style:text-properties style:font-name=\"Liberation Serif\" fo:font-size=\"12pt\" style:use-window-font-color=\"true\"/>",
                                             StringComparison.Ordinal);
        Assert.AreNotEqual(OdtTexts.Styles, styles);

        var laid = Lay(Document(
            "<style:style style:name=\"P1\" style:family=\"paragraph\" style:parent-style-name=\"Standard\"><style:text-properties fo:color=\"#4F81BD\"/></style:style>",
            "<text:p text:style-name=\"P1\">Blue.</text:p>", styles));

        var words = Pieces(laid).SelectMany(Marks).OfType<TextMark>().First(mark => mark.Glyphs.Text.StartsWith("Blue", StringComparison.Ordinal));
        Assert.AreEqual(new LayoutColor(255, 0x4F, 0x81, 0xBD), words.Ink.Color);
    }

    [TestMethod]
    public void WordsTurnedInTheirLine_ReadUpwards_AndTheLineGrowsToHoldThem()
    {
        string Source(string angle) => Document(
            $"<style:style style:name=\"T1\" style:family=\"text\"><style:text-properties style:text-rotation-angle=\"{angle}\"/></style:style>",
            "<text:p>Flat <text:span text:style-name=\"T1\">turned a quarter</text:span> again.</text:p><text:p>Next.</text:p>");

        var turned = Lay(Source("90"));
        var piece = Pieces(turned).Single(each => each.Kind == OdtPieceKinds.Words && each.Painting?.Turn is { Count: > 0 });
        var turn = piece.Painting!.Turn![0].Matrix;
        var along = turn.Transform(new LayoutPoint(100, 0)) - turn.Transform(new LayoutPoint(0, 0));

        Assert.AreEqual(-100, along.Y, 0.01, "its length runs up the page");

        double Next(Laid laid) => Pieces(laid).First(each => each.Words?.Glyphs.Text.StartsWith("Next", StringComparison.Ordinal) == true).Bounds.Y;
        Assert.IsTrue(Next(turned) > Next(Lay(Source("0"))) + 20, "the line holding them is as tall as they are long");
    }

    [TestMethod]
    public void AnUnderlineColouredApart_AndAnOverline_AreRuledInTheirOwnColours()
    {
        var laid = Lay(Document(
            "<style:style style:name=\"T1\" style:family=\"text\"><style:text-properties style:text-underline-style=\"solid\" style:text-underline-width=\"auto\" "
            + "style:text-underline-color=\"#00A000\" style:text-overline-style=\"dash\" style:text-overline-color=\"#0000FF\"/></style:style>",
            "<text:p><text:span text:style-name=\"T1\">Lined.</text:span></text:p>"));

        var colours = Pieces(laid).SelectMany(Marks).OfType<GeometryMark>().Select(mark => mark.Stroke?.Ink?.Color).ToList();

        CollectionAssert.Contains(colours, new LayoutColor(255, 0x00, 0xA0, 0x00), "the underline, green");
        CollectionAssert.Contains(colours, new LayoutColor(255, 0x00, 0x00, 0xFF), "the overline, blue");
    }

    [TestMethod]
    public void ACellsValue_IsShownAsItsDataStyleWritesIt_WhereItsParagraphsSayNothing()
    {
        var laid = Lay(Document(
            "<number:date-style xmlns:number=\"urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0\" style:name=\"N1\"><number:day number:style=\"long\"/><number:text>/</number:text>"
            + "<number:month number:style=\"long\"/><number:text>/</number:text><number:year number:style=\"long\"/></number:date-style>"
            + "<style:style style:name=\"ce1\" style:family=\"table-cell\" style:data-style-name=\"N1\"/>",
            "<table:table xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\"><table:table-column/><table:table-column/><table:table-row>"
            + "<table:table-cell table:style-name=\"ce1\" office:value-type=\"date\" office:date-value=\"2012-02-18T00:00:00\"><text:p/></table:table-cell>"
            + "<table:table-cell office:value-type=\"string\" office:string-value=\"USD\"><text:p>Not shown</text:p></table:table-cell>"
            + "</table:table-row></table:table>"));

        var said = string.Concat(Pieces(laid).Where(piece => piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text));

        StringAssert.Contains(said, "18/02/2012", "the date, as its data style writes it");
        StringAssert.Contains(said, "USD", "the string the cell holds");
        Assert.IsFalse(said.Contains("Not shown", StringComparison.Ordinal), "in place of what its paragraph says");
    }

    [TestMethod]
    public void APictureBehindABox_IsTiledAtItsOwnSize_OrStretchedOverIt_AsItsStyleSays()
    {
        var tile = Picture(16, 16);

        int Tiles(string repeat) => Pieces(Lay(Document(
                $"<style:style style:name=\"fr1\" style:family=\"graphic\"><style:graphic-properties><style:background-image xlink:href=\"Pictures/t.png\" style:repeat=\"{repeat}\"/></style:graphic-properties></style:style>",
                "<text:p><draw:frame draw:style-name=\"fr1\" text:anchor-type=\"as-char\" svg:width=\"4cm\" svg:height=\"4cm\"><draw:text-box><text:p>In it.</text:p></draw:text-box></draw:frame></text:p>"),
                named => named == "Pictures/t.png" ? tile : null))
            .SelectMany(Marks).OfType<PictureMark>().Count(mark => ReferenceEquals(mark.Picture, tile));

        Assert.IsTrue(Tiles("repeat") > 16, "tiled at its own size over a box many times its size");
        Assert.AreEqual(1, Tiles("stretch"), "stretched over it, once");
        Assert.AreEqual(1, Tiles("no-repeat"), "set once where its position puts it");
    }

    [TestMethod]
    public void AFormsControls_AreDrawnWhereTheDocumentShowsThem_FilledInAsTheFormIs()
    {
        var laid = Lay(Document("",
            "<office:forms xmlns:form=\"urn:oasis:names:tc:opendocument:xmlns:form:1.0\"><form:form form:name=\"Form\">"
            + "<form:checkbox form:id=\"control1\" form:label=\"Pickles\" form:current-state=\"checked\"/>"
            + "<form:button form:id=\"control2\" form:label=\"Order now\"/></form:form></office:forms>"
            + "<text:p><draw:control text:anchor-type=\"as-char\" svg:width=\"4cm\" svg:height=\"0.6cm\" draw:control=\"control1\"/>"
            + "<draw:control text:anchor-type=\"as-char\" svg:width=\"3cm\" svg:height=\"0.8cm\" draw:control=\"control2\"/></text:p>"));

        var frames = Pieces(laid).Where(piece => piece.Kind == OdtPieceKinds.Frame).ToList();
        var said = string.Join("|", frames.Select(frame => string.Concat(frame.SelfAndDescendants().Where(piece => piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text))));

        StringAssert.Contains(said, "Pickles", "the check box's label beside it");
        StringAssert.Contains(said, "Order now", "the button's label on it");
        Assert.IsTrue(frames[0].SelfAndDescendants().SelectMany(Marks).OfType<GeometryMark>().Count() >= 3, "its box, and the two strokes of its tick");
    }

    [TestMethod]
    public void ATimeField_ShowsItsTimeAsItsDataStyleWritesIt()
    {
        var laid = Lay(Document(
            "<number:time-style xmlns:number=\"urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0\" style:name=\"C41\"><number:hours number:style=\"long\"/>"
            + "<number:text>:</number:text><number:minutes number:style=\"long\"/><number:text>:</number:text><number:seconds number:style=\"long\"/></number:time-style>"
            + "<style:style style:name=\"gr1\" style:family=\"graphic\" style:data-style-name=\"C41\"/>",
            "<office:forms xmlns:form=\"urn:oasis:names:tc:opendocument:xmlns:form:1.0\"><form:form form:name=\"Form\">"
            + "<form:time form:id=\"control1\" form:current-value=\"12120000\"/></form:form></office:forms>"
            + "<text:p><draw:control draw:style-name=\"gr1\" text:anchor-type=\"as-char\" svg:width=\"4cm\" svg:height=\"1cm\" draw:control=\"control1\"/></text:p>"));

        var said = string.Concat(Pieces(laid).Where(piece => piece.Kind == OdtPieceKinds.Frame).SelectMany(frame => frame.SelfAndDescendants())
                                             .Where(piece => piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text));

        Assert.AreEqual("12:12:00", said);
    }

    [TestMethod]
    public void AMasterPagesHeader_IsDrawnWhereItsPageLayoutSaysNothingOfHeaders()
    {
        var styles = OdtTexts.Styles.Replace("<style:header-style><style:header-footer-properties fo:min-height=\"0cm\" fo:margin-bottom=\"0.5cm\"/></style:header-style>",
                                             "", StringComparison.Ordinal);
        Assert.AreNotEqual(OdtTexts.Styles, styles);

        var laid = Lay(Document("", "<text:p>Body.</text:p>", styles));
        var header = Pieces(laid).FirstOrDefault(piece => piece.Kind == OdtPieceKinds.Header);

        Assert.IsTrue(header.Exists, "the master page writes a header, so the page has one");
        StringAssert.Contains(string.Concat(header.SelfAndDescendants().Where(piece => piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text)), "Page");
    }

    [TestMethod]
    public void ARowTallerThanAPageUnderItsRepeatedHeadings_IsSetOnce_NotCarriedOnForEver()
    {
        var styles = OdtTexts.Styles.Replace("fo:page-width=\"21.001cm\" fo:page-height=\"29.7cm\"", "fo:page-width=\"10.5cm\" fo:page-height=\"14.8cm\"", StringComparison.Ordinal);
        var tall = string.Concat(Enumerable.Range(0, 60).Select(at => $"<text:p>Line {at}</text:p>"));
        var source = (styles + "\n" + Head.Replace("office:version", "xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\" office:version", StringComparison.Ordinal)
                      + "<office:body><office:text><table:table><table:table-column/><table:table-header-rows><table:table-row><table:table-cell><text:p>Heading</text:p></table:table-cell></table:table-row></table:table-header-rows>"
                      + $"<table:table-row><table:table-cell>{tall}</table:table-cell></table:table-row></table:table><text:p>After.</text:p></office:text></office:body></office:document-content>");

        var pages = Pieces(Lay(source)).Count(piece => piece.Kind == OdtPieceKinds.Page);

        Assert.IsTrue(pages is >= 1 and < 5, $"{pages} page(s): the row is set under its heading once, and what follows comes after it");
    }
}
