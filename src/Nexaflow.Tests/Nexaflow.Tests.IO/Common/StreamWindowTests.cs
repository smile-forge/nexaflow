using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.IO.Common;

/// <summary>A window onto part of a stream reads, seeks and ends as if that part were the whole stream, and leaves the rest alone.</summary>
[TestClass]
[CoversNode("compressed-backends")]
public class StreamWindowTests
{
    private static MemoryStream Bytes() => new([.. Enumerable.Range(0, 32).Select(i => (byte)i)]);

    [TestMethod]
    public void AWindow_ReadsItsPartFromTheStart_AndEndsWhereThePartEnds()
    {
        using var window = new StreamWindow(Bytes(), offset: 10, length: 6);

        var read = new byte[16];
        var count = window.Read(read, 0, read.Length);

        Assert.AreEqual(6, count, "no further than its part");
        CollectionAssert.AreEqual(new byte[] { 10, 11, 12, 13, 14, 15 }, read[..6]);
        Assert.AreEqual(0, window.Read(read, 0, read.Length), "at its end, nothing more");
        Assert.AreEqual(6, window.Length);
    }

    [TestMethod]
    public void AWindow_SeeksWithinItsPart_FromEachOrigin()
    {
        using var window = new StreamWindow(Bytes(), offset: 10, length: 6);

        window.Seek(2, SeekOrigin.Begin);
        Assert.AreEqual(12, window.ReadByte());
        window.Seek(1, SeekOrigin.Current);
        Assert.AreEqual(14, window.ReadByte());
        window.Seek(-1, SeekOrigin.End);
        Assert.AreEqual(15, window.ReadByte());
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => window.Position = -1);
    }

    [TestMethod]
    public void AWindow_ReadsWhereItStands_WhateverTheStreamBeneathWasMovedTo()
    {
        var inner = Bytes();
        using var window = new StreamWindow(inner, offset: 4, length: 8, leaveOpen: true);

        window.Position = 3;
        inner.Position = 30;   // another reader of the same stream moved it

        Assert.AreEqual(7, window.ReadByte());
    }

    [TestMethod]
    public void AWindow_LeftOpen_LeavesItsStreamOpen_OtherwiseClosesIt()
    {
        var kept = Bytes();
        new StreamWindow(kept, 0, 4, leaveOpen: true).Dispose();
        Assert.IsTrue(kept.CanRead, "left open");

        var owned = Bytes();
        new StreamWindow(owned, 0, 4).Dispose();
        Assert.IsFalse(owned.CanRead, "closed with the window");
    }

    [TestMethod]
    public void AWindow_IsReadOnly()
    {
        using var window = new StreamWindow(Bytes(), 0, 4);

        Assert.IsFalse(window.CanWrite);
        Assert.ThrowsExactly<NotSupportedException>(() => window.WriteByte(1));
        Assert.ThrowsExactly<NotSupportedException>(() => window.SetLength(2));
    }
}
