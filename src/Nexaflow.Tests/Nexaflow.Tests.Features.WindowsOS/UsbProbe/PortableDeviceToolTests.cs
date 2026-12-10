using Nexaflow.Features.UsbProbe.PortableTools;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Hardware;
using Nexaflow.IO.Native.Windows;
using Nexaflow.IO.Usb.Diagnostics;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.UsbProbe;

/// <summary>
/// A phone's files tool: offered for an MTP function only; where Windows made a portable device of the function, the location
/// its devnode names — the one the portable-device backend mounts — opened in a file browser tab; where it has not, how to share it.
/// </summary>
[TestClass]
[CoversNode("usbprobe-portable")]
public class PortableDeviceToolTests
{
    const string MtpFunction = @"USB\VID_04E8&PID_6860&MS_COMP_MTP&SAMSUNG_Android\8&130557e0&2&0000";

    RecordingHost _host = null!;

    [TestInitialize]
    public void Setup() => _host = new RecordingHost();

    static UsbDeviceNode Phone() => UsbProbeSamples.Lg() with
    {
        Functions =
        [
            new(MtpFunction, [0], "Phone", UsbDevNodeDriver.None with { Service = "WUDFWpdMtp" },
                UsbFunctionMode.WindowsClass, UsbPowerState.D0, [], null, []) { FunctionInterface = 0 },
        ],
    };

    PortableDeviceTool ToolOver(Func<string, IReadOnlyList<string>> interfacesOf)
        => (PortableDeviceTool)new PortableToolProvider(interfacesOf).Offer(Phone(), _host).Single();

    static IReadOnlyList<string> AsAPhone(string instanceId) => instanceId == MtpFunction ? [@"\\?\usb#phone"] : [];

    [TestMethod]
    public void OnlyAnMtpFunction_IsOffered()
    {
        var provider = new PortableToolProvider(_ => []);
        Assert.AreEqual(1, provider.Offer(Phone(), _host).Count);
        Assert.AreEqual(0, provider.Offer(UsbProbeSamples.Lg(), _host).Count, "a monitor's HID and serial functions share no files");
    }

    [TestMethod]
    public async Task APhone_OpensAsTheLocationItsDevnodeNames()
    {
        var tool = ToolOver(AsAPhone);
        Assert.IsFalse(tool.OpenFilesCommand.CanExecute(null), "nothing to open before the tile is");

        await tool.ActivateAsync(CancellationToken.None);

        Assert.AreEqual(VirtualMount.RootFor(PortableDevices.LocationIdOf(MtpFunction)), tool.Location);
        StringAssert.StartsWith(tool.Location, "::wpd-usb-vid-04e8-pid-6860");
        StringAssert.Contains(tool.Status, tool.Location!);
        Assert.IsNull(tool.Note);

        tool.OpenFilesCommand.Execute(null);
        CollectionAssert.AreEqual(new[] { tool.Location }, _host.OpenedPaths, "its files open in a file browser tab");
        StringAssert.Contains(tool.Describe(), tool.Location!, "the agent's file tools are told where to reach them");
    }

    [TestMethod]
    public async Task NoPortableDevice_SaysHowToShare_AndOpensNothing()
    {
        var tool = ToolOver(_ => []);
        await tool.ActivateAsync(CancellationToken.None);

        Assert.IsNull(tool.Location);
        StringAssert.Contains(tool.Note, "portable device");
        Assert.IsFalse(tool.OpenFilesCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task ItsDebugDetails_SayWhatWindowsMadeOfIt_EvenUnopened()
    {
        var tool = ToolOver(AsAPhone);
        var details = await tool.DebugDetailsAsync(new UsbDebugMask([]), CancellationToken.None);

        Assert.AreEqual(@"\\?\usb#phone", (string?)details["devicePaths"]![0]);
        Assert.AreEqual(PortableDevices.LocationIdOf(MtpFunction), (string?)details["location"]);
        Assert.IsNull(tool.Location, "and the tile is left as it was");
    }
}
