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

    private static DiskNode Row(VirtualDiskViewModel page, string name) =>
        page.VisibleRows.Single(r => r.InnerPath.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string[] Names(VirtualDiskViewModel page) =>
        page.VisibleRows.Select(r => r.InnerPath.ToLowerInvariant()).ToArray();

    /// <summary>The chevron on <paramref name="row"/>'s row — the grid draws its rows in whatever order it makes them.</summary>
    private static Button ChevronOf(Control view, DiskNode row) =>
        All<Button>(view, "VirtualDisk_RowExpand").Single(b => ReferenceEquals(b.DataContext, row));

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
                     "VirtualDiskView", "VirtualDisk_Format", "VirtualDisk_Volumes", "VirtualDisk_Contents", "VirtualDisk_RowExpand",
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
    public void TheEntriesAreTheGridsRows_AndTheChevronOpensAFolder() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var grid = Named<NexaGrid>(view, "VirtualDisk_Contents");

        Assert.AreSame(page.VisibleRows, grid.ItemsSource);
        Assert.AreSame(page.ActivateRowCommand, grid.RowActivatedCommand, "a double-click or Enter on a row is the page's to answer");
        CollectionAssert.AreEqual(new[] { "docs", "big.bin", "mid.log", "readme.txt" }, Names(page), "folders first, then files, by name");

        var docs = Row(page, "docs");
        Invoke(ChevronOf(view, docs));
        await Until(window, () => docs.IsExpanded, "the chevron opens the folder, read from the image");
        CollectionAssert.AreEqual(new[] { "docs", "docs/guide.txt", "big.bin", "mid.log", "readme.txt" }, Names(page));
        Assert.IsTrue(ChevronOf(view, docs).Classes.Contains("open"), "the chevron points the way the folder is");

        Invoke(ChevronOf(view, docs));
        await Until(window, () => !docs.IsExpanded, "and closes it again");
        Assert.IsFalse(ChevronOf(view, docs).Classes.Contains("open"));

        Assert.AreEqual(1, All<Button>(view, "VirtualDisk_RowExpand").Count(), "a file has no chevron: only docs holds anything");
        window.Close();
    });

    [TestMethod]
    [CoversNode("vdisk-tree-keys")]
    public void RightAndLeft_OpenAndCloseTheSelectedFolder() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var grid = Named<NexaGrid>(view, "VirtualDisk_Contents");
        var docs = Row(page, "docs");
        page.SelectedRow = docs;
        Settle(window);
        Assert.AreSame(docs, grid.SelectedItem, "the page's selection is the grid's");
        grid.Focus();

        window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        await Until(window, () => docs.IsExpanded, "Right opens the selected folder");

        window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        await Until(window, () => page.SelectedRow?.Name.Equals("guide.txt", StringComparison.OrdinalIgnoreCase) == true,
                    "Right again steps into it");
        Assert.AreSame(page.SelectedRow, grid.SelectedItem, "and the grid's selection follows");

        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        await Until(window, () => ReferenceEquals(page.SelectedRow, docs), "Left steps out to the folder");

        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        await Until(window, () => !docs.IsExpanded, "and closes it");
        window.Close();
    });

    [TestMethod]
    [CoversNode("vdisk-contents-order")]
    public void AHeader_OrdersEachFolder_AndShowsWhichWay() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var grid = Named<NexaGrid>(view, "VirtualDisk_Contents");
        var size = Column(grid, "VirtualDisk_Column_Size");
        var name = Column(grid, "VirtualDisk_Column_Name");

        grid.Sort(size);
        Settle(window);
        CollectionAssert.AreEqual(new[] { "docs", "readme.txt", "mid.log", "big.bin" }, Names(page), "smallest first, the folder still on top");
        Assert.AreEqual(ListSortDirection.Ascending, size.SortDirection, "the header shows the way the rows run");
        Assert.IsNull(name.SortDirection);

        grid.Sort(size);
        Settle(window);
        CollectionAssert.AreEqual(new[] { "docs", "big.bin", "mid.log", "readme.txt" }, Names(page), "then largest first");
        Assert.AreEqual(ListSortDirection.Descending, size.SortDirection);

        grid.Sort(size);
        Settle(window);
        CollectionAssert.AreEqual(new[] { "docs", "big.bin", "mid.log", "readme.txt" }, Names(page), "and a third time back to by name");
        Assert.IsNull(size.SortDirection);
        window.Close();
    });

    [TestMethod]
    [CoversNode("vdisk-search")]
    public void ASearchHit_IsWashed_ApartFromTheFolderAboveIt() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var grid = Named<NexaGrid>(view, "VirtualDisk_Contents");

        await page.SearchAsync(SearchSyntax.ParseRequest("guide", [new GlobTermRecognizer()]), display: true, default);
        Settle(window);

        var rows = grid.RealizedRows.ToList();
        var hit = rows.Single(r => r.DataContext is DiskNode { IsSearchHit: true });
        var docs = rows.Single(r => r.DataContext is DiskNode { IsFolder: true });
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
