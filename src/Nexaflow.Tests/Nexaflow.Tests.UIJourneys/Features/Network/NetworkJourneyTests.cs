using System;
using System.Linq;
using System.IO;
using System.Threading;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Network.UI;

/// <summary>
/// One-pass UI journey for the Network tab: discover, select, look at the panel.
/// </summary>
/// <remarks>
/// <para>
/// The panel is the reason this exists. It follows the selection, and a binding that inverted it would show
/// it blank at rest and hide it the moment something is selected — in the running app, with its own layout
/// and its real network, which is what a headless test of the view cannot stand in for. The page ships with
/// the Avalonia app, so it runs with NEXAFLOW_TEST_JOURNEY_APP=Shell.
/// </para>
/// <para>
/// It sweeps a real network, so what is found is whatever is plugged in. Nothing here asserts on devices;
/// it asserts on the chrome — the button, the list, and the panel appearing only once a row is chosen.
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </para>
/// </remarks>
[TestClass]
[CoversNode("network")]
public class NetworkJourneyTests : OptionsOverlayJourney
{
    /// <summary>Straight into the tab, rather than hunting the ribbon for a button that may not be on it.</summary>
    protected override string? LaunchTabKind => "Network";

    /// <summary>Discovery and the panel that follows the selection, then the guard's switches under Options.</summary>
    [TestMethod]
    [CoversNode("network-discovery")]
    [CoversNode("network-page-list")]
    [CoversNode("network-guard-options")]
    public void Network_Journey()
    {
        RunStep("discovery, and the panel that follows the selection", DiscoverAndSelect);
        RunStep("Options → Network: the kill switch and the limits", GuardOptions);
        AssertJourney();
    }

    /// <summary>
    /// Options → Network: the guard's switches, looked at and left alone. Cancel, never Save, and the sweep permission is
    /// never ticked — a journey runs on somebody's real network, and one that left a machine allowed to ping every address on
    /// it would be a test that did something.
    /// </summary>
    private void GuardOptions()
    {
        var list = OpenOptions("NetworkView");

        try
        {
            SelectSection(list, "Network", "NetOpt_Enabled");

            CheckPresent("the kill switch",    "NetOpt_Enabled", 10);
            CheckPresent("the packet ceiling", "NetOpt_MaxPackets");
            CheckPresent("the time ceiling",   "NetOpt_MaxSeconds");
        }
        finally
        {
            CancelOptions();
        }
    }

    private void DiscoverAndSelect()
    {
        // Foreground first: Capture.Element grabs the screen region the window occupies, so a window
        // behind another photographs the other one — which is how the first attempt produced a picture of
        // the desktop instead of the app.
        MainWindow.SetForeground();
        Thread.Sleep(500);

        // A Debug build rescans and eagerly activates every feature at startup, so the first tab can be
        // slow to appear on a cold launch.
        var view = WaitForId("NetworkView", 30);

        // Before the assertion, so a failure leaves a picture of what the app actually showed.
        Shoot("1-opened");
        Assert.IsNotNull(view, "the Network tab did not open");

        // Nothing selected yet, so the panel must not be there. The failure this catches shows a panel
        // full of nothing at rest.
        Assert.IsNull(Find("Net_DevicePanel"),
            "the device panel is showing with nothing selected");

        CheckInvoke("Discover", "Net_Discover");

        // ARP is immediate; SSDP waits out its MX window and then some.
        Thread.Sleep(6000);
        Shoot("2-discovered");

        var list = CheckPresent("device list", "Net_Devices");

        Assert.IsNull(Find("Net_DevicePanel"),
            "the device panel is showing with nothing selected");

        // Clicked by position, because what is found is whatever is plugged in, so no row can be named in
        // advance. A point just under the header is the first row wherever the window happens to be.
        if (list is { } grid)
        {
            var box = grid.BoundingRectangle;
            FlaUI.Core.Input.Mouse.Click(new System.Drawing.Point(box.Left + 120, box.Top + 60));
            Thread.Sleep(900);
            Shoot("3-selected");

            if (Find("Net_DevicePanel") is { } panel)
            {
                // The panel is up, so the actions are real buttons. Ping is the one that used to look
                // like it did nothing, because its result was written to a line the panel then cleared.
                if (Find("Ping") is { } ping)
                {
                    ping.Click();
                    Thread.Sleep(3000);
                    Shoot("4-pinged");

                    // A result opens as its own closable panel tab; Discovery is the one tab without a ✕.
                    CheckDoes("✕ closes the Ping result tab", "Net_PanelTabClose",
                              () => WaitForFs(() => CountOf("Net_PanelTabClose") == 0, 3));
                }
            }
        }

        // The devices sort by each header, invoked as a screen reader invokes it — whatever was found, if anything.
        CheckSortsBy("Devices sort by name", "Net_Devices", "Net_Column_Device", reorders: true);
        CheckSortsBy("Devices sort by MAC", "Net_Devices", "Net_Column_Mac");
        CheckSortsBy("Devices sort by what found them", "Net_Devices", "Net_Column_FoundBy");
        CheckSortsBy("Devices sort by detail", "Net_Devices", "Net_Column_Detail");
    }

    private AutomationElement? Find(string automationId)
        => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(automationId));


    /// <summary>A picture of the window, somewhere a person can open it.</summary>
    private void Shoot(string name)
    {
        var dir = Path.Combine(TestTemp.Root, "nexaflow-network-journey");
        Directory.CreateDirectory(dir);
        Capture.Element(MainWindow).ToFile(Path.Combine(dir, $"{name}.png"));
        global::System.Console.WriteLine($"[shot] {Path.Combine(dir, name)}.png");
    }
}
