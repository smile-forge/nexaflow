using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.Features.Wsl.Services;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Location.Wsl;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.Tests.Features.Console;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Wsl;

/// <summary>What a folder sync copies: names leave out every file or folder so named, paths match from the synced folder, excluded wins.</summary>
[TestClass]
[CoversNode("wslshell-sync")]
public sealed class SyncFilterTests
{
    [TestMethod]
    public void AName_LeavesOutEveryFolderSoNamed_WhereverItIs()
    {
        var filter = new SyncFilter(include: "", exclude: FolderSyncRule.DefaultExclude);

        Assert.IsTrue(filter.Excludes("node_modules"));
        Assert.IsTrue(filter.Excludes("web/node_modules/react/index.js"));
        Assert.IsFalse(filter.Copies("src/.git/config"));
        Assert.IsTrue(filter.Copies("src/main.c"), "with nothing to include, everything else is");
    }

    [TestMethod]
    public void WhatIsIncluded_IsAllThatIsCopied_ByNameOrByPath()
    {
        var filter = new SyncFilter(include: "*.cs; docs/**", exclude: "obj");

        Assert.IsTrue(filter.Copies("src/App.cs"));
        Assert.IsTrue(filter.Copies("docs/guide/intro.md"));
        Assert.IsFalse(filter.Copies("src/App.xaml"));
        Assert.IsFalse(filter.Copies("obj/Debug/App.cs"), "excluded wins");
    }
}

/// <summary>
/// A folder kept in sync, one way: the first compare copies what is missing or newer and leaves out what the rule leaves out; each change
/// after is copied once it settles; what the source deletes goes too only when the rule says; and nothing unchanged is copied twice.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("wslshell-sync")]
public sealed class FolderSyncTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly IShellServices _shell = Consoles.RunningShell();
    private string _from = "";
    private string _to = "";

    [TestInitialize]
    public void Folders()
    {
        FolderSync.Settle = TimeSpan.FromMilliseconds(100);
        _from = TestTemp.CreateSubdirectory("nexa-wsl-sync-from-").FullName;
        _to   = TestTemp.CreateSubdirectory("nexa-wsl-sync-to-").FullName;
        File.WriteAllText(Path.Combine(_from, "notes.txt"), "one");
        Directory.CreateDirectory(Path.Combine(_from, "src"));
        File.WriteAllText(Path.Combine(_from, "src", "main.c"), "int main;");
        Directory.CreateDirectory(Path.Combine(_from, "node_modules", "react"));
        File.WriteAllText(Path.Combine(_from, "node_modules", "react", "index.js"), "huge");
    }

    private FolderSync Sync(bool mirrorDeletes = false, bool paused = false, string include = "")
        => new(new FolderSyncRule { WindowsFolder = _from, DistroFolder = _to, MirrorDeletes = mirrorDeletes, Paused = paused, Include = include },
               VirtualFileSystem.Instance, _shell, path => path);

    private static async Task Until(Func<bool> met, string what)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!met())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail($"Waited for {what}.");
            await Task.Delay(50);
        }
    }

    [TestMethod]
    public async Task TheFirstCompare_CopiesWhatIsMissing_LeavingOutWhatTheRuleLeavesOut()
    {
        using var sync = Sync();
        sync.Start();

        await Until(() => sync.State == FolderSyncState.Watching, "the folders to be compared");
        Assert.AreEqual("one", File.ReadAllText(Path.Combine(_to, "notes.txt")));
        Assert.AreEqual("int main;", File.ReadAllText(Path.Combine(_to, "src", "main.c")));
        Assert.IsFalse(Directory.Exists(Path.Combine(_to, "node_modules")), "node_modules is made again, never copied");
        Assert.AreEqual(2, sync.FilesCopied);
    }

    [TestMethod]
    public async Task AChangeAfterwards_IsCopiedOnceItSettles()
    {
        using var sync = Sync();
        sync.Start();
        await Until(() => sync.State == FolderSyncState.Watching, "the folders to be compared");

        File.WriteAllText(Path.Combine(_from, "src", "util.c"), "int util;");
        File.WriteAllText(Path.Combine(_from, "notes.txt"), "one, two");

        await Until(() => File.Exists(Path.Combine(_to, "src", "util.c")) && File.ReadAllText(Path.Combine(_to, "notes.txt")) == "one, two",
                    "the new file and the changed one to be copied");
    }

    [TestMethod]
    public async Task WhatTheSourceDeletes_GoesOnlyWhenTheRuleSays()
    {
        File.WriteAllText(Path.Combine(_to, "stale.txt"), "old");
        using (var keeping = Sync())
        {
            keeping.Start();
            await Until(() => keeping.State == FolderSyncState.Watching, "the folders to be compared");
        }
        Assert.IsTrue(File.Exists(Path.Combine(_to, "stale.txt")), "a sync that does not mirror deletes nothing");

        using var mirroring = Sync(mirrorDeletes: true);
        mirroring.Start();
        await Until(() => mirroring.State == FolderSyncState.Watching, "the folders to be compared");
        Assert.IsFalse(File.Exists(Path.Combine(_to, "stale.txt")));

        File.Delete(Path.Combine(_from, "src", "main.c"));
        await Until(() => !File.Exists(Path.Combine(_to, "src", "main.c")), "the deleted file to go");
    }

    [TestMethod]
    public async Task NothingUnchanged_IsCopiedTwice()
    {
        using (var first = Sync())
        {
            first.Start();
            await Until(() => first.State == FolderSyncState.Watching, "the first compare");
        }

        using var second = Sync();
        second.Start();
        await Until(() => second.State == FolderSyncState.Watching, "the second compare");
        Assert.AreEqual(0, second.FilesCopied);
    }

    [TestMethod]
    public void APausedSync_IsKeptButDoesNotRun()
    {
        using var sync = Sync(paused: true);
        sync.Start();

        Assert.AreEqual(FolderSyncState.Paused, sync.State);
        Assert.IsFalse(sync.IsActive);
        Assert.IsFalse(File.Exists(Path.Combine(_to, "notes.txt")));
    }
}

/// <summary>
/// A sync runs while a shell of its distro is open, and only then: the pages of a distro hold its rules, a rule runs once however many
/// hold it, and it stops once the last lets go — closing the tab stops it. Adding, editing, pausing and removing a rule keeps the settings.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("wslshell-sync")]
public sealed class FolderSyncsTests
{
    private const string Home = $@"{TerminalFiles.Distro}\home\adam";

    private readonly IShellServices _shell = Consoles.RunningShell();
    private readonly WslConfig _config = new();
    private readonly FakeTerminal _distro = new();

    private FolderSyncRule Rule(string windows, bool paused = true)
        => new() { WindowsFolder = windows, DistroFolder = $@"{Home}\src", Paused = paused };

    [TestMethod]
    public void ARule_RunsOnce_HoweverManyShellsHoldIt_AndStopsWhenTheLastLetsGo()
    {
        var syncs = new FolderSyncs(_config, _shell, TerminalFiles.With(_distro));
        var rule  = Rule(@"C:\work");
        syncs.Save(rule);

        var first  = syncs.Hold(rule, path => path);
        var second = syncs.Hold(rule, path => path);
        var sync   = syncs.SyncOf(rule);
        Assert.IsNotNull(sync);

        first.Dispose();
        Assert.AreSame(sync, syncs.SyncOf(rule), "one shell still holds it");
        second.Dispose();
        Assert.IsNull(syncs.SyncOf(rule), "no shell holds it, so it stops");
    }

    [TestMethod]
    public void TheRules_AreTheSettings_AndEachDistroHasItsOwn()
    {
        var syncs = new FolderSyncs(_config, _shell, TerminalFiles.With(_distro));
        var mine  = Rule(@"C:\work");
        var other = new FolderSyncRule { WindowsFolder = @"C:\other", DistroFolder = @"::wsl-debian\srv" };

        syncs.Save(mine);
        syncs.Save(other);
        CollectionAssert.AreEqual(new[] { mine }, syncs.RulesOf(TerminalFiles.Distro).ToArray());

        syncs.SetPaused(mine, paused: false);
        Assert.IsFalse(_config.SyncRules.Single(r => r.Id == mine.Id).Paused);

        syncs.Remove(mine);
        CollectionAssert.AreEqual(new[] { other }, _config.SyncRules.ToArray());
        _shell.Received(4).SaveFeatureConfig(_config);
    }

    [TestMethod]
    public async Task ClosingTheShell_StopsItsDistrosSyncs()
    {
        var files = TerminalFiles.With(_distro);
        var syncs = new FolderSyncs(_config, _shell, files);
        var rule  = Rule(@"C:\work");
        syncs.Save(rule);

        var page = new Nexaflow.Features.Wsl.ViewModels.WslShellViewModel(TerminalShellRoute.ForLocationShell(files, Home), _shell,
                                                                          Substitute.For<IAIService>(), _config, syncs);
        await page.ShellStarted;
        Assert.AreSame(syncs.SyncOf(rule), page.Syncs.Single(), "the shell holds its distro's rule, and lists it");

        page.Dispose();
        Assert.IsNull(syncs.SyncOf(rule), "the tab closed, so the sync stopped");
    }
}

/// <summary>A sync into a real distro, where a fake cannot answer: a folder of this PC is copied in, and a change to it follows.</summary>
[TestClass]
[DoNotParallelize]
[TestCategory("Interactive")]
[TestCategory("Wsl")]
[CoversNode("wslshell-sync")]
public sealed class LiveFolderSyncTests
{
    private sealed class NoSecrets : ISecretStore
    {
        public string? Read(string target) => null;
        public void Write(string target, string? userName, string secret) { }
        public bool Delete(string target) => false;
    }

    [TestMethod]
    public async Task AFolderOfThisPc_IsKeptInSyncWithTheDistro()
    {
        var provider = new WslLocationProvider();
        var distros  = await provider.DiscoverAsync(CancellationToken.None);
        if (distros.Count == 0) Assert.Inconclusive("WSL has no distro installed on this machine.");

        var registry = new LocationProviderRegistry();
        registry.Register(provider);
        await using var pool = new LocationSessionPool(registry, new StoredCredentialSource(new NoSecrets()));
        var set   = pool.Acquire([distros[0]]);
        var files = new LocationFileSystem(VirtualFileSystem.Instance);
        files.RegisterLocation(set.Mounts[0]);

        FolderSync.Settle = TimeSpan.FromMilliseconds(200);
        var local = TestTemp.CreateSubdirectory("nexa-wsl-live-sync-").FullName;
        File.WriteAllText(Path.Combine(local, "notes.txt"), "from windows");
        var folder = $@"{set.Mounts[0].Root}\tmp\nexaflow-sync-{Guid.NewGuid():N}";
        try
        {
            using var sync = new FolderSync(new FolderSyncRule { WindowsFolder = local, DistroFolder = folder }, files,
                                            Consoles.RunningShell(), path => path);
            sync.Start();

            var copied = files.ChildPath(folder, "notes.txt");
            for (var waited = 0; waited < 300 && !await files.ExistsAsync(copied); waited++) await Task.Delay(100);
            Assert.AreEqual("from windows", await files.ReadAllTextAsync(copied));

            File.WriteAllText(Path.Combine(local, "notes.txt"), "changed on windows");
            for (var waited = 0; waited < 300 && await files.ReadAllTextAsync(copied) != "changed on windows"; waited++) await Task.Delay(100);
            Assert.AreEqual("changed on windows", await files.ReadAllTextAsync(copied));
        }
        finally
        {
            if (await files.ExistsAsync(folder)) await files.DeleteAsync(folder, recursive: true);
            pool.Release(set);
        }
    }
}
