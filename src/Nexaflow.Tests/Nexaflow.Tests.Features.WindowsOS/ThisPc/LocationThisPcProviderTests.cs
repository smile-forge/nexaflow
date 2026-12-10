using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.Common.ThisPc;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.ThisPc;

/// <summary>
/// The runtime's locations in This PC that no feature lists as its own: a row per location this computer's provider answers for,
/// opening at its own root; one per connection that could not be mounted, saying why; none for a location with a provider of its own —
/// a distro, a phone — whose feature lists it; and nothing that would touch a location to draw them.
/// </summary>
[TestClass]
[CoversNode("locations-this-pc")]
public sealed class LocationThisPcProviderTests
{
    private sealed class Locations : ILocationDirectory
    {
        public IReadOnlyList<MountedLocation> Mounted { get; set; } = [];

        public IReadOnlyList<UnreachableLocation> Unreachable { get; set; } = [];

        public event Action? Changed;

        public void Change() => Changed?.Invoke();
    }

    /// <summary>A shell whose file systems give a path to the provider whose id is first named for a prefix of it, else to this
    /// computer's.</summary>
    private static IShellServices Owning(params (string Prefix, string Id)[] owners)
    {
        var providers = new Dictionary<string, IFileSystemProvider>();
        foreach (var id in owners.Select(o => o.Id).Append(WindowsFileSystemProvider.WindowsId).Distinct())
        {
            var provider = Substitute.For<IFileSystemProvider>();
            provider.Id.Returns(id);
            providers[id] = provider;
        }
        var fileSystems = Substitute.For<IFileSystems>();
        fileSystems.ProviderFor(Arg.Any<string>()).Returns(call =>
            providers[owners.FirstOrDefault(o => call.Arg<string>().StartsWith(o.Prefix, StringComparison.OrdinalIgnoreCase)).Id
                      ?? WindowsFileSystemProvider.WindowsId]);
        var shell = Substitute.For<IShellServices>();
        shell.FileSystems.Returns(fileSystems);
        return shell;
    }

    private static readonly MountedLocation Nas = new("sftp-nas", "NAS", "sftp", "::sftp-nas", LocationCapabilities.Shell, "sftp://nas/");

    [TestMethod]
    public void AServerIsANetworkRow_OpeningAtItsRoot()
    {
        var row = new LocationThisPcProvider(new Locations { Mounted = [Nas] }, Owning()).GetItems().Single();

        Assert.AreEqual("::sftp-nas", row.TargetPath);
        Assert.AreEqual("NAS", row.Label);
        Assert.AreEqual(ThisPcItemBacking.Virtual, row.Backing, "a location is served by the file system, not mounted from a folder");
        Assert.AreEqual(ThisPcItemIcon.Network, row.Icon);
    }

    [TestMethod]
    public void ALocationOnThisComputer_IsADiskRow()
    {
        var here = new MountedLocation("mem-here", "Here", "mem", "::mem-here", LocationCapabilities.SameMachine, "mem://here/");
        Assert.AreEqual(ThisPcItemIcon.Disk, new LocationThisPcProvider(new Locations { Mounted = [here] }, Owning()).GetItems().Single().Icon);
    }

    [TestMethod]
    public void ALocationWithAProviderOfItsOwn_IsLeftToItsFeature()
    {
        var distro = new MountedLocation("wsl-ubuntu", "Ubuntu", "wsl", "::wsl-ubuntu", LocationCapabilities.SameMachine, "wsl://Ubuntu/");
        var phone  = new MountedLocation("wpd-usb-x", "Pixel 8", "wpd", "::wpd-usb-x", LocationCapabilities.Watch, "wpd://Pixel 8/");
        var provider = new LocationThisPcProvider(new Locations { Mounted = [distro, Nas, phone] }, Owning(("::wsl-", "wsl"), ("::wpd-", "phone")));

        Assert.AreEqual("NAS", provider.GetItems().Single().Label, "the distro and the phone are their features' rows");
    }

    [TestMethod]
    public async Task AMountedLocationIsThere_WithoutBeingTouched()
    {
        var provider = new LocationThisPcProvider(new Locations { Mounted = [Nas] }, Owning());

        var detail = await provider.GetDetailAsync(provider.GetItems().Single());

        Assert.IsTrue(detail.Available);
        Assert.IsTrue(detail.HasChildren);
    }

    [TestMethod]
    public async Task AConnectionThatCouldNotBeMounted_IsListedUnavailable_SayingWhy()
    {
        var gone = new ConnectionProfile("ftp-old", "ftp", "Old FTP", "old");
        var provider = new LocationThisPcProvider(new Locations { Unreachable = [new UnreachableLocation(gone, "No backend reaches 'ftp' locations.")] },
                                                  Owning());

        var row    = provider.GetItems().Single();
        var detail = await provider.GetDetailAsync(row);

        Assert.AreEqual("::ftp-old", row.TargetPath);
        Assert.IsFalse(detail.Available);
        StringAssert.Contains(detail.Label, "No backend reaches");
    }

    [TestMethod]
    public void TheRowsFollowTheRuntime()
    {
        var directory = new Locations();
        var provider  = new LocationThisPcProvider(directory, Owning());
        bool told = false;
        provider.Changed += () => told = true;

        directory.Mounted = [Nas];
        directory.Change();

        Assert.IsTrue(told);
        Assert.AreEqual("NAS", provider.GetItems().Single().Label);
    }
}
