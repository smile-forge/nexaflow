using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Features.Common;
using Nexaflow.Features.UsbProbe;
using Nexaflow.Features.UsbProbe.AudioTools;
using Nexaflow.Features.UsbProbe.AudioTools.Views;
using Nexaflow.Features.UsbProbe.HidTools;
using Nexaflow.Features.UsbProbe.HidTools.Views;
using Nexaflow.Features.UsbProbe.PortableTools;
using Nexaflow.Features.UsbProbe.PortableTools.Views;
using Nexaflow.Features.UsbProbe.RawTools;
using Nexaflow.Features.UsbProbe.RawTools.Views;
using Nexaflow.Features.UsbProbe.SerialLink;
using Nexaflow.Features.UsbProbe.SerialLink.Views;
using Nexaflow.Features.UsbProbe.StorageTools;
using Nexaflow.Features.UsbProbe.StorageTools.Views;
using Nexaflow.Features.UsbProbe.ViewModels;
using Nexaflow.Features.UsbProbe.Views;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.IO.Usb.Naming;
using Nexaflow.IO.Usb.Storage;
using Nexaflow.IO.Usb.Tools;
using Nexaflow.Plugins;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Features.UsbProbe;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Trees;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using NSubstitute;

namespace Nexaflow.Tests.Shell.Features.UsbProbe;

/// <summary>
/// The USB pages as the Avalonia shell draws them, on the shell's own application and themes, against a machine the test
/// controls (bus 1, a hub on its port 2, an LG monitor with a HID and a serial function on the hub's port 4): every model
/// has its view; the USB page's tree, listing and detail, the listing's columns following the place, and the filter; the
/// device page drawing each live tool with the view the tool's own assembly ships, what no tool covers, the structure as a
/// tree, and the band while the device is unplugged; and each tool's view with its controls.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("usbprobe-ui")]
public class UsbProbeViewTests
{
    static readonly Assembly[] UsbAssemblies =
    [
        typeof(UsbProbeView).Assembly, typeof(UsbStorageToolView).Assembly, typeof(PortableDeviceToolView).Assembly,
        typeof(SerialLinkToolView).Assembly, typeof(AudioOutputToolView).Assembly, typeof(HidToolView).Assembly,
        typeof(UsbRawToolView).Assembly,
    ];

    /// <summary>The view the USB assemblies mark as drawing <paramref name="model"/>, as the app's catalog would find it.</summary>
    static Type? ViewOf(Type model) => UsbAssemblies.SelectMany(a => a.GetTypes())
        .FirstOrDefault(t => t.GetCustomAttributes<ViewForAttribute>().Any(a => a.ModelType == model));

    string _dir = "";
    FakeUsbInventory _inventory = null!;
    IShellServices _shell = null!;

    [TestInitialize]
    public void Setup()
    {
        _dir = TestTemp.CreateSubdirectory("usb-views").FullName;
        _inventory = new FakeUsbInventory(UsbProbeSamples.Machine());
        _shell = Substitute.For<IShellServices>();
        _shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
    }

    UsbIdsStore Names() => new(_dir, () => null);

    static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1400, Height = 900, Content = view };
        ViewRegistry.SetRegistry(window, new ViewRegistry(ViewOf));
        window.Show();
        Settle(window);
        return window;
    }

    static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == automationId);

    static HashSet<string> Shown(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    [TestMethod]
    public void EveryUsbModel_HasItsView()
    {
        foreach (var model in new[]
                 {
                     typeof(UsbProbeViewModel), typeof(UsbDeviceViewModel), typeof(UsbProbeConfig), typeof(UsbStorageTool),
                     typeof(PortableDeviceTool), typeof(SerialLinkTool), typeof(AudioOutputTool), typeof(AudioInputTool),
                     typeof(HidTool), typeof(UsbTakeOverTool), typeof(UsbRawTool),
                 })
            Assert.IsNotNull(ViewOf(model), $"no view is marked as drawing {model.Name}");
    }

    [TestMethod]
    [CoversNode("usbprobe-ui")]
    public void TheUsbPage_ShowsTheTreeTheListingAndTheDetail_AndTheColumnsFollowThePlace() => HeadlessShell.RunAsync(async () =>
    {
        var vm = new UsbProbeViewModel(_inventory, Names(), new UsbProbeConfig { CheckDeviceNamesMonthly = false }, [], _shell, "1-2");
        var view = new UsbProbeView(vm);
        var window = Show(view);
        await vm.StartAsync();
        Settle(window);

        var shown = Shown(view);
        foreach (var id in new[] { "UsbProbeView", "Usb_Up", "Usb_Refresh", "Usb_OpenDevice", "Usb_ReRead", "Usb_Tree", "Usb_Listing", "Usb_Detail", "Usb_DetailPath", "Usb_Status" })
            CollectionAssert.Contains(shown.ToList(), id, $"{id} is on the page");

        var listing = Named<NexaGrid>(view, "Usb_Listing");
        Assert.AreEqual(7, listing.Columns.Count, "on a hub: name, port, IDs, speed, driver, power and summary");
        Assert.AreEqual(vm.Rows.Count, listing.RowCount);

        var tree = Named<NexaTree>(view, "Usb_Tree");
        Assert.AreSame(vm.SelectedTreeNode, tree.SelectedNode, "the tree holds the place the page is on");
        Assert.AreEqual("1-2", ((UsbTreeNode)tree.SelectedNode!).Path);

        Assert.IsTrue(vm.Navigate("1-2.4"));
        Settle(window);
        Assert.AreEqual(5, listing.Columns.Count, "inside a device: name, type, summary, offset and length");
        Assert.AreEqual("1-2.4", ((UsbTreeNode)tree.SelectedNode!).Path, "inside a device, the tree holds the device");
        window.Close();
    });

    [TestMethod]
    [CoversNode("usbprobe-ui")]
    public void TheFilter_NarrowsTheListing_AndSaysWhenNothingMatches() => HeadlessShell.RunAsync(async () =>
    {
        var vm = new UsbProbeViewModel(_inventory, Names(), new UsbProbeConfig { CheckDeviceNamesMonthly = false }, [], _shell, "1-2");
        var view = new UsbProbeView(vm);
        var window = Show(view);
        await vm.StartAsync();
        Settle(window);
        var listing = Named<NexaGrid>(view, "Usb_Listing");
        int all = listing.RowCount;

        vm.FilterText = "043E:9A39";
        Settle(window);
        Assert.AreEqual(1, listing.RowCount, "only the LG monitor has those IDs");
        Assert.IsFalse(vm.FilterHidesAll);

        vm.FilterText = "nothing here is called this";
        Settle(window);
        Assert.AreEqual(0, listing.RowCount);
        Assert.IsTrue(vm.FilterHidesAll, "the listing says nothing matches, rather than looking like an empty place");

        vm.Navigate("1");
        Settle(window);
        Assert.AreEqual("", vm.FilterText, "going somewhere else starts unfiltered");
        Assert.IsTrue(listing.RowCount > 0 && all > 0);
        window.Close();
    });

    UsbDeviceViewModel DevicePage(params IUsbToolProvider[] providers) =>
        new(_inventory, Names(), [.. providers.Select((p, i) => (ISubfeatureHandle<IUsbToolProvider>)new FakeHandle<IUsbToolProvider>(p, $"p{i}"))],
            _shell, new FakeBroker(), "1-2.4");

    [TestMethod]
    [CoversNode("usbprobe-device-tools")]
    public void TheDevicePage_DrawsEachToolWithItsOwnView_AndSaysWhatNoToolCovers() => HeadlessShell.RunAsync(async () =>
    {
        var vm = DevicePage(new UsbSerialToolProvider());
        var view = new UsbDeviceView(vm);
        var window = Show(view);
        await vm.StartAsync();
        await vm.Offered;
        vm.SelectedTab = UsbDeviceViewModel.LiveToolsTab;
        Settle(window);

        var shown = Shown(view);
        CollectionAssert.Contains(shown.ToList(), "UsbDevice_TileToggle", "the serial function has a tile");
        CollectionAssert.Contains(shown.ToList(), "UsbSerial_OpenTerminal", "drawn by the view the serial link's assembly ships");
        Assert.IsTrue(view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == Nexaflow.Localization.Str.Get("UsbProbe.Device.Tools.Uncovered")),
            "the HID function no tool here covers is said, last");

        var tile = vm.Tiles.OfType<UsbToolTile>().Single();
        tile.IsExpanded = false;
        Settle(window);
        Assert.IsFalse(Shown(view).Contains("UsbSerial_OpenTerminal"), "a shut tile shows only its header");
        window.Close();
    });

    [TestMethod]
    [CoversNode("usbprobe-device")]
    public void TheDevicePage_ShowsItsStructureAsATree_AndSaysWhenItIsUnplugged() => HeadlessShell.RunAsync(async () =>
    {
        var vm = DevicePage();
        var view = new UsbDeviceView(vm);
        var window = Show(view);
        await vm.StartAsync();
        vm.SelectedTab = UsbDeviceViewModel.InterfacesTab;
        Settle(window);

        var tree = Named<NexaTree>(view, "UsbDevice_Structure");
        Assert.AreSame(vm.SelectedStructure, tree.SelectedNode, "the interface picked is the one in the tree");
        Assert.IsTrue(tree.ItemCount > 2, "the configuration, its interfaces and their endpoints, all open");
        Assert.IsFalse(view.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == Nexaflow.Localization.Str.Get("UsbProbe.Device.Unplugged")));

        _inventory.Become(UsbProbeSamples.Tree(UsbProbeSamples.Hub()));
        Settle(window);
        Assert.IsTrue(view.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == Nexaflow.Localization.Str.Get("UsbProbe.Device.Unplugged")),
            "while it is gone, the page says so");
        window.Close();
    });

    sealed class OneVolume : IUsbStorageLocator
    {
        public IReadOnlyList<UsbDisk> DisksOf(UsbFunctionNode function) =>
            [new UsbDisk("disk", "SanDisk Ultra", 3, 32_000_000_000, [new UsbVolume(@"\\?\Volume{1}\", [@"E:\"], "Backups", "exFAT", 32_000_000_000, 8_000_000_000, false, null)], null)];
    }

    [TestMethod]
    [CoversNode("usbprobe-storage")]
    public void AUsbDisksTile_ListsItsVolumes_HowFullEachIs_AndOpensOne() => HeadlessShell.RunAsync(async () =>
    {
        var host = new RecordingHost();
        var stick = UsbProbeSamples.Stick();
        var tool = new UsbStorageTool(stick.Functions[0], new OneVolume(), host);
        var view = new UsbStorageToolView(tool);
        var window = Show(view);
        await tool.ActivateAsync(CancellationToken.None);
        Settle(window);

        var shown = Shown(view);
        CollectionAssert.Contains(shown.ToList(), "UsbStorage_Refresh");
        CollectionAssert.Contains(shown.ToList(), "UsbStorage_OpenVolume");
        var full = view.GetVisualDescendants().OfType<ProgressBar>().Single();
        Assert.AreEqual(0.75, full.Value, 0.001, "24 GB of 32 used");

        Named<Button>(view, "UsbStorage_OpenVolume").Command!.Execute(tool.Volumes[0]);
        CollectionAssert.AreEqual(new[] { @"E:\" }, host.OpenedPaths, "the volume opens in a file browser tab");
        window.Close();
    });

    [TestMethod]
    [CoversNode("usbprobe-portable")]
    public void APhonesTile_SaysWhereItsFilesAre_OrHowToShareThem() => HeadlessShell.RunAsync(async () =>
    {
        var host = new RecordingHost();
        var phone = UsbProbeSamples.Stick().Functions[0];
        var sharing = new PortableDeviceTool(phone, host, _ => [@"\\?\usb#vid_04e8&pid_6860#phone#{6ac27878-a6fa-4155-ba85-f98f491d4f33}"]);
        var view = new PortableDeviceToolView(sharing);
        var window = Show(view);
        await sharing.ActivateAsync(CancellationToken.None);
        Settle(window);
        CollectionAssert.Contains(Shown(view).ToList(), "UsbPortable_OpenFiles");
        Assert.IsFalse(Shown(view).Contains("UsbPortable_Note"));
        window.Close();

        var locked = new PortableDeviceTool(phone, host, _ => []);
        view = new PortableDeviceToolView(locked);
        window = Show(view);
        await locked.ActivateAsync(CancellationToken.None);
        Settle(window);
        CollectionAssert.Contains(Shown(view).ToList(), "UsbPortable_Note", "no portable device yet: the tile says how to share it");
        Assert.IsFalse(Shown(view).Contains("UsbPortable_OpenFiles"));
        window.Close();
    });

    [TestMethod]
    [CoversNode("usbprobe-takeover")]
    public void ATakeOverTile_OffersTheWayThere_AndTheWayBack() => HeadlessShell.RunAsync(async () =>
    {
        var host = new RecordingHost();
        var gadget = UsbProbeSamples.Gadget();
        var tool = new UsbTakeOverToolProvider().Offer(gadget, host).OfType<UsbTakeOverTool>().Single();
        var view = new UsbTakeOverToolView(tool);
        var window = Show(view);
        await tool.ActivateAsync(CancellationToken.None);
        Settle(window);
        CollectionAssert.Contains(Shown(view).ToList(), "UsbTakeOver_TakeOver");
        Assert.IsFalse(Shown(view).Contains("UsbTakeOver_Restore"));
        window.Close();
    });

    [TestMethod]
    [CoversNode("usbprobe-ui")]
    public void TheViews_HardCodeNoColour()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Nexaflow.slnx"))) root = root.Parent;
        Assert.IsNotNull(root, "the repository is above the test binaries");
        var views = Directory.GetDirectories(Path.Combine(root.FullName, "src", "Nexaflow.Features"), "Nexaflow.Features.UsbProbe*")
            .SelectMany(project => Directory.GetFiles(project, "*.axaml", SearchOption.AllDirectories))
            .ToList();
        Assert.IsTrue(views.Count >= 12, "every USB view is read");
        foreach (var file in views)
            Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), @"=""#[0-9A-Fa-f]{6,8}"""),
                $"{Path.GetFileName(file)} must not hard-code a colour — see docs/theming.md");
    }
}
