using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.IO.Usb.Windows;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.UsbProbe.UI;

/// <summary>
/// The USB pages in one launch of the app, on whatever this machine has plugged in: the USB page walked from the top
/// down to a descriptor and back, then each kind of device on its own page — a hub, a device with its four tabs, a
/// disk browsed like the file browser, a phone, an audio device, a function on WinUSB — and Options → USB last.
/// </summary>
/// <remarks>
/// <para>
/// Each device's section is walked when such a device is plugged in and said to be skipped when it is not, so one run
/// covers what the machine has and is never inconclusive for what it lacks. Every section closes the pages it opened,
/// so the next starts on the USB page as a person would.
/// </para>
/// <para>
/// Nothing is written to a device and no driver is changed: no copy is started (the picker is cancelled), no tone
/// played, no report sent, the serial terminal is opened without connecting, and the one raw transfer is
/// GET_DESCRIPTOR for the device — the request the USB page itself sends. Options is cancelled, and Check now is never
/// pressed. Interactive desktop only — run with --filter "TestCategory=UI".
/// </para>
/// </remarks>
[TestClass]
[CoversNode("usbprobe")]
public class UsbJourneyTests : UsbJourneyBase
{
    /// <summary>How long the input meters run before what they read is written down.</summary>
    static readonly TimeSpan MeterSettle = TimeSpan.FromSeconds(1);

    protected override string ShotFolder => "nexaflow-usb-journey";

    [TestMethod]
    [CoversNode("usbprobe-ui")]
    [CoversNode("usbprobe-device")]
    [CoversNode("usbprobe-device-tools")]
    [CoversNode("usbprobe-storage")]
    [CoversNode("usbprobe-portable")]
    [CoversNode("usbprobe-audio")]
    [CoversNode("usbprobe-takeover")]
    [CoversNode("usbprobe-raw")]
    [CoversNode("usbprobe-names")]
    public void Usb_WalksThePage_AndEveryKindOfDevicePluggedIn()
    {
        Assert.IsNotNull(WaitForId("UsbProbeView", 30), "the USB tab did not open");
        UsbPage();

        var raw = new WinUsbRawAccess();
        Section("a hub", Devices.FirstOrDefault(d => d.IsHub), HubPage);
        Section("a device", Devices.Where(d => !d.IsHub).OrderByDescending(d => d.Functions.Any(f => f.ComPort is not null)).FirstOrDefault(), DevicePage);
        Section("a USB disk", Devices.FirstOrDefault(d => Runs(d, "USBSTOR", "UASPStor")), DiskPage);
        Section("a phone or camera over MTP", Devices.FirstOrDefault(d => Runs(d, "WUDFWpdMtp", "WpdUsb", "WUDFWpdFs")
            || d.Functions.Any(f => f.Children.Any(c => string.Equals(c.ClassName, "WPD", StringComparison.OrdinalIgnoreCase)))), PhonePage);
        Section("a USB audio device", Devices.FirstOrDefault(d => Runs(d, "usbaudio", "usbaudio2")), AudioPage);
        Section("a function on WinUSB", Devices.FirstOrDefault(d => d.Functions.Any(f => raw.UnreachableReason(f) is null)), RawPage);

        OptionsPage();
        AssertJourney();
    }

    /// <summary>One device's section: walked when one is plugged in, said to be skipped when not, and its pages closed
    /// after it either way.</summary>
    void Section(string what, UsbDeviceNode? device, Action<UsbDeviceNode> walk)
    {
        if (device is null)
        {
            global::System.Console.WriteLine($"[skip] {what}: none plugged in");
            return;
        }
        walk(device);
        Check($"{what}: its pages close, back to the USB page", BackToUsbPage);
    }

    // ── The USB page ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What each place's right-click offers, a click on blank space, '&gt;' to bus 1, a device's descriptor
    /// beside its bytes, and Up back to the top.</summary>
    void UsbPage()
    {
        Shoot("01-opened");
        Check("Up is greyed at the top", () => WaitForId("Usb_Up", 10) is { IsEnabled: false });
        Check("Open device is greyed with no device in view", () => WaitForId("Usb_OpenDevice", 5) is { IsEnabled: false });
        var tree = CheckPresent("the tree of places", "Usb_Tree", 10);
        CheckPresent("the listing", "Usb_Listing");
        CheckPresent("the detail pane", "Usb_Detail");
        CheckPresent("the open place's path", "Usb_DetailPath");
        CheckPresent("the status line", "Usb_Status");
        CheckInvoke("Refresh", "Usb_Refresh");

        // The tree shows its open places as rows one under another, the top first: opened, a bus is the next row. A machine
        // with no bus has nothing to open the top onto.
        var opener = tree is null ? null : TreeRows(tree).FirstOrDefault()?.Patterns.ExpandCollapse.PatternOrDefault;
        if (tree is not null && opener is not null
            && opener.ExpandCollapseState.ValueOrDefault != FlaUI.Core.Definitions.ExpandCollapseState.LeafNode)
        {
            if (opener.ExpandCollapseState.ValueOrDefault != FlaUI.Core.Definitions.ExpandCollapseState.Expanded) opener.Expand();
            if (WaitForFs(() => TreeRows(tree).Length > 1, 3))
            {
                var bus = TreeRows(tree)[1];
                Check("right-click on a tree node offers Copy USB path", () =>
                    RightClick(CentreOf(bus)) && MenuItemNamed("Copy USB path") is { IsEnabled: true });
                ShootWindowArea(ShotFolder, "02-tree-menu");
                Keyboard.Type(VirtualKeyShort.ESCAPE);
                bus.Click();
            }
        }

        // A device row: its own menu, with the IDs to copy — one that is not a hub, so inside it the listing is short.
        var list = WaitForId("Usb_Listing", 5)!;
        WaitForFs(() => RowsOf(list).Any(r => IdsOf(r) is not null), 3);
        if (DeviceRow(list) is { } device)
        {
            string ids = IdsOf(device)!;
            Check("right-click on a device offers its instance ID", () =>
                RightClick(CentreOf(device)) && MenuItemNamed("Copy device instance ID") is { IsEnabled: true });
            Check("…and Open device", () => MenuItemNamed("Open device") is { IsEnabled: true });
            Check("…and its debug details", () =>
                MenuItemNamed("Copy debug details") is { IsEnabled: true } && MenuItemNamed("Save debug details…") is { IsEnabled: true });
            ShootWindowArea(ShotFolder, "03-device-menu");
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            Check("the right-clicked row is the one selected", () => IsSelected(device));

            // A device opens on its own page, not into what it is made of; its tab is left open, and the USB page brought back.
            Check("double-clicking a device opens its page", () =>
            {
                device.DoubleClick();
                return WaitForId("UsbDeviceView", Affordable(15)) is not null;
            });
            MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("TabItem_UsbProbe"))?.Click();
            WaitForId("UsbProbeView", 5);
            // Inside the device the listing is its few configurations, so there is blank space below them for the checks after.
            if (Devices.FirstOrDefault(d => !d.IsHub) is { } small) GoTo(small.Location.PortPath);
            list = WaitForId("Usb_Listing", 5)!;
            WaitForFs(() => RowsOf(list).Length > 0, 3);
            RowsOf(list)[0].Click();
            WaitForFs(() => IsSelected(RowsOf(list)[0]), 2);
        }

        // The blank space just below the last row, clear of the scroll bar — or, with no rows (a machine with no bus), the
        // middle of the listing: the selection clears, and the menu is the open place's.
        var lastRow = RowsOf(list).LastOrDefault();
        var blank = lastRow is null
            ? CentreOf(list)
            : new System.Drawing.Point(lastRow.BoundingRectangle.X + lastRow.BoundingRectangle.Width / 2, lastRow.BoundingRectangle.Bottom + 24);
        Check("a click on blank space clears the selection", () =>
        {
            Mouse.Click(blank);
            return WaitForFs(() => RowsOf(list).All(row => !IsSelected(row)), 2);
        });
        Check("right-click on blank space offers Refresh", () => RightClick(blank) && MenuItemNamed("Refresh") is not null);
        ShootWindowArea(ShotFolder, "04-blank-menu");
        Keyboard.Type(VirtualKeyShort.ESCAPE);

        // The filter narrows what the open place lists to what matches, says when nothing does, and clears.
        Check("the filter narrows the listing, and clears", () =>
        {
            int before = RowsOf(list).Length;
            if (WaitForId("Usb_Search", 5) is not { } filter) return false;
            filter.Click();
            Keyboard.Type("no device is called this");
            bool narrowed = WaitForFs(() => RowsOf(list).Length == 0, 3);
            Shoot("04b-filtered");
            WaitForId("Usb_SearchClear", 2)?.AsButton().Invoke();
            return narrowed && WaitForFs(() => RowsOf(list).Length == before, 3);
        });

        // '>' on this page goes to a place, as it does in the file browser — given a bus to go to. A machine with none (Windows
        // Sandbox has no USB) lists nothing at the top, and the steps below it are said to be skipped.
        if (RowsOf(list).Length == 0)
        {
            global::System.Console.WriteLine("[skip] bus 1, its devices' descriptors and Up from there: this machine has no USB bus");
            return;
        }
        Check("'> 1' opens bus 1", () => GoTo("1"));
        Shoot("05-bus");

        AutomationElement? descriptorTab = null;
        WaitForFs(() => DeviceRow(list) is not null, 3);
        if (DeviceRow(list) is { } row)
        {
            row.Click();
            descriptorTab = WaitFor(() => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Usb_Tab_Descriptor")), 3);
        }
        Check("a device on bus 1 shows a Descriptor tab", () => descriptorTab is not null);
        if (descriptorTab is not null)
        {
            Check("the Descriptor tab opens the fields beside the bytes", () =>
                Select("Usb_Tab_Descriptor") && WaitForFs(() => Exists("Usb_Fields") && Exists("Usb_Hex"), 2));
            if (MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Usb_Hex")) is { } hex)
            {
                // Pointing at the bytes names the field under them, below the hex.
                Mouse.MoveTo(new System.Drawing.Point(hex.BoundingRectangle.Left + 80, hex.BoundingRectangle.Top + 12));
                Wait.UntilInputIsProcessed();
                Shoot("06-hovered");
            }
            Check("the Overview tab shows the device's facts", () => Select("Usb_Tab_Overview"));
            CheckInvoke("Read device again", "Usb_ReRead");
        }

        CheckInvoke("Up", "Usb_Up");
        Shoot("07-up");
    }

    /// <summary>The tree's rows as it shows them, each open place followed by what it holds.</summary>
    static AutomationElement[] TreeRows(AutomationElement tree) =>
        tree.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.TreeItem));

    /// <summary>The VID:PID of every device here that is not a hub.</summary>
    static readonly HashSet<string> NotHubs =
        [.. Devices.Where(d => !d.IsHub).Select(d => $"{d.VendorId:X4}:{d.ProductId:X4}")];

    /// <summary>A device's row in the listing — one that is not a hub first.</summary>
    /// <remarks>Only a row wholly in view: the grid makes a few rows past its edges, and a click on one lands outside it.</remarks>
    static AutomationElement? DeviceRow(AutomationElement list) =>
        RowsOf(list).Where(r => IdsOf(r) is not null && InView(list, r)).OrderBy(r => NotHubs.Contains(IdsOf(r)!) ? 0 : 1).FirstOrDefault();

    /// <summary>Whether <paramref name="row"/>'s height lies wholly inside the list's rows, clear of its scroll bar, and its middle, where it
    /// is clicked, inside its width: with columns wider than the list, every row runs on past the edge.</summary>
    static bool InView(AutomationElement list, AutomationElement row)
    {
        var (area, r) = (list.BoundingRectangle, row.BoundingRectangle);
        var middle = CentreOf(row).X;
        return r.Top >= area.Top && r.Bottom <= area.Bottom - 20 && middle > area.Left && middle < area.Right;
    }

    /// <summary>A row's VID:PID, which only a device's row has; null for any other.</summary>
    static string? IdsOf(AutomationElement row) =>
        row.FindAllDescendants()
            .Select(t => t.Name ?? "")
            .FirstOrDefault(n => System.Text.RegularExpressions.Regex.IsMatch(n, "^[0-9A-F]{4}:[0-9A-F]{4}$"));

    // ── A hub ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A hub's own page: no tools, and the tab says why.</summary>
    void HubPage(UsbDeviceNode hub)
    {
        Check("a hub opens on its own page", () => OpenDevicePage(hub));
        Check("Live tools", () => Select("UsbDevice_Tab_Tools"));
        Check("no tiles on a hub", () => ToolsOffered() && CountOf("UsbDevice_TileToggle") == 0);
        CheckPresent("the tab says why it is empty", "UsbDevice_NoTools");
        Shoot("08-hub");
    }

    // ── A device and its four tabs ─────────────────────────────────────────────────────────────────────────

    /// <summary>The first device that is not a hub, one with a COM port first so the serial terminal is reached too:
    /// its four tabs, the live tools it offers with each tool's controls, its debug details, and its terminal or the
    /// way back to the tree.</summary>
    void DevicePage(UsbDeviceNode device)
    {
        string path = device.Location.PortPath;
        Check($"'> {path}' goes to the device", () => GoTo(path));
        CheckInvoke("Open device", "Usb_OpenDevice");
        Check("the device page opens", () => WaitForId("UsbDeviceView", 15) is not null);
        CheckPresent("the device's port path", "UsbDevice_Path");
        Shoot("10-overview");

        Check("Overview", () => Select("UsbDevice_Tab_Overview"));
        Check("Live tools", () => Select("UsbDevice_Tab_Tools"));
        CheckPresent("the tiles", "UsbDevice_Tiles");
        Check("the tools are offered", ToolsOffered);
        Shoot("11-tools");

        if (CountOf("UsbDevice_TileToggle") > 0)
        {
            Check("a tile shuts and opens again", () => ToggledTwice("UsbDevice_TileToggle"));
            foreach (var (tool, always, _) in ToolControls)
                if (Exists(always[0]))
                    foreach (var id in always) CheckExists($"{tool}: {id}", id);
        }

        if (Exists("UsbStorage_Refresh")) CheckInvoke("storage: read the volumes again", "UsbStorage_Refresh");

        Check("Interfaces", () => Select("UsbDevice_Tab_Interfaces"));
        CheckPresent("the device's structure", "UsbDevice_Structure");
        Shoot("12-interfaces");
        Check("Diagnostics", () => Select("UsbDevice_Tab_Diagnostics"));
        CheckPresent("the problems", "UsbDevice_Problems");
        CheckPresent("what the tools did", "UsbDevice_Log");
        CheckInvoke("Read device again", "UsbDevice_ReRead");
        // The debug details are read from the device and its tools, then copied; the status line says so once they are.
        CheckDoes("Copy debug details", "UsbDevice_CopyDebug",
                  () => WaitForFs(() => TextOf("UsbDevice_Status")?.Contains("copied") == true, Affordable(30)));
        CheckPresent("Save debug details", "UsbDevice_SaveDebug");
        Shoot("13-diagnostics");

        // A serial device's terminal opens on its port, and does not connect.
        Check("Live tools again", () => Select("UsbDevice_Tab_Tools"));
        if (Exists("UsbSerial_OpenTerminal"))
        {
            CheckInvoke("open the serial terminal", "UsbSerial_OpenTerminal");
            Check("the Serial page opens on the device's port", () => WaitForId("SerialView", 15) is not null);
            Check("…without connecting", () => Exists("Serial_Connect") && !Exists("Serial_Disconnect"));
        }
        else
        {
            CheckInvoke("Show in USB tree", "UsbDevice_ShowInTree");
            Check("back on the USB page", () => WaitForId("UsbProbeView", 10) is not null);
        }
    }

    /// <summary>A tile's header is a toggle: shut it, see it shut, open it again.</summary>
    bool ToggledTwice(string id)
    {
        var toggle = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(id))?.Patterns.Toggle.PatternOrDefault;
        if (toggle is null) return false;
        var open = toggle.ToggleState.Value;
        toggle.Toggle();
        bool shut = WaitForFs(() => toggle.ToggleState.Value != open, 2);
        toggle.Toggle();
        return shut && WaitForFs(() => toggle.ToggleState.Value == open, 2);
    }

    // ── A USB disk ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A disk's volumes, each with its file system and room, and one opened in a file browser tab — where its files are
    /// browsed, copied and changed as any disk's are.</summary>
    void DiskPage(UsbDeviceNode disk)
    {
        if (!Opened("the disk's page opens", disk)) return;
        Check("its volumes are listed, each to be opened", () => WaitForFs(() => CountOf("UsbStorage_OpenVolume") > 0, 15));
        foreach (var id in StorageControls) CheckExists(id, id);
        Shoot("20-storage");

        // Clicked, not invoked: the tab opens on the window's own thread, and an Invoke would wait on it.
        Mouse.Click(CentreOf(WaitForId("UsbStorage_OpenVolume", 5)!));
        Check("Open opens the volume in a file browser tab", () => WaitFor(() => FindInAppWindows("FileListView"), 15) is not null);
        Shoot("21-storage-volume");
    }

    /// <summary>Opens the picker's places one by one until a file shows its tick; that tick, or null when none does.</summary>
    AutomationElement? TickAFileInThePicker()
    {
        var window = FindInAppWindows("FileBrowser_Ok");
        while (window is not null && window.ControlType != FlaUI.Core.Definitions.ControlType.Window) window = window.Parent;
        if (window?.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Tree))?.AsTree() is not { } tree) return null;
        foreach (var place in tree.Items.Take(Affordable(4)))
        {
            place.Expand();
            if (WaitFor(() => window.FindFirstDescendant(cf => cf.ByAutomationId("FileBrowser_Tick")), 2) is { } tick) return tick;
        }
        return null;
    }

    // ── A phone ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A phone or camera over MTP: where its files are, opened in a file browser tab; or — Windows having made no portable
    /// device of it — the tile saying how to share it.</summary>
    void PhonePage(UsbDeviceNode phone)
    {
        if (!Opened("the phone's page opens", phone)) return;
        Check("where its files are, or how to share them", () =>
            WaitFor(() => FindInAppWindows("UsbPortable_OpenFiles") ?? FindInAppWindows("UsbPortable_Note"), 15) is not null);
        if (Exists("UsbPortable_OpenFiles"))
        {
            CheckExists("UsbPortable_Location", "UsbPortable_Location");
            Mouse.Click(CentreOf(WaitForId("UsbPortable_OpenFiles", 5)!));
            Check("Open its files opens them in a file browser tab", () => WaitFor(() => FindInAppWindows("FileListView"), 15) is not null);
        }
        Shoot("30-phone");
    }

    // ── An audio device ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A tool for each output and input the device drives, with every control there. Nothing is played or
    /// recorded.</summary>
    void AudioPage(UsbDeviceNode audio)
    {
        if (!Opened("the audio device's page opens", audio)) return;
        bool output = Exists("UsbAudio_Play"), input = Exists("UsbAudio_Meters");
        Check("an output or an input of the device has a tool", () => output || input);
        if (output) foreach (var id in AudioOutControls) CheckExists(id, id);
        if (input) foreach (var id in AudioInControls) CheckExists(id, id);
        Shoot("40-audio");
        if (input)
        {
            // What the meters read, for the record: a silent or muted microphone reads the floor, so this is shown, not asserted.
            Thread.Sleep(MeterSettle);
            var meters = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("UsbAudio_Meters"));
            var readings = meters?.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text)).Select(t => t.Name) ?? [];
            global::System.Console.WriteLine($"[meters] {string.Join(" | ", readings)}");
            Shoot("41-audio-later");
        }
    }

    // ── Raw access ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A function on WinUSB: its Raw access tile with every control there, GET_DESCRIPTOR for the device
    /// into its session, and the function let go again.</summary>
    void RawPage(UsbDeviceNode device)
    {
        if (!Opened("the WinUSB device's page opens", device)) return;
        foreach (var id in ToolControls.Single(t => t.Tool == "raw").Always) CheckExists($"raw: {id}", id);
        Shoot("50-raw");

        // The console starts on GET_DESCRIPTOR (device); sending it opens the function and logs the answer.
        CheckDoes("send GET_DESCRIPTOR (device)", "UsbRaw_SendControl", () => WaitForFs(() => SessionRows() > 0, Affordable(10)));
        CheckPresent("the function is held open, with the way to let it go", "UsbRaw_LetGo");
        Shoot("51-raw-read");
        CheckDoes("let it go", "UsbRaw_LetGo", () => WaitForFs(() => !Exists("UsbRaw_LetGo"), Affordable(5)));
    }

    /// <summary>The session's rows: a list with columns shows each as a data item.</summary>
    int SessionRows() =>
        MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("UsbRaw_Session"))?
            .FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem)).Length ?? 0;

    // ── Options ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Options → USB: the monthly check and Check now, looked at and left alone — Cancel, never Save, and Check
    /// now never pressed, since a journey that downloaded from linux-usb.org would be one that did something.</summary>
    void OptionsPage()
    {
        var list = OpenOptions("UsbProbeView");
        try
        {
            SelectSection(list, "USB", "UsbOpt_CheckMonthly");
            CheckPresent("the monthly check", "UsbOpt_CheckMonthly", 10);
            CheckPresent("Check now", "UsbOpt_CheckNow");
        }
        finally
        {
            CancelOptions();
        }
    }

    /// <summary>Opens the device's page on its Live tools tab, with its tools offered — as one check, so a section whose
    /// page does not open says so and stops there.</summary>
    bool Opened(string label, UsbDeviceNode device)
    {
        bool opened = false;
        Check(label, () => opened = OpenDevicePage(device) && Select("UsbDevice_Tab_Tools") && ToolsOffered());
        return opened;
    }
}
