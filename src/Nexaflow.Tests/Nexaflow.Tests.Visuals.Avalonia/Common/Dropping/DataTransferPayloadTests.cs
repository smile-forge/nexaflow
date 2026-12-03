using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Interaction;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Dropping;

/// <summary>The formats other applications drag in, read as the kinds targets name.</summary>
/// <remarks>
/// A file with no path of its own — what the platform reads out of a mail's attachment or a zip — cannot be made here: only
/// the platform makes one, from a real drag. What is read of it is the same reading as a file's, by name and content.
/// </remarks>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class DataTransferPayloadTests
{
    private static DataTransfer Holding(params DataTransferItem[] items)
    {
        var data = new DataTransfer();
        foreach (var item in items) data.Add(item);
        return data;
    }

    private static DataTransferItem Bytes(string format, byte[] bytes)
    {
        var item = new DataTransferItem();
        item.Set(DataFormat.CreateBytesPlatformFormat(format), bytes);
        return item;
    }

    [TestMethod]
    public void Files_AreTheirPaths() => AvaloniaSession.Run(() =>
    {
        using var disk = new TempDisk();
        var path = disk.File("a.txt");
        var window = new Window();
        using var payload = new DataTransferPayload(Holding(DataTransferItem.CreateFile(TempDisk.Item(window, path))));

        Assert.IsTrue(payload.CarriesFiles());
        CollectionAssert.AreEqual(new[] { path }, payload.Files().ToArray());
        Assert.IsFalse(payload.Contains(DragKinds.FileContents), "a file on disk is a file, not content");
        window.Close();
    });

    [TestMethod]
    public void FilesCut_AreSaidToBeCutBySource() => AvaloniaSession.Run(() =>
    {
        using var disk = new TempDisk();
        var window = new Window();
        var item = DataTransferItem.CreateFile(TempDisk.Item(window, disk.File("a.txt")));
        item.Set(DataFormat.CreateBytesPlatformFormat("Preferred DropEffect"), BitConverter.GetBytes((int)DragDropEffects.Move));
        using var payload = new DataTransferPayload(Holding(item));

        Assert.IsTrue(payload.Contains(DragKinds.FilesCut));
        window.Close();
    });

    [TestMethod]
    public void ALinkDraggedFromABrowser_IsALink()
    {
        using var payload = new DataTransferPayload(Holding(Bytes("UniformResourceLocatorW", Encoding.Unicode.GetBytes("https://example.com\0"))));

        Assert.AreEqual("https://example.com", payload.Link());
        Assert.IsFalse(payload.CarriesFiles());
    }

    [TestMethod]
    public void WordsThatAreOneAddress_AreALinkAsWell()
    {
        using var payload = new DataTransferPayload(Holding(DataTransferItem.CreateText(" https://example.com/a ")));

        Assert.AreEqual("https://example.com/a", payload.Link());
        Assert.IsTrue(payload.Contains(DragKinds.Text));
    }

    [TestMethod]
    public void Html_IsReadToTheNulThatEndsIt()
    {
        using var payload = new DataTransferPayload(Holding(Bytes("HTML Format", Encoding.UTF8.GetBytes("<b>bold</b>\0junk"))));

        Assert.AreEqual("<b>bold</b>", payload.Html());
    }

    [TestMethod]
    public void APicture_IsPngBytes() => AvaloniaSession.Run(() =>
    {
        var item = new DataTransferItem();
        item.SetBitmap(new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul));
        using var payload = new DataTransferPayload(Holding(item));

        var png = payload.Image();

        Assert.IsNotNull(png);
        CollectionAssert.AreEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
    });

    [TestMethod]
    public void APictureTheSourceEncoded_IsTakenAsItEncodedIt()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
        using var payload = new DataTransferPayload(Holding(Bytes("PNG", png)));

        CollectionAssert.AreEqual(png, payload.Image());
    }

    [TestMethod]
    public void TheAppsOwnKind_IsItselfAndNothingShared()
    {
        var row = new object();
        var item = new DataTransferItem();
        item.Set(DataFormat.CreateBytesPlatformFormat("Nexaflow.Tests.Kind"), Encoding.Unicode.GetBytes("value\0"));
        item.Set(DataFormat.CreateInProcessFormat<object>("Nexaflow.Tests.Row"), row);
        using var payload = new DataTransferPayload(Holding(item));

        Assert.AreEqual("value", payload.Read("Nexaflow.Tests.Kind"), "words as Windows carries them");
        Assert.AreSame(row, payload.Read("Nexaflow.Tests.Row"), "an object, within the process");
        Assert.IsFalse(payload.IsShareable());
    }

    [TestMethod]
    public void OnceLetGo_NothingIsRead()
    {
        var payload = new DataTransferPayload(Holding(DataTransferItem.CreateText("words")));
        payload.Dispose();

        Assert.IsFalse(payload.Contains(DragKinds.Text));
    }

    /// <summary>The clipboard is read asynchronously: what it held is fetched first, for the kinds asked and no others.</summary>
    [TestMethod]
    public void TheClipboardsTransfer_IsReadForTheKindsAsked()
    {
        var item = DataTransferItem.CreateText("words");
        item.Set(DataFormat.CreateBytesPlatformFormat("HTML Format"), Encoding.UTF8.GetBytes("<i>words</i>\0"));

        using var payload = DataTransferPayload.ReadAsync(Holding(item), [DragKinds.Text]).GetAwaiter().GetResult();

        Assert.AreEqual("words", payload.Text());
        Assert.IsFalse(payload.Contains(DragKinds.Html), "not asked for, so not fetched");
    }
}
