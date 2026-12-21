using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Media;
using Nexaflow.Fonts;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Docx;
using Nexaflow.Markdown.Layout.Maths;
using Nexaflow.Markdown.Prose;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using SkiaSharp;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A Word document's formulas as the docx language lays them, through the real engine and medium: set by the maths face's own MATH table
/// where the medium reads it — a fraction taller than what it holds, a superscript above the baseline, a display centred on its line, a
/// display's operator larger than one in a line — every character a run writes standing for what it was written as, letter by letter, and
/// everything the structure draws standing for nothing written.
/// </summary>
[TestClass]
[CoversNode("docx-math")]
public class DocxMathLayoutTests
{
    private const string Namespaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"";

    private static string Package(string body, string? settings = null)
    {
        var text = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                   + $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<w:document {Namespaces}><w:body>{body}</w:body></w:document>";
        if (settings is null) return text;

        return text
               + DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: false)
               + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
               + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings\" Target=\"settings.xml\"/>"
               + "</Relationships>"
               + DocxPackageText.Header("/word/settings.xml", DocxPartBytes.Utf8, first: false)
               + $"<w:settings {Namespaces}><m:mathPr>{settings}</m:mathPr></w:settings>";
    }

    private static string Paragraph(string inside) => $"<w:p>{inside}</w:p>";

    private static string Formula(string inside) => $"<m:oMath>{inside}</m:oMath>";

    private static string Display(string inside, string properties = "") => $"<m:oMathPara>{properties}{Formula(inside)}</m:oMathPara>";

    private static string Run(string text) => $"<m:r><m:t>{text}</m:t></m:r>";

    private static string Fraction(string over, string under) => $"<m:f><m:num>{over}</m:num><m:den>{under}</m:den></m:f>";

    /// <summary><paramref name="body"/> laid as a document, in a medium reading the maths face's tables unless told another.</summary>
    private static Laid Lay(string body, string? settings = null, ILayoutMedium? medium = null) =>
        new ContentEngine(medium ?? new FontTablesMedium(AvaloniaMedium.OnThisThread), AvaloniaStyles.Light, "docx")
            .Lay(ContentDocument.Of(Package(body, settings)), AvaloniaStyles.Light, 1000, true);

    private static List<(LayoutPiece Piece, LayoutRect Where)> Pieces(Laid laid, string kind) =>
        [.. laid.Root.Placed().Where(placed => placed.Piece.Kind == kind)];

    private static LayoutRect FormulaOf(Laid laid) => Pieces(laid, DocxMathPieceKinds.Formula).First().Where;

    /// <summary>The words laid for the run text <paramref name="drawn"/>, where they stand.</summary>
    private static (LayoutPiece Piece, LayoutRect Where) WordsOf(Laid laid, string drawn) =>
        Pieces(laid, DocxPieceKinds.Words).Single(placed => placed.Piece.Words?.Glyphs.Text == drawn);

    [TestMethod]
    public void AFraction_IsTallerThanItsNumeratorAlone_ItsNumeratorOverItsDenominator()
    {
        var alone = FormulaOf(Lay(Paragraph(Formula(Run("1")))));
        var laid = Lay(Paragraph(Formula(Fraction(Run("1"), Run("2")))));
        var fraction = FormulaOf(laid);

        Assert.IsTrue(fraction.Height > alone.Height * 1.5, $"a fraction {fraction.Height} high against its numerator's {alone.Height}");
        Assert.IsTrue(WordsOf(laid, "1").Where.Bottom <= WordsOf(laid, "2").Where.Top + 1, "the numerator stands over the denominator");
    }

    [TestMethod]
    public void ASuperscript_SitsAboveTheBaseline_SetSmaller()
    {
        var laid = Lay(Paragraph(Formula("<m:sSup><m:e>" + Run("x") + "</m:e><m:sup>" + Run("2") + "</m:sup></m:sSup>")));

        var nucleus = WordsOf(laid, "\U0001D465").Where;
        var script = WordsOf(laid, "2").Where;

        Assert.IsTrue(script.Bottom < nucleus.Bottom - 2, $"the superscript's line {script} is raised over its base's {nucleus}");
        Assert.IsTrue(script.Height < nucleus.Height, "the superscript is set smaller than its base");
        Assert.IsTrue(script.Left >= nucleus.Left + (nucleus.Width / 2), "the superscript follows its base");
    }

    [TestMethod]
    public void ALetterIsSetInMathsItalic_AndEveryLetterMapsToWhatItWasWrittenAs()
    {
        var laid = Lay(Paragraph(Formula(Run("ab") + "<m:r><m:t>1&amp;2</m:t></m:r>")));

        var letters = WordsOf(laid, "\U0001D44E\U0001D44F").Piece.Words!;
        Assert.AreEqual(5, letters.WrittenFrom(0), "the italic a stands for the a written after <m:t>");
        Assert.AreEqual(6, letters.WrittenFrom(2), "the italic b \u2014 two units of the drawn text \u2014 stands for the b written next");

        var (piece, _) = WordsOf(laid, "1&2");
        var words = piece.Words!;
        var ampersand = words.Glyphs.LetterAt(1);
        var right = new LayoutPoint(ampersand.X + (ampersand.Width * 0.75), ampersand.Y + (ampersand.Height / 2));
        var left = new LayoutPoint(ampersand.X + (ampersand.Width * 0.25), ampersand.Y + (ampersand.Height / 2));

        Assert.AreEqual(11, words.WrittenAt(right), "a press on the right of the & puts the caret after the whole of &amp;");
        Assert.AreEqual(6, words.WrittenAt(left), "a press on its left puts the caret before it");
        Assert.AreEqual("t", ((DocxElement)((ContentPart)piece.Part!).Node).Local, "the words stand for the m:t they were written in");
    }

    [TestMethod]
    public void WhatTheStructureDraws_StandsForNothingWritten()
    {
        var laid = Lay(Paragraph(Formula(Fraction(Run("a"), "<m:rad><m:radPr><m:degHide/></m:radPr><m:deg/><m:e>" + Run("b") + "</m:e></m:rad>")
                                         + "<m:d><m:e>" + Run("c") + "</m:e></m:d>")));

        var formula = laid.Root.Placed().First(placed => placed.Piece.Kind == DocxMathPieceKinds.Formula).Piece;
        foreach (var piece in formula.SelfAndDescendants())
        {
            if (piece.Part is not ContentPart part) continue;

            var element = (DocxElement)part.Node;
            Assert.IsTrue(element.Local is "t" or "oMath", $"a piece stands for {element.Local}");
        }

        Assert.AreEqual(3, Pieces(laid, DocxPieceKinds.Words).Count(placed => placed.Piece.Part is ContentPart { Node: DocxElement { Local: "t" } }));
    }

    [TestMethod]
    public void ADisplay_IsCentredOnItsLine_OrSetAsItsParagraphJustifiesIt()
    {
        static string Justified(string jc) => Paragraph(Display(Run("x=1"), $"<m:oMathParaPr><m:jc m:val=\"{jc}\"/></m:oMathParaPr>"));

        var left = FormulaOf(Lay(Justified("left")));
        var right = FormulaOf(Lay(Justified("right")));
        var centred = FormulaOf(Lay(Paragraph(Display(Run("x=1")))));

        Assert.IsTrue(right.Left > left.Left + 100, $"set to the right {right} it stands at its line's end, to the left {left} at its start");
        Assert.AreEqual((left.Left + right.Right) / 2, centred.Left + (centred.Width / 2), 1, "set as Word sets a display, it stands in the middle of its line");

        var margined = Lay(Justified("left"), "<m:lMargin m:val=\"720\"/>");
        var formulas = Pieces(margined, DocxMathPieceKinds.Formula);
        Assert.AreEqual(formulas[0].Where.Left + (36 * 96.0 / 72), formulas[1].Where.Left, 1, "the formula keeps the settings' left margin");
    }

    [TestMethod]
    public void ADisplaysOperator_IsLargerThanOneInALine()
    {
        const string sum = "<m:nary><m:naryPr><m:chr m:val=\"\u2211\"/></m:naryPr><m:sub>" + "<m:r><m:t>i</m:t></m:r>" + "</m:sub><m:sup/><m:e><m:r><m:t>x</m:t></m:r></m:e></m:nary>";

        var inline = FormulaOf(Lay(Paragraph(Formula(sum))));
        var display = FormulaOf(Lay(Paragraph(Display(sum))));

        Assert.IsTrue(display.Height > inline.Height, $"a display's sum {display.Height} high against a line's {inline.Height}");
    }

    [TestMethod]
    public void ARadicalsSign_GrowsWithWhatItHolds()
    {
        var plain = FormulaOf(Lay(Paragraph(Formula("<m:rad><m:radPr><m:degHide/></m:radPr><m:deg/><m:e>" + Run("x") + "</m:e></m:rad>"))));
        var tall = FormulaOf(Lay(Paragraph(Formula("<m:rad><m:radPr><m:degHide/></m:radPr><m:deg/><m:e>" + Fraction(Run("1"), Fraction(Run("2"), Run("3"))) + "</m:e></m:rad>"))));

        Assert.IsTrue(tall.Height > plain.Height * 2, $"a radical over a stack {tall.Height} high against one over a letter's {plain.Height}");
    }

    [TestMethod]
    public void InAMediumReadingNoTables_AFormulaIsStillSet()
    {
        var laid = Lay(Paragraph(Formula(Fraction(Run("1"), Run("2")))), medium: AvaloniaMedium.OnThisThread);

        var over = WordsOf(laid, "1").Where;
        var under = WordsOf(laid, "2").Where;
        Assert.IsTrue(over.Top + (over.Height / 2) < under.Top + (under.Height / 2) - 4, $"set by TeX's constants, the numerator {over} still stands over the denominator {under}");
    }

    [TestMethod]
    public void CambriaMathsTables_AreRead()
    {
        if (FontTablesMedium.TablesOf("Cambria Math") is not { } tables)
        {
            Assert.Inconclusive("Cambria Math is not on this machine");
            return;
        }

        Assert.IsTrue(tables.UnitsPerEm > 0);
        Assert.IsTrue(tables.ScriptPercentScaleDown is > 50 and < 100, $"scripts set at {tables.ScriptPercentScaleDown}%");
        Assert.IsTrue(tables[MathConstant.AxisHeight] > 0);
        Assert.IsTrue(tables[MathConstant.FractionRuleThickness] > 0);

        var parenthesis = tables.Glyph('(');
        Assert.AreNotEqual((ushort)0, parenthesis);
        Assert.AreNotEqual((ushort)0, tables.Glyph(0x1D465), "the italic x of the Mathematical Alphanumeric Symbols");

        var variants = tables.Variants(parenthesis, vertical: true);
        Assert.IsTrue(variants.Count > 1, "a parenthesis comes in larger forms");
        for (var at = 1; at < variants.Count; at++) Assert.IsTrue(variants[at].Advance >= variants[at - 1].Advance, "smallest first");
        Assert.IsNotNull(tables.Assembly(parenthesis, vertical: true), "and is built from parts past them");

        Assert.IsTrue(tables.ItalicCorrection(tables.Glyph(0x1D453)) > 0, "the italic f leans past its advance");
        Assert.IsTrue(tables.Bounds(tables.Glyph('x')) is { YMax: > 0 }, "a glyph's box is read from its outline");
    }

    [TestMethod]
    [TestCategory("UI")]
    public void WriteFiguresOfFormulas()
    {
        var folder = Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_MATH_FIGURES");
        if (string.IsNullOrEmpty(folder)) Assert.Inconclusive("set NEXAFLOW_DOCX_MATH_FIGURES to a folder to write pictures of the formulas to");

        Directory.CreateDirectory(folder);
        var source = Environment.GetEnvironmentVariable("NEXAFLOW_DOCX_MATH_SOURCE");
        var text = string.IsNullOrEmpty(source) ? Package(Samples) : File.ReadAllText(source);

        var laid = new ContentEngine(new FontTablesMedium(AvaloniaMedium.OnThisThread), AvaloniaStyles.Light, "docx")
            .Lay(ContentDocument.Of(text), AvaloniaStyles.Light, 1000, true);

        var page = 0;
        foreach (var sheet in laid.Root.Children)
        {
            using var picture = AvaloniaPainter.Painted(laid.Root, sheet.Bounds, 2, Brushes.Black, Brushes.White);
            picture?.Save(Path.Combine(folder, $"formulas-{++page:000}.png"));
        }
    }

    /// <summary>A formula of every kind, each in a paragraph of its own: in a line of text, and standing apart.</summary>
    private static string Samples =>
        Paragraph("<w:r><w:t xml:space=\"preserve\">In a line: </w:t></w:r>" + Formula(Fraction(Run("a+b"), Run("c")) + Run("+") + "<m:sSup><m:e>" + Run("x") + "</m:e><m:sup>" + Run("2") + "</m:sup></m:sSup>")
                  + "<w:r><w:t xml:space=\"preserve\"> and on.</w:t></w:r>")
        + Paragraph(Display("<m:sSub><m:e>" + Run("x") + "</m:e><m:sub>" + Run("1,2") + "</m:sub></m:sSub>" + Run("=")
                            + Fraction("<m:r><m:t>\u2212b\u00B1</m:t></m:r><m:rad><m:radPr><m:degHide/></m:radPr><m:deg/><m:e>"
                                       + "<m:sSup><m:e>" + Run("b") + "</m:e><m:sup>" + Run("2") + "</m:sup></m:sSup>" + Run("\u22124ac") + "</m:e></m:rad>",
                                       Run("2a"))))
        + Paragraph(Display("<m:nary><m:naryPr><m:chr m:val=\"\u2211\"/></m:naryPr><m:sub>" + Run("k=0") + "</m:sub><m:sup>" + Run("n") + "</m:sup><m:e>"
                            + "<m:sSup><m:e>" + Run("k") + "</m:e><m:sup>" + Run("2") + "</m:sup></m:sSup></m:e></m:nary>" + Run("=")
                            + "<m:nary><m:naryPr><m:limLoc m:val=\"subSup\"/></m:naryPr><m:sub>" + Run("0") + "</m:sub><m:sup>" + Run("\u221E") + "</m:sup><m:e>"
                            + "<m:sSup><m:e>" + Run("e") + "</m:e><m:sup>" + Run("\u2212x") + "</m:sup></m:sSup>" + Run("dx") + "</m:e></m:nary>"))
        + Paragraph(Display("<m:d><m:e>" + Fraction(Run("1"), "<m:rad><m:deg>" + Run("3") + "</m:deg><m:e>" + Run("x") + "</m:e></m:rad>") + "</m:e></m:d>"
                            + Run("+") + "<m:d><m:dPr><m:begChr m:val=\"{\"/><m:endChr m:val=\"}\"/></m:dPr><m:e>" + Run("a") + "</m:e><m:e>" + Run("b") + "</m:e></m:d>"
                            + Run("+") + "<m:acc><m:e>" + Run("x") + "</m:e></m:acc>" + Run("+") + "<m:acc><m:accPr><m:chr m:val=\"\u0303\"/></m:accPr><m:e>" + Run("abc") + "</m:e></m:acc>"
                            + Run("+") + "<m:bar><m:barPr><m:pos m:val=\"top\"/></m:barPr><m:e>" + Run("z") + "</m:e></m:bar>"))
        + Paragraph(Display("<m:d><m:dPr><m:begChr m:val=\"[\"/><m:endChr m:val=\"]\"/></m:dPr><m:e><m:m><m:mr><m:e>" + Run("1") + "</m:e><m:e>" + Run("0") + "</m:e></m:mr>"
                            + "<m:mr><m:e>" + Run("0") + "</m:e><m:e>" + Run("1") + "</m:e></m:mr></m:m></m:e></m:d>"
                            + "<m:func><m:fName><m:limLow><m:e><m:r><m:rPr><m:sty m:val=\"p\"/></m:rPr><m:t>lim</m:t></m:r></m:e><m:lim>" + Run("n\u2192\u221E") + "</m:lim></m:limLow></m:fName><m:e>"
                            + "<m:sSup><m:e><m:d><m:e>" + Run("1+") + Fraction(Run("1"), Run("n")) + "</m:e></m:d></m:e><m:sup>" + Run("n") + "</m:sup></m:sSup></m:e></m:func>"
                            + "<m:groupChr><m:e>" + Run("a+b") + "</m:e></m:groupChr>"))
        + Paragraph(Display("<m:eqArr><m:e>" + Run("x&amp;=1+2") + "</m:e><m:e>" + Run("y+z&amp;=3") + "</m:e></m:eqArr>"
                            + "<m:func><m:fName><m:r><m:rPr><m:sty m:val=\"p\"/></m:rPr><m:t>sin</m:t></m:r></m:fName><m:e>" + Run("\u03B8") + "</m:e></m:func>"
                            + "<m:borderBox><m:e>" + Run("E=m") + "<m:sSup><m:e>" + Run("c") + "</m:e><m:sup>" + Run("2") + "</m:sup></m:sSup></m:e></m:borderBox>"));

    /// <summary>
    /// The app's medium, reading the tables of the fonts its faces are set from as the app's would — what the maths face's constants and
    /// larger glyphs are read from — through Skia, which opens the system's fonts. Everything else it hands to the medium it stands for.
    /// </summary>
    private sealed class FontTablesMedium(ILayoutMedium inner) : ILayoutMedium, ILayoutFontTables
    {
        private static readonly ConcurrentDictionary<(string Family, int Weight, bool Italic, string Tag), byte[]> Read = new();

        public ReadOnlyMemory<byte> Table(LayoutFace face, string tag) => Read.GetOrAdd((face.Family, face.Weight, face.Italic, tag), static key =>
        {
            using var typeface = SKTypeface.FromFamilyName(key.Family, key.Weight, (int)SKFontStyleWidth.Normal,
                                                           key.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            if (typeface is null || !string.Equals(typeface.FamilyName, key.Family, StringComparison.OrdinalIgnoreCase)) return [];

            var name = (uint)((key.Tag[0] << 24) | (key.Tag[1] << 16) | (key.Tag[2] << 8) | key.Tag[3]);
            return typeface.TryGetTableData(name, out var data) ? data : [];
        });

        /// <summary>The tables of the face <paramref name="family"/> names, or null where it has none to set maths by.</summary>
        public static MathFontTables? TablesOf(string family)
        {
            var medium = new FontTablesMedium(AvaloniaMedium.OnThisThread);
            var face = medium.Face(family);
            return MathFontTables.Read(tag => medium.Table(face, tag));
        }

        public LayoutInk Ink(LayoutColor color) => inner.Ink(color);
        public LayoutFace Face(string family, int weight = 400, bool italic = false) => inner.Face(family, weight, italic);

        public bool Holds(string family) => inner.Holds(family);
        public IShapedText Shape(string text, LayoutFace face, double size, LayoutInk ink, TextLines lines = TextLines.None, LayoutInk? dots = null,
                                 IReadOnlyList<(int Start, int Length, LayoutFace Face)>? faces = null, double letterSpacing = 0,
                                 LayoutFontFeatures features = LayoutFontFeatures.FontsOwn) =>
            inner.Shape(text, face, size, ink, lines, dots, faces, letterSpacing, features);
        public TextMeasure Measuring(LayoutFace face, double size, LayoutFontFeatures features = LayoutFontFeatures.FontsOwn) => inner.Measuring(face, size, features);
        public ShapedLine Line(string line, LayoutFace face, double size) => inner.Line(line, face, size);
        public IShapedGlyphs Glyphs(LayoutFace face, double size, LayoutPoint origin, ushort[] indices, double[] advances, LayoutVector[]? offsets = null) =>
            inner.Glyphs(face, size, origin, indices, advances, offsets);
        public LayoutFace Font(string file) => inner.Font(file);
        public LayoutPicture? Decoded(EmbeddedPicture picture, double textSize) => inner.Decoded(picture, textSize);
        public byte[]? PaintedPng(LayoutPiece laid, LayoutRect area, double scale, LayoutInk text) => inner.PaintedPng(laid, area, scale, text);
        public IShapedGlyphs? Character(LayoutFace face, char character, double size, LayoutPoint origin) => inner.Character(face, character, size, origin);
        public LetterInk Letter(LayoutFace face, char character) => inner.Letter(face, character);
        public LayoutShape? GlyphOutline(LayoutFace face, int codepoint, double size, LayoutPoint baseline) => inner.GlyphOutline(face, codepoint, size, baseline);
        public double GlyphAdvance(LayoutFace face, int codepoint, double size) => inner.GlyphAdvance(face, codepoint, size);
        public ShapeBuilder Outline(bool evenOdd = true) => inner.Outline(evenOdd);
        public LayoutShape Rectangle(LayoutRect box, double radiusX = 0, double radiusY = 0) => inner.Rectangle(box, radiusX, radiusY);
        public LayoutShape Ellipse(LayoutPoint centre, double radiusX, double radiusY) => inner.Ellipse(centre, radiusX, radiusY);
        public LayoutShape Ellipse(LayoutRect box) => inner.Ellipse(box);
        public LayoutShape Line(LayoutPoint from, LayoutPoint to) => inner.Line(from, to);
        public LayoutShape Group(IReadOnlyList<LayoutShape> shapes, bool evenOdd = true) => inner.Group(shapes, evenOdd);
        public LayoutShape Transformed(LayoutShape shape, LayoutMatrix matrix) => inner.Transformed(shape, matrix);
        public LayoutInk Gradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint from, LayoutPoint to) => inner.Gradient(stops, from, to);
        public LayoutInk LinearGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint from, LayoutPoint to, LayoutMatrix transform) =>
            inner.LinearGradient(stops, from, to, transform);
        public LayoutInk RadialGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint centre, double radiusX, double radiusY, LayoutPoint focus,
                                        LayoutMatrix transform) => inner.RadialGradient(stops, centre, radiusX, radiusY, focus, transform);
        public LayoutShape Combine(LayoutShape a, LayoutShape b, ShapeCombine combine) => inner.Combine(a, b, combine);
        public LayoutShape Widen(LayoutShape shape, double thickness) => inner.Widen(shape, thickness);
        public LayoutShape Resolved(LayoutShape shape) => inner.Resolved(shape);
        public LayoutStroke Stroke(LayoutInk? ink, double thickness, ReadOnlySpan<double> dashes = default, StrokeEnds? ends = null) =>
            inner.Stroke(ink, thickness, dashes, ends);
        public LayoutTurn Turn(LayoutMatrix matrix) => inner.Turn(matrix);
        public LayoutTurn Rotation(double degrees, LayoutPoint about) => inner.Rotation(degrees, about);
        public LayoutGuides Guides(double[] across, double[] down) => inner.Guides(across, down);
        public LayoutInk Faded(LayoutInk ink, double opacity) => inner.Faded(ink, opacity);
        public LayoutShape? TextOutline(IShapedText text, LayoutPoint origin) => inner.TextOutline(text, origin);
        public LayoutShape? Covering(IShapedText text, LayoutPoint at, int from, int count) => inner.Covering(text, at, from, count);
        public IReadOnlyList<LayoutFigure> Flattened(LayoutShape shape, double tolerance) => inner.Flattened(shape, tolerance);
        public LayoutPicture Picture(LayoutPixels pixels) => inner.Picture(pixels);
        public LayoutInk PictureInk(LayoutPicture picture, LayoutRect box, LayoutMatrix placement) => inner.PictureInk(picture, box, placement);
        public LayoutInk TileInk(LayoutPiece cell, LayoutRect cellBox, LayoutVector step, LayoutMatrix placement, LayoutRect reach, LayoutInk? tint = null) =>
            inner.TileInk(cell, cellBox, step, placement, reach, tint);
        public LayoutInk MaskInk(LayoutPiece drawn, LayoutMaskReads reads, LayoutColor backdrop, byte[]? transfer, LayoutRect reach) =>
            inner.MaskInk(drawn, reads, backdrop, transfer, reach);
        public LayoutInk RadialGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint fromCentre, double fromRadius, LayoutPoint toCentre,
                                        double toRadius, LayoutMatrix transform) => inner.RadialGradient(stops, fromCentre, fromRadius, toCentre, toRadius, transform);
        public LayoutShape Widen(LayoutShape shape, LayoutStroke stroke) => inner.Widen(shape, stroke);
    }
}
