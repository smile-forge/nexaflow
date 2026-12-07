using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Network;
using Nexaflow.Features.Network.ViewModels;
using Nexaflow.Features.Network.Views;
using Nexaflow.IO.Network.Actions;
using Nexaflow.IO.Network.Model;
using Nexaflow.Plugins;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Network page as the Avalonia shell draws it, on the shell's own application and themes: the panel is there only while
/// a device is selected and its column closes with it, a second click on the selected row lets it go, the actions offered
/// are the ones that apply, an action's result opens as a tab its ✕ closes, and every control a journey names carries its
/// AutomationId. Nothing here sends: the page is given no layers, and its one action is a fake.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("network-page")]
public class NetworkViewTests
{
    private static NetworkViewModel Page(params IDeviceAction[] actions)
    {
        var handles = actions.Select(action =>
        {
            var handle = Substitute.For<ISubfeatureHandle<IDeviceAction>>();
            handle.Value.Returns(action);
            return handle;
        }).ToList();

        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        return new NetworkViewModel([], handles, new NetworkConfig(), shell);
    }

    private static IDeviceAction Ping()
    {
        var ping = Substitute.For<IDeviceAction>();
        ping.ActionId.Returns("network.ping");
        ping.DisplayName.Returns("Ping");
        ping.Icon.Returns("◉");
        ping.Description.Returns("Asks the device to answer.");
        ping.AppliesTo(Arg.Any<DeviceNode>()).Returns(true);
        ping.PerformAsync(Arg.Any<DeviceNode>(), Arg.Any<IDeviceActionHost>(), Arg.Any<CancellationToken>())
            .Returns(DeviceActionResult.Worked("Answered in 3 ms."));
        return ping;
    }

    private static DeviceRow Device(string name) => new()
    {
        Name = name,
        Icon = null,
        IPv4 = ["192.168.1.20", "192.168.1.21"],
        IPv6 = ["fe80::1"],
        Mac = "aa:bb:cc:dd:ee:01",
        Detail = "Printer",
        FoundBy = "network.arp",
        IsNew = false,
        Presence = Presence.Present,
        Node = new DeviceNode { Id = name },
    };

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1400, Height = 800, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Window window) =>
        ((Control)window.Content!).GetSelfAndVisualDescendants().OfType<Control>()
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static DevicePanel Panel(Window window) =>
        ((Control)window.Content!).GetVisualDescendants().OfType<DevicePanel>().Single();

    private static ColumnDefinition PanelColumn(Window window) =>
        ((Grid)Panel(window).Parent!).ColumnDefinitions[^1];

    [TestMethod]
    public void TheViews_DrawThePageAndItsOptions()
    {
        CollectionAssert.Contains(typeof(NetworkView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(NetworkViewModel));
        CollectionAssert.Contains(typeof(NetworkOptionsView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(NetworkConfig));
    }

    [TestMethod]
    public void TheView_CarriesTheIdsItsJourneyAndHelpPageName() => HeadlessShell.Run(() =>
    {
        var page = Page(Ping());
        var window = Show(new NetworkView(page));
        CollectionAssert.IsSubsetOf(new[] { "NetworkView", "Net_Discover", "Net_Devices" }, Ids(window).ToArray());

        page.Devices.Add(Device("printer"));
        page.Selected = page.Devices[0];
        Settle(window);
        CollectionAssert.IsSubsetOf(new[] { "Net_DevicePanel", "Net_PanelTabs", "Ping" }, Ids(window).ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("network-page-panel")]
    public void ThePanel_IsThereOnlyWhileADeviceIsSelected_AndItsColumnClosesWithIt() => HeadlessShell.Run(() =>
    {
        var page = Page();
        page.Devices.Add(Device("printer"));
        var window = Show(new NetworkView(page));

        Assert.IsFalse(Panel(window).IsEffectivelyVisible, "nothing is selected, so there is no panel");
        Assert.AreEqual(0, PanelColumn(window).ActualWidth, "and no band the width of one");

        page.Selected = page.Devices[0];
        Settle(window);
        Assert.IsTrue(Panel(window).IsEffectivelyVisible, "a selected device opens the panel");
        Assert.IsTrue(PanelColumn(window).ActualWidth > 0);

        // The reader drags it wider; the width they chose comes back the next time a device is opened.
        PanelColumn(window).Width = new GridLength(500);
        Settle(window);
        page.Selected = null;
        Settle(window);
        Assert.AreEqual(0, PanelColumn(window).ActualWidth);

        page.Selected = page.Devices[0];
        Settle(window);
        Assert.AreEqual(500, PanelColumn(window).ActualWidth, 0.5);
        window.Close();
    });

    [TestMethod]
    [CoversNode("network-page-list")]
    public void TheListAndThePage_AgreeOnTheSelection_AndASecondClickLetsItGo() => HeadlessShell.Run(() =>
    {
        var page = Page();
        page.Devices.Add(Device("printer"));
        page.Devices.Add(Device("router"));
        var window = Show(new NetworkView(page));
        var grid = Named<NexaGrid>((Control)window.Content!, "Net_Devices");

        grid.SelectedItem = page.Devices[1];
        Settle(window);
        Assert.AreSame(page.Devices[1], page.Selected);

        var row = grid.GetVisualDescendants().OfType<NexaGridRow>().Single(r => ReferenceEquals(r.DataContext, page.Devices[1]));
        var at = row.TranslatePoint(new Point(40, row.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Settle(window);

        Assert.IsNull(page.Selected, "clicking the selected row lets it go");
        Assert.IsNull(grid.SelectedItem);
        window.Close();
    });

    [TestMethod]
    [CoversNode("network-page-list")]
    public void EachAddress_IsAnEntryOfItsOwn() => HeadlessShell.Run(() =>
    {
        var page = Page();
        page.Devices.Add(Device("printer"));
        var window = Show(new NetworkView(page));
        var shown = Named<NexaGrid>((Control)window.Content!, "Net_Devices")
            .GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

        CollectionAssert.IsSubsetOf(new[] { "192.168.1.20", "192.168.1.21", "fe80::1", "aa:bb:cc:dd:ee:01" }, shown);
        window.Close();
    });

    [TestMethod]
    [CoversNode("network-action-ping")]
    public void AnActionsResult_OpensAsATab_ThatItsCloseMarkCloses() => HeadlessShell.Run(() =>
    {
        var page = Page(Ping());
        page.Devices.Add(Device("printer"));
        var window = Show(new NetworkView(page));
        page.Selected = page.Devices[0];
        Settle(window);

        Named<Button>((Control)window.Content!, "Ping").Command!.Execute(null);
        for (var i = 0; i < 50 && page.Tabs.Count < 2; i++) { Thread.Sleep(20); Settle(window); }
        Settle(window);

        Assert.AreEqual(2, page.Tabs.Count, "Discovery, and the ping's own tab");
        Assert.AreSame(page.Tabs[1], page.ActiveTab);
        CollectionAssert.AreEqual(new[] { "Discovery", "Ping" },
            ((Control)window.Content!).GetVisualDescendants().OfType<TabItem>().Select(AutomationProperties.GetName).ToArray(),
            "each tab is named for UI Automation by its title");
        var close = ((Control)window.Content!).GetVisualDescendants().OfType<Button>()
            .Where(b => AutomationProperties.GetAutomationId(b) == "Net_PanelTabClose" && b.IsEffectivelyVisible)
            .ToList();
        Assert.AreEqual(1, close.Count, "only the action's tab can be closed");

        close[0].Command!.Execute(null);
        Settle(window);
        Assert.AreEqual(1, page.Tabs.Count);
        window.Close();
    });

    [TestMethod]
    [CoversNode("network-guard-options")]
    public void TheOptionsPage_EditsACopy_UntilApplied() => HeadlessShell.Run(() =>
    {
        var config = new NetworkConfig();
        var view = new NetworkOptionsView(config);
        var window = Show(view);
        CollectionAssert.IsSubsetOf(new[] { "NetOpt_Enabled", "NetOpt_MaxPackets", "NetOpt_MaxSeconds" }, Ids(window).ToArray());

        var changed = 0;
        view.HasChangesChanged += (_, _) => changed++;
        Named<ToggleSwitch>(view, "NetOpt_Enabled").IsChecked = false;
        Settle(window);

        Assert.IsTrue(config.Enabled, "nothing reaches the live config before Save");
        Assert.IsTrue(view.HasChanges);
        Assert.IsTrue(changed > 0, "the Options panel is told, so Save can light up");

        view.Apply();
        Assert.IsFalse(config.Enabled);
        Assert.IsFalse(view.HasChanges);

        Named<TextBox>(view, "NetOpt_MaxPackets").Text = "5";
        Settle(window);
        Assert.IsFalse(view.IsValid, "a ceiling out of range cannot be saved");
        window.Close();
    });

    [TestMethod]
    [CoversNode("network-page-panel")]
    public void ATabMovedToAnotherWindow_KeepsTheDeviceItWasOn() => HeadlessShell.Run(() =>
    {
        var page = Page(Ping());
        page.Devices.Add(Device("printer"));
        var view = new NetworkView(page);
        var first = Show(view);
        page.Selected = page.Devices[0];
        Settle(first);

        // As the shell moves a tab between panes or windows: the same view, out of one and into another.
        first.Content = null;
        Settle(first);
        var second = Show(view);

        Assert.AreSame(page.Devices[0], page.Selected, "the panel stays on the device it was on");
        Assert.AreSame(page.Devices[0], Named<NexaGrid>(view, "Net_Devices").SelectedItem);
        Assert.IsTrue(Panel(second).IsEffectivelyVisible);
        first.Close();
        second.Close();
    });
}
