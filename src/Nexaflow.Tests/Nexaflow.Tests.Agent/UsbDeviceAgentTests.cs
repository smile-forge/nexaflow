using System.Text.Json.Nodes;

using Nexaflow.Tests.Features.UsbProbe;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on a USB device's page, over the made-up bus's monitor and a live tool of the test's: what the model is told of the
/// device, and the two tools that list its live tools and run their operations. No tool of the app's is offered the device, so
/// nothing is opened, sent or recorded.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("usbprobe-device-ai")]
public class UsbDeviceAgentTests
{
    private static void OnUi(Func<OpenedPage, FakeTool, FakeUsbInventory, Task> body)
    {
        var tool = new FakeTool("sample", PageSamples.MonitorFunction);
        var inventory = new FakeUsbInventory(UsbProbeSamples.Machine());
        AgentTest.OnUi(PageSamples.UsbDevice(PageSamples.SampleTools(tool), inventory), page => body(page, tool, inventory));
    }

    private static JsonObject Run(string operation, JsonObject? arguments = null)
    {
        var call = new JsonObject { ["tool"] = "sample", ["operation"] = operation };
        if (arguments is not null) call["arguments"] = arguments;
        return call;
    }

    [TestMethod]
    [AgentCovers("context:UsbDevice")]
    public void TheModelIsToldTheDevice_AndWhatItsLiveToolsCanDo() => OnUi(async (page, _, _) =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A monitor's controls."));

        var told = asked.Instructions();
        StringAssert.Contains(told, "USB device page for");
        StringAssert.Contains(told, "at '1-2.4'");
        StringAssert.Contains(told, "Live tools (1):");
        StringAssert.Contains(told, "op poke(value) — asks the user first");
    });

    [TestMethod]
    [AgentCovers("context:UsbDevice")]
    public void TheModelIsToldThereIsNoDeviceThere_OrThatTheTreeCouldNotBeRead()
    {
        AgentTest.OnUi(PageSamples.UsbDevice(target: "1-3"), page =>
        {
            Assert.AreEqual("USB device page: no device at '1-3' right now.", page.Context);
            return Task.CompletedTask;
        });
        AgentTest.OnUi(PageSamples.UsbDevice(inventory: new BrokenUsbInventory()), page =>
        {
            StringAssert.Contains(page.Context, "could not be read");
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    [AgentCovers("tool:UsbDevice/usb_device_tools")]
    [CoversNode("usbprobe-device-tools")]
    public void UsbDeviceTools_ListsEachToolAndItsOperations() => OnUi(async (page, _, _) =>
    {
        var run = await page.CalledAsync("usb_device_tools");

        run.AssertCalledOnce("usb_device_tools");
        StringAssert.Contains(run.AnswerToStep(0), "Tool sample — key 'sample:");
        StringAssert.Contains(run.AnswerToStep(0), "op peek(): reads");
    });

    [TestMethod]
    [AgentCovers("tool:UsbDevice/usb_tool_run")]
    [CoversNode("usbprobe-device-tools")]
    public void UsbToolRun_ReadsAtOnce_AndWritesOnlyWithApproval() => OnUi(async (page, tool, _) =>
    {
        var read = await page.CalledAsync("usb_tool_run", Run("peek"));

        read.AssertCalledOnce("usb_tool_run");
        Assert.AreEqual(0, read.Approver.BatchRequests, "an operation that only reads asks nobody");
        StringAssert.Contains(read.AnswerToStep(0), "sample peeked");

        var declined = await page.CalledAsync("usb_tool_run", Run("poke", new JsonObject { ["value"] = "on" }),
                                              approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual(0, tool.Written.Count);

        var written = await page.CalledAsync("usb_tool_run", Run("poke", new JsonObject { ["value"] = "on" }));
        CollectionAssert.AreEqual(new[] { "on" }, tool.Written);
        StringAssert.Contains(written.AnswerToStep(0), "sample wrote on");

        var unnamed = await page.CalledAsync("usb_tool_run", Run("poke"));
        StringAssert.Contains(unnamed.AnswerToStep(0), "'poke' needs 'value'");
        Assert.AreEqual(1, tool.Written.Count);
    });

    [TestMethod]
    [AgentCovers("tool:UsbDevice/usb_tool_run")]
    [CoversNode("usbprobe-device-tools")]
    public void UsbToolRun_RunsNothingOnADeviceThatHasGone() => OnUi(async (page, tool, inventory) =>
    {
        inventory.Become(UsbProbeSamples.Tree(UsbProbeSamples.Hub()));
        await page.SettleUntilAsync(() => page.Context.Contains("unplugged"), "the page says the device has gone");

        var run = await page.CalledAsync("usb_tool_run", Run("poke", new JsonObject { ["value"] = "on" }));

        StringAssert.Contains(run.AnswerToStep(0), "is unplugged");
        Assert.AreEqual(0, tool.Written.Count);
    });
}
