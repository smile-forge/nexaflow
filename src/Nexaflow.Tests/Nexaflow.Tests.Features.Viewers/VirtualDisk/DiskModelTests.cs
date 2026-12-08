using System;
using System.Linq;
using Nexaflow.Features.VirtualDisk.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.VirtualDisk;

/// <summary>
/// What the inspector decides in no view: an entry's place in the image read from its path, and the order a folder's entries are
/// listed in — folders before files whichever column orders them, so ordering never pulls an entry out from under its folder.
/// </summary>
[TestClass]
[CoversNode("vdisk-contents-order")]
public class DiskModelTests
{
    private static DiskEntry Folder(string path) => new(path, IsFolder: true, 0, default);
    private static DiskEntry File(string path, long size, int day = 1) => new(path, IsFolder: false, size, new DateTime(2026, 1, day));

    [TestMethod]
    [CoversNode("vdisk-contents-tree")]
    public void AnEntry_IsPlacedByItsPath()
    {
        var deep = File("Volume 1/docs/guide.txt", 10);

        Assert.AreEqual("guide.txt", deep.Name);
        Assert.AreEqual(2, deep.Depth, "two folders above it");
        Assert.AreEqual("Volume 1/docs", deep.FolderPath);
        Assert.IsNull(File("readme.txt", 1).FolderPath, "an entry at the root has no folder");
        Assert.AreEqual("docs/guide.txt", DiskEntry.PathOf("docs", "guide.txt"));
        Assert.AreEqual("guide.txt", DiskEntry.PathOf(string.Empty, "guide.txt"));
        Assert.AreEqual("docs/guide.txt", DiskEntry.Normalise(@"\docs\guide.txt\"), "however a person or the model writes it");
    }

    [TestMethod]
    public void ByName_ListsFoldersFirst_ThenEachByName_IgnoringCase()
    {
        DiskEntry[] entries = [File("b.txt", 1), Folder("Zeta"), File("A.txt", 2), Folder("alpha")];

        var ordered = entries.Order(DiskEntryOrder.ByName).Select(e => e.Name).ToArray();

        CollectionAssert.AreEqual(new[] { "alpha", "Zeta", "A.txt", "b.txt" }, ordered);
    }

    [TestMethod]
    public void BySize_OrdersTheFiles_EitherWay_AndKeepsTheFoldersAboveThem()
    {
        DiskEntry[] entries = [File("mid.log", 100), Folder("docs"), File("big.bin", 300), File("small.txt", 10)];

        var up   = entries.Order(DiskEntryOrder.For("Size", ascending: true)).Select(e => e.Name).ToArray();
        var down = entries.Order(DiskEntryOrder.For("Size", ascending: false)).Select(e => e.Name).ToArray();

        CollectionAssert.AreEqual(new[] { "docs", "small.txt", "mid.log", "big.bin" }, up);
        CollectionAssert.AreEqual(new[] { "docs", "big.bin", "mid.log", "small.txt" }, down, "the other way, folders still first");
    }

    [TestMethod]
    public void ByModified_OrdersByDate_AndEntriesItCannotTellApart_ByName()
    {
        DiskEntry[] entries = [File("c.txt", 1, day: 3), File("b.txt", 1, day: 1), File("a.txt", 1, day: 3)];

        var ordered = entries.Order(DiskEntryOrder.For("Modified", ascending: false)).Select(e => e.Name).ToArray();

        CollectionAssert.AreEqual(new[] { "a.txt", "c.txt", "b.txt" }, ordered, "newest first, and the two of a day by name");
    }

    [TestMethod]
    public void AKeyItDoesNotKnow_ListsByName() =>
        Assert.AreSame(DiskEntryOrder.ByName, DiskEntryOrder.For("Colour", ascending: false));
}
