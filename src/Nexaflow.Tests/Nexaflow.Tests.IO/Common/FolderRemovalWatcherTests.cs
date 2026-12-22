using System;
using System.IO;
using System.Threading;

using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.IO.Common;

/// <summary>A folder's own going is heard, whether it is deleted, renamed or taken with the folder holding it; what happens in it or beside it is not.</summary>
[TestClass]
[CoversNode("winfs-folder-watch")]
public class FolderRemovalWatcherTests
{
    private string _root = string.Empty;
    private string _folder = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _root   = TestTemp.CreateSubdirectory("removal-").FullName;
        _folder = Directory.CreateDirectory(Path.Combine(_root, "holding", "watched")).FullName;
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [TestMethod]
    public void TheFolderDeleted_IsHeard() => AssertHeard(() => Directory.Delete(_folder));

    [TestMethod]
    public void TheFolderRenamed_IsHeard() => AssertHeard(() => Directory.Move(_folder, _folder + "-after"));

    [TestMethod]
    public void TheFolderHoldingItDeleted_IsHeard() => AssertHeard(() => Directory.Delete(Path.GetDirectoryName(_folder)!, recursive: true));

    /// <summary>Its own deletion, heard after, shows the watch was listening all along.</summary>
    [TestMethod]
    public void WhatHappensInItOrBesideIt_IsNotHeard()
    {
        string beside = Directory.CreateDirectory(Path.Combine(_root, "holding", "beside")).FullName;
        using var removed = new ManualResetEventSlim();
        using var watcher = new FolderRemovalWatcher(_folder);
        watcher.Removed += removed.Set;
        watcher.Start();

        File.WriteAllText(Path.Combine(_folder, "in.txt"), "x");
        File.Delete(Path.Combine(_folder, "in.txt"));
        Directory.Move(beside, beside + "-after");
        Directory.Delete(beside + "-after");
        Assert.IsFalse(removed.Wait(300), "nothing took the folder away");

        Directory.Delete(_folder);
        Assert.IsTrue(removed.Wait(TimeSpan.FromSeconds(10)), "its own deletion is heard");
    }

    [TestMethod]
    public void ARoot_IsHeldByNoFolder()
        => Assert.ThrowsExactly<ArgumentException>(() => new FolderRemovalWatcher(Path.GetPathRoot(_folder)!));

    private void AssertHeard(Action takeAway)
    {
        using var removed = new ManualResetEventSlim();
        using var watcher = new FolderRemovalWatcher(_folder);
        watcher.Removed += removed.Set;
        watcher.Start();

        takeAway();
        Assert.IsTrue(removed.Wait(TimeSpan.FromSeconds(10)), "the folder's going was heard");
    }
}
