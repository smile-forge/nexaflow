using Nexaflow.Features.Common.ThisPc;
using Nexaflow.Features.PortableDevices;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.PortableDevices;

/// <summary>
/// Phones and cameras in This PC: a row per portable device's location, opening at its root with a phone's icon, one that could not
/// be mounted saying why, and no other kind of location among them.
/// </summary>
[TestClass]
[CoversNode("portable-devices")]
public sealed class PortableDeviceThisPcProviderTests
{
    private sealed class Locations : ILocationDirectory
    {
        public IReadOnlyList<MountedLocation> Mounted { get; set; } = [];

        public IReadOnlyList<UnreachableLocation> Unreachable { get; set; } = [];

        public event Action? Changed;

        public void Change() => Changed?.Invoke();
    }

    private static readonly MountedLocation Phone =
        new("wpd-usb-vid-04e8", "Galaxy S21", "wpd", "::wpd-usb-vid-04e8", LocationCapabilities.Watch, "wpd://Galaxy S21/");

    private static readonly MountedLocation Distro =
        new("wsl-ubuntu", "Ubuntu", "wsl", "::wsl-ubuntu", LocationCapabilities.Shell, "wsl://Ubuntu/");

    [TestMethod]
    public async Task APhone_IsARowOpeningAtItsRoot_AndNoOtherLocationIs()
    {
        var provider = new PortableDeviceThisPcProvider(new Locations { Mounted = [Distro, Phone] });

        var row = provider.GetItems().Single();
        Assert.AreEqual("::wpd-usb-vid-04e8", row.TargetPath);
        Assert.AreEqual("Galaxy S21", row.Label);
        Assert.AreEqual(ThisPcItemIcon.Phone, row.Icon);
        Assert.AreEqual(ThisPcItemBacking.Virtual, row.Backing);

        var detail = await provider.GetDetailAsync(row);
        Assert.IsTrue(detail.Available);
        Assert.IsTrue(detail.HasChildren);
    }

    [TestMethod]
    public async Task APhoneThatCouldNotBeMounted_IsListedUnavailable_SayingWhy()
    {
        var phone = new ConnectionProfile("wpd-usb-x", "wpd", "Pixel 8", "Pixel 8");
        var provider = new PortableDeviceThisPcProvider(new Locations { Unreachable = [new UnreachableLocation(phone, "Its id is already taken.")] });

        var row = provider.GetItems().Single();
        var detail = await provider.GetDetailAsync(row);

        Assert.AreEqual("::wpd-usb-x", row.TargetPath);
        Assert.IsFalse(detail.Available);
        StringAssert.Contains(detail.Label, "already taken");
    }

    [TestMethod]
    public void TheRowsFollowDevicesComingAndGoing()
    {
        var directory = new Locations();
        var provider  = new PortableDeviceThisPcProvider(directory);
        bool told = false;
        provider.Changed += () => told = true;

        directory.Mounted = [Phone];
        directory.Change();

        Assert.IsTrue(told);
        Assert.AreEqual("Galaxy S21", provider.GetItems().Single().Label);
    }
}
