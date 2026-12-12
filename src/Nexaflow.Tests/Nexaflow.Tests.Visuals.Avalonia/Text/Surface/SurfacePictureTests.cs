using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Surface;

/// <summary>
/// A picture the content shows, painted where a block keeps the picture it was painted as: recorded into that drawing as the bitmap filling
/// its rectangle — Avalonia's recorder draws no bitmap of its own — so it comes out as its pixels, the first paint and every one after.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Text has no node in the product tree")]
public class SurfacePictureTests
{
    /// <summary>The one picture a page holds, by the name it is written as.</summary>
    private sealed class OnePicture(string name, byte[] png) : IContentPictures
    {
        public byte[]? Named(string named) => named == name ? png : null;

        public event EventHandler? Arrived { add { } remove { } }
    }

    /// <summary>A square of pure red, as the bytes of a PNG file.</summary>
    private static byte[] RedSquare(int side)
    {
        using var picture = new RenderTargetBitmap(new PixelSize(side, side), new Vector(96, 96));
        using (var dc = picture.CreateDrawingContext()) dc.FillRectangle(Brushes.Red, new Rect(0, 0, side, side));
        return AvaloniaPainter.Png(picture);
    }

    /// <summary>How many of the frame's pixels are red.</summary>
    private static int RedPixels(WriteableBitmap frame)
    {
        using var held = frame.Lock();
        var stride = held.RowBytes;
        var pixels = new byte[stride * held.Size.Height];
        System.Runtime.InteropServices.Marshal.Copy(held.Address, pixels, 0, pixels.Length);

        var (red, blue) = held.Format == PixelFormats.Rgba8888 ? (0, 2) : (2, 0);
        var count = 0;
        for (var y = 0; y < held.Size.Height; y++)
            for (var x = 0; x < held.Size.Width; x++)
            {
                var at = (y * stride) + (x * 4);
                if (pixels[at + red] > 200 && pixels[at + 1] < 60 && pixels[at + blue] < 60) count++;
            }

        return count;
    }

    [TestMethod]
    public void APictureInABlockKeptAsAPicture_IsPaintedAsItsPixels() => AvaloniaSession.Run(() =>
    {
        var surface = new NexaTextSurface
        {
            Document = new EditedDocument("![dot](dot.png)"),
            Pictures = new OnePicture("dot.png", RedSquare(40)),
        };

        Themed.Showing(surface, window =>
        {
            var first = window.CaptureRenderedFrame();
            Assert.IsNotNull(first, "painting the block records its picture without the recorder refusing it");
            Assert.IsTrue(RedPixels(first) >= 30 * 30, "and the picture comes out as its pixels");

            // Painted again from what the block kept.
            surface.InvalidateVisual();
            Themed.Settle(window);
            var again = window.CaptureRenderedFrame();
            Assert.IsNotNull(again);
            Assert.AreEqual(RedPixels(first), RedPixels(again), "the kept picture paints as the first did");
        });
    });

    [TestMethod]
    public void APlaceableWindowsMetafile_IsPlayed_AtTheSizeItsHeaderSays()
    {
        // A placeable header saying an inch by half an inch at 1440 to the inch, then a metafile of nothing but its own header and end.
        var bytes = new List<byte>();
        void Words(params ushort[] words) { foreach (var word in words) bytes.AddRange(BitConverter.GetBytes(word)); }

        Words(0xCDD7, 0x9AC6, 0, 0, 0, 1440, 720, 1440, 0, 0);
        var sum = (ushort)0;
        for (var at = 0; at < 20; at += 2) sum ^= BitConverter.ToUInt16([.. bytes], at);
        Words(sum);
        Words(1, 9, 0x0300, 12, 0, 0, 3, 0, 0);
        Words(3, 0, 0);

        using var picture = PictureDecoding.Decode([.. bytes]);

        Assert.IsNotNull(picture, "a metafile no decoder reads is played");
        Assert.AreEqual(96, picture.PixelSize.Width, 1, "an inch across, at the reader's 96 to the inch");
        Assert.AreEqual(48, picture.PixelSize.Height, 1, "half an inch down");
    }
}
