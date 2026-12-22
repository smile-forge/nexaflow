using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Nexaflow.Shell.Services;
using Nexaflow.Features.Common;
using Nexaflow.Tests.Fixtures;
using Nexaflow.IO.Native.Windows;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// A folder watched through the shell's change notifications: what changes in it is told once a burst settles, naming the
/// entries that changed; a watch that is let go is told nothing more; and a folder the shell cannot name is not watched.
/// </summary>
[TestClass]
[TestCategory("Desktop")]
[DoNotParallelize]
[CoversNode("winfs-folder-watch")]
public class ShellFolderWatcherTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _folder = TestTemp.CreateSubdirectory("watch-").FullName;
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>The shell names the entry, or — when it has coalesced several notifications — says the whole folder changed.</summary>
    [TestMethod]
    public void AFileMadeInTheFolder_IsTold() => UiTurns.OnUi(async () =>
    {
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, new ShellChangeNotices());
        var told = new List<FolderChange>();
        using var watch = watcher.Watch(_folder, told.Add);
        await Armed(told);

        var made = Path.Combine(_folder, "made.txt");
        File.WriteAllText(made, "hello");
        await Told(() => told.Any(change => change.Touches(made)));
    });

    [TestMethod]
    public void ABurstOfChanges_IsToldOnce() => UiTurns.OnUi(async () =>
    {
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, new ShellChangeNotices());
        var told = new List<FolderChange>();
        using var watch = watcher.Watch(_folder, told.Add);
        await Armed(told);

        for (int i = 0; i < 5; i++) File.WriteAllText(Path.Combine(_folder, $"file{i}.txt"), "x");
        await Told(() => told.Count > 0);
        await Task.Delay(600);

        string seen = string.Join(" | ", told.Select(c => (c.Whole ? "whole; " : "") + string.Join(", ", c.Items)));
        Assert.AreEqual(1, told.Count, "five files made at once are one change: " + seen);
        Assert.IsTrue(Enumerable.Range(0, 5).All(i => told[0].Touches(Path.Combine(_folder, $"file{i}.txt"))), "naming each: " + seen);
    });

    [TestMethod]
    public void AWatchLetGo_IsToldNothingMore() => UiTurns.OnUi(async () =>
    {
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, new ShellChangeNotices());
        var told = new List<FolderChange>();
        var watch = watcher.Watch(_folder, told.Add);
        await Armed(told);
        watch.Dispose();

        File.WriteAllText(Path.Combine(_folder, "late.txt"), "x");
        await Task.Delay(800);

        Assert.AreEqual(0, told.Count);
    });

    [TestMethod]
    public void TwoWatchesOnOneFolder_AreBothTold() => UiTurns.OnUi(async () =>
    {
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, new ShellChangeNotices());
        var first = new List<FolderChange>();
        var second = new List<FolderChange>();
        using var one = watcher.Watch(_folder, first.Add);
        using var two = watcher.Watch(_folder, second.Add);
        await Armed(first);
        second.Clear();

        File.WriteAllText(Path.Combine(_folder, "shared.txt"), "x");
        await Told(() => first.Count > 0 && second.Count > 0);
    });

    /// <summary>A watched folder taken away is itself the change: its view reads it again, and finds it gone.</summary>
    [TestMethod]
    public void TheWatchedFolderDeleted_IsToldWhole() => UiTurns.OnUi(async () =>
    {
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, new ShellChangeNotices());
        var told = new List<FolderChange>();
        using var watch = watcher.Watch(_folder, told.Add);
        await Armed(told);
        foreach (var file in Directory.GetFiles(_folder)) File.Delete(file);
        await Told(() => told.Count > 0);
        await Task.Delay(500);
        told.Clear();

        Directory.Delete(_folder);
        await Told(() => told.Any(change => change.Whole));
    });

    [TestMethod]
    public void TheWatchedFolderRenamed_IsToldWhole() => UiTurns.OnUi(async () =>
    {
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, new ShellChangeNotices());
        string folder = Directory.CreateDirectory(Path.Combine(_folder, "before")).FullName;
        var told = new List<FolderChange>();
        using var watch = watcher.Watch(folder, told.Add);
        await Armed(told, folder);

        Directory.Move(folder, Path.Combine(_folder, "after"));
        await Told(() => told.Any(change => change.Whole));
    });

    /// <summary>Of several folders taken away at once the shell may name none; each one's watch is told all the same.</summary>
    [TestMethod]
    public void SeveralWatchedFoldersDeletedAtOnce_AreEachToldWhole() => UiTurns.OnUi(async () =>
    {
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, new ShellChangeNotices());
        var folders = Enumerable.Range(0, 6).Select(i => Directory.CreateDirectory(Path.Combine(_folder, $"held{i}")).FullName).ToList();
        var told = folders.Select(_ => new List<FolderChange>()).ToList();
        var watches = folders.Select((folder, i) => watcher.Watch(folder, told[i].Add)).ToList();
        await Task.WhenAll(folders.Select((folder, i) => Armed(told[i], folder)));
        foreach (var each in told) each.Clear();

        foreach (var folder in folders) Directory.Delete(folder, recursive: true);
        await Told(() => told.All(each => each.Any(change => change.Whole)));
        foreach (var watch in watches) watch.Dispose();
    });

    /// <summary>
    /// Waits until the shell is listening: its registration arms a moment after the call returns, and a change made before
    /// then goes unheard (the folder's own listing is what covers that moment in the app). Writes a marker until one is told,
    /// then lets that settle and forgets it.
    /// </summary>
    private async Task Armed(List<FolderChange> told, string? folder = null)
    {
        for (int i = 0; i < 50 && told.Count == 0; i++)
        {
            File.WriteAllText(Path.Combine(folder ?? _folder, $"arm{i}.txt"), "x");
            await Task.Delay(100);
        }
        await Task.Delay(500);
        Assert.IsTrue(told.Count > 0, "the shell never started listening");
        told.Clear();
    }

    /// <summary>Waits, the UI thread turning, until the shell's notification has done what <paramref name="done"/> asks.</summary>
    private static Task Told(Func<bool> done) => UiTurns.Until(done, "the shell's notification arrived", seconds: 10);
}
