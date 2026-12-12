using System.Text.Json.Nodes;

using Nexaflow.Features.UsbProbe.ViewModels;
using Nexaflow.Tests.Features.UsbProbe;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the USB page, over a made-up bus (<see cref="UsbProbeSamples"/>): what the model is told of the tree, and what each
/// of its ways round it gives. Nothing of this computer's is walked and nothing is sent to a device: a re-read is one the made-up
/// inventory records.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("usbprobe-ai")]
public class UsbProbeAgentTests
{
    private const string Monitor = "1-2.4";

    private static void OnUi(Func<OpenedPage, FakeUsbInventory, Task> body, string location = "1-2")
    {
        var inventory = new FakeUsbInventory(UsbProbeSamples.Machine());
        AgentTest.OnUi(PageSamples.UsbProbe(inventory, location: location), page => body(page, inventory));
    }

    private static UsbProbeViewModel Model(OpenedPage page) => (UsbProbeViewModel)page.ViewModel;

    private static JsonObject At(string location) => new() { ["location"] = location };

    [TestMethod]
    [AgentCovers("context:UsbProbe")]
    public void TheModelIsToldThePlaceThePageIsAt_AndWhatItHolds() => OnUi(async (page, _) =>
    {
        var asked = await page.AskAsync("What is plugged in here?", ModelPlays.Answering("A monitor."));

        var told = asked.Instructions();
        StringAssert.Contains(told, "USB page at '1-2'");
        StringAssert.Contains(told, $"- {Monitor} |");
    });

    [TestMethod]
    [AgentCovers("context:UsbProbe")]
    public void TheModelIsToldTheTreeCouldNotBeRead() => AgentTest.OnUi(PageSamples.UsbProbe(new BrokenUsbInventory()), page =>
    {
        StringAssert.Contains(page.Context, "could not be read");
        return Task.CompletedTask;
    });

    [TestMethod]
    [AgentCovers("tool:UsbProbe/usb_list")]
    public void UsbList_NamesWhatIsInside_AndRefusesAPlaceThereIsNone() => OnUi(async (page, _) =>
    {
        var run = await page.CalledAsync("usb_list", At("1-2"));

        run.AssertCalledOnce("usb_list");
        StringAssert.Contains(run.AnswerToStep(0), $"- {Monitor} |");

        var missing = await page.CalledAsync("usb_list", At("9-9"));

        StringAssert.Contains(missing.AnswerToStep(0), "No USB location '9-9'.");
    });

    [TestMethod]
    [AgentCovers("tool:UsbProbe/usb_describe")]
    public void UsbDescribe_GivesEveryFieldOfADescriptorAndItsBytes() => OnUi(async (page, _) =>
    {
        var run = await page.CalledAsync("usb_describe", At($"{Monitor}/config1/if0.0"));

        run.AssertCalledOnce("usb_describe");
        StringAssert.Contains(run.AnswerToStep(0), "Descriptor:");
        StringAssert.Contains(run.AnswerToStep(0), "bInterfaceClass");
        StringAssert.Contains(run.AnswerToStep(0), "bytes:");
    });

    [TestMethod]
    [AgentCovers("tool:UsbProbe/usb_find")]
    public void UsbFind_FindsADeviceByItsIds() => OnUi(async (page, _) =>
    {
        var run = await page.CalledAsync("usb_find", new JsonObject { ["query"] = "043e:9a39" });

        run.AssertCalledOnce("usb_find");
        StringAssert.Contains(run.AnswerToStep(0), Monitor);

        var none = await page.CalledAsync("usb_find", new JsonObject { ["query"] = "northwind" });

        StringAssert.Contains(none.AnswerToStep(0), "No attached USB device matches 'northwind'.");
    });

    [TestMethod]
    [AgentCovers("tool:UsbProbe/usb_open")]
    public void UsbOpen_MovesThePage() => OnUi(async (page, _) =>
    {
        var run = await page.CalledAsync("usb_open", At(Monitor));

        run.AssertCalledOnce("usb_open");
        Assert.AreEqual(Monitor, Model(page).CurrentPath);
        StringAssert.Contains(page.Context, $"USB page at '{Monitor}'");
    });

    [TestMethod]
    [AgentCovers("tool:UsbProbe/usb_reread")]
    public void UsbReread_AsksTheOneDeviceAgain() => OnUi(async (page, inventory) =>
    {
        var run = await page.CalledAsync("usb_reread", At($"{Monitor}/config1"));

        run.AssertCalledOnce("usb_reread");
        CollectionAssert.AreEqual(new[] { UsbProbeSamples.LgId }, inventory.ReRead);
    });

    // ── The same things, from the page's buttons ──────────────────────────────

    [TestMethod]
    [AgentCovers("action:UsbProbe/Usb_ReRead")]
    public void TheReReadButton_AsksTheDeviceTheToolDoes() => OnUi(async (page, inventory) =>
    {
        page.Press("Usb_ReRead");
        await page.SettleUntilAsync(() => inventory.ReRead.Count == 1 && Model(page).IsContextReady, "the button re-reads the device in view");

        await page.CalledAsync("usb_reread", At(Monitor));

        CollectionAssert.AreEqual(new[] { UsbProbeSamples.LgId, UsbProbeSamples.LgId }, inventory.ReRead);
    }, Monitor);

    [TestMethod]
    [AgentCovers("action:UsbProbe/Usb_Up")]
    public void TheUpButton_GoesWhereOpeningTheHolderDoes() => OnUi(async (page, _) =>
    {
        page.Press("Usb_Up");
        var byHand = Model(page).CurrentPath;

        await page.CalledAsync("usb_open", At(Monitor));
        await page.CalledAsync("usb_open", At("1-2"));

        Assert.AreEqual("1-2", byHand);
        Assert.AreEqual(byHand, Model(page).CurrentPath);
    }, Monitor);
}
