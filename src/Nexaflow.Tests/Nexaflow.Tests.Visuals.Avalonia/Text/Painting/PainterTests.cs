using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Immutable;
using Avalonia.Media.Imaging;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Painting;

/// <summary>A laid document painted by the Avalonia painter: its words drawn where they were laid, and nothing past them.</summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Text has no node in the product tree")]
public class PainterTests
{
    private static readonly ImmutableSolidColorBrush Ground = new(global::Avalonia.Media.Color.FromRgb(0x0F, 0x13, 0x20));

    [TestMethod]
    public void ALaidDocument_IsPaintedWhereItWasLaid() => AvaloniaSession.Run(() =>
    {
        var style = AvaloniaStyles.Dark;
        var laid = OffScreen.Lay(AvaloniaMedium.OnThisThread, style, ContentLanguages.MarkdownLanguage, "# A heading\n\nSome words under it.", 400);
        var (width, height) = (400, (int)Math.Ceiling(laid.Height) + 40);

        using var picture = AvaloniaPainter.Painted(laid.Root, new LayoutRect(0, 0, width, height), 1, style.Text.Brush(), Ground)
                            ?? throw new AssertFailedException("nothing was painted");
        var pixels = Pixels(picture, width, height);

        bool Inked(int fromRow, int toRow) =>
            Enumerable.Range(fromRow, toRow - fromRow).Any(row => Enumerable.Range(0, width).Any(column => pixels[(row * width) + column] != pixels[0]));

        Assert.IsTrue(Inked(0, (int)laid.Height), "the words are drawn");
        Assert.IsFalse(Inked((int)Math.Ceiling(laid.Height) + 2, height), "nothing is drawn below the document");
    });

    [TestMethod]
    public void APicture_SmoothsItsLettersInGrey() => AvaloniaSession.Run(() =>
        // Words on white paper: every pixel is the paper and the ink mixed in one share across all three of its colours. Smoothed in the colours
        // of a screen's pixels instead, a letter's edge covers its red, green and blue by different shares.
        Assert.AreEqual(0, Fringed(letters: null), "every pixel is the paper and the ink mixed alike in all three colours"));

    [TestMethod]
    public void APicturePaintedAsAScreenSetsLetters_SmoothsThemInItsPixelsColours() => AvaloniaSession.Run(() =>
        Assert.IsTrue(Fringed(AvaloniaPainter.ScreenLetters(global::Avalonia.Media.TextRenderingMode.SubpixelAntialias)) > 0,
                      "the letters' edges cover red, green and blue by different shares, as ClearType sets them"));

    /// <summary>How many pixels of words painted on white paper, letters set by <paramref name="letters"/>, mix the paper and the ink by different
    /// shares in their red, green and blue.</summary>
    private static int Fringed(global::Avalonia.Media.TextOptions? letters)
    {
        var laid = OffScreen.Lay(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, ContentLanguages.MarkdownLanguage, "Some words, smoothed at their edges.", 400);
        var (width, height) = (400, (int)Math.Ceiling(laid.Height));

        using var picture = AvaloniaPainter.Painted(laid.Root, new LayoutRect(0, 0, width, height), 2, global::Avalonia.Media.Brushes.Black,
                                                    global::Avalonia.Media.Brushes.White, letters: letters)
                            ?? throw new AssertFailedException("nothing was painted");
        var pixels = Pixels(picture, width * 2, height * 2);

        static (int B, int G, int R) Colours(uint pixel) => ((int)(pixel & 0xFF), (int)((pixel >> 8) & 0xFF), (int)((pixel >> 16) & 0xFF));

        var ink = Colours(pixels.MinBy(static pixel => Colours(pixel).G));
        Assert.IsTrue(ink.G < 0x80, "the words are drawn");

        // How far a pixel's red and blue stand from where its green says it is between the paper and the ink.
        int Astray(uint pixel)
        {
            var (b, g, r) = Colours(pixel);
            var share = (255.0 - g) / (255 - ink.G);
            return (int)Math.Max(Math.Abs(r - (255 - (share * (255 - ink.R)))), Math.Abs(b - (255 - (share * (255 - ink.B)))));
        }

        return pixels.Count(pixel => Astray(pixel) > 8);
    }

    /// <summary>The picture's pixels, one premultiplied BGRA word each, row by row.</summary>
    private static uint[] Pixels(Bitmap picture, int width, int height)
    {
        var bytes = width * height * 4;
        var held = Marshal.AllocHGlobal(bytes);
        try
        {
            picture.CopyPixels(new PixelRect(0, 0, width, height), held, bytes, width * 4);
            var pixels = new int[width * height];
            Marshal.Copy(held, pixels, 0, pixels.Length);
            return [.. pixels.Select(pixel => unchecked((uint)pixel))];
        }
        finally
        {
            Marshal.FreeHGlobal(held);
        }
    }
}
