using Avalonia;
using Avalonia.Media.Imaging;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Previews;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Previews;

/// <summary>
/// A page's snapshot is kept no larger than the preview needs: its longer edge brought down to <see cref="PageSnapshot.MaxEdge"/>,
/// its shape kept, and a small one decoded as it is.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class PageSnapshotTests
{
    [TestMethod]
    [DataRow(1000, 500, 480, 240)]
    [DataRow(300, 900, 160, 480)]
    [DataRow(960, 960, 480, 480)]
    [DataRow(200, 100, 200, 100)]
    public void ASnapshot_IsKeptNoLargerThanThePreviewNeeds(int width, int height, int keptWidth, int keptHeight) => AvaloniaSession.Run(() =>
    {
        var kept = PageSnapshot.Decode(Png(width, height));

        Assert.AreEqual(new PixelSize(keptWidth, keptHeight), kept.PixelSize);
    });

    [TestMethod]
    public void WhatIsNotAPng_IsRefused()
        => Assert.ThrowsExactly<ArgumentException>(() => PageSnapshot.Decode([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25]));

    private static byte[] Png(int width, int height)
    {
        using var picture = new RenderTargetBitmap(new PixelSize(width, height));
        using var png = new MemoryStream();
        picture.Save(png, new PngBitmapEncoderOptions());
        return png.ToArray();
    }
}
