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
