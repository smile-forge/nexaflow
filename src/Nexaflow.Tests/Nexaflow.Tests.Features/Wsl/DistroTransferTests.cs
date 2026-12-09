using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.Common.Jobs;
using Nexaflow.Features.Wsl;
using Nexaflow.Features.Wsl.FileActions;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.FilePane;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Location.Wsl;
using Nexaflow.IO.Terminal;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.Tests.Features.Console;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Wsl;

/// <summary>
/// Files move between this PC and a distro as a Windows person expects: dropped, pasted or picked files are copied into the shell's
/// folder as a job of the workspace's, each under its own name; a file of the Files panel opens in Nexaflow, goes onto the clipboard as
/// the file Explorer pastes, or is copied out to a folder of this PC; and the file browser's "Copy to Ubuntu" copies a selection of this
/// PC's files into the shell last looked at. The copy itself goes through the file system and says where it got to.
/// </summary>
[TestClass]
[CoversNode("wslshell-transfer")]
public sealed class DistroTransferTests
{
    private const string Home = $@"{TerminalFiles.Distro}\home\adam";

    private readonly FakeTerminal _distro = new();
    private readonly IShellServices _shell = Consoles.RunningShell();
    private readonly IVirtualFileSystem _files;

    public DistroTransferTests()
    {
        _files = TerminalFiles.With(_distro);
        _files.GetDisplayName(Arg.Any<string>()).Returns(ci => Path.GetFileName(ci.Arg<string>()));
        _files.ChildPath(Arg.Any<string>(), Arg.Any<string>()).Returns(ci => $@"{ci.ArgAt<string>(0)}\{ci.ArgAt<string>(1)}");
    }

    private async Task<WslShellViewModel> StartedOn(string folder)
    {
        var page = DistroShells.Open(TerminalShellRoute.ForLocationShell(_files, folder), _shell, Substitute.For<IAIService>(), new WslConfig());
        await page.ShellStarted;
        return page;
    }

    private DistroCopy StartedJob()
        => (DistroCopy)_shell.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(IShellServices.StartWorkspaceJob)).GetArguments()[0]!;

    /// <summary>The runtime's file systems, as far as the Files panel asks them: a pane over an empty folder, and each path handed over as
    /// <paramref name="handOver"/>, or as itself.</summary>
    private static IFileSystems FileSystems(string? handOver = null)
    {
        var source = Substitute.For<IFilePaneSource>();
        source.OpenFolderAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
              .Returns(call => ValueTask.FromResult<FilePaneFolder?>(new FilePaneFolder { Path = call.Arg<string>() }));
        var fileSystems = Substitute.For<IFileSystems>();
        fileSystems.CreatePane(Arg.Any<FileReach>()).Returns(_ => new FilePaneModel(source, Substitute.For<IFilePaneHost>()));
        fileSystems.HandOverAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                   .Returns(call => ValueTask.FromResult<string?>(handOver ?? call.Arg<string>()));
        return fileSystems;
    }

    [TestMethod]
    public async Task FilesDroppedOnTheFilesPanel_AreCopiedIntoTheShellsFolder_EachUnderItsOwnName()
    {
        using var page = await StartedOn(Home);
        var dropped = new DragPayload((DragKinds.Files, new[] { @"C:\work\notes.txt", @"C:\work\src" }));

        Assert.IsTrue(page.CanCopyIn(dropped));
        page.CopyIn(dropped);

        var job = StartedJob();
        CollectionAssert.AreEqual(new[] { $@"{Home}\notes.txt", $@"{Home}\src" }, job.Items.Select(i => i.Destination).ToArray());
        Assert.IsFalse(string.IsNullOrWhiteSpace(job.Description), "the row says what it copies, and where");
        Assert.IsFalse(page.CanCopyIn(new DragPayload((DragKinds.Text, "words"))), "words are typed, not copied");
    }

    [TestMethod]
    public async Task FilesOnTheClipboard_ArePastedIntoTheShellsFolder()
    {
        _shell.Clipboard.ReadAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
              .Returns(Task.FromResult<IDragPayload>(new DragPayload((DragKinds.Files, new[] { @"C:\work\a.png" }))));
        using var page = await StartedOn(Home);

        await page.PasteFilesCommand.ExecuteAsync(null);

        Assert.AreEqual($@"{Home}\a.png", StartedJob().Items.Single().Destination);
    }

    [TestMethod]
    public async Task AFileOfTheFilesPanel_OpensInNexaflow_AndAFolderIsChangedInto()
    {
        using var page = await StartedOn(Home);
        var panel = (IFilePaneCommands)new WslFilesPanel(FileSystems(), page);

        Assert.IsTrue(panel.Open(new FilePaneItem { Name = "notes.txt", Path = $@"{Home}\notes.txt" }));
        Assert.IsTrue(panel.Open(new FilePaneItem { Name = "src", Path = $@"{Home}\src", IsFolder = true }));

        _shell.Received().HandleObject(new FileViewRequest($@"{Home}\notes.txt"));
        StringAssert.Contains(_distro.Written, "cd -- '/home/adam/src'");
    }

    [TestMethod]
    public async Task AFileCopied_GoesOnTheClipboardAsTheFileWindowsOpens()
    {
        using var page = await StartedOn(Home);
        var panel = new WslFilesPanel(FileSystems(handOver: @"\\wsl.localhost\Probe\home\adam\notes.txt"), page);

        await panel.CopyEntryCommand.ExecuteAsync(new FilePaneItem { Name = "notes.txt", Path = $@"{Home}\notes.txt" });

        await _shell.Clipboard.Received().WriteAsync(
            Arg.Is<IDragPayload>(p => p.FilesOnDisk().SequenceEqual(new[] { @"\\wsl.localhost\Probe\home\adam\notes.txt" })),
            Arg.Any<CancellationToken>());
    }

    [TestMethod]
    public async Task AFileCopiedToWindows_LandsInTheFolderPicked()
    {
        _shell.PickFolderAsync(Arg.Any<string?>()).Returns(Task.FromResult<string?>(@"C:\Users\adam\Downloads"));
        using var page = await StartedOn(Home);
        var panel = new WslFilesPanel(FileSystems(), page);

        await panel.CopyToWindowsCommand.ExecuteAsync(new FilePaneItem { Name = "notes.txt", Path = $@"{Home}\notes.txt" });

        Assert.AreEqual(@"C:\Users\adam\Downloads\notes.txt", StartedJob().Items.Single().Destination);
    }

    [TestMethod]
    public async Task ARowsMenu_OpensIt_CopiesIt_AndCopiesItToWindows_EachNamedForAJourney()
    {
        using var page = await StartedOn(Home);
        var panel = (IFilePaneCommands)new WslFilesPanel(FileSystems(), page);

        var menu = panel.MenuFor([new FilePaneItem { Name = "notes.txt", Path = $@"{Home}\notes.txt" }]);

        CollectionAssert.AreEqual(new[] { "Wsl_FileOpen", "Wsl_FileCopy", "Wsl_FileCopyToWindows" }, menu.Select(m => m.AutomationId).ToArray());
        Assert.AreEqual(0, panel.MenuFor([]).Count, "nothing on blank space");
    }

    [TestMethod]
    public async Task TheCopy_GoesThroughTheFileSystem_SaysHowFarItGot_AndSaysWhenItIsDone()
    {
        var from = TestTemp.CreateSubdirectory("nexa-wsl-copy-from-").FullName;
        var to   = TestTemp.CreateSubdirectory("nexa-wsl-copy-to-").FullName;
        File.WriteAllText(Path.Combine(from, "notes.txt"), "half past");
        Directory.CreateDirectory(Path.Combine(from, "src"));
        File.WriteAllText(Path.Combine(from, "src", "main.c"), "int main;");
        var tab    = new Page();
        var landed = false;
        var job    = new DistroCopy(_shell, VirtualFileSystem.Instance, [Path.Combine(from, "notes.txt"), Path.Combine(from, "src")], to,
                                    "/home/adam", tab, () => landed = true);
        var run    = Substitute.For<IJobRun>();

        await job.RunAsync(run, CancellationToken.None);

        Assert.AreEqual("half past", File.ReadAllText(Path.Combine(to, "notes.txt")));
        Assert.AreEqual("int main;", File.ReadAllText(Path.Combine(to, "src", "main.c")), "a folder goes whole");
        Assert.IsTrue(landed, "the page is told, so its Files panel lists them");
        run.ReceivedWithAnyArgs().Tell(default);
        _shell.Received().ShowNotification(Arg.Any<string>(), tab);
    }

    [TestMethod]
    public async Task ANameAlreadyThere_IsKept_TheCopyTakingAFreeOneBesideIt()
    {
        var from = TestTemp.CreateSubdirectory("nexa-wsl-copy-from-").FullName;
        var to   = TestTemp.CreateSubdirectory("nexa-wsl-copy-to-").FullName;
        File.WriteAllText(Path.Combine(from, "notes.txt"), "new");
        File.WriteAllText(Path.Combine(to, "notes.txt"), "mine");

        await new DistroCopy(_shell, VirtualFileSystem.Instance, [Path.Combine(from, "notes.txt")], to, to, null)
            .RunAsync(Substitute.For<IJobRun>(), CancellationToken.None);

        Assert.AreEqual("mine", File.ReadAllText(Path.Combine(to, "notes.txt")));
        Assert.AreEqual(2, Directory.GetFiles(to).Length);
    }

    [TestMethod]
    [CoversNode("wslshell-send-to")]
    public async Task CopyToTheDistro_IsOfferedWhileAShellIsOpen_AndCopiesIntoTheOneLastLookedAt()
    {
        var locations = Substitute.For<ILocationDirectory>();
        locations.Mounted.Returns([new MountedLocation("probe", "Probe", DistroPlaces.Kind, TerminalFiles.Distro, LocationCapabilities.Shell, "wsl://Probe/")]);
        var tabs   = new List<Page>();
        _shell.GetOpenTabs().Returns(_ => tabs);
        var action = new SendToShellAction(_shell, locations);
        Assert.IsFalse(action.CanPerformAction, "no shell, nowhere to copy to");

        using var older = await StartedOn(Home);
        using var newer = await StartedOn($@"{TerminalFiles.Distro}\srv");
        foreach (var page in new[] { older, newer })
        {
            var tab = new Page { PageKind = WslShellTabRegistration.StaticPageKind, ViewModelFactory = () => page };
            tab.GetOrCreateViewModel();
            page.Tab = tab;
            tab.IsActive = true;
            tab.IsActive = false;
            tabs.Add(tab);
            await Task.Delay(20);
        }

        Assert.IsTrue(action.CanPerformAction);
        Assert.IsTrue(action.AppliesToFolder(@"C:\work"));
        Assert.IsFalse(action.AppliesToFolder(Home), "a distro's own folders are already there");
        Assert.IsTrue(await action.PerformActionAsync([@"C:\work\notes.txt", $@"{Home}\already-there.txt"]));

        var job = StartedJob();
        CollectionAssert.AreEqual(new[] { $@"{TerminalFiles.Distro}\srv\notes.txt" }, job.Items.Select(i => i.Destination).ToArray(),
                                  "into the shell last looked at, and only this PC's files");
    }
}

/// <summary>A copy into a real distro, where a fake cannot answer: a file of this PC lands in the distro's folder, its bytes intact.</summary>
[TestClass]
[DoNotParallelize]
[TestCategory("Interactive")]
[TestCategory("Wsl")]
[CoversNode("wslshell-transfer")]
public sealed class LiveDistroCopyTests
{
    private sealed class NoSecrets : ISecretStore
    {
        public string? Read(string target) => null;
        public void Write(string target, string? userName, string secret) { }
        public bool Delete(string target) => false;
    }

    [TestMethod]
    public async Task AFileOfThisPc_IsCopiedIntoTheDistro_AndBackOut()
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

        var local  = TestTemp.CreateSubdirectory("nexa-wsl-live-copy-").FullName;
        var source = Path.Combine(local, "notes 12.txt");
        File.WriteAllText(source, "from windows");
        var folder = $@"{set.Mounts[0].Root}\tmp\nexaflow-copy-{Guid.NewGuid():N}";
        await files.CreateDirectoryAsync(folder);
        try
        {
            var shell = Consoles.RunningShell();
            await new DistroCopy(shell, files, [source], folder, "/tmp", null).RunAsync(Substitute.For<IJobRun>(), CancellationToken.None);
            Assert.AreEqual("from windows", await files.ReadAllTextAsync(files.ChildPath(folder, "notes 12.txt")));

            var back = TestTemp.CreateSubdirectory("nexa-wsl-live-back-").FullName;
            await new DistroCopy(shell, files, [files.ChildPath(folder, "notes 12.txt")], back, back, null)
                .RunAsync(Substitute.For<IJobRun>(), CancellationToken.None);
            Assert.AreEqual("from windows", File.ReadAllText(Path.Combine(back, "notes 12.txt")));
        }
        finally
        {
            await files.DeleteAsync(folder, recursive: true);
            pool.Release(set);
        }
    }
}
