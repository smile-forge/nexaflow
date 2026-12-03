using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Interaction;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// What the app puts on the clipboard or drags out, written in the formats other applications read and read back as the same
/// kinds — the transfer's two halves meeting in one vocabulary.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class PayloadTransferTests
{
    /// <summary><paramref name="payload"/> written through a window's storage — on the headless platform, the disk.</summary>
    private static IDataTransfer Written(IDragPayload payload)
    {
        var window = new Window();
        try
        {
            return PayloadTransfer.FromAsync(payload, window.StorageProvider).GetAwaiter().GetResult();
        }
        finally
        {
            window.Close();
        }
    }

    private static DataTransferPayload RoundTrip(IDragPayload payload) => new(Written(payload));

    /// <summary>One pixel, red and half transparent.</summary>
    private static byte[] HalfTransparentPixel()
    {
        var bitmap = new WriteableBitmap(new PixelSize(1, 1), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var locked = bitmap.Lock()) Marshal.Copy(new byte[] { 0, 0, 255, 128 }, 0, locked.Address, 4);
        using var png = new MemoryStream();
        bitmap.Save(png, new PngBitmapEncoderOptions());
        return png.ToArray();
    }

    private static byte AlphaOf(byte[] png)
    {
        using var decoded = new Bitmap(new MemoryStream(png));
        var pixel = new byte[4];
        var pinned = GCHandle.Alloc(pixel, GCHandleType.Pinned);
        try
        {
            decoded.CopyPixels(new PixelRect(0, 0, 1, 1), pinned.AddrOfPinnedObject(), 4, 4);
        }
        finally
        {
            pinned.Free();
        }
        return pixel[3];
    }

    [TestMethod]
    public void Words_AreReadBackAsTheyWereWritten() => AvaloniaSession.Run(() =>
    {
        Assert.AreEqual("naïve — café", Written(ComposedPayload.OfText("naïve — café")).TryGetText());
        using var read = RoundTrip(ComposedPayload.OfText("naïve — café"));
        Assert.AreEqual("naïve — café", read.Text());
    });

    [TestMethod]
    public void APicture_KeepsItsTransparency_AndIsOfferedAsABitmap() => AvaloniaSession.Run(() =>
    {
        var png = HalfTransparentPixel();

        Assert.IsTrue(Written(ComposedPayload.OfImage(png)).Contains(DataFormat.Bitmap), "for what reads only a bitmap");
        using var read = RoundTrip(ComposedPayload.OfImage(png));
        Assert.AreEqual(128, AlphaOf(read.Image()!), "alpha and all");
    });

    [TestMethod]
    public void FilesCopied_AreNotCut_AndFilesCut_SaySo() => AvaloniaSession.Run(() =>
    {
        using var disk = new TempDisk();
        string[] paths = [disk.File("a.txt"), disk.Folder("b folder")];

        using var copied = RoundTrip(ComposedPayload.OfFiles(paths, cut: false));
        using var cut    = RoundTrip(ComposedPayload.OfFiles(paths, cut: true));

        CollectionAssert.AreEqual(paths, copied.Files().ToArray());
        Assert.IsFalse(copied.Contains(DragKinds.FilesCut));
        CollectionAssert.AreEqual(paths, cut.Files().ToArray());
        Assert.IsTrue(cut.Contains(DragKinds.FilesCut), "a paste moves what was cut, here or in Explorer");
    });

    [TestMethod]
    public void AFileNotOnDisk_IsNotOffered() => AvaloniaSession.Run(() =>
    {
        using var disk = new TempDisk();

        var written = Written(ComposedPayload.OfFiles([Path.Combine(disk.Root, "gone.txt")], cut: true));

        Assert.AreEqual(0, written.Formats.Count, "neither the file nor that it was cut");
    });

    [TestMethod]
    public void HtmlAndWords_TravelTogether() => AvaloniaSession.Run(() =>
    {
        using var read = RoundTrip(ComposedPayload.OfText("bold").With(DragKinds.Html, "<b>bold</b>"));

        Assert.AreEqual("bold", read.Text());
        Assert.AreEqual("<b>bold</b>", read.Html());
    });

    [TestMethod]
    public void AKindOfTheAppsOwn_IsReadBackAsItself() => AvaloniaSession.Run(() =>
    {
        var row = new object();
        using var read = RoundTrip(ComposedPayload.Empty.With("Nexaflow.Tests.Markdown", "# title").With("Nexaflow.Tests.Row", row));

        Assert.AreEqual("# title", read.Read("Nexaflow.Tests.Markdown"));
        Assert.AreSame(row, read.Read("Nexaflow.Tests.Row"));
    });

    [TestMethod]
    public void NothingComposed_PutsNothingThere() => AvaloniaSession.Run(() =>
        Assert.AreEqual(0, Written(ComposedPayload.Empty).Formats.Count));
}
