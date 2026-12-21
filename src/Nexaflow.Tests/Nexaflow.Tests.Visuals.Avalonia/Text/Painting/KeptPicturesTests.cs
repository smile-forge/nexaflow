using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Layout.Prose;
using Avalonia.Media.Imaging;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A long document is painted a screen at a time, each block near what is shown drawn from a picture kept of it: the pictures a paint
/// drew are held for as long as what it painted is kept (<see cref="PaintedPictures"/>), and one no paint draws any more is let go.
/// </summary>
[TestClass]
[CoversNode("markdown-laid-again")]
public class KeptPicturesTests
{
    [TestMethod]
    public void OnlyTheBlocksNearWhatIsShown_ArePaintedAndKept() => AvaloniaSession.Run(() =>
    {
        var laid = Long();
        var held = Paint(laid, new LayoutRect(0, 0, 480, 100));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var blocks = Blocks(laid);

        Assert.IsTrue(blocks[0].Holds, "the first block is on screen, and what painted it is kept");
        Assert.IsFalse(blocks[^1].Holds, "the last is nowhere near it");
        GC.KeepAlive(held);
    });

    [TestMethod]
    public void ScrollingFarAway_LetsWhatWasKeptGo() => AvaloniaSession.Run(() =>
    {
        var laid = Long();
        PaintedAndLeft(laid, new LayoutRect(0, 0, 480, 100));
        var held = Paint(laid, new LayoutRect(0, laid.Size.Height - 100, 480, 100));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var blocks = Blocks(laid);

        Assert.IsFalse(blocks[0].Holds, "the first block is far from the end, and nothing draws it now");
        Assert.IsTrue(blocks[^1].Holds, "the last is what is shown now");
        GC.KeepAlive(held);
    });

    [TestMethod]
    public void APaintKeptAgain_DrawsFromWhatWasKept() => AvaloniaSession.Run(() =>
    {
        var laid = Long();
        var first = Paint(laid, null);
        var picture = Blocks(laid)[0];

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var second = Paint(laid, null);

        Assert.IsTrue(picture.Holds, "kept across a collection while what painted it is kept");
        Assert.AreEqual(first.Count, second.Count, "every block is drawn from its picture again");
        GC.KeepAlive(first);
    });

    private static Laid Long() =>
        OffScreen.Lay(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, ContentLanguages.MarkdownLanguage,
                      string.Join("\n\n", Enumerable.Range(1, 200).Select(n => $"Paragraph {n} says something.")), 480);

    private static List<LayoutKept> Blocks(Laid laid) =>
        [.. laid.Root.SelfAndDescendants().Where(piece => piece.Kind == LayoutPieces.Whole).Select(piece => piece.Painting!.Kept!)];

    /// <summary>The page drawn with <paramref name="showing"/> on screen, and what holds the pictures it drew, as a surface keeps it.</summary>
    private static PaintedPictures Paint(Laid laid, LayoutRect? showing)
    {
        var held = new PaintedPictures();
        using var target = new RenderTargetBitmap(new PixelSize(1, 1));
        using (var dc = target.CreateDrawingContext()) AvaloniaPainter.Paint(dc, laid.Root, Brushes.Black, showing, holding: held);
        return held;
    }

    /// <summary>The page painted and then drawn no more — in a frame of its own, so nothing holds what it drew once this returns.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PaintedAndLeft(Laid laid, LayoutRect showing) => Paint(laid, showing);
}
