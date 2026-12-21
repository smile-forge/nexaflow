using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Avalonia.Media.Immutable;
using SkiaSharp;

namespace Nexaflow.Tests.Visuals.Editing;

/// <summary>
/// How much of a piece shows (<see cref="LayoutPaint.Clip"/>, <see cref="LayoutPaint.Opacity"/>,
/// <see cref="LayoutPaint.Mask"/>) and how an outline's pen is shaped (<see cref="StrokeEnds"/>): painted into a picture the
/// way a document's picture is saved, and read back a pixel at a time; and pressed, where what a clip cuts away is not
/// there to be pressed.
///
/// <para>
/// The pieces stand away from the origin on purpose. The painter carries where a piece stands down to its marks rather
/// than pushing it, so a clip or a mask said in the piece's own frame lands in the right place only if the painter put the
/// frame there first.
/// </para>
/// </summary>
[TestClass]
[CoversNode("layout-paint")]
public class LayoutPaintTests
{
    /// <summary>The stretch of page every picture here is painted from.</summary>
    private static readonly Rect Page = new(0, 0, 120, 40);

    private static readonly TestPart CutPart = new(0, 5);
    private static readonly TestPart BesidePart = new(6, 5);
    private static readonly TestPart HiddenPart = new(12, 5);

    [TestMethod]
    public void AClippedPieceIsPaintedOnlyInsideItsClip_WhereverItStands() => UiThread.Run(() =>
    {
        // The bar runs from 20 to 100 across the page; its clip keeps its first 30, which is 20 to 50 on the page.
        var picture = Read(Painted(Bar(new LayoutPaint(Clip: Clip(new Rect(0, 0, 30, 20)))), Brushes.White));

        Assert.IsTrue(IsRed(picture.At(35, 20)), "inside the clip, where the piece stands");
        Assert.IsTrue(IsWhite(picture.At(60, 20)), "past the clip, though the bar runs on there");
        Assert.IsTrue(IsWhite(picture.At(10, 20)), "and nothing before the bar");
    });

    [TestMethod]
    public void AClippedPieceKeepingItsPictureIsClippedJustTheSame() => UiThread.Run(() =>
    {
        var kept = new LayoutKept();
        var bar = Bar(new LayoutPaint(Kept: kept, Clip: Clip(new Rect(0, 0, 30, 20))));

        // Kept while what painted it holds it — however much is collected meanwhile.
        var held = new PaintedPictures();
        using var target = new RenderTargetBitmap(new PixelSize(1, 1));
        using (var dc = target.CreateDrawingContext()) AvaloniaPainter.Paint(dc, bar.Root, Brushes.White, holding: held);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.IsTrue(kept.Holds, "the picture was let go while something still drew it");
        GC.KeepAlive(held);

        var first = Read(Painted(bar, Brushes.White));
        var again = Read(Painted(bar, Brushes.White));

        foreach (var picture in new[] { first, again })
        {
            Assert.IsTrue(IsRed(picture.At(35, 20)));
            Assert.IsTrue(IsWhite(picture.At(60, 20)), "the clip is round the kept picture, not lost from it");
        }
    });

    [TestMethod]
    public void AFadedPieceShowsAtTheStrengthItAsksFor() => UiThread.Run(() =>
    {
        var half = Read(Painted(Bar(new LayoutPaint(Opacity: 0.5)), ground: null)).At(50, 20);

        Assert.AreEqual(128, half.A, 2, "half its alpha");
        Assert.IsTrue(half.R > 240 && half.G < 15, "and still its own colour");

        var none = Read(Painted(Bar(new LayoutPaint(Opacity: 0)), ground: null)).At(50, 20);
        Assert.AreEqual(0, none.A, "a piece that does not show at all is not there");
    });

    [TestMethod]
    public void AMaskedPieceShowsWhereItsMaskDoes() => UiThread.Run(() =>
    {
        // Opaque over the first half of what the piece draws and clear over the second: the bar runs 20 to 100 on the page,
        // so the mask's edge is at 60.
        var mask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Colors.Black, 0),
                new GradientStop(Colors.Black, 0.5),
                new GradientStop(Colors.Transparent, 0.5),
                new GradientStop(Colors.Transparent, 1),
            },
        };

        var picture = Read(Painted(Bar(new LayoutPaint(Mask: Medium.Ink(mask))), ground: null));

        Assert.AreEqual(255, picture.At(40, 20).A, "where the mask is opaque");
        Assert.AreEqual(0, picture.At(85, 20).A, "and nothing where it is clear");
    });

    [TestMethod]
    public void InsideAClippedFrameABlockFarFromWhatIsShownStillLetsItsPictureGo() => UiThread.Run(() =>
    {
        // A clip puts the painter in the piece's own frame. What is near the screen has to move with it, or every block inside
        // a clipped piece is painted and kept however far down the page it is.
        var near = new LayoutKept();
        var far = new LayoutKept();

        var build = new LayoutBuilder(AvaloniaMedium.OnThisThread);
        build.Open("page");
        build.Open("cut", at: new LayoutPoint(0, 1000), paints: new LayoutPaint(Clip: Clip(new Rect(0, 0, 100, 6000))));

        foreach (var (kept, y) in new[] { (near, 0d), (far, 5000d) })
        {
            build.Open("block", at: new LayoutPoint(0, y), paints: new LayoutPaint(Kept: kept));
            build.Draw(new RuleMark(new LayoutRect(0, 0, 50, 50), Medium.Ink(Brushes.Red)));
            build.Close();
        }

        build.Close();
        build.Close();
        var root = build.Seal().Root;

        var held = new PaintedPictures();
        using var target = new RenderTargetBitmap(new PixelSize(1, 1));
        using (var dc = target.CreateDrawingContext()) AvaloniaPainter.Paint(dc, root, Brushes.Black, new LayoutRect(0, 1000, 200, 100), holding: held);

        Assert.IsTrue(near.Holds, "the block on screen is painted and kept");
        Assert.IsFalse(far.Holds, "the one four thousand below it is not");
        GC.KeepAlive(held);
    });

    [TestMethod]
    public void AnOutlineIsDrawnWithThePenItAsksFor_BuiltOnce() => UiThread.Run(() =>
    {
        var stroke = (AvaloniaStroke)Medium.Stroke(Medium.Ink(Brushes.Red), 2, [3, 1],
                                              new StrokeEnds(StrokeCap.Round, StrokeCap.Round, StrokeCap.Round, StrokeJoin.Bevel, 4, 1.5));

        using var paint = new SKPaint();
        Assert.IsTrue(stroke.Stroking(paint));

        Assert.AreEqual(SKPaintStyle.Stroke, paint.Style);
        Assert.AreEqual(2, paint.StrokeWidth);
        Assert.AreEqual(SKStrokeCap.Round, paint.StrokeCap);
        Assert.AreEqual(SKStrokeJoin.Bevel, paint.StrokeJoin);
        Assert.AreEqual(4, paint.StrokeMiter);
        CollectionAssert.AreEqual(new[] { 6f, 2f }, stroke.Dashed!.Value.Intervals, "its dashes, in thicknesses");
        Assert.AreEqual(3f, stroke.Dashed.Value.Phase, "begun as far along as its offset, in thicknesses");

        var dashing = paint.PathEffect;
        using var again = new SKPaint();
        stroke.Stroking(again);
        Assert.AreEqual(dashing!.Handle, again.PathEffect!.Handle, "its dashes made once and handed over from then on");
    });

    [TestMethod]
    public void AnOutlineWithNoEndsOfItsOwnIsDrawnAsTheRecordSaysOne() => UiThread.Run(() =>
    {
        // The record's defaults are a pen's as SVG and the page's own drawing have them — flat ends, a mitred join, a limit of ten — whatever
        // the toolkit's own pen defaults to.
        var stroke = (AvaloniaStroke)Medium.Stroke(Medium.Ink(Brushes.Red), 1, [2, 2]);
        using var paint = new SKPaint();
        stroke.Stroking(paint);
        var defaults = new StrokeEnds();

        Assert.AreEqual(SKStrokeCap.Butt, paint.StrokeCap, defaults.StartCap.ToString());
        Assert.AreEqual(SKStrokeJoin.Miter, paint.StrokeJoin, defaults.Join.ToString());
        Assert.AreEqual(defaults.MiterLimit, paint.StrokeMiter);
        // Square dashes with flat ends are Skia's flat pen with each dash a thickness longer, each gap a thickness shorter, begun half a
        // thickness early — which inks what square dash caps ink.
        CollectionAssert.AreEqual(new[] { 3f, 1f }, stroke.Dashed!.Value.Intervals);
        Assert.AreEqual(0.5f, stroke.Dashed.Value.Phase);
    });

    [TestMethod]
    public void AnOutlineInNoColourOfItsOwnIsPennedInWhateverItIsHanded_AndACopyInItsOwnPen() => UiThread.Run(() =>
    {
        var shape = Medium.Line(new LayoutPoint(0, 20), new LayoutPoint(120, 20));
        var bevelled = Medium.Stroke(null, 4, ends: new StrokeEnds(Join: StrokeJoin.Bevel));
        var mark = new GeometryMark(shape, null, bevelled);

        var build = new LayoutBuilder(Medium);
        build.Open("page");
        build.Draw(mark);
        build.Close();
        var tree = build.Seal();

        Assert.IsTrue(IsBlack(Read(AvaloniaPainter.Painted(tree.Root, Page.ToLayout(), 1, Brushes.Black, Brushes.White)!).At(60, 20)), "penned in the ink it is handed");
        Assert.IsTrue(IsWhite(Read(AvaloniaPainter.Painted(tree.Root, Page.ToLayout(), 1, Brushes.White, Brushes.Black)!).At(60, 20)),
                      "a theme changing is a line of the new colour");

        var rounded = mark with { Stroke = Medium.Stroke(null, 4, ends: new StrokeEnds(Join: StrokeJoin.Round)) };
        using var paint = new SKPaint();
        ((AvaloniaStroke)rounded.Stroke!).Stroking(paint);
        Assert.AreEqual(SKStrokeJoin.Round, paint.StrokeJoin, "a copy is drawn with its own pen");
        ((AvaloniaStroke)mark.Stroke!).Stroking(paint);
        Assert.AreEqual(SKStrokeJoin.Bevel, paint.StrokeJoin, "and the original keeps its");

        Assert.AreEqual(new GeometryMark(shape, null, bevelled), mark, "a mark painted is still equal to the same mark never painted");
    });
    [TestMethod]
    public void APressOutsideAClipIsNotOnWhatItCuts()
    {
        var root = Pressed().Root;
        var bar = root.PieceAt(new LayoutPoint(30, 10));

        Assert.AreEqual(CutPart.Start, bar.Sits().Start, "inside the clip, the bar");
        Assert.IsTrue(bar.Squarely(new LayoutPoint(30, 10)));
        Assert.IsFalse(bar.Squarely(new LayoutPoint(105, 10)), "past the clip its box still reaches, and nothing of it is there");

        Assert.AreEqual(BesidePart.Start, root.PieceAt(new LayoutPoint(105, 10)).Sits().Start,
                        "on the bar's box past its clip is nearer the piece beside it than what is left of the bar");
        Assert.AreEqual(BesidePart.Start, root.PieceAt(new LayoutPoint(210, 10)).Sits().Start,
                        "and a piece its clip cuts away entirely is never the nearest");
    }

    [TestMethod]
    public void APictureDrawnSmallerAveragesThePixelsEachPixelShownCovers() => UiThread.Run(() =>
    {
        // A board of single black and white pixels, 64 across, drawn 25 across: each pixel shown covers about six and a half
        // of the board's, half of them black, so every one is grey. Sampled between neighbours instead, a pixel that lands
        // squarely on one of the board's comes out black or white, and the board aliases into speckle.
        const int Side = 64;
        var squares = new byte[Side * Side];
        for (var y = 0; y < Side; y++)
            for (var x = 0; x < Side; x++)
                squares[(y * Side) + x] = (byte)((x + y) % 2 == 0 ? 0 : 255);
        var board = new LayoutPixels(squares, Side, Side, LayoutPixelFormat.Gray8);

        var build = new LayoutBuilder(AvaloniaMedium.OnThisThread);
        build.Open("page");
        build.Draw(new PictureMark(Medium.Picture(board), new LayoutRect(10, 5, 25, 25)));
        build.Close();
        var picture = Read(Painted(build.Seal(), Brushes.White));

        for (var y = 7; y < 28; y++)
            for (var x = 12; x < 33; x++)
                Assert.AreEqual(128, picture.At(x, y).R, 40, $"({x}, {y}) is the board's average, not one of its squares");
    });

    [TestMethod]
    public void ABlendedPieceIsWorkedOutFromWhatIsUnderIt() => UiThread.Run(() =>
    {
        // Cyan multiplied onto yellow is green; where the cyan bar does not reach, the yellow shows as it is.
        var build = new LayoutBuilder(Medium);
        build.Open("page");
        build.Draw(new RuleMark(new LayoutRect(0, 0, 120, 40), Medium.Ink(Brushes.Yellow)));
        build.Open("over", at: new LayoutPoint(20, 10), paints: new LayoutPaint(Blend: LayoutBlend.Multiply));
        build.Draw(new RuleMark(new LayoutRect(0, 0, 80, 20), Medium.Ink(Brushes.Cyan)));
        build.Close();
        build.Close();

        var picture = Read(Painted(build.Seal(), Brushes.White));

        Assert.IsTrue(picture.At(50, 20) is { R: < 15, G: > 240, B: < 15 }, $"multiplied, green: {picture.At(50, 20)}");
        Assert.IsTrue(picture.At(10, 20) is { R: > 240, G: > 240, B: < 15 }, "and yellow where nothing is blended onto it");
    });

    [TestMethod]
    public void APieceThatIsolatesBlendsHidesWhatIsUnderItFromThem() => UiThread.Run(() =>
    {
        // The same cyan, multiplied onto nothing — the yellow is outside the piece that isolates it — so it is cyan, put over the
        // yellow as anything is.
        var build = new LayoutBuilder(Medium);
        build.Open("page");
        build.Draw(new RuleMark(new LayoutRect(0, 0, 120, 40), Medium.Ink(Brushes.Yellow)));
        build.Open("sheet", paints: new LayoutPaint(Isolated: true));
        build.Open("over", at: new LayoutPoint(20, 10), paints: new LayoutPaint(Blend: LayoutBlend.Multiply));
        build.Draw(new RuleMark(new LayoutRect(0, 0, 80, 20), Medium.Ink(Brushes.Cyan)));
        build.Close();
        build.Close();
        build.Close();

        var picture = Read(Painted(build.Seal(), Brushes.White));

        Assert.IsTrue(picture.At(50, 20) is { R: < 15, G: > 240, B: > 240 }, $"cyan, blended with nothing: {picture.At(50, 20)}");
    });

    [TestMethod]
    public void APieceMaskedByLuminosityShowsWhereItsMaskIsBright() => UiThread.Run(() =>
    {
        // White over the bar's first half, on black: read as brightness, the bar shows there and not past it.
        var drawn = new LayoutBuilder(Medium);
        drawn.Open("mask");
        drawn.Draw(new RuleMark(new LayoutRect(0, 0, 40, 20), Medium.Ink(Brushes.White)));
        drawn.Close();

        var mask = Medium.MaskInk(drawn.Seal().Root, LayoutMaskReads.Luminosity, LayoutColor.Of(0, 0, 0), null, new LayoutRect(0, 0, 80, 20));
        var picture = Read(Painted(Bar(new LayoutPaint(Mask: mask)), ground: null));

        Assert.AreEqual(255, picture.At(40, 20).A, 2, "where the mask is white");
        Assert.AreEqual(0, picture.At(85, 20).A, 2, "and nothing where it is black");
    });

    [TestMethod]
    public void AMaskThroughATransferShowsAsTheTransferSays() => UiThread.Run(() =>
    {
        // An inverting transfer: black shows the bar, white hides it.
        var drawn = new LayoutBuilder(Medium);
        drawn.Open("mask");
        drawn.Draw(new RuleMark(new LayoutRect(0, 0, 40, 20), Medium.Ink(Brushes.White)));
        drawn.Close();

        var inverted = Enumerable.Range(0, 256).Select(level => (byte)(255 - level)).ToArray();
        var mask = Medium.MaskInk(drawn.Seal().Root, LayoutMaskReads.Luminosity, LayoutColor.Of(0, 0, 0), inverted, new LayoutRect(0, 0, 80, 20));
        var picture = Read(Painted(Bar(new LayoutPaint(Mask: mask)), ground: null));

        Assert.AreEqual(0, picture.At(40, 20).A, 2, "white, inverted, hides");
        Assert.AreEqual(255, picture.At(85, 20).A, 2, "and the black backdrop past it, inverted, shows");
    });

    [TestMethod]
    public void ATiledInkRepeatsItsCell_InItsOwnColoursOrInATint() => UiThread.Run(() =>
    {
        // A cell ten square, its left half filled: every ten across, five filled and five not.
        var cell = new LayoutBuilder(Medium);
        cell.Open("cell");
        cell.Draw(new RuleMark(new LayoutRect(0, 0, 5, 10), Medium.Ink(Brushes.Red)));
        cell.Close();
        var root = cell.Seal().Root;

        foreach (var (tint, expected) in new (LayoutInk?, Color)[] { (null, Colors.Red), (Medium.Ink(Brushes.Blue), Colors.Blue) })
        {
            var tiles = Medium.TileInk(root, new LayoutRect(0, 0, 10, 10), new LayoutVector(10, 10), LayoutMatrix.Identity,
                                       new LayoutRect(0, 0, 120, 40), tint);
            var picture = Read(Painted(Filled(tiles), Brushes.White));

            foreach (var x in new[] { 2, 22, 82 })
                Assert.AreEqual(expected, Opaque(picture.At(x, 15)), $"filled at {x}");

            foreach (var x in new[] { 7, 27, 87 })
                Assert.IsTrue(IsWhite(picture.At(x, 15)), $"and not at {x}");
        }
    });

    [TestMethod]
    public void APictureInkFillsWhatItIsCarriedOnto() => UiThread.Run(() =>
    {
        // One red pixel, stretched by its placement over the bar's 80 by 20.
        var red = Medium.Picture(new LayoutPixels([0, 0, 255, 255], 1, 1));
        var ink = Medium.PictureInk(red, new LayoutRect(0, 0, 1, 1), new LayoutMatrix(80, 0, 0, 20, 20, 10));
        var picture = Read(Painted(Filled(ink), Brushes.White));

        Assert.IsTrue(IsRed(picture.At(50, 20)), "inside where it was carried");
        Assert.IsTrue(IsWhite(picture.At(110, 20)), "and nothing past it");
    });

    [TestMethod]
    public void APictureInkReachingPastWhatItFills_StandsWhereItsBoxSays() => UiThread.Run(() =>
    {
        // A picture stretched over a box starting left of and above the bar, as a fill whose insets reach past its shape says: its left half
        // red, its right half white, so where the red stops is where the box stands.
        var halves = Medium.Picture(new LayoutPixels([0, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255], 4, 1));
        var ink = Medium.PictureInk(halves, new LayoutRect(-20, -10, 80, 40), LayoutMatrix.Identity);
        var picture = Read(Painted(Filled(ink), Brushes.White));

        Assert.IsTrue(IsRed(picture.At(10, 20)), "the red half reaches as far as the box's middle, 20 across");
        Assert.IsTrue(IsWhite(picture.At(30, 20)), "and stops there, not where a box at the origin would put its middle, 40 across");
    });

    [TestMethod]
    public void AGradientBetweenTwoCirclesRunsFromTheInnerToTheOuter() => UiThread.Run(() =>
    {
        var ink = Medium.RadialGradient([(LayoutColor.Of(255, 0, 0), 0), (LayoutColor.Of(0, 0, 255), 1)],
                                        new LayoutPoint(60, 20), 10, new LayoutPoint(60, 20), 40, LayoutMatrix.Identity);
        var picture = Read(Painted(Filled(ink), Brushes.White));

        Assert.IsTrue(IsRed(picture.At(65, 20)), "inside the inner circle, its first colour");
        Assert.IsTrue(picture.At(95, 20) is { B: > 180, R: < 75 }, $"near the outer, nearly its last: {picture.At(95, 20)}");
    });

    [TestMethod]
    public void PicturesHeldInFewerBytesAreDrawnAsTheirColours() => UiThread.Run(() =>
    {
        // A bit to a pixel — the first blue, the second red — and a byte of grey.
        var bits = Medium.Picture(new LayoutPixels([0b0100_0000], 2, 1, LayoutPixelFormat.Indexed1, [LayoutColor.Of(0, 0, 255), LayoutColor.Of(255, 0, 0)]));
        var grey = Medium.Picture(new LayoutPixels([128], 1, 1, LayoutPixelFormat.Gray8));

        var build = new LayoutBuilder(Medium);
        build.Open("page");
        build.Draw(new PictureMark(bits, new LayoutRect(0, 0, 80, 40)));
        build.Draw(new PictureMark(grey, new LayoutRect(80, 0, 40, 40)));
        build.Close();

        var picture = Read(Painted(build.Seal(), Brushes.White));

        Assert.IsTrue(picture.At(10, 20) is { B: > 200, R: < 55 }, $"the first bit's colour: {picture.At(10, 20)}");
        Assert.IsTrue(picture.At(70, 20) is { R: > 200, B: < 55 }, $"the second's: {picture.At(70, 20)}");
        Assert.AreEqual(128, picture.At(100, 20).R, 3, "and the grey");
    });

    [TestMethod]
    public void AnOutlineWidenedByAPenReachesAsFarAsItsEnds() => UiThread.Run(() =>
    {
        var line = Medium.Line(new LayoutPoint(10, 10), new LayoutPoint(50, 10));
        var round = Medium.Widen(line, Medium.Stroke(null, 10, ends: new StrokeEnds(StrokeCap.Round, StrokeCap.Round)));
        var flat = Medium.Widen(line, Medium.Stroke(null, 10));

        Assert.AreEqual(5, round.Bounds.X, 0.5, "a round end reaches half the pen past it");
        Assert.AreEqual(10, flat.Bounds.X, 0.5, "a flat end stops where the line does");
        Assert.IsFalse(Medium.Widen(line, Medium.Stroke(null, 2, [1, 1], new StrokeEnds(DashCap: StrokeCap.Flat))).Contains(new LayoutPoint(13, 10)), "and a dash's gap is not inked");
    });

    [TestMethod]
    public void BlendingWorksEachModeAsItIsDefined()
    {
        // A pixel at a time, premultiplied: mid grey under, one colour over.
        byte[] Pixel(byte r, byte g, byte b) => [b, g, r, 255];

        var under = Pixel(128, 128, 128);
        var red = Pixel(255, 0, 0);

        Assert.AreEqual(Pixel(128, 0, 0)[2], LayoutCompositing.Blended(under, red, LayoutBlend.Multiply)[2], 1, "multiplied: the grey's red");
        Assert.AreEqual(255, LayoutCompositing.Blended(under, red, LayoutBlend.Screen)[2], "screened: full red");
        Assert.AreEqual(128, LayoutCompositing.Blended(under, red, LayoutBlend.Screen)[1], 1, "and the grey's green");
        Assert.AreEqual(127, LayoutCompositing.Blended(under, red, LayoutBlend.Difference)[2], 1, "the difference");
        Assert.AreEqual(255, LayoutCompositing.Blended(under, red, LayoutBlend.Normal)[2], "over it, itself");
        Assert.AreEqual(0, LayoutCompositing.Blended(new byte[4], red, LayoutBlend.Multiply)[0], "onto nothing, itself");

        var levels = LayoutCompositing.Levels(Pixel(255, 255, 255), LayoutMaskReads.Luminosity, null);
        Assert.AreEqual(255, levels[3], "white read as luminosity masks nothing away");
        Assert.AreEqual(0, levels[2], "and the levels draw no colour");
    }

    /// <summary>The page filled with <paramref name="ink"/>.</summary>
    private static LayoutTree Filled(LayoutInk ink)
    {
        var build = new LayoutBuilder(Medium);
        build.Open("page");
        build.Draw(new GeometryMark(Medium.Rectangle(new LayoutRect(0, 0, 120, 40)), ink, null));
        build.Close();
        return build.Seal();
    }

    /// <summary>
    /// A bar 100 wide, cut by the frame holding it to the 40 from 10 to 50 on the page; beside it at 130, an uncut box; and
    /// at 200, a box its own clip cuts away entirely.
    /// </summary>
    private static LayoutTree Pressed()
    {
        var build = new LayoutBuilder(AvaloniaMedium.OnThisThread);
        build.Open("page");

        build.Open("cut", at: new LayoutPoint(10, 0), paints: new LayoutPaint(Clip: Clip(new Rect(0, 0, 40, 20))));
        build.Open("bar", CutPart);
        build.Draw(new RuleMark(new LayoutRect(0, 0, 100, 20), null));
        build.Close();
        build.Close();

        build.Open("beside", BesidePart, at: new LayoutPoint(130, 0));
        build.Draw(new RuleMark(new LayoutRect(0, 0, 40, 20), null));
        build.Close();

        build.Open("hidden", HiddenPart, at: new LayoutPoint(200, 0),
                   paints: new LayoutPaint(Clip: Clip(new Rect(100, 100, 5, 5))));
        build.Draw(new RuleMark(new LayoutRect(0, 0, 20, 20), null));
        build.Close();

        build.Close();
        return build.Seal();
    }

    /// <summary>A page holding one red bar 80 by 20, standing at (20, 10) and painted as <paramref name="paints"/> says.</summary>
    private static LayoutTree Bar(LayoutPaint paints)
    {
        var build = new LayoutBuilder(AvaloniaMedium.OnThisThread);
        build.Open("page");
        build.Open("bar", at: new LayoutPoint(20, 10), paints: paints);
        build.Draw(new RuleMark(new LayoutRect(0, 0, 80, 20), Medium.Ink(Brushes.Red)));
        build.Close();
        build.Close();
        return build.Seal();
    }

    /// <summary>The page of <paramref name="tree"/> painted into a picture, on <paramref name="ground"/> or on nothing.</summary>
    private static Bitmap Painted(LayoutTree tree, IBrush? ground) =>
        AvaloniaPainter.Painted(tree.Root, Page.ToLayout(), 1, Brushes.Black, ground)!;

    /// <summary>What the pieces here are laid out in.</summary>
    private static AvaloniaMedium Medium => AvaloniaMedium.OnThisThread;

    /// <summary>A clip of <paramref name="box"/>, in the piece's own frame.</summary>
    private static LayoutShape Clip(Rect box) => Medium.Rectangle(box.ToLayout());

    /// <summary>A picture as the PNG it is saved as, read back.</summary>
    private static Pixels Read(Bitmap picture)
    {
        using var decoded = new Bitmap(new MemoryStream(AvaloniaPainter.Png(picture)));
        return new Pixels(decoded.Bgra(premultiplied: false), decoded.PixelSize.Width * 4);
    }

    private static bool IsRed(Color pixel) => pixel is { A: 255, R: > 240, G: < 15, B: < 15 };

    private static bool IsWhite(Color pixel) => pixel is { A: 255, R: > 240, G: > 240, B: > 240 };

    private static bool IsBlack(Color pixel) => pixel is { A: 255, R: < 15, G: < 15, B: < 15 };

    /// <summary>A picture's pixels, blue, green, red and alpha, alpha not multiplied in.</summary>
    private sealed record Pixels(byte[] Bytes, int Stride)
    {
        public Color At(int x, int y)
        {
            var at = (y * Stride) + (x * 4);
            return Color.FromArgb(Bytes[at + 3], Bytes[at + 2], Bytes[at + 1], Bytes[at]);
        }
    }

    /// <summary><paramref name="pixel"/>'s colour with nothing of it see-through.</summary>
    private static Color Opaque(Color pixel) => Color.FromArgb(255, pixel.R, pixel.G, pixel.B);
}
