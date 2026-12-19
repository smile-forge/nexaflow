using System.Text.Json.Nodes;
using Nexaflow.Features.Network.ViewModels;
using Nexaflow.IO.Network.Model;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the network page, opened as the app opens it: what the model is told before a sweep and of the devices one lists. The
/// page offers one tool, to look at a device, and nothing is sent — no test presses Discover or runs an action; the device it lists is put there by hand,
/// from the addresses kept for documentation.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("network-ai")]
public class NetworkAgentTests
{
    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Network(), body);

    private static DeviceRow Printer(string name = "contoso-printer", string address = "192.0.2.10", string mac = "00:00:5e:00:53:01") => new()
    {
        Name = name,
        Icon = null,
        IPv4 = [address],
        IPv6 = [],
        Mac = mac,
        Detail = "Printer",
        FoundBy = "network.arp",
        IsNew = true,
        Presence = Presence.Present,
        Node = new DeviceNode { Id = name },
    };

    [TestMethod]
    [AgentCovers("context:Network")]
    public void TheModelIsToldNothingHasBeenFoundYet() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What is on the network?", ModelPlays.Answering("Nothing yet."));

        var told = asked.Instructions();
        StringAssert.Contains(told, "Network discovery page");
        StringAssert.Contains(told, "No devices found yet.");
        CollectionAssert.AreEqual(new[] { "show_device" }, page.Tools.Select(tool => tool.Name).ToArray(), "the page offers the assistant nothing that reaches the wire");
        Assert.IsFalse(((NetworkViewModel)page.ViewModel).IsSweeping);
    });

    [TestMethod]
    [AgentCovers("context:Network")]
    public void TheModelIsToldEachDeviceListed_AndTheOneOpenInThePanel() => OnUi(async page =>
    {
        var model = (NetworkViewModel)page.ViewModel;
        var printer = Printer();
        model.Devices.Add(printer);
        model.Selected = printer;
        page.Settle();

        var asked = await page.AskAsync("What is that?", ModelPlays.Answering("A printer."));

        var told = asked.Instructions();
        StringAssert.Contains(told, "1 device(s):");
        StringAssert.Contains(told, "contoso-printer; IPv4 192.0.2.10; MAC 00:00:5e:00:53:01; Printer; found by network.arp; present, new");
        StringAssert.Contains(told, "Open in the panel: contoso-printer");
    });

    [TestMethod]
    [AgentCovers("tool:Network/show_device")]
    [AgentCovers("action:Network/Net_Devices")]
    [CoversNode("network-ai-act-show-device")]
    public void ShowDevice_OpensTheRowAsClickingItDoes_AndSaysWhatIsKnown() => UiTurns.OnUi(async () =>
    {
        using var byHand = await OpenedPage.OpenAsync(PageSamples.Network());
        using var byTool = await OpenedPage.OpenAsync(PageSamples.Network());
        foreach (var page in new[] { byHand, byTool })
        {
            var model = (NetworkViewModel)page.ViewModel;
            model.Devices.Add(Printer());
            model.Devices.Add(Printer("contoso-scanner", "192.0.2.11", "00:00:5e:00:53:02"));
            page.Settle();
        }
        ((NetworkViewModel)byHand.ViewModel).Selected = ((NetworkViewModel)byHand.ViewModel).Devices[0];
        byHand.Settle();

        var none = await byTool.CalledAsync("show_device", new JsonObject { ["device"] = "northwind" });
        StringAssert.Contains(none.AnswerToStep(0), "No device found");
        var many = await byTool.CalledAsync("show_device", new JsonObject { ["device"] = "contoso" });
        StringAssert.Contains(many.AnswerToStep(0), "2 devices match");
        Assert.IsNull(((NetworkViewModel)byTool.ViewModel).Selected, "nothing opens until one device is named");

        var run = await byTool.CalledAsync("show_device", new JsonObject { ["device"] = "192.0.2.10" });

        run.AssertCalledOnce("show_device");
        Assert.AreEqual(0, run.Approver.BatchRequests);
        Assert.AreEqual(((NetworkViewModel)byHand.ViewModel).Selected!.Name, ((NetworkViewModel)byTool.ViewModel).Selected!.Name);
        Assert.AreEqual(byHand.Context, byTool.Context);
        StringAssert.Contains(run.AnswerToStep(0), "Open in the panel: contoso-printer");
    });
}
