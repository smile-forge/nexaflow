using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Pdf;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Pdf;

/// <summary>
/// A PDF on the shared layout tree: its pages one under another, each at its own size with room round it, drawing what its stage
/// worked out — and its words, laid invisibly over its glyphs, standing for the characters of the strings that set them, so a page
/// is searched, chosen and copied as what it draws.
/// </summary>
[TestClass]
[CoversNode("pdf-document-ast")]
public class PdfPagesDrawingTests
{
    private const string Shared =
        "%NFPDF-1\n%%Shared\ntrailer\n<< /Root 1 0 R >>\n1 0 obj\n<< /Type /Catalog >>\nendobj\n"
        + "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n";

    private const string Fonts = "/Resources << /Font << /F1 5 0 R >> >>";

    [TestMethod]
    public void PagesStandOneUnderAnother_EachAtItsOwnSize_WithRoomRoundIt()
    {
        var source = Shared + Page(1, 10, "/MediaBox [0 0 300 200]", "") + Page(2, 20, "/MediaBox [0 0 300 100]", "");
        var laid = Lay(source);
        var pages = laid.Root.SelfAndDescendants().Where(static piece => piece.Kind == PdfPieceKinds.Page).ToList();
        var (scale, margin) = (PdfPageMeasure.DipsPerPoint, PdfPageMeasure.Margin);

        Assert.AreEqual(2, pages.Count);
        Assert.AreEqual(margin, pages[0].Bounds.Y, 1e-6);
        Assert.AreEqual((200 * scale) + (3 * margin), pages[1].Bounds.Y, 1e-6);
        Assert.AreEqual(300 * scale, pages[1].Bounds.Width, 1e-6);
        Assert.AreEqual((300 * scale) + (4 * margin), laid.Height, 1e-6);
    }

    [TestMethod]
    public void HowTallAUnitIsIsSaidFromWhatWasRead_AsItIsLaid()
    {
        var source = Shared + Page(1, 10, "/MediaBox [0 0 300 200]", "") + Page(2, 20, "/MediaBox [0 0 300 100] /Rotate 90", "");

        Assert.AreEqual(Lay(source).Height, PdfPageMeasure.UnitHeight(PdfParser.Parse(source), AvaloniaStyles.Light, AvaloniaMedium.OnThisThread, null), 1e-6);
    }

    [TestMethod]
    public void APathIsFilledInItsColour()
    {
        var laid = Lay(Shared + Page(1, 10, "/MediaBox [0 0 300 200]", "0 0 1 rg 10 10 50 20 re f"));
        var filled = laid.Root.SelfAndDescendants().SelectMany(static piece => piece.Marks.ToArray()).OfType<GeometryMark>().Single();

        Assert.AreEqual(Color.FromRgb(0, 0, 255), ((ISolidColorBrush)filled.Fill!.Brush()).Color);
    }

    [TestMethod]
    public void ABlendedStraightLine_ReachesAsFarAsItPaints_SoItsBlendHasRoomToBeMade()
    {
        var laid = Lay(Shared + Page(1, 10, "/MediaBox [0 0 300 200] /Resources << /ExtGState << /GS1 << /BM /Multiply >> >> >>",
                                     "q /GS1 gs 4 w 10 50 m 200 50 l S Q"));
        var blended = laid.Root.SelfAndDescendants().Single(static piece => piece.Painting is { Blend: LayoutBlend.Multiply });

        Assert.AreEqual(4 * PdfPageMeasure.DipsPerPoint, blended.Box.Height, 1e-6, "as thick as the line, though its outline is not");
    }

    [TestMethod]
    public void AStencilInOneColour_IsDrawnAsAPictureInThatColour_NotThroughAMaskOfItsBits()
    {
        var source = Shared + "6 0 obj\n<< /Type /XObject /Subtype /Image /ImageMask true /Width 2 /Height 2 /Held true >>\nendobj\n"
                     + Page(1, 10, "/MediaBox [0 0 300 200] /Resources << /XObject << /Im1 6 0 R >> >>", "0 g q 100 0 0 100 10 10 cm /Im1 Do Q");
        var laid = Lay(source);
        var mark = laid.Root.SelfAndDescendants().SelectMany(static piece => piece.Marks.ToArray()).OfType<PictureMark>().Single();
        var pixels = ((Avalonia.Media.Imaging.Bitmap)((AvaloniaPicture)mark.Picture).Source).Bgra(premultiplied: false);
        var colours = Enumerable.Range(0, pixels.Length / 4)
                                .Select(at => Color.FromArgb(pixels[(at * 4) + 3], pixels[(at * 4) + 2], pixels[(at * 4) + 1], pixels[at * 4]))
                                .Distinct().ToList();

        CollectionAssert.IsSubsetOf(colours, new[] { Color.FromArgb(0, 0, 0, 0), Color.FromArgb(255, 0, 0, 0) }, "clear, and the paint");
        Assert.IsFalse(laid.Root.SelfAndDescendants().Any(static piece => piece.Painting?.Mask is not null), "no mask of its bits");
    }

    [TestMethod]
    public void TheWordsOverAPagesGlyphs_StandForTheCharactersThatSetThem()
    {
        var source = Shared + Page(1, 10, $"/MediaBox [0 0 300 200] {Fonts}", "BT /F1 14 Tf 20 150 Td (the peregrine) Tj ET");
        var words = Lay(source).Root.SelfAndDescendants().Single(static piece => piece.Kind == LayoutPieces.Words);

        Assert.AreEqual("the peregrine", words.Words!.Glyphs.Text);
        Assert.IsTrue(words.Words.Maps, "every glyph draws the character that set it");
        Assert.AreEqual(source.IndexOf("the peregrine", StringComparison.Ordinal), words.Part!.Start);
        Assert.AreEqual("the peregrine".Length, words.Part.Length);
    }

    /// <summary>A showing spaced between its strings, one of them a code: the words <c>peregrine</c>.</summary>
    private const string Spaced = "[(pe) -20 (re) 30 <67> (rine)] TJ";

    [TestMethod]
    public void AShowingIsOnePieceOfWords_EachLetterStandingForWhatSetIt_AndTheSpacingBetweenTwoStringsOnePlace()
    {
        var source = Shared + Page(1, 10, $"/MediaBox [0 0 300 200] {Fonts}", $"BT /F1 14 Tf 20 150 Td {Spaced} ET");
        var root = Lay(source).Root;
        var at = source.IndexOf(Spaced, StringComparison.Ordinal);
        var words = root.SelfAndDescendants().Single(static piece => piece.Kind == LayoutPieces.Words);

        Assert.AreEqual("peregrine", words.Words!.Glyphs.Text);
        Assert.IsTrue(words.Words.Maps, "pressed and picked out letter by letter");
        Assert.AreEqual(at + 2, words.Part!.Start, "from the first letter written");
        Assert.AreEqual(at + Spaced.IndexOf("rine", StringComparison.Ordinal) + 4, words.Part.End(), "to the last");

        var afterPe = root.CaretRect(at + Spaced.IndexOf("e)", StringComparison.Ordinal) + 1);
        var beforeRe = root.CaretRect(at + Spaced.IndexOf("(re", StringComparison.Ordinal) + 1);
        Assert.AreEqual(afterPe.X, beforeRe.X, 1e-6, "the spacing written between two strings is one place between two letters");

        var code = at + Spaced.IndexOf("67", StringComparison.Ordinal);
        var (before, after) = (root.CaretRect(code), root.CaretRect(code + 2));
        var g = root.RangeRects(code, 2).Single();
        Assert.IsTrue(after.X > before.X, "a code is one letter");
        Assert.AreEqual(before.X, g.Left, 0.01, "what the code writes is picked out as its letter");
        Assert.AreEqual(after.X, g.Right, 0.01);
    }

    [TestMethod]
    public void APressOnALetterACodeSet_PutsTheCaretAfterTheCode_OrAfterTheLetterBeforeIt()
    {
        var source = Shared + Page(1, 10, $"/MediaBox [0 0 300 200] {Fonts}", $"BT /F1 14 Tf 20 150 Td {Spaced} ET");
        var root = Lay(source).Root;
        var at = source.IndexOf(Spaced, StringComparison.Ordinal);
        var code = at + Spaced.IndexOf("67", StringComparison.Ordinal);
        var (before, after) = (root.CaretRect(code), root.CaretRect(code + 2));
        var (middle, level) = ((before.X + after.X) / 2, before.Y + (before.Height / 2));
        var quarter = (after.X - before.X) / 4;

        Assert.AreEqual(code + 2, root.OffsetAt(new LayoutPoint(middle + quarter, level)), "its right half: after the code");
        Assert.AreEqual(at + Spaced.IndexOf("re)", StringComparison.Ordinal) + 2, root.OffsetAt(new LayoutPoint(middle - quarter, level)),
                        "its left half: after the letter before it, in its own string");
    }

    [TestMethod]
    public void BackspaceAfterALetterACodeSet_TakesTheWholeCode()
    {
        var source = Shared + Page(1, 10, $"/MediaBox [0 0 300 200] {Fonts}", $"BT /F1 14 Tf 20 150 Td {Spaced} ET");
        var engine = Shown(source, 800, readOnly: false);
        var code = source.IndexOf(Spaced, StringComparison.Ordinal) + Spaced.IndexOf("67", StringComparison.Ordinal);

        engine.TakeCaret(code + 2);
        Assert.IsTrue(engine.Backspace());

        StringAssert.Contains(engine.Editor.State.Document.ToString(), "30 <> (rine)", "the code went whole, and nothing else");
        Assert.AreEqual(code, engine.Editor.State.Caret);
    }

    [TestMethod]
    public void EachLetterStandsWhereItsGlyphIsDrawn_HoweverFarTheShowingSpacesThem()
    {
        // Each glyph is half its 20 point size wide, and the spacing moves the second a whole em on from where the first ends.
        var source = Shared + Page(1, 10, $"/MediaBox [0 0 300 200] {Fonts}", "BT /F1 20 Tf 20 150 Td [(a) -1000 (b)] TJ ET");
        var root = Lay(source).Root;
        var (a, b) = (source.IndexOf("(a)", StringComparison.Ordinal) + 1, source.IndexOf("(b)", StringComparison.Ordinal) + 1);
        var scale = PdfPageMeasure.DipsPerPoint;

        var (beforeA, beforeB, afterB) = (root.CaretRect(a), root.CaretRect(b), root.CaretRect(b + 1));
        Assert.AreEqual(30 * scale, beforeB.X - beforeA.X, 1e-6, "the second letter begins where its glyph does, not part-way along the run");
        Assert.AreEqual(10 * scale, afterB.X - beforeB.X, 1e-6, "and ends where its glyph's advance does");
        Assert.AreEqual(20 * scale, beforeA.Height, 1e-6, "as tall as the font reaches, ascent to descent");
        Assert.AreEqual(b + 1, root.OffsetAt(new LayoutPoint(beforeB.X + (8 * scale), beforeB.Y + (beforeB.Height / 2))), "a press on the glyph's right half");
    }

    [TestMethod]
    public void ASearchFindsTheWordsAPageDraws_WhereTheyWereWritten()
    {
        var source = Shared + Page(1, 10, $"/MediaBox [0 0 300 200] {Fonts}", "BT /F1 14 Tf 20 150 Td (the peregrine) Tj ET");
        var found = MarkdownFind.Drawn(Read(source), "peregrine").Single();

        Assert.AreEqual(source.IndexOf("peregrine", StringComparison.Ordinal), found.Start);
        Assert.AreEqual("peregrine".Length, found.Length);
    }

    [TestMethod]
    public void WordsSetApartReadWithASpace_AndALineSetBelowReadsAsALine()
    {
        var source = Shared + Page(1, 10, $"/MediaBox [0 0 300 200] {Fonts}",
                                   "BT /F1 14 Tf 20 150 Td (one) Tj 40 0 Td (two) Tj -40 -30 Td (three) Tj ET");

        Assert.AreEqual("one two\nthree", Read(source).Text);
    }

    [TestMethod]
    public void WhatIsPickedOutIsCopiedAsTheWordsDrawn()
    {
        var source = Shared + Page(1, 10, $"/MediaBox [0 0 300 200] {Fonts}", "BT /F1 14 Tf 20 150 Td (one) Tj 40 0 Td (two) Tj ET");
        var from = source.IndexOf("(one)", StringComparison.Ordinal);
        var to = source.IndexOf("(two)", StringComparison.Ordinal) + 5;

        Assert.AreEqual("one two", Read(source).Within(from, to - from));
    }

    [TestMethod]
    public void ALinkGoesToThePageItNames()
    {
        var source = Shared
                     + Page(1, 10, "/MediaBox [0 0 300 200] /Annots [12 0 R]", "")
                     + "12 0 obj\n<< /Type /Annot /Subtype /Link /Rect [10 10 110 40] /Dest [20 0 R /XYZ 0 80 0] >>\nendobj\n"
                     + Page(2, 20, "/MediaBox [0 0 300 200]", "");
        var link = Lay(source).Root.SelfAndDescendants().Single(static piece => piece.Kind == PdfPieceKinds.Link);

        Assert.AreEqual(new PdfPageLink(2, 80).Href, link.Acts!.Click!.Target);
    }

    [TestMethod]
    public void ALinkToAPage_IsAnsweredByTheDocument_TheHeightItNamesStoodAtTheTop()
    {
        var source = Shared
                     + Page(1, 10, "/MediaBox [0 0 300 200] /Annots [12 0 R]", "")
                     + "12 0 obj\n<< /Type /Annot /Subtype /Link /Rect [10 10 110 40] /Dest [20 0 R /XYZ 0 80 0] >>\nendobj\n"
                     + Page(2, 20, "/MediaBox [0 0 300 200]", "");
        var engine = Shown(source, height: 50);

        Assert.IsTrue(engine.Open(engine.LaidLinks().Single()), "the document answers a link to one of its pages");

        // The second page stands below the first and the room round both; 80 up its 200 is 120 down it.
        var (scale, margin) = (PdfPageMeasure.DipsPerPoint, PdfPageMeasure.Margin);
        Assert.AreEqual((200 * scale) + (3 * margin) + (120 * scale), engine.View.ScrolledDown, 1e-6);
    }

    [TestMethod]
    public void APageGoneTo_StandsAtTheTop_AsFarDownItAsAsked()
    {
        var source = Shared + Page(1, 10, "/MediaBox [0 0 300 200]", "") + Page(2, 20, "/MediaBox [0 0 300 200]", "");
        var engine = Shown(source, height: 50);
        var second = source.IndexOf("%%Page 2", StringComparison.Ordinal);

        var laid = engine.View.StandOn(second, 10);

        Assert.IsNotNull(laid, "the page was laid");
        Assert.AreEqual(laid.Value.Y + 10, engine.View.ScrolledDown, 1e-6);
        Assert.IsNull(engine.View.StandOn(second + 1), "nothing laid starts part-way into a page");
    }

    [TestMethod]
    public void APageOnPaper_IsASheetOfItsOwn_AtItsOwnSize_LaidForWhereItIsWritten()
    {
        var source = Shared + Page(1, 10, "/MediaBox [0 0 300 200]", "") + Page(2, 20, "/MediaBox [0 0 300 100]", "0 0 1 rg 10 10 50 20 re f");
        var area = new LayoutSize(300 * PdfPageMeasure.DipsPerPoint, 100 * PdfPageMeasure.DipsPerPoint);

        using var sheets = new ContentPrint("Pages", ContentDocument.Of(source), AvaloniaStyles.Light, new ContentInputs(PdfResources: new SquareResources()), PdfParser.Language)
                               .Lay(area, AvaloniaMedium.OnThisThread);
        var sheet = sheets.SheetAsync(1, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        var (page, where) = sheet.Placed().Single(static placed => placed.Piece.Kind == PdfPieceKinds.Page);

        Assert.AreEqual(2, sheets.Count, "a sheet to each page");
        Assert.IsTrue(new[] { where.X, where.Y, where.Width - area.Width, where.Height - area.Height }.All(off => Math.Abs(off) < 1e-3),
                      $"the page is the whole of a sheet its size: {where}");
        Assert.AreEqual(source.IndexOf("%%Page 2", StringComparison.Ordinal), page.Part!.Start, "laid for where the page is written");
        Assert.IsTrue(sheet.Placed().SelectMany(static placed => placed.Piece.Marks.ToArray()).OfType<GeometryMark>().Any(), "drawing what the page draws");
    }

    [TestMethod]
    public void PagesAreMagnifiedWhereTheyAreDrawn_NeverLaidAgain_AndStandInTheMiddleOfTheScreen()
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        engine.EditedDocument = new EditedDocument(Shared + Page(1, 10, "/MediaBox [0 0 300 200]", "") + Page(2, 20, "/MediaBox [0 0 300 200]", ""));
        engine.Show(new ShownAs(AvaloniaStyles.Light) { Language = PdfParser.Language, IsReadOnly = true, Inputs = new ContentInputs(PdfResources: new SquareResources()) });
        engine.View.Scrolls = true;
        engine.View.Slides = true;
        engine.View.Centres = true;
        engine.Fit(1000);
        engine.View.Sized(1000, 300);

        var laid = engine.Laid;
        var wide = engine.View.Extent.Width;
        Assert.AreEqual(PdfPageMeasure.Wide(new LayoutSize(300, 200)), wide, 1e-6, "the page is as wide as the pages laid");
        Assert.AreEqual((1000 - wide) / 2, engine.View.CentredBy, 1e-6, "a page narrower than the screen stands in its middle");

        // Three times as large the pages are wider than the screen, so the place under the pointer can stay under it both ways.
        var under = engine.View.ToContent(new LayoutPoint(500, 150));
        engine.View.MagnifyTo(3, new LayoutPoint(500, 150));

        Assert.AreSame(laid, engine.Laid, "magnified, the pages are drawn larger, not laid again");
        Assert.AreEqual(100, engine.View.OnScreen!.Value.Height, 1e-6, "three times as large, a third as much of the page is on a screen");
        Assert.AreEqual(0, engine.View.CentredBy, 1e-6, "pages wider than the screen stand from its edge");

        var still = engine.View.ToContent(new LayoutPoint(500, 150));
        Assert.AreEqual(under.X, still.X, 1e-6, "the place under the pointer stays under it");
        Assert.AreEqual(under.Y, still.Y, 1e-6);
    }

    [TestMethod]
    public void TheLanguageIsReadAsWhatItDraws()
    {
        Assert.IsTrue(ContentLanguages.For(PdfParser.Language)!.Editing.ReadsAsDrawn);
    }

    // ── Writing and reading pages ───────────────────────────────────────────

    /// <summary>Page <paramref name="number"/>: its dictionary numbered <paramref name="object"/>, its content the next.</summary>
    private static string Page(int number, int @object, string entries, string content) =>
        $"%%Page {number}\n{@object} 0 obj\n<< /Type /Page {entries} /Contents {@object + 1} 0 R >>\nendobj\n"
        + $"{@object + 1} 0 obj\n<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n";

    private static Laid Lay(string source) =>
        Laying.Lay(PdfParser.Language, source, 1000, AvaloniaStyles.Light, inputs: new ContentInputs(PdfResources: new SquareResources()));

    /// <summary>The pages shown as a PDF's tab shows them, on a screen 1000 wide and <paramref name="height"/> tall — written in, where not <paramref name="readOnly"/>.</summary>
    private static ContentEngine Shown(string source, double height, bool readOnly = true)
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        engine.EditedDocument = new EditedDocument(source);
        engine.Show(new ShownAs(AvaloniaStyles.Light) { Language = PdfParser.Language, IsReadOnly = readOnly, Inputs = new ContentInputs(PdfResources: new SquareResources()) });
        engine.View.Scrolls = true;
        engine.Fit(1000);
        engine.View.Sized(1000, height);

        return engine;
    }

    /// <summary>What the document reads as, read from what its stage worked out.</summary>
    private static DrawnText Read(string source) =>
        DrawnText.Of(new PdfPainted(new SquareResources(), PdfObjects.Of(ContentDocument.Of(source))).Run(PdfParser.Parse(source)));

    /// <summary>Whoever read the document: every font a square glyph half an em wide, each byte a letter.</summary>
    private sealed class SquareResources : IPdfResources
    {
        public event EventHandler? Arrived { add { } remove { } }

        public long PicturesArrived => 0;

        public Task SettledAsync(CancellationToken ct) => Task.CompletedTask;

        public IPdfFont? Font(string font) => new SquareFont();

        public PdfRaster? Picture(string picture, long begun) => picture == "6 0 R"
            ? new PdfRaster(new LayoutPixels([0b0100_0000, 0b1000_0000], 2, 2, LayoutPixelFormat.Indexed1, [new LayoutColor(0, 0, 0, 0), new LayoutColor(255, 0, 0, 0)]),
                            stencil: true, smooth: false)
            : null;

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
        public string Name => "Helvetica";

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
            var square = new PdfContour.Writer();
            square.Rectangle(0, 0, 0.5, 0.5);

            return new PdfGlyphShape(square.Take(), ((char)code).ToString(), 0.5);
        }

        public string? Procedure(int code) => null;
    }
}
