using Nexaflow.Features.Network.ViewModels;
using Nexaflow.IO.Network.Model;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the network page, opened as the app opens it: what the model is told before a sweep and of the devices one lists. The
/// page offers no tool, and nothing is sent — no test presses Discover or runs an action; the device it lists is put there by hand,
/// from the addresses kept for documentation.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("network-ai")]
public class NetworkAgentTests
{
    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.Network(), body);

    private static DeviceRow Printer() => new()
    {
        Name = "contoso-printer",
        Icon = null,
        IPv4 = ["192.0.2.10"],
        IPv6 = [],
        Mac = "00:00:5e:00:53:01",
        Detail = "Printer",
        FoundBy = "network.arp",
        IsNew = true,
        Presence = Presence.Present,
        Node = new DeviceNode { Id = "contoso-printer" },
    };

    [TestMethod]
    [AgentCovers("context:Network")]
    public void TheModelIsToldNothingHasBeenFoundYet() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What is on the network?", ModelPlays.Answering("Nothing yet."));

        var told = asked.Instructions();
        StringAssert.Contains(told, "Network discovery page");
        StringAssert.Contains(told, "No devices found yet.");
        Assert.AreEqual(0, page.Tools.Count, "the page offers the assistant nothing that reaches the wire");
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
}
