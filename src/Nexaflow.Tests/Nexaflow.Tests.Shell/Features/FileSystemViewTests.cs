using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Visuals.Avalonia.Common.Trees;
using Nexaflow.Features.WindowsFileSystem.Controls;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Features.WindowsFileSystem.Operations;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Features.WindowsFileSystem.Views;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Session.FileSystems;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;
using Microsoft.Extensions.Logging;
using Nexaflow.Session.Services.Logging;
using Nexaflow.Shell.Services;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The file browser as the Avalonia shell draws it, on the shell's own application and themes, over a real scratch folder:
/// the list the tab shows is the one given the rows, the footer's counts filter them, the columns a folder does not need are
/// not there, every control a journey names carries its id — and the reader is left looking at what they were looking at
/// while rows come and go above them, a reload of a folder big enough to stream included.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("winfs-filelist")]
public class FileSystemViewTests
{
    // Over the loader's streaming threshold (1000), so opening the folder streams it; reloading it in place reads it whole.
    private const int Photos = 1100;

    private string _scratch = string.Empty;

    [TestInitialize]
    public void CreateScratch()
    {
        _scratch = Path.Combine(TestTemp.Root, "nexafs_view_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_scratch);
    }

    [TestCleanup]
    public void RemoveScratch() { try { Directory.Delete(_scratch, recursive: true); } catch { } }

    // ── Harness ───────────────────────────────────────────────────────────────

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        // Two of the browser's own actions, offered for files and folders both, so a row has something to offer.
        shell.DiscoverImplementations<IFileAction>().Returns([typeof(CopyFiles), typeof(CopyPaths)]);
        shell.DiscoverImplementations<IFolderAction>().Returns([typeof(CopyFiles), typeof(CopyPaths)]);
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderViewlet>().Returns(Array.Empty<Type>());
        // The shell's delays, on the session's dispatcher, so the strip's settle window comes due as it does in the app.
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>())
             .Returns(c => new DispatcherDelay(c.ArgAt<TimeSpan>(0), c.ArgAt<Action>(1)));
        return shell;
    }

    /// <summary>Lays the window out and lets the dispatcher idle — its timers come due — until <paramref name="done"/>.</summary>
    private static async Task Pumped(Window window, Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!done())
        {
            Assert.IsTrue(DateTime.UtcNow < deadline, $"timed out waiting for {what}");
            window.UpdateLayout();
            await Task.Delay(5);
        }
        window.UpdateLayout();
    }

    /// <summary>
    /// A browser tab on <paramref name="folder"/>, or on This PC, with the services one runtime holds — the file-system providers the
    /// browser publishes among them, routed as the session routes them, This PC's places collected on the UI thread as the shell does.
    /// </summary>
    private static FileSystemViewModel Browse(string? folder)
    {
        var shell      = Shell();
        var ai         = Substitute.For<IAIService>();
        // The views are read here as the place lists them; Smart's arranging of them is read by its own tests. Hidden folders are shown
        // because the scratch folder is inside one, AppData, and the tree goes down to a folder only through folders it shows.
        var configs    = new Dictionary<Type, IFeatureConfig> { [typeof(FileBrowsingConfig)] = new FileBrowsingConfig { Smart = false, ShowHiddenFiles = true } };
        var vfs        = VirtualFileSystem.Instance;
        var companions = new FileCompanions(shell);
        var operations = new FileOperationQueue(shell, vfs, companions);
        var registry   = new FileSystemFeatureRegistry(shell, ai, configs, vfs, operations, companions, new ShellDiscoveredTypes(shell));
        var thisPc     = new ThisPcFileSystemProvider(shell, vfs, registry);
        var disks      = new WindowsFileSystemProvider(shell, vfs, registry, companions);
        shell.FileSystems.Returns(new RuntimeFileSystems(() => [thisPc, disks], new ShellFilePaneHost(shell), new VfsPlaces(vfs, shell)));
        shell.RunOnUiAsync(Arg.Any<Func<Task<IReadOnlyList<FilePaneItem>>>>())
             .Returns(call => Dispatcher.UIThread.InvokeAsync(call.Arg<Func<Task<IReadOnlyList<FilePaneItem>>>>()));
        return folder is null
            ? FileSystemViewModel.CreateThisPc(shell, ai, configs, vfs, registry, operations, companions, new BrowsingHistory(shell, configs))
            : new FileSystemViewModel(folder, shell, ai, configs, vfs, registry, operations, companions, new BrowsingHistory(shell, configs));
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1200, Height = 800, Content = view };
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

    /// <summary>Runs the UI thread's work until <paramref name="done"/>, so the loader's continuations reach the view the
    /// way they do in the app.</summary>
    private static void Until(Window window, Func<bool> done, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!done())
        {
            Assert.IsTrue(DateTime.UtcNow < deadline, $"timed out waiting for {what}");
            Settle(window);
            if (!done()) Thread.Sleep(5);
        }
        Settle(window);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    /// <summary>The rows on screen, top to bottom.</summary>
    private static List<NexaGridRow> RowsOnScreen(NexaGrid list)
    {
        var view = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        return [.. list.RealizedRows
            .Where(r => r.IsVisible && r.TranslatePoint(default, view) is { } top && top.Y + r.Bounds.Height > 0.5 && top.Y < view.Bounds.Height)
            .OrderBy(r => r.Index)];
    }

    private static object? Top(NexaGrid list) => RowsOnScreen(list).FirstOrDefault()?.DataContext;

    private void MakePhotos(int count)
    {
        for (var i = 0; i < count; i++)
            File.WriteAllText(Path.Combine(_scratch, $"photo_{i:D4}.jpg"), "jpg");
    }

    // ── What draws what ───────────────────────────────────────────────────────

    [TestMethod]
    public void TheViews_DrawTheBrowserAndItsOptions()
    {
        static Type[] Marks(Type view) => [.. view.GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType)];

        CollectionAssert.Contains(Marks(typeof(FileSystemView)), typeof(FileSystemViewModel));
        CollectionAssert.Contains(Marks(typeof(FileMapEditorControl)), typeof(FileMapConfig));
        CollectionAssert.Contains(Marks(typeof(ExternalAppsEditorControl)), typeof(ExternalAppsConfig));
        CollectionAssert.Contains(Marks(typeof(DefaultActionsEditorControl)), typeof(DefaultActionsConfig));
        CollectionAssert.Contains(Marks(typeof(TemplatedCreateEditorControl)), typeof(TemplatedCreateConfig));
    }

    [TestMethod]
    public void TheView_CarriesTheIdsItsJourneysName() => HeadlessShell.Run(() =>
    {
        var window = Show(new FileSystemView(Browse(_scratch)));
        var ids = ((Control)window.Content!).GetSelfAndVisualDescendants().OfType<Control>()
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

        CollectionAssert.IsSubsetOf(new[] { "DirectoryTree", "FileListView", "DriveListView", "FileOps_Panel" }, ids.ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("winfs-config-editors")]
    public void TheOptionsEditors_CarryTheIdsTheirJourneysName() => HeadlessShell.Run(() =>
    {
        (Control View, string[] Ids)[] editors =
        [
            (new FileMapEditorControl(new FileMapConfig()), ["FileMap_Tree"]),
            (new ExternalAppsEditorControl(new ExternalAppsConfig()), ["ExternalApps_UseRegistry", "ExternalApps_List", "ExternalApps_Add", "ExternalApps_Remove"]),
            (new DefaultActionsEditorControl(new DefaultActionsConfig()), ["DefaultActions_Add"]),
            (new TemplatedCreateEditorControl(new TemplatedCreateConfig()), ["TemplatedCreate_List", "TemplatedCreate_Add", "TemplatedCreate_Remove"]),
        ];

        foreach (var (view, expected) in editors)
        {
            var window = Show(view);
            var ids = view.GetSelfAndVisualDescendants().OfType<Control>().Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();
            CollectionAssert.IsSubsetOf(expected, ids.ToArray(), view.GetType().Name);
            window.Close();
        }
    });

    [TestMethod]
    [CoversNode("winfs-config-editors")]
    public void TheExperienceTree_ShowsWhatItsModelSelects_AndTellsItWhatIsPicked() => HeadlessShell.Run(() =>
    {
        var view   = new FileMapEditorControl(new FileMapConfig());
        var window = Show(view);
        var tree   = Named<NexaTree>(view, "FileMap_Tree");
        var model  = (FileMapEditorViewModel)tree.DataContext!;

        // Levels added once the tree is up are drawn, open, under their parent.
        var text = new ExperienceNode("text", "/journey-text");
        var json = new ExperienceNode("json", "/journey-text/json");
        text.Children.Add(json);
        model.Roots[0].Children.Add(text);
        Settle(window);
        Assert.IsNotNull(tree.ItemOf(json));

        model.SelectedNode = json;
        Settle(window);
        Assert.AreSame(tree.ItemOf(json)!.Row, tree.SelectedItem);

        tree.SelectedItem = tree.ItemOf(text)!.Row;
        Assert.AreSame(text, model.SelectedNode);
        Assert.AreEqual("/journey-text", model.ExperienceId, "its rules are the ones shown");
        window.Close();
    });

    // ── The two lists ─────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("winfs-thispc")]
    public void ThisPc_ListsItsPlacesInTheDriveList_AndAFolderInTheFileList() => HeadlessShell.Run(() =>
    {
        var vm = Browse(null);
        var window = Show(new FileSystemView(vm));
        var view = (Control)window.Content!;
        var drives = Named<NexaGrid>(view, "DriveListView");
        var files  = Named<NexaGrid>(view, "FileListView");

        Assert.IsTrue(drives.IsVisible, "This PC shows its places");
        Assert.IsFalse(files.IsVisible);
        Assert.IsNull(files.ItemsSource, "the list nobody sees is not given the rows");

        File.WriteAllText(Path.Combine(_scratch, "one.txt"), "x");
        _ = vm.BrowseToAsync(_scratch);
        Until(window, () => files.IsVisible && !vm.Model.Listing.IsLoadingEntries && vm.Model.Listing.Entries.Count == 1, "the folder to open");

        Assert.IsFalse(drives.IsVisible);
        Assert.IsNull(drives.ItemsSource, "the drive list lets go of the rows once the folder's list has them");
        Assert.AreEqual("one.txt", ((FilePaneItem)RowsOnScreen(files).Single().DataContext!).Name);
        window.Close();
    });

    /// <summary>This PC, then a folder with a folder in the tree under it, then the page put away: nothing bound looks through what is
    /// not there — the slots the browser puts in the pane speak to the browser, a row with no mark and a tree folder with no place facts
    /// bind nothing of them. A journey fails on each binding error.</summary>
    [TestMethod]
    [CoversNode("winfs-thispc")]
    [CoversNode("winfs-tree")]
    public void ThisPc_AFolder_AndPuttingThePageAway_BindNothingThatIsNotThere() => HeadlessShell.Run(() =>
    {
        Directory.CreateDirectory(Path.Combine(_scratch, "inner"));
        File.WriteAllText(Path.Combine(_scratch, "one.txt"), "x");
        var logDir = TestTemp.CreateSubdirectory("filesystem-bindings-").FullName;

        using (var logs = new LoggerFactory([new BindingErrorLogProvider(() => logDir)]))
        using (BindingErrorSink.Attach(logs))
        {
            var vm = Browse(null);
            var window = Show(new FileSystemView(vm));
            Until(window, () => !vm.Model.Listing.IsLoadingEntries && vm.Model.Listing.Entries.Count > 0, "This PC's places");

            _ = vm.BrowseToAsync(_scratch);
            Until(window, () => !vm.Model.Listing.IsLoadingEntries && vm.Model.Listing.Entries.Count == 2
                                && vm.Model.Navigation.SelectedTreeNode is { Children.Count: > 0 }, "the folder, its folder in the tree");
            window.Close();
            Settle(window);
        }

        CollectionAssert.AreEqual(Array.Empty<string>(), AppLaunchRecipe.ReadBindingErrors(logDir).ToArray(),
            "a journey fails on each of these");
    });

    [TestMethod]
    [CoversNode("winfs-footer-filter")]
    public void TheFootersCounts_FilterTheList_AndClickedAgain_ShowItAll() => HeadlessShell.Run(() =>
    {
        Directory.CreateDirectory(Path.Combine(_scratch, "folder"));
        File.WriteAllText(Path.Combine(_scratch, "file.txt"), "x");
        var vm = Browse(_scratch);
        var window = Show(new FileSystemView(vm));
        var files = Named<NexaGrid>((Control)window.Content!, "FileListView");
        Until(window, () => !vm.Model.Listing.IsLoadingEntries && RowsOnScreen(files).Count == 2, "the folder to list");

        vm.Model.Pane.ToggleFolderFilterCommand.Execute(null);
        Settle(window);
        Assert.IsTrue(vm.Model.Pane.ShowsFoldersOnly);
        Assert.AreEqual("folder", ((FilePaneItem)RowsOnScreen(files).Single().DataContext!).Name);

        vm.Model.Pane.ToggleFolderFilterCommand.Execute(null);
        Settle(window);
        Assert.AreEqual(2, RowsOnScreen(files).Count);
        window.Close();
    });

    [TestMethod]
    [CoversNode("winfs-smart")]
    public void TheStripsSwitches_AreRuledOff_LevelWithTheListsHeaders() => HeadlessShell.Run(() =>
    {
        File.WriteAllText(Path.Combine(_scratch, "file.txt"), "x");
        var vm = Browse(_scratch);
        var window = Show(new FileSystemView(vm));
        var files = Named<NexaGrid>((Control)window.Content!, "FileListView");
        Until(window, () => !vm.Model.Listing.IsLoadingEntries && RowsOnScreen(files).Count == 1, "the folder to list");

        var smart = Named<ToggleButton>((Control)window.Content!, "FileSystem_SmartToggle");
        var rule  = smart.GetVisualAncestors().OfType<Border>().First(border => border.BorderThickness.Bottom > 0);
        var ruleFoot  = rule.TranslatePoint(new Point(0, rule.Bounds.Height), window)!.Value.Y;
        var rows      = files.GetVisualDescendants().OfType<ScrollViewer>().First(scroller => scroller.Name == "PART_Scroller");
        var headsFoot = rows.TranslatePoint(default, window)!.Value.Y;
        Assert.AreEqual(headsFoot, ruleFoot, 0.5, "the strip's rule runs on from the line under the list's headers, where its rows begin");
        window.Close();
    });

    [TestMethod]
    [CoversNode("winfs-cloud-status")]
    public void AnOrdinaryFolder_ShowsNeitherTheCloudStatusNorThePosixColumns() => HeadlessShell.Run(() =>
    {
        var vm = Browse(_scratch);
        var window = Show(new FileSystemView(vm));
        var files = Named<NexaGrid>((Control)window.Content!, "FileListView");
        Until(window, () => vm.Model.Location.Folder is not null, "the folder to open");

        Assert.AreEqual(0, vm.Model.Location.Folder!.Fields.Count, "no cloud status outside a synced folder");
        Assert.IsFalse(vm.Model.Location.Folder.ShowsPosix);
        // Out of the grid, not hidden in it: a grid makes a cell for every column it holds.
        Assert.IsFalse(files.Columns.Any(c => Equals(c.Tag, WindowsFileSystemProvider.CloudField) || Equals(c.Tag, "PosixColumn")));
        window.Close();
    });

    [TestMethod]
    [CoversNode("winfs-cloud-status")]
    public void AFolderThatShowsTheStatusAndPosixColumns_HasThemInTheirPlaces_AndLeavingIt_TakesThemOut() => HeadlessShell.Run(() =>
    {
        var vm = Browse(_scratch);
        var window = Show(new FileSystemView(vm));
        var files = Named<NexaGrid>((Control)window.Content!, "FileListView");
        // Read through first: the read itself says which columns the folder carries.
        Until(window, () => vm.Model.Location.Folder is not null && !vm.Model.Listing.IsLoadingEntries, "the folder to be read");
        var plain = files.Columns.ToList();
        var ordinary = vm.Model.Location.Folder!;

        // The folder as its provider describes one in a synced folder on a place that reports permissions.
        vm.Model.Location.Folder = ordinary with
        {
            ShowsPosix = true,
            Fields     = [new FilePaneField(WindowsFileSystemProvider.CloudField, "Status", 56)],
        };
        Settle(window);
        var tags = files.Columns.Select(c => c.Tag as string).ToList();
        Assert.AreEqual(WindowsFileSystemProvider.CloudField, tags[0], "the cloud status leads");
        CollectionAssert.AreEqual(plain, files.Columns.Skip(1).Take(plain.Count).ToList(), "the plain columns keep their order");
        CollectionAssert.AreEqual(new[] { "PosixColumn", "PosixColumn", "PosixColumn" }, tags.Skip(1 + plain.Count).ToArray(), "permissions, owner and group close the row");

        vm.Model.Location.Folder = ordinary;
        Settle(window);
        CollectionAssert.AreEqual(plain, files.Columns.ToList());
        window.Close();
    });

    // ── Menus ─────────────────────────────────────────────────────────────────

    /// <summary>A right-click on a row selects it and, on release, opens the actions for it — as Explorer does.</summary>
    [TestMethod]
    [CoversNode("winfs-context-menu")]
    public void RightClickingARow_SelectsIt_AndOpensItsActionsOnRelease() => HeadlessShell.Run(() =>
    {
        File.WriteAllText(Path.Combine(_scratch, "a.txt"), "x");
        File.WriteAllText(Path.Combine(_scratch, "b.txt"), "x");
        var vm = Browse(_scratch);
        var view = new FileSystemView(vm);
        var window = Show(view);
        var files = Named<NexaGrid>(view, "FileListView");
        Until(window, () => !vm.Model.Listing.IsLoadingEntries && RowsOnScreen(files).Count == 2, "the folder to list");

        var row = RowsOnScreen(files)[1];
        var at = row.TranslatePoint(new Point(40, row.Bounds.Height / 2), window)!.Value;
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Right);
        Settle(window);
        Assert.IsNull(view.OpenMenu, "nothing opens on the press — a right-drag may still begin");
        Assert.AreSame(row.DataContext, files.SelectedItem, "the row pressed is the row acted on");

        MouseButton? released = null;
        files.AddHandler(InputElement.PointerReleasedEvent, (_, e) => released ??= e.InitialPressMouseButton,
                         Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        window.MouseUp(at, MouseButton.Right);
        Settle(window);
        Assert.AreEqual(MouseButton.Right, released, "the release the menu opens on reaches the list");
        Assert.AreSame(row.DataContext, files.SelectedItem, "the release leaves the row selected");
        window.Close();
    });

    /// <summary>A folder's menu in the tree: its actions, and past a rule, opening it in the right pane.</summary>
    [TestMethod]
    [CoversNode("winfs-context-menu")]
    public void TheTreesMenu_OffersToOpenTheFolderInTheRightPane() => HeadlessShell.Run(() =>
    {
        Directory.CreateDirectory(Path.Combine(_scratch, "inner"));
        var vm = Browse(_scratch);
        var view = new FileSystemView(vm);
        var window = Show(view);
        var tree = Named<NexaTree>(view, "DirectoryTree");
        Until(window, () => RowsMade(tree).Any(), "the tree to fill");

        var item = RowsMade(tree).First();
        var at = item.TranslatePoint(new Point(40, 10), window)!.Value;
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        Settle(window);
        if (view.OpenMenu is null)
        {
            // The platform's own context request, as the menu key raises it, where the release did not.
            item.RaiseEvent(new ContextRequestedEventArgs());
            Settle(window);
        }

        Assert.IsNotNull(view.OpenMenu, "the tree's menu opened");
        Assert.IsTrue(view.OpenMenu!.IsOpen);
        CollectionAssert.Contains(view.OpenMenu.Items.OfType<MenuItem>().Select(m => m.Header as string).ToArray(),
                                  Nexaflow.Localization.Str.Get("WindowsFileSystem.Menu.OpenInRightPane"));
        view.OpenMenu.Close();
        window.Close();
    });

    // ── The folder tree ───────────────────────────────────────────────────────

    /// <summary>A folder of <paramref name="count"/> folders in the scratch folder.</summary>
    private string MakeFolders(int count)
    {
        var big = Path.Combine(_scratch, "big");
        for (var i = 0; i < count; i++) Directory.CreateDirectory(Path.Combine(big, $"f{i:D4}"));
        return big;
    }

    /// <summary>The rows the tree has made, on screen or held for reuse.</summary>
    private static List<NexaTreeItem> RowsMade(NexaTree tree) => [.. tree.GetVisualDescendants().OfType<NexaTreeItem>()];

    private static NexaTreeItem? RowOf(NexaTree tree, FilePaneTreeNode node)
        => RowsMade(tree).FirstOrDefault(r => r.IsEffectivelyVisible && ReferenceEquals(r.Node, node));

    /// <summary>Where the node's row is, down from the top of the tree's viewport; null while it has none.</summary>
    private static double? TopOf(NexaTree tree, FilePaneTreeNode node)
    {
        var view = tree.GetVisualDescendants().OfType<ScrollViewer>().First();
        return RowOf(tree, node) is { Header: { Bounds.Height: > 0 } row } ? row.TranslatePoint(default, view)?.Y : null;
    }

    /// <summary>Whether the node's row is wholly inside the tree's viewport.</summary>
    private static bool OnScreen(NexaTree tree, FilePaneTreeNode node)
    {
        var view = tree.GetVisualDescendants().OfType<ScrollViewer>().First();
        return TopOf(tree, node) is { } top && RowOf(tree, node)!.Header is { } row
            && top >= -0.5 && top + row.Bounds.Height <= view.Viewport.Height + 0.5;
    }

    private static bool IsSelectedFolder(NexaTree tree, string path)
        => tree.SelectedNode is FilePaneTreeNode node && string.Equals(node.Path, path, StringComparison.OrdinalIgnoreCase);

    private static FilePaneTreeNode Selected(NexaTree tree) => (FilePaneTreeNode)tree.SelectedNode!;

    private static void Press(Window window, Key key, PhysicalKey physical, int times = 1)
    {
        for (var i = 0; i < times; i++)
        {
            window.KeyPress(key, RawInputModifiers.None, physical, null);
            Settle(window);
        }
    }

    [TestMethod]
    [CoversNode("winfs-tree")]
    public void AFolderOfThousandsOfFolders_CostsTheTreeAScreenfulOfRows_WithTheFolderGoneToOnScreen() => HeadlessShell.Run(() =>
    {
        var big = MakeFolders(3000);
        var target = Path.Combine(big, "f2950");
        Directory.CreateDirectory(Path.Combine(target, "inner"));
        var vm = Browse(_scratch);
        var view = new FileSystemView(vm);
        var window = Show(view);
        var tree = Named<NexaTree>(view, "DirectoryTree");

        _ = vm.BrowseToAsync(target);
        Until(window, () => IsSelectedFolder(tree, target) && OnScreen(tree, Selected(tree)), "the folder gone to, selected and on screen");

        var rows = RowsMade(tree).Count;
        Assert.IsTrue(rows < 60, $"the tree made {rows} rows for a folder of 3,000 folders");

        // An open folder's rows are rows like any other, so shutting and opening one moves nothing on screen.
        var at = TopOf(tree, Selected(tree));
        Selected(tree).IsExpanded = false;
        Settle(window);
        Assert.AreEqual(at, TopOf(tree, Selected(tree)), "shut, the folder stays where it is");
        Selected(tree).IsExpanded = true;
        Until(window, () => RowsMade(tree).Any(r => r.IsEffectivelyVisible && r.Node is FilePaneTreeNode { Name: "inner" }), "its folder back");
        Assert.AreEqual(at, TopOf(tree, Selected(tree)), "opened again, it stays where it is");
        window.Close();
    });

    [TestMethod]
    [CoversNode("winfs-tree")]
    public void TheArrowKeys_WalkTheTree_PastTheRowsOnScreen_AndLeftAndRight_StepOutAndIn() => HeadlessShell.Run(() =>
    {
        var big = MakeFolders(3000);
        var start = Path.Combine(big, "f0100");
        var vm = Browse(_scratch);
        var view = new FileSystemView(vm);
        var window = Show(view);
        var tree = Named<NexaTree>(view, "DirectoryTree");

        _ = vm.BrowseToAsync(start);
        Until(window, () => IsSelectedFolder(tree, start) && OnScreen(tree, Selected(tree)), "the first folder selected");
        RowOf(tree, Selected(tree))!.Focus();
        Settle(window);

        Press(window, Key.Down, PhysicalKey.ArrowDown, 80);
        var walked = Path.Combine(big, "f0180");
        Until(window, () => IsSelectedFolder(tree, walked) && OnScreen(tree, Selected(tree)), "eighty presses of Down to reach the eightieth folder on");
        Until(window, () => string.Equals(vm.CurrentPath, walked, StringComparison.OrdinalIgnoreCase), "the tab to go where the keys went");

        Press(window, Key.Up, PhysicalKey.ArrowUp, 80);
        Until(window, () => IsSelectedFolder(tree, start) && OnScreen(tree, Selected(tree)), "eighty presses of Up to come back");

        Press(window, Key.Left, PhysicalKey.ArrowLeft);
        Until(window, () => IsSelectedFolder(tree, big), "Left to step out to the folder it is in");
        Press(window, Key.Left, PhysicalKey.ArrowLeft);
        Until(window, () => !Selected(tree).IsExpanded && RowsMade(tree).Count(r => r.IsEffectivelyVisible) < 5, "Left again to shut it");
        Press(window, Key.Right, PhysicalKey.ArrowRight);
        Until(window, () => Selected(tree).IsExpanded, "Right to open it");
        Press(window, Key.Right, PhysicalKey.ArrowRight);
        Until(window, () => IsSelectedFolder(tree, Path.Combine(big, "f0000")), "Right again to step into its first folder");
        window.Close();
    });

    // ── The folder tree ───────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("winfs-action-strip")]
    public void OpeningAFolderFromASelectedRow_OffersWhatTheNewFolderOffers() => HeadlessShell.RunAsync(async () =>
    {
        Directory.CreateDirectory(Path.Combine(_scratch, "docs"));
        Directory.CreateDirectory(Path.Combine(_scratch, "spikes", "inner"));
        var vm = Browse(_scratch);
        var view = new FileSystemView(vm);
        var window = Show(view);
        var files = Named<NexaGrid>(view, "FileListView");
        bool OffersNew() => vm.FileActions.Any(t => t.Action is FolderActionAdapter { Inner: NewMenuAction });
        await Pumped(window, () => !vm.Model.Listing.IsLoadingEntries && RowsOnScreen(files).Count == 2 && OffersNew(), "the folder and its New");

        files.SelectedItem = vm.Model.Listing.Entries.First(e => e.Name == "docs");
        await Pumped(window, () => vm.FileActions.Count > 0 && !OffersNew(), "the selected folder's actions");

        // A double-click on another row: its first click selects it, its second opens it.
        var spikes = vm.Model.Listing.Entries.First(e => e.Name == "spikes");
        files.SelectedItem = spikes;
        vm.OpenEntryCommand.Execute(spikes);
        await Pumped(window, () => vm.CurrentPath == spikes.Path && !vm.Model.Listing.IsLoadingEntries && RowsOnScreen(files).Count == 1, "spikes to list");
        await Task.Delay(400);   // past any settle window

        Assert.AreEqual(0, vm.CurrentSelection.Count, $"a folder opens with nothing selected: {string.Join(", ", vm.CurrentSelection.Select(e => e.Path))}; grid holds {files.SelectedItems.Count}");
        Assert.IsTrue(OffersNew(), $"the strip offers what the new folder offers, not the row left behind: {string.Join(", ", vm.FileActions.Select(t => t.DisplayName))}");
        window.Close();
    });

    [TestMethod]
    [CoversNode("winfs-action-strip")]
    public void AFileChosenBeforeARefresh_IsChosenAfterIt_InTheListThePageAndTheStripAlike() => HeadlessShell.RunAsync(async () =>
    {
        File.WriteAllText(Path.Combine(_scratch, "note.txt"), "a note");
        var vm = Browse(_scratch);
        var view = new FileSystemView(vm);
        var window = Show(view);
        var files = Named<NexaGrid>(view, "FileListView");
        // The strip offers the place's New only while nothing is chosen; a chosen file's strip is its own.
        bool StripIsForAFile() => vm.FileActions.Count > 0 && !vm.FileActions.Any(t => t.Action is FolderActionAdapter { Inner: NewMenuAction });
        await Pumped(window, () => !vm.Model.Listing.IsLoadingEntries && RowsOnScreen(files).Count == 1, "the note to list");

        files.SelectedItem = vm.Model.Listing.Entries.Single(e => e.Name == "note.txt");
        await Pumped(window, () => vm.CurrentSelection.Count == 1 && StripIsForAFile(), "the note's actions");

        // What a paste beside it does: a file appears, and the place is read again.
        File.WriteAllText(Path.Combine(_scratch, "Copy of note.txt"), "a note");
        vm.Model.Navigation.Refresh();
        await Pumped(window, () => !vm.Model.Listing.IsLoadingEntries && RowsOnScreen(files).Count == 2, "the copy to list");
        await Task.Delay(400);   // past any settle window
        Settle(window);

        var inGrid = files.SelectedItems.OfType<FilePaneItem>().Select(e => e.Name).ToArray();
        var inPage = vm.CurrentSelection.Select(e => e.Name).ToArray();
        CollectionAssert.AreEqual(inGrid, inPage, $"the list shows [{string.Join(", ", inGrid)}] chosen, the page holds [{string.Join(", ", inPage)}]");
        Assert.AreEqual(inPage.Length == 1, StripIsForAFile(), $"the strip is for what the page holds: {string.Join(", ", vm.FileActions.Select(t => t.DisplayName))}");
        window.Close();
    });

    // ── The reader's place ────────────────────────────────────────────────────

    /// <summary>A folder of <see cref="Photos"/> photos open in the browser, scrolled so <c>photo_0300</c> is on top.</summary>
    private (FileSystemViewModel Vm, Window Window, NexaGrid List, FilePaneItem Looking) ScrolledDown()
    {
        MakePhotos(Photos);
        var listed = Directory.EnumerateFileSystemEntries(_scratch).Count();
        var vm = Browse(_scratch);
        var window = Show(new FileSystemView(vm));
        var list = Named<NexaGrid>((Control)window.Content!, "FileListView");
        Until(window, () => !vm.Model.Listing.IsLoadingEntries && vm.Model.Listing.Entries.Count == listed, "the folder to load");

        // Scrolled to the bottom of the list first, then up to the row, so the row lands on top.
        list.ScrollIntoView(vm.Model.Listing.Entries[^1]);
        Settle(window);
        var looking = vm.Model.Listing.Entries[300];
        list.ScrollIntoView(looking);
        Settle(window);
        Assert.AreSame(looking, Top(list), "scrolled before anything changed");
        return (vm, window, list, looking);
    }

    [TestMethod]
    [CoversNode("winfs-reader-place")]
    public void RowsRemovedAboveTheReader_LeaveTheSameRowOnTop() => HeadlessShell.Run(() =>
    {
        var (vm, window, list, looking) = ScrolledDown();

        vm.Model.Listing.Entries.RemoveAt(0);
        vm.Model.Listing.Entries.RemoveAt(3);
        Settle(window);

        Assert.AreSame(looking, Top(list));
        window.Close();
    });

    [TestMethod]
    [CoversNode("winfs-reader-place")]
    public void RowsInsertedAboveTheReader_LeaveTheSameRowOnTop() => HeadlessShell.Run(() =>
    {
        var (vm, window, list, looking) = ScrolledDown();

        vm.Model.Listing.Entries.Insert(0, new FilePaneItem { Name = "new a", Path = Path.Combine(_scratch, "new a") });
        vm.Model.Listing.Entries.Insert(10, new FilePaneItem { Name = "new b", Path = Path.Combine(_scratch, "new b") });
        vm.Model.Listing.Entries.Move(5, 1000);
        Settle(window);

        Assert.AreSame(looking, Top(list));
        window.Close();
    });

    /// <summary>
    /// The reload a delete, a paste or a refresh ends in, while scrolled down a folder big enough that opening it streams:
    /// the file deleted above the screen is one removal, the reader is left on the file they were on, and the rows on
    /// screen run on from it with none skipped.
    /// </summary>
    [TestMethod]
    [CoversNode("winfs-reload-in-place")]
    public void DeletingAFileWhileScrolledDown_ReloadsInPlace_WithEveryRowWhereItBelongs() => HeadlessShell.Run(() =>
    {
        File.WriteAllText(Path.Combine(_scratch, "album.zip"), "zip");   // sorts above the rows on screen
        var (vm, window, list, looking) = ScrolledDown();

        File.Delete(Path.Combine(_scratch, "album.zip"));
        vm.Refresh();
        Until(window, () => !vm.Model.Listing.IsLoadingEntries && vm.Model.Listing.Entries.Count == Photos,
              "the reload to finish");

        var top = vm.Model.Listing.Entries.IndexOf(looking);
        Assert.AreNotEqual(-1, top, "the file the reader was looking at is still the same row, not one read again in its place");
        var rows = RowsOnScreen(list);
        Assert.AreSame(looking, rows[0].DataContext, "the top row is the file that was on top before the reload");
        for (var i = 1; i < rows.Count; i++)
            Assert.AreSame(vm.Model.Listing.Entries[top + i], rows[i].DataContext, $"row {i} on screen is the next entry, none skipped");
        window.Close();
    });
}
