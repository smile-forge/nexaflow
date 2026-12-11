using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common.Listing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// What the session makes of the OS's notices of a folder's changes: a burst told once a quiet moment later, naming each entry; the
/// folder itself named told as a change to the whole of it; a folder listened to once however many watch it, and no longer once
/// none does; and a folder the OS cannot watch never told anything. The OS here is a stand-in that notes what a test says.
/// </summary>
[TestClass]
[CoversNode("winfs-folder-watch")]
public class SettledFolderWatcherTests
{
    private static readonly string Folder = Path.Combine(TestTemp.Root, "settled-watch");

    [TestMethod]
    public void ABurstNoted_IsToldOnce_NamingEachEntry() => UiTurns.OnUi(async () =>
    {
        var notices = new NoticesByHand();
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, notices);
        var told = new List<FolderChange>();
        using var watch = watcher.Watch(Folder, told.Add);

        string[] entries = [Path.Combine(Folder, "a.txt"), Path.Combine(Folder, "b.txt"), Path.Combine(Folder, "c.txt")];
        foreach (var entry in entries) notices.Note(Folder, entry);
        await UiTurns.Until(() => told.Count > 0, "the burst was told", seconds: 5);
        await Task.Delay(500);

        Assert.AreEqual(1, told.Count, "three notices at once are one change");
        Assert.IsFalse(told[0].Whole);
        CollectionAssert.AreEquivalent(entries, told[0].Items.ToList());
    });

    [TestMethod]
    public void TheFolderItselfNoted_IsToldWhole() => UiTurns.OnUi(async () =>
    {
        var notices = new NoticesByHand();
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, notices);
        var told = new List<FolderChange>();
        using var watch = watcher.Watch(Folder, told.Add);

        notices.Note(Folder, Folder);
        await UiTurns.Until(() => told.Count > 0, "the folder's own change was told", seconds: 5);

        Assert.IsTrue(told[0].Whole);
        Assert.AreEqual(0, told[0].Items.Count);
    });

    [TestMethod]
    public void TwoWatchesOnOneFolder_ListenOnce_AndLettingBothGo_EndsTheListening() => UiTurns.OnUi(() =>
    {
        var notices = new NoticesByHand();
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, notices);

        var one = watcher.Watch(Folder, _ => { });
        var two = watcher.Watch(Folder, _ => { });
        Assert.AreEqual(1, notices.Listens, "one folder is listened to once");

        one.Dispose();
        Assert.IsTrue(notices.IsListening(Folder), "a watch is left");
        two.Dispose();
        Assert.IsFalse(notices.IsListening(Folder), "no watch is left");
        return Task.CompletedTask;
    });

    [TestMethod]
    public void AFolderTheOsCannotWatch_IsNeverTold() => UiTurns.OnUi(async () =>
    {
        var notices = new NoticesByHand { Refuses = true };
        using var watcher = new SettledFolderWatcher(UiTurns.Ui, notices);
        var told = new List<FolderChange>();
        using var watch = watcher.Watch(Folder, told.Add);

        await Task.Delay(400);
        Assert.AreEqual(0, told.Count);
        Assert.IsFalse(notices.IsListening(Folder));
    });

    /// <summary>The OS's notices as a test gives them: each folder listened to, and what is noted in it when the test says.</summary>
    private sealed class NoticesByHand : IFolderChangeNotices
    {
        private readonly Dictionary<string, Action<string>> _listening = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Refuses every folder, as the OS does one it cannot name.</summary>
        public bool Refuses { get; init; }

        /// <summary>How many listenings were made.</summary>
        public int Listens { get; private set; }

        public bool IsListening(string folder) => _listening.ContainsKey(folder);

        public void Note(string folder, string changed) => _listening[folder](changed);

        public IDisposable? Listen(string folder, Action<string> noted)
        {
            if (Refuses) return null;
            Listens++;
            _listening[folder] = noted;
            return new Ending(() => _listening.Remove(folder));
        }

        private sealed class Ending(Action end) : IDisposable
        {
            public void Dispose() => end();
        }
    }
}
