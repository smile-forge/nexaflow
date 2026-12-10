using System.IO;
using Nexaflow.Features.UsbProbe.StorageTools;
using Nexaflow.IO.Usb.Diagnostics;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.IO.Usb.Storage;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.UsbProbe;

/// <summary>
/// The mass-storage tool over a "volume" that is a folder the test owns: offered for disks only, each volume listed with its file
/// system and room and opened in a file browser tab, why there is none said, and the agent told where the volumes are.
/// </summary>
[TestClass]
[CoversNode("usbprobe-storage")]
public class UsbStorageToolTests
{
    sealed class Disks(IReadOnlyList<UsbDisk> disks) : IUsbStorageLocator
    {
        public IReadOnlyList<UsbDisk> DisksOf(UsbFunctionNode function) => disks;
    }

    string _stick = "";
    RecordingHost _host = null!;

    [TestInitialize]
    public void Setup()
    {
        _stick = TestTemp.CreateSubdirectory("nexaflow-usbstorage-").FullName + "\\";
        _host = new RecordingHost();
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_stick, recursive: true);

    IUsbStorageLocator Stick() =>
        new Disks([new UsbDisk("disk", "SanDisk Ultra USB Device", 3, 32_000_000_000,
            [new UsbVolume(@"\\?\Volume{test}\", [_stick], "STICK", "exFAT", 32_000_000_000, 14_000_000_000, false, null)], null)]);

    UsbStorageTool ToolOver(IUsbStorageLocator locator)
        => (UsbStorageTool)new UsbStorageToolProvider(locator).Offer(UsbProbeSamples.Stick(), _host).Single();

    [TestMethod]
    public void OnlyADisk_IsOffered()
    {
        var provider = new UsbStorageToolProvider(Stick());
        Assert.AreEqual(1, provider.Offer(UsbProbeSamples.Stick(), _host).Count);
        Assert.AreEqual(0, provider.Offer(UsbProbeSamples.Lg(), _host).Count, "a monitor's HID and serial functions are no disk");
    }

    [TestMethod]
    public async Task ItsVolumes_AreListedWithTheirRoom_AndOpenInAFileBrowserTab()
    {
        var tool = ToolOver(Stick());
        await tool.ActivateAsync(CancellationToken.None);

        var volume = tool.Volumes.Single();
        Assert.AreEqual(_stick, volume.Root);
        StringAssert.Contains(volume.Name, "STICK");
        StringAssert.Contains(volume.Facts, "exFAT");
        StringAssert.Contains(volume.Facts, "free of");
        StringAssert.Contains(tool.Status, "free of");
        Assert.IsNull(tool.Note);

        tool.OpenVolumeCommand.Execute(volume);
        CollectionAssert.AreEqual(new[] { _stick }, _host.OpenedPaths);
    }

    [TestMethod]
    public async Task NoVolume_SaysWhy()
    {
        var bare = ToolOver(new Disks([new UsbDisk("disk", "Card reader", 3, 0, [], null)]));
        await bare.ActivateAsync(CancellationToken.None);
        Assert.AreEqual(0, bare.Volumes.Count);
        StringAssert.Contains(bare.Note, "no volume");

        var none = ToolOver(new Disks([]));
        await none.ActivateAsync(CancellationToken.None);
        StringAssert.Contains(none.Note, "not made a disk");
        Assert.AreEqual(none.Note, none.Status);
    }

    [TestMethod]
    public async Task ReadingAgain_FollowsWhatIsMounted()
    {
        var disks = new List<UsbDisk>();
        var tool = ToolOver(new Disks(disks));
        await tool.ActivateAsync(CancellationToken.None);
        Assert.AreEqual(0, tool.Volumes.Count);

        disks.AddRange(Stick().DisksOf(null!));
        await tool.ReadVolumesCommand.ExecuteAsync(null);
        Assert.AreEqual(_stick, tool.Volumes.Single().Root);
    }

    [TestMethod]
    public async Task TheAgent_IsToldWhereTheVolumesAre()
    {
        var tool = ToolOver(Stick());
        StringAssert.Contains(tool.Describe(), "Not read yet");

        var list = tool.Operations.Single(o => o.Name == "list_volumes");
        Assert.IsFalse(list.ChangesSomething);
        var said = await list.RunAsync(new Dictionary<string, string>(), CancellationToken.None);
        StringAssert.Contains(said, _stick);
        StringAssert.Contains(said, "exFAT");
    }

    [TestMethod]
    public async Task ItsDebugDetails_AreTheDisksAndVolumes_WithoutTheUsersNames()
    {
        var tool = ToolOver(Stick());
        var details = await tool.DebugDetailsAsync(new UsbDebugMask(["4C530001"]), CancellationToken.None);
        var volume = details["disks"]![0]!["volumes"]![0]!;

        Assert.AreEqual("exFAT", (string?)volume["fileSystem"]);
        StringAssert.StartsWith((string)volume["label"]!, "NAME-");
        Assert.AreEqual(1, (int?)volume["folderMounts"], "a folder it is mounted on is counted, not named");
        Assert.IsFalse(details.ToJsonString().Contains("STICK") || details.ToJsonString().Contains("usbstorage"), "neither the label nor the folder's path");
    }

    [TestMethod]
    public async Task ItShowsItsVolumesWhole_AndNothingElseOfThisPc()
    {
        var tool = ToolOver(Stick());
        Assert.AreEqual(0, tool.ShownFolders.Count, "nothing is shown before the volumes are read");

        await tool.ActivateAsync(CancellationToken.None);
        CollectionAssert.AreEqual(new[] { _stick }, tool.ShownFolders.ToArray());
    }
}
