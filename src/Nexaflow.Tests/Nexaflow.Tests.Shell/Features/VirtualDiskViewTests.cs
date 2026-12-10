using System.ComponentModel;
using System.Reflection;
using System.Text;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DiscUtils.Iso9660;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.VirtualDisk.Handlers;
using Nexaflow.Features.VirtualDisk.ViewModels;
using Nexaflow.Features.VirtualDisk.Views;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Search;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The "As Disk" inspector as the Avalonia shell draws it, on the shell's own application and themes: every control its journey
/// names carries its AutomationId; the image's facts and a bar per volume on the left; the contents are the grid's rows, a folder
/// opened by its chevron, by the grid's own activation, or by Right and closed by Left; a header orders each folder's entries and
/// shows which way; a "?" hit is washed apart from the folder above it; and the page names no colour of its own.
/// <para>
/// The image is a real ISO, read through the disk handler the shell's catalog brings, so what the page shows is what it reads.
/// </para>
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("vdisk-ui")]
public class VirtualDiskViewTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("virtualdiskview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>An ISO holding a folder with a file in it, and three files of different sizes beside it.</summary>
    private string Sample()
    {
        var path = Path.Combine(_folder, "sample.iso");
        var builder = new CDBuilder { UseJoliet = true, VolumeIdentifier = "VIEWTEST" };
        builder.AddDirectory("docs");
        builder.AddFile(@"docs\guide.txt", Encoding.UTF8.GetBytes("nested file body"));
        builder.AddFile("readme.txt", Encoding.UTF8.GetBytes("hello"));
        builder.AddFile("big.bin", new byte[4000]);
        builder.AddFile("mid.log", new byte[900]);
        builder.Build(path);
        return path;
    }

    /// <summary>The process-wide file system the shell gives a page, reading disk images as the shell's catalog has it do. Named in
    /// full: DiscUtils has a type of the same name.</summary>
    private static IVirtualFileSystem DiskVfs() => Nexaflow.IO.Common.VirtualFileSystem.Instance;

    [ClassInitialize]
    public static void Formats(TestContext context) => Nexaflow.IO.Common.VirtualFileSystem.Instance.RegisterHandler(new DiskImageArchiveHandler());

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Func<Task<bool>>>()).Returns(call => call.Arg<Func<Task<bool>>>()());
        // The contents are a file pane over the runtime's file systems, reading the image as the shell does.
        TestFileSystems.Wire(shell, DiskVfs());
        return shell;
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1200, Height = 700, Content = view };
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

    /// <summary>Turns the dispatcher until <paramref name="done"/> holds — so many turns of it, not so much time.</summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var turn = 0; turn < 200 && !done(); turn++)
        {
            await Task.Delay(10);
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    private async Task<(VirtualDiskViewModel Page, VirtualDiskView View, Window Window)> OpenAsync()
    {
        var page = new VirtualDiskViewModel(Sample(), Shell(), DiskVfs());
        await page.WhenLoaded;
        var view = new VirtualDiskView(page);
        var window = Show(view);
        return (page, view, window);
    }

    private static IEnumerable<T> All<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>()
            .Where(c => c.IsEffectivelyVisible && AutomationProperties.GetAutomationId(c) == automationId);

    private static T Named<T>(Control root, string automationId) where T : Control => All<T>(root, automationId).First();

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static NexaGridColumn Column(NexaGrid grid, string automationId) =>
        grid.Columns.Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static FilePaneItem Row(VirtualDiskViewModel page, string name) =>
        page.Pane.Listing.Entries.Single(r => Inner(page, r).Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>A row's path inside the image: the outline's root is the image.</summary>
    private static string Inner(VirtualDiskViewModel page, FilePaneItem row) =>
        Path.GetRelativePath(page.Pane.CurrentPath, row.Path).Replace(Path.DirectorySeparatorChar, '/');

    private static string[] Names(VirtualDiskViewModel page) =>
        [.. page.Pane.Listing.Entries.Where(r => page.Pane.RowFilter?.Invoke(r) ?? true).Select(r => Inner(page, r).ToLowerInvariant())];

    /// <summary>The chevron on <paramref name="row"/>'s row — the grid draws its rows in whatever order it makes them.</summary>
    private static Button ChevronOf(Control view, FilePaneItem row) =>
        All<Button>(view, "FileList_OutlineToggle").Single(b => ReferenceEquals(b.DataContext, row));

    /// <summary>Presses <paramref name="button"/> as UI Automation does — the way a journey presses it.</summary>
    private static void Invoke(Button button) =>
        ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!).Invoke();

    [TestMethod]
    public void TheView_DrawsTheDiskPage() =>
        CollectionAssert.Contains(typeof(VirtualDiskView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(VirtualDiskViewModel));

    [TestMethod]
    [CoversNode("vdisk-action-bar")]
    public void EveryControlTheJourneyNames_IsOnThePage() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync();

        var ids = Ids(view);
        foreach (var id in new[]
                 {
                     "VirtualDiskView", "VirtualDisk_Format", "VirtualDisk_Volumes", "VirtualDisk_Contents", "FileList_OutlineToggle",
                     "VirtualDisk_Status", "VirtualDisk_Extract", "VirtualDisk_Mount",
                 })
            Assert.IsTrue(ids.Contains(id), $"{id} is on the page");

        Assert.IsTrue(Named<Button>(view, "VirtualDisk_Extract").IsEffectivelyEnabled, "a readable image can be extracted");
        Assert.IsTrue(Named<Button>(view, "VirtualDisk_Mount").IsEffectivelyVisible, "and an ISO is one Windows mounts itself");
        window.Close();
    });

    [TestMethod]
    [CoversNode("vdisk-volume-table")]
    public void TheFactsPane_NamesTheFormat_AndBarsEachVolumeByHowFullItIs() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();

        Assert.AreEqual(page.Format, Named<TextBlock>(view, "VirtualDisk_Format").Text);
        var volumes = Named<ItemsControl>(view, "VirtualDisk_Volumes");
        var bars = volumes.GetVisualDescendants().OfType<ProgressBar>().ToList();
        Assert.AreEqual(page.Volumes.Count, bars.Count, "a bar for each volume");
        for (var i = 0; i < bars.Count; i++)
        {
            Assert.AreEqual(page.Volumes[i].HasUsage, bars[i].IsVisible, "shown where the volume reports how full it is");
            if (page.Volumes[i].UsedShare is { } share) Assert.AreEqual(share, bars[i].Value, 1e-9);
        }
        window.Close();
    });

    [TestMethod]
    [CoversNode("vdisk-contents-tree")]
    public void TheEntriesAreThePanesRows_AndTheChevronOpensAFolder() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var grid = Named<NexaGrid>(view, "FileListView");

        Assert.AreSame(page.Pane.Listing.Entries, grid.ItemsSource);
        CollectionAssert.AreEqual(new[] { "docs", "big.bin", "mid.log", "readme.txt" }, Names(page), "folders first, then files, by name");

        var docs = Row(page, "docs");
        Invoke(ChevronOf(view, docs));
        await Until(window, () => Names(page).Contains("docs/guide.txt"), "the chevron opens the folder, read from the image");
        CollectionAssert.AreEqual(new[] { "docs", "docs/guide.txt", "big.bin", "mid.log", "readme.txt" }, Names(page), string.Join(",", Names(page)));
        Assert.IsTrue(ChevronOf(view, docs).Classes.Contains("open"), "the chevron points the way the folder is");

        Invoke(ChevronOf(view, docs));
        await Until(window, () => !docs.IsExpanded, "and closes it again");
        Assert.IsFalse(ChevronOf(view, docs).Classes.Contains("open"));

        Assert.AreEqual(1, All<Button>(view, "FileList_OutlineToggle").Count(), "a file has no chevron: only docs holds anything");
        window.Close();
    });

    [TestMethod]
    [CoversNode("vdisk-contents-tree")]
    public void AFolderShutRoundTheSelection_TakesTheSelection() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var grid = Named<NexaGrid>(view, "FileListView");
        var docs = Row(page, "docs");
        Invoke(ChevronOf(view, docs));
        await Until(window, () => Names(page).Contains("docs/guide.txt"), "docs opens, read from the image");
        grid.SelectedItem = Row(page, "docs/guide.txt");
        Settle(window);

        Invoke(ChevronOf(view, docs));

        await Until(window, () => ReferenceEquals(grid.SelectedItem, docs), "the row the selection was on has gone, so the folder takes it");
        window.Close();
    });

    [TestMethod]
    [CoversNode("vdisk-tree-keys")]
    public void RightAndLeft_OpenAndCloseTheSelectedFolder() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var grid = Named<NexaGrid>(view, "FileListView");
        var docs = Row(page, "docs");
        grid.SelectedItem = docs;
        Settle(window);
        grid.Focus();

        window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        await Until(window, () => Names(page).Contains("docs/guide.txt"), "Right opens the selected folder");

        window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        await Until(window, () => (grid.SelectedItem as FilePaneItem)?.Name.Equals("guide.txt", StringComparison.OrdinalIgnoreCase) == true,
                    "Right again steps into it");

        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        await Until(window, () => ReferenceEquals(grid.SelectedItem, docs), "Left steps out to the folder");

        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        await Until(window, () => !docs.IsExpanded, "and closes it");
        window.Close();
    });

    [TestMethod]
    [CoversNode("vdisk-contents-order")]
    public void AHeader_OrdersEachFolder_AndClickedAgainTurnsItRound() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var grid = Named<NexaGrid>(view, "FileListView");
        var size = Column(grid, "FileList_Column_Size");

        grid.Sort(size);
        Settle(window);
        CollectionAssert.AreEqual(new[] { "docs", "readme.txt", "mid.log", "big.bin" }, Names(page), "smallest first, the folder still on top");
        Assert.AreEqual(FilePaneSortKeys.Size, page.Pane.Listing.SortColumn, "the header shows the column the rows run by");
        Assert.IsTrue(page.Pane.Listing.SortAscending);

        grid.Sort(size);
        Settle(window);
        CollectionAssert.AreEqual(new[] { "docs", "big.bin", "mid.log", "readme.txt" }, Names(page), "then largest first");
        Assert.IsFalse(page.Pane.Listing.SortAscending);
        window.Close();
    });

    [TestMethod]
    [CoversNode("vdisk-search")]
    public void ASearchHit_IsWashed_ApartFromTheFolderAboveIt() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        await page.SearchAsync(SearchSyntax.ParseRequest("guide", [new GlobTermRecognizer()]), display: true, default);
        Settle(window);

        var cells = view.GetVisualDescendants().OfType<Panel>().Where(p => p.Classes.Contains("nameCell") && p.IsEffectivelyVisible).ToList();
        var hit   = cells.Single(p => p.DataContext is FilePaneItem { IsFolder: false });
        var docs  = cells.Single(p => p.DataContext is FilePaneItem { IsFolder: true });
        Assert.IsTrue(hit.TryFindResource("Search.RowWash", hit.ActualThemeVariant, out var wash));
        Assert.AreSame(wash, hit.Background, "the entry found is washed");
        Assert.AreNotSame(wash, docs.Background, "the folder it is in is not: it is only on the way to it");
        Assert.IsTrue(Ids(view).Contains("VirtualDisk_SearchClear"), "the chip offers to clear the search");
        window.Close();
    });

    [TestMethod]
    [CoversNode("vdisk-ui")]
    public void TheView_HardCodesNoColour()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(System.IO.Path.Combine(root.FullName, "Nexaflow.slnx"))) root = root.Parent;
        Assert.IsNotNull(root, "the repository root is above the test output");

        var xaml = File.ReadAllText(System.IO.Path.Combine(root.FullName, "src", "Nexaflow.Features", "Nexaflow.Features.VirtualDisk", "Views", "VirtualDiskView.axaml"));
        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(xaml, @"=""#[0-9A-Fa-f]{6,8}"""),
            "the disk page must not hard-code a colour — see docs/theming.md");
    }
}
