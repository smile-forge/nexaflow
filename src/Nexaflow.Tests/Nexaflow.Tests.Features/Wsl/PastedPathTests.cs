using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl.Models;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Location.Wsl;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.Tests.Features.Console;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Wsl;

/// <summary>
/// A path of this PC pasted into a distro's shell — as Explorer's address bar or Copy as path gives it — arrives as the distro reaches it:
/// a drive's path under where the distro mounts the drives, a distro's own folder by its Linux path, quoted as the shell reads it. Anything
/// else pasted, and everything typed, arrives as it came.
/// </summary>
[TestClass]
[CoversNode("wslshell-paste-paths")]
public sealed class PastedPathTests
{
    private const string Home = $@"{TerminalFiles.Distro}\home\adam";

    private readonly FakeTerminal _distro = new();
    private readonly IShellServices _shell = Consoles.RunningShell();
    private readonly IVirtualFileSystem _files;

    /// <summary>A distro that mounts this PC's drives under /mnt/, as wslpath says.</summary>
    private sealed class MountsUnderMnt : IProgramHost
    {
        public string Label => "Probe";
        public string? HostPathOf(string path) => path;
        public string PathOnLocation(string hostPath) => hostPath;

        public ValueTask<ProgramExit> RunProgramAsync(ProgramRun run, IProgress<string>? lines, CancellationToken ct)
            => ValueTask.FromResult(run.Program == "wslpath" ? new ProgramExit(0, "/mnt/c/\n", "") : new ProgramExit(127, "", "not here"));
    }

    public PastedPathTests()
    {
        _files = TerminalFiles.With(_distro);
        _files.GetProgramHost(Arg.Any<string>()).Returns(new MountsUnderMnt());
    }

    private async Task<string> Pasted(string text)
    {
        using var page = DistroShells.Open(TerminalShellRoute.ForLocationShell(_files, Home), _shell);
        await page.ShellStarted;
        var before = _distro.Written.Length;
        page.Type(text);
        return _distro.Written[before..];
    }

    [TestMethod]
    public async Task ADrivesPath_ArrivesWhereTheDistroMountsIt_QuotedAndStillBracketed()
        => Assert.AreEqual("\u001b[200~'/mnt/c/Users/adam/My Site'\u001b[201~", await Pasted("\u001b[200~C:\\Users\\adam\\My Site\u001b[201~"));

    [TestMethod]
    public async Task ADistrosOwnFolder_ArrivesByItsLinuxPath()
    {
        _files.TryToVirtual(@"\\wsl.localhost\Probe\home\adam\notes.txt").Returns($@"{Home}\notes.txt");

        Assert.AreEqual("'/home/adam/notes.txt'", await Pasted(@"\\wsl.localhost\Probe\home\adam\notes.txt"));
    }

    [TestMethod]
    public async Task AnythingElse_ArrivesAsItCame()
    {
        Assert.AreEqual("echo C:\\work", await Pasted("echo C:\\work"), "a line that names a path is not a path");
        Assert.AreEqual("C", await Pasted("C"), "what is typed is typed");
        Assert.AreEqual("relative\\folder", await Pasted("relative\\folder"));
    }

    [TestMethod]
    public void TheDrives_AreWhereWslpathSaysTheyAre()
    {
        var drives = new WindowsDrives();
        Assert.IsNull(drives.ToLinux(@"C:\work"), "not before the distro has said");

        drives.LearnAsync(new MountsUnderMnt(), Home, CancellationToken.None).GetAwaiter().GetResult();

        Assert.AreEqual("/mnt/", drives.MountRoot);
        Assert.AreEqual("/mnt/d/data/x.csv", drives.ToLinux(@"D:\data\x.csv"));
        Assert.AreEqual("/mnt/c", drives.ToLinux(@"C:\"));
        Assert.IsNull(drives.ToLinux(@"\\server\share\x"), "a share is no lettered drive");
    }
}

/// <summary>Where a real distro mounts this PC's drives, as its own wslpath says.</summary>
[TestClass]
[DoNotParallelize]
[TestCategory("Interactive")]
[TestCategory("Wsl")]
[CoversNode("wslshell-paste-paths")]
public sealed class LiveWindowsDrivesTests
{
    private sealed class NoSecrets : ISecretStore
    {
        public string? Read(string target) => null;
        public void Write(string target, string? userName, string secret) { }
        public bool Delete(string target) => false;
    }

    [TestMethod]
    public async Task TheDistroSaysWhereItMountsTheDrives()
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
        try
        {
            var folder = $@"{set.Mounts[0].Root}\tmp";
            var drives = new WindowsDrives();
            await drives.LearnAsync(files.GetProgramHost(folder)!, folder, CancellationToken.None);

            Assert.IsNotNull(drives.MountRoot);
            StringAssert.EndsWith(drives.ToLinux(@"C:\Windows"), "/c/Windows");
        }
        finally
        {
            pool.Release(set);
        }
    }
}
