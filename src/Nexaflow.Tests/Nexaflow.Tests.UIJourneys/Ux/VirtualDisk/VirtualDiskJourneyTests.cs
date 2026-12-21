using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// One-pass UI journey for the "OpenAsDiskAction" inspector: opens the corpus VHD through the explicit <b>As Disk</b>
/// action (a double-click browses <i>into</i> the image instead — the journey's other step)
/// and walks the contents tree's expand chevron and the action bar; a "?" search from the AI bar finds a file inside a folder left closed,
/// because it walks the image rather than the rows on screen. A double-click browses into the image, and a file there opens in its own
/// viewer; the file pane offers Mount for the image.
/// <para>
/// <b>Both action-bar buttons are present-checked and never pressed.</b> Extract raises a folder picker and
/// writes every entry out; Mount attaches the image to the OS and, for a VHD, asks for elevation. Mount is
/// only shown for a natively mountable format, which is why the fixture is a <c>.vhd</c> rather than any
/// DiscUtils-readable image.
/// </para>
/// Interactive desktop only — run with <c>--filter "TestCategory=UI"</c>.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("vdisk-action-bar")]
public class VirtualDiskJourneyTests : UiJourneyTestBase
{
    /// <summary>The image's inspector through the As Disk action, then a double-click that browses into the image instead.</summary>
    [TestMethod]
    [CoversNode("virtual-disk-viewer")]
    [CoversNode("vdisk-ui")]
    [JourneyCovers("node:vdisk-open-actions")]
    [JourneyCovers("node:vdisk-search")]
    [JourneyCovers("node:vdisk-vfs")]
    [JourneyCovers("node:vdisk-mount-service")]
    public void An_image_is_inspected_searched_and_browsed_into_and_its_files_open()
    {
        RunStep("the inspector's contents tree and action bar", ActionBar);
        RunStep("a double-click browses into the image's contents", DoubleClickBrowsesIntoImage);
        RunStep("an ISO mounted is a drive of its own that offers Unmount, and unmounted it goes", MountedAsADrive);
        AssertJourney();
    }

    /// <summary>
    /// The corpus VHD's folder. Writing a real disk image needs DiscUtils — the library the feature reads it with — so the
    /// image is built into the corpus and only opened here.
    /// </summary>
    private static string DiskFolder() => Path.GetDirectoryName(
        RequiredFixture.File(Path.Combine("disk", "sample.vhd"),
                             "DiskUiFixtureTests in Nexaflow.Tests.Features.Viewers"))!;

    /// <summary>
    /// A double-click browses <i>into</i> the image (the runtime VFS registers the DiscUtils-backed handler at startup, so a
    /// disk is a container): reflection registration → container detection → lazy directory read, in the shipping app.
    /// </summary>
    private void DoubleClickBrowsesIntoImage()
    {
        NavigateFileBrowserTo(DiskFolder());

        var row = WaitForName("sample.vhd", 8);
        Assert.IsNotNull(row, "sample.vhd not found in the file list.");
        row!.DoubleClick();
        Wait.UntilInputIsProcessed();

        // FAT may report 8.3 upper-case names, so accept either casing for the known entries.
        bool browsedIn = WaitForFs(() =>
            HasName("readme.txt") || HasName("README.TXT") || HasName("docs") || HasName("DOCS"), 12);

        Assert.IsTrue(browsedIn, "Double-clicking the VHD did not browse into its contents.");

        // A file inside opens in its own viewer, read out of the image on demand.
        var readme = WaitForName("readme.txt", 3) ?? WaitForName("README.TXT", 3);
        Assert.IsNotNull(readme, "readme.txt is not listed inside the image.");
        readme!.DoubleClick();
        Wait.UntilInputIsProcessed();
        Assert.IsNotNull(WaitForId("TextView", 10), "readme.txt inside the image did not open in the text viewer.");
        Assert.IsFalse(App.HasExited, "App crashed opening the VHD.");
    }

    private bool HasName(string name) => MainWindow.FindFirstDescendant(cf => cf.ByName(name)) is not null;

    /// <summary>
    /// The inspector through the As Disk action: its facts, the contents grid — a folder opened by its chevron, closed and opened
    /// again by Left and Right, every column ordering the rows — the status line, and the action bar.
    /// </summary>
    private void ActionBar()
    {
        var view = OpenFileVia(DiskFolder(), "sample.vhd", "OpenAsDiskAction", "VirtualDiskView");
        Assert.IsNotNull(view, "VirtualDiskView did not open via the 'As Disk' action.");

        CheckPresent("Format", "VirtualDisk_Format");
        CheckPresent("Volume cards", "VirtualDisk_Volumes");
        CheckPresent("Contents grid", "VirtualDisk_Contents");
        CheckPresent("Status line", "VirtualDisk_Status");

        // One id on N controls: the chevron is in the file pane's name cell and only renders for a folder row — the fixture's
        // docs/ folder — so this presses whichever folder row comes first. Expanding is a lazy read of the image, never a write.
        CheckDoes("Row expand chevron opens the folder", "FileList_OutlineToggle", () => WaitForFs(HasGuide, 10));

        // The tree's keys, on the folder's row: Left closes it, Right opens it again.
        Check("Left closes the selected folder", () =>
        {
            if (FolderRow() is not { } docs) return false;
            docs.Click();
            Wait.UntilInputIsProcessed();
            Keyboard.Type(VirtualKeyShort.LEFT);
            return WaitForFs(() => !HasGuide(), 6);
        });
        Check("Right opens it again", () =>
        {
            Keyboard.Type(VirtualKeyShort.RIGHT);
            return WaitForFs(HasGuide, 6);
        });

        // "?" walks the image, not the rows on screen: with docs closed again, its guide is found and shown.
        // docs is still the selected row, so Left closes it without a second click, which would start renaming it.
        Check("Left closes docs again", () =>
        {
            Keyboard.Type(VirtualKeyShort.LEFT);
            return WaitForFs(() => !HasGuide(), 6);
        });
        Check("With docs closed, '?guide' finds docs/guide.txt and shows it", () => AskTheAiBar("?guide") && WaitForFs(HasGuide, 10));

        // Every column orders each folder's entries within it.
        CheckSortsBy("The Name header orders the rows", "FileListView", "FileList_Column_Name");
        CheckSortsBy("The Size header orders the rows", "FileListView", "FileList_Column_Size");
        CheckSortsBy("The Modified header orders the rows", "FileListView", "FileList_Column_Modified");

        CheckPresent("Extract", "VirtualDisk_Extract");
        CheckPresent("Mount",   "VirtualDisk_Mount");

        // The file pane offers Mount for the image as an action of its own — present, never pressed: it attaches the image to the OS.
        Check("The file pane offers Mount for the image", () =>
        {
            NavigateFileBrowserTo(DiskFolder());
            return SelectInFileList("sample.vhd", 10) && WaitForId("MountDiskAction", 6) is not null;
        });
    }

    /// <summary>Whether docs/guide.txt is on screen — FAT may report 8.3 upper-case names, so either casing.</summary>
    private bool HasGuide() => HasName("guide.txt") || HasName("GUIDE.TXT");

    /// <summary>The docs folder's name in the contents grid.</summary>
    private AutomationElement? FolderRow() =>
        MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("VirtualDisk_Contents"))
                  ?.FindFirstDescendant(cf => cf.ByName("docs").Or(cf.ByName("DOCS")));

    /// <summary>
    /// A copy of the sample ISO mounted — an ISO needs no elevation — comes up as a drive of its own; that drive offers Unmount where a drive
    /// no image backs offers none; and Unmount takes the drive away again.
    /// </summary>
    private void MountedAsADrive()
    {
        var folder = TestTemp.CreateSubdirectory("ux-vdisk-mount-").FullName;
        File.Copy(TestSampleData.Path("disk-formats", "disc.iso"), Path.Combine(folder, "disc.iso"));
        var before = Drives();
        string? drive = null;

        NavigateFileBrowserTo(folder);
        Check("an ISO picked out offers Mount", () => SelectInFileList("disc.iso", 8) && WaitForId("MountDiskAction", 6) is not null);
        CheckDoes("Mount attaches it as a drive of its own", "MountDiskAction",
                  () => WaitForFs(() => (drive = Drives().Except(before).FirstOrDefault()) is not null, 30), 10);
        if (drive is null) return;

        // Drives are picked out on This PC, where Unmount is offered for the one an image backs and for no other.
        var letter = drive.TrimEnd('\\');
        CheckDoes("This PC lists the drives", "Ribbon_This PC", () => WaitFor(() => DriveRow(letter), 10) is not null, 10);
        Check("the drive the image is on, picked out, offers Unmount", () =>
            DriveRow(letter) is { } mounted && Picked(mounted) && WaitForId("UnmountDiskAction", 8) is not null);
        Check("a drive no image backs, picked out, offers none", () =>
            DriveRow("C:") is { } system && Picked(system) && !WaitForFs(() => Exists("UnmountDiskAction"), 3));
        Check("Unmount detaches it, and the drive goes", () =>
        {
            if (DriveRow(letter) is not { } mounted || !Picked(mounted) || WaitForId("UnmountDiskAction", 8) is not { } unmount) return false;
            unmount.AsButton().Invoke();
            return WaitForFs(() => !Drives().Contains(drive), 30);
        });
    }

    /// <summary>This PC's row for the drive <paramref name="letter"/> (<c>"D:"</c>): named <c>C:\</c>, or for its label with the letter beside it.</summary>
    private AutomationElement? DriveRow(string letter) =>
        WaitForId("DriveListView", 2)?.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem))
            .FirstOrDefault(row => row.Name?.Contains(letter, StringComparison.OrdinalIgnoreCase) == true);

    private static bool Picked(AutomationElement row)
    {
        row.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>The drives Windows has now, by their roots.</summary>
    private static HashSet<string> Drives() =>
        DriveInfo.GetDrives().Select(drive => drive.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
}

