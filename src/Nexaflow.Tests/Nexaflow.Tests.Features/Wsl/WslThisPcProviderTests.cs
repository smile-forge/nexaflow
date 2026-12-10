using Nexaflow.Features.Common.ThisPc;
using Nexaflow.Features.Wsl;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Wsl;

/// <summary>WSL distros in This PC: a row per mounted distro, a Linux on this PC opening at its root, no other location among them,
/// and the rows following the runtime as distros are mounted.</summary>
[TestClass]
[CoversNode("locations-this-pc")]
public sealed class WslThisPcProviderTests
{
    private sealed class Locations : ILocationDirectory
    {
        public IReadOnlyList<MountedLocation> Mounted { get; set; } = [];

        public IReadOnlyList<UnreachableLocation> Unreachable { get; set; } = [];

        public event Action? Changed;

        public void Change() => Changed?.Invoke();
    }

    private static MountedLocation Distro(string name)
        => new($"wsl-{name.ToLowerInvariant()}", name, "wsl", $"::wsl-{name.ToLowerInvariant()}",
               LocationCapabilities.Shell | LocationCapabilities.SameMachine, $"wsl://{name}/");

    private static readonly MountedLocation Nas = new("sftp-nas", "NAS", "sftp", "::sftp-nas", LocationCapabilities.Shell, "sftp://nas/");

    [TestMethod]
    public async Task ADistroIsALinuxRow_OpeningAtItsRoot_AndNoOtherLocationIs()
    {
        var provider = new WslThisPcProvider(new Locations { Mounted = [Nas, Distro("Ubuntu")] });

        var row = provider.GetItems().Single();
        Assert.AreEqual("::wsl-ubuntu", row.TargetPath);
        Assert.AreEqual("Ubuntu", row.Label);
        Assert.AreEqual(ThisPcItemIcon.Linux, row.Icon, "a distro is a Linux on this PC, not a disk");
        Assert.AreEqual(ThisPcItemBacking.Virtual, row.Backing, "served by the file system, not mounted from a folder");

        var detail = await provider.GetDetailAsync(row);
        Assert.IsTrue(detail.Available);
        Assert.IsTrue(detail.HasChildren);
    }

    [TestMethod]
    public void TheRowsFollowTheRuntime_InTheOrderItMountedThem()
    {
        var directory = new Locations();
        var provider  = new WslThisPcProvider(directory);
        bool told = false;
        provider.Changed += () => told = true;

        directory.Mounted = [Distro("Debian"), Distro("Alpine")];
        directory.Change();

        Assert.IsTrue(told);
        CollectionAssert.AreEqual(new[] { "Debian", "Alpine" }, provider.GetItems().Select(r => r.Label).ToArray(), "the default distro first");
    }
}
