using Nexaflow.IO.Common.Hardware;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Location.Wpd;
using Nexaflow.IO.Native.Windows;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.IO.Location;

/// <summary>
/// The portable-device location against whatever phone or camera this machine has plugged in, reading only: it is found, named
/// by its devnode, opens, and lists the storages it shares and the top of each. Inconclusive with none plugged in; a locked phone
/// shares no storage, and that is an answer too.
/// </summary>
[TestClass]
[CoversNode("io-locations-wpd")]
public class WpdLocationTests
{
    [TestMethod]
    public void ADevicesLocation_IsNamedByItsDevnode()
    {
        Assert.AreEqual("wpd-usb-vid-04e8-pid-6860-ms-comp-mtp-samsung-android-8-130557e0-2-0000",
            PortableDevices.LocationIdOf(@"USB\VID_04E8&PID_6860&MS_COMP_MTP&SAMSUNG_Android\8&130557e0&2&0000"));
    }

    [TestMethod]
    public void AVolumesPortableDeviceView_IsNotAPortableDevice()
    {
        Assert.IsTrue(PortableDevices.IsVolumeView(
            @"SWD\WPDBUSENUM\_??_USBSTOR#DISK&VEN_GENERIC&PROD_FLASH_DISK&REV_8.07#802E34F5&0#{53F56307-B6BF-11D0-94F2-00A0C91EFB8B}"));
        Assert.IsFalse(PortableDevices.IsVolumeView(@"USB\VID_04E8&PID_6860&MS_COMP_MTP&SAMSUNG_Android\8&130557e0&2&0000"));
        Assert.IsFalse(PortableDevices.IsVolumeView(null));
    }

    [TestMethod]
    public async Task APluggedInPhone_IsFound_AndListsWhatItShares()
    {
        var provider = new WpdLocationProvider();
        var phones = (await provider.DiscoverAsync(CancellationToken.None))
            .Where(c => c.Options[WpdLocationProvider.InterfaceOption].StartsWith(@"\\?\usb#", StringComparison.OrdinalIgnoreCase)).ToList();
        if (phones.Count == 0) Assert.Inconclusive("no phone or camera is plugged in over USB");

        var phone = phones[0];
        StringAssert.StartsWith(phone.Id, "wpd-");
        Assert.AreEqual(PortableDevices.LocationKind, phone.Kind);
        Assert.IsFalse(string.IsNullOrEmpty(phone.Label));
        Assert.AreEqual(phone.Label, phone.Host, "shown by its name, not its interface path");

        await using var session = await provider.ConnectAsync(phone, null!, CancellationToken.None);
        await foreach (var storage in session.EnumerateAsync("/", CancellationToken.None))
        {
            Assert.IsTrue(storage.IsDirectory, "a storage is a folder at the root");
            var path = "/" + storage.Name;
            Assert.IsNotNull(await session.GetEntryAsync(path, CancellationToken.None));
            await foreach (var entry in session.EnumerateAsync(path, CancellationToken.None))
                Assert.IsTrue(entry.Name.Length > 0, "every entry has a name");
        }
    }
}
