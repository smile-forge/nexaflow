using System.Text.Json.Nodes;
using Nexaflow.Features.Network.ViewModels;
using Nexaflow.IO.Network.Model;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Network;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the network page, opened as the app opens it: what the model is told before a sweep and of the devices one lists. The
/// page offers a tool to look at a device and one to run discovery. Nothing is ever sent: a sweep runs over a made-up network
/// (<see cref="FakeNetwork"/>) whose wire only records what the real guard lets through, and the devices a test lists by hand are
/// put there from the addresses kept for documentation.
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
        CollectionAssert.AreEqual(new[] { "show_device", "network_discover" }, page.Tools.Select(tool => tool.Name).ToArray(), "the page offers the assistant a look at a device and a discovery, and no device action");
        Assert.AreEqual(ToolSafety.RequiresApproval, page.Tools.Single(tool => tool.Name == "network_discover").Safety, "the one tool that reaches the wire asks first");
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

    private static NetworkViewModel Model(OpenedPage page) => (NetworkViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("tool:Network/network_discover")]
    [AgentCovers("action:Network/Net_Discover")]
    [CoversNode("network-ai-act-network-discover")]
    public void NetworkDiscover_AsksFirst_AndSweepsAsTheDiscoverButtonDoes() => UiTurns.OnUi(async () =>
    {
        var handNetwork = new FakeNetwork();
        var toolNetwork = new FakeNetwork();
        using var byHand = await OpenedPage.OpenAsync(PageSamples.Network(handNetwork));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.Network(toolNetwork));

        byHand.Press("Net_Discover");
        await byHand.SettleUntilAsync(() => Model(byHand).Devices.Count > 0 && !Model(byHand).IsSweeping, "the button sweeps");

        var answer = await byTool.AskedFirstAsync("network_discover", null, () => toolNetwork.Sent.Count == 0 && Model(byTool).Devices.Count == 0);

        StringAssert.Contains(answer, "1 device(s)");
        CollectionAssert.AreEqual(Model(byHand).Devices.Select(device => device.Name).ToArray(), Model(byTool).Devices.Select(device => device.Name).ToArray());
        Assert.AreEqual(Model(byHand).Status, Model(byTool).Status);
        Assert.AreEqual(byHand.Context, byTool.Context);
        CollectionAssert.AreEqual(handNetwork.Sent.Select(sent => sent.Target).ToArray(), toolNetwork.Sent.Select(sent => sent.Target).ToArray(), "the same datagrams, the same targets");
        Assert.AreEqual(1, toolNetwork.Sent.Count, "the sweep ran once, after the person said yes");
    });

    [TestMethod]
    [AgentCovers("tool:Network/network_discover")]
    [CoversNode("network-ai-act-network-discover")]
    public void NetworkDiscover_SendsNothingWhileSendingIsSwitchedOff_AndNeverMoreThanTheLimitAllows() => UiTurns.OnUi(async () =>
    {
        var silent = new FakeNetwork();
        using (var off = await OpenedPage.OpenAsync(PageSamples.Network(silent, new NetworkConfig { Enabled = false })))
        {
            var run = await off.CalledAsync("network_discover");

            StringAssert.Contains(run.AnswerToStep(0), "switched off in Options");
            Assert.AreEqual(0, silent.Sent.Count, "the kill switch is the person's: the tool leaves it as it is and sends nothing");
            Assert.AreEqual(0, Model(off).Devices.Count);
        }

        var greedy = new FakeNetwork(packetsPerSweep: 70);
        using var capped = await OpenedPage.OpenAsync(PageSamples.Network(greedy, new NetworkConfig { MaxPacketsPerRun = NetworkConfig.FewestPacketsPerRun }));

        await capped.CalledAsync("network_discover");

        Assert.AreEqual(NetworkConfig.FewestPacketsPerRun, greedy.Sent.Count, "a layer that wants 70 datagrams gets the 64 the person's limit allows");
    });
}
