using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Executable.Controls;
using Nexaflow.Features.Executable.Models;
using Nexaflow.Features.Executable.Services;
using Nexaflow.Features.Executable.ViewModels;
using Nexaflow.Features.Executable.Views;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Trees;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The PE inspector as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names
/// carries its AutomationId in the section that shows it, the banner shows the binary's own icon, the exports and the strings are
/// tables that sort by what their columns mean, a right-click opens the menu about what was under the pointer, the entropy strip
/// opens a sample's bytes from the keyboard as well as the mouse, the dependency detail pane keeps the width it was dragged to, and
/// closing the page lets go of the binary.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("ui-2")]
public class ExecutableViewTests
{
    /// <summary>A shell that runs the page's background work as it is queued and hands its results to the UI thread.</summary>
    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => Dispatcher.UIThread.InvokeAsync(call.Arg<Action>()).GetTask());
        shell.When(s => s.QueueBackgroundTask(Arg.Any<IBackgroundTask>(), Arg.Any<Action<bool>>(), Arg.Any<CancellationToken>()))
             .Do(call =>
             {
                 var task = call.Arg<IBackgroundTask>();
                 var ct   = call.Arg<CancellationToken>();
                 ThreadPool.QueueUserWorkItem(_ => task.RunAsync(ct));
             });
        // A search asks from the UI thread, which these tests are on.
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>()).Returns(call => call.Arg<Func<Task<SearchOutcome>>>()());
        shell.HandleObject(Arg.Any<object>()).Returns(true);
        return shell;
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1400, Height = 900, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Waits on real reads of the binary, off the UI thread, by the clock — turning the dispatcher between looks.</summary>
    private static async Task Until(Window window, Func<bool> done, string because, int tries = 300)
    {
        for (var waited = 0; waited < tries && !done(); waited++)
        {
            await Task.Delay(30);
            Settle(window);
        }
        Assert.IsTrue(done(), because);
    }

    /// <summary>The page over <paramref name="binary"/>, shown, its parse landed.</summary>
    private static async Task<(ExecutableViewModel Page, ExecutableView View, Window Window, IShellServices Shell)> OpenAsync(string binary)
    {
        if (!File.Exists(binary)) Assert.Inconclusive($"{binary} is not on this machine.");

        var shell = Shell();
        var page  = new ExecutableViewModel(binary, shell, VirtualFileSystem.Instance);
        var view  = new ExecutableView(page);
        var window = Show(view);
        await Until(window, () => page.Loaded.IsCompleted && !page.IsLoading, "the binary is parsed");
        Settle(window);
        return (page, view, window, shell);
    }

    private static async Task ShowSection(Window window, ExecutableViewModel page, string section)
    {
        page.SelectedSection = section;
        Settle(window);
        await Task.Yield();
        Settle(window);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static void AssertDrawn(Control view, string where, params string[] ids)
    {
        var drawn = Ids(view);
        foreach (var id in ids) Assert.IsTrue(drawn.Contains(id), $"{where}: {id} is drawn");
    }

    private static void Press(ToggleButton toggle) => ((IToggleProvider)ControlAutomationPeer.CreatePeerForElement(toggle)).Toggle();

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(ExecutableView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(ExecutableViewModel));

    [TestMethod]
    public void Opening_DrawsTheBannerWithTheBinarysIcon_AndEveryOverviewIdTheJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(PeFixtures.Notepad);

        AssertDrawn(view, "the overview", "ExecutableView", "Executable_SectionTree", "Executable_Tab_Overview", "Executable_Tab_ImportsExports",
                    "Executable_Tab_Dependencies", "Executable_Tab_Resources", "Executable_Tab_Manifest", "Executable_Tab_Strings",
                    "Executable_Tab_Analysis");
        Assert.IsFalse(Ids(view).Contains("Executable_Tab_Dotnet"), "a native binary is offered no .NET section");
        Assert.IsTrue(page.Summary.Contains("PE32"), "the banner says what the binary is");

        var icon = view.GetVisualDescendants().OfType<Image>().First();
        Assert.IsInstanceOfType<Bitmap>(icon.Source, "the binary's own icon is decoded for the banner");
        Assert.IsTrue(((Bitmap)icon.Source!).PixelSize.Width >= 32, "from the largest size it carries, not its smallest");

        var sections = Named<NexaTree>(view, "Executable_SectionTree");
        var first = sections.GetVisualDescendants().OfType<NexaTreeItem>().First();
        Assert.AreEqual(page.SectionNodes[0].Label, AutomationProperties.GetName(first), "a tree row is named by its node for UI Automation");
        window.Close();
    });

    [TestMethod]
    public void EverySection_DrawsTheIdsTheJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(PeFixtures.ManagedAssembly);
        Assert.IsTrue(page.IsManaged, "the sample is a managed assembly");

        await ShowSection(window, page, "ImportsExports");
        AssertDrawn(view, "imports / exports", "Executable_ImportTree", "Executable_ExportList");

        await ShowSection(window, page, "Dependencies");
        await Until(window, () => page.DependencyNodes.Count > 0 && !page.DependenciesLoading, "the dependency walk lands");
        AssertDrawn(view, "dependencies", "Executable_DependencyViewport", "Executable_DependencyTreeToggle", "Executable_CollapseDependencies");
        Press(Named<ToggleButton>(view, "Executable_DependencyTreeToggle"));
        Settle(window);
        AssertDrawn(view, "dependencies as a tree", "Executable_DependencyTree");

        await ShowSection(window, page, "Resources");
        AssertDrawn(view, "resources", "Executable_ResourceTree", "Executable_ExtractAllResources");

        await ShowSection(window, page, "Manifest");
        AssertDrawn(view, "manifest", "Executable_RawManifest");
        Press(Named<ToggleButton>(view, "Executable_RawManifest"));
        Settle(window);
        AssertDrawn(view, "the raw manifest", "Executable_ManifestXml");

        await ShowSection(window, page, "Dotnet");
        AssertDrawn(view, ".NET", "Executable_Tab_Dotnet", "Executable_DotnetCards");

        await ShowSection(window, page, "Strings");
        await Until(window, () => page.StringRows.Count > 0 && !page.StringsLoading, "the string sweep lands");
        AssertDrawn(view, "strings", "Executable_StringList", "Executable_StringLength", "Executable_RescanStrings");

        await ShowSection(window, page, "Analysis");
        AssertDrawn(view, "analysis", "Executable_EntropyHeatmap", "Executable_ScanButton", "Executable_AnalysisCards");
        window.Close();
    });

    [TestMethod]
    public void TheExports_AreATable_ThatSortsByOrdinalAsANumber() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(PeFixtures.Kernel32);
        await ShowSection(window, page, "ImportsExports");

        var grid = Named<NexaGrid>(view, "Executable_ExportList");
        Assert.AreEqual(page.ExportRows.Count, grid.RowCount, "a row for every export shown");

        var ordinal = grid.Columns.Single(c => c.SortKey == nameof(InspectorRow.Position));
        grid.Sort(ordinal);
        Settle(window);

        var ordinals = Enumerable.Range(0, Math.Min(grid.RowCount, 200)).Select(i => ((InspectorRow)grid.ItemAt(i)!).Position!.Value).ToList();
        CollectionAssert.AreEqual(ordinals.OrderBy(o => o).ToList(), ordinals, "ordinal 10 follows ordinal 9, as numbers do, not as text does");
        window.Close();
    });

    [TestMethod]
    public void AStringsSearch_NarrowsTheTable_AndClearingItShowsEveryRunAgain() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(PeFixtures.Notepad);
        await ShowSection(window, page, "Strings");
        await Until(window, () => page.StringRows.Count > 0 && !page.StringsLoading, "the string sweep lands");

        var grid = Named<NexaGrid>(view, "Executable_StringList");
        int every = grid.RowCount;
        var wanted = page.StringRows.First(r => r.Label.Length >= 6 && r.Label.All(char.IsLetterOrDigit)).Label;

        var request = Nexaflow.Search.SearchSyntax.Parse(wanted);
        var outcome = await page.SearchAsync(request, display: true, CancellationToken.None);
        Settle(window);

        Assert.IsTrue(outcome.MatchCount > 0, "the run searched for is found");
        Assert.IsTrue(grid.RowCount < every && grid.RowCount == outcome.MatchCount, "the table narrows to the matches");
        Assert.IsTrue(page.IsSearchActive);

        page.ClearSearchCommand.Execute(null);
        Settle(window);
        Assert.AreEqual(every, grid.RowCount, "dropping the search shows every run again");
        window.Close();
    });

    [TestMethod]
    public void ARightClickOnATreeNode_OpensItsTreesMenu_AboutThatNode() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(PeFixtures.Notepad);
        await ShowSection(window, page, "ImportsExports");

        var tree = Named<NexaTree>(view, "Executable_ImportTree");
        var item = tree.GetVisualDescendants().OfType<NexaTreeItem>().First();
        var node = (InspectorNode)item.Node!;

        item.RaiseEvent(new ContextRequestedEventArgs());
        Settle(window);

        var menu = (ContextMenu)view.Resources["ImportMenu"]!;
        Assert.IsTrue(menu.IsOpen, "the import tree's own menu opens");
        Assert.AreSame(node, menu.Tag, "about the node right-clicked");
        Assert.AreSame(node, tree.SelectedNode, "which is picked out, so what the menu acts on is what is marked");
        menu.Close();
        window.Close();
    });

    [TestMethod]
    public void TheEntropyStrip_OpensASamplesBytes_FromTheKeyboard() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, shell) = await OpenAsync(PeFixtures.Notepad);
        await ShowSection(window, page, "Analysis");

        var strip = Named<EntropyHeatmap>(view, "Executable_EntropyHeatmap");
        Assert.IsTrue(strip.Buckets is { Count: > 2 }, "the strip has its samples");
        strip.Focus();
        foreach (var key in new[] { Key.Home, Key.Right, Key.Right, Key.Enter })
            strip.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        Settle(window);

        shell.Received(1).HandleObject(Arg.Is<FileByteRange>(r => r.Offset == 2 * page.Image!.Entropy.BucketBytes));
        Assert.IsNotNull(ToolTip.GetTip(strip), "the sample the keyboard is on is named");
        window.Close();
    });

    [TestMethod]
    public void TheDependencyDetailPane_OpensOnAPick_AndOpensAgainAtTheWidthItWasDraggedTo() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(PeFixtures.Notepad);
        await ShowSection(window, page, "Dependencies");
        await Until(window, () => page.DependencyNodes.Count > 0 && !page.DependenciesLoading, "the dependency walk lands");

        var panes = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "DependencyPanes");
        var detail = panes.ColumnDefinitions[2];
        Assert.AreEqual(0, detail.Width.Value, "nothing picked: the pane takes no room");

        var root = (DependencyNode)page.DependencyNodes[0].Payload!;
        page.SelectDependency(root.Name);
        Settle(window);
        AssertDrawn(view, "the root picked", "Executable_DependencyDetail", "Executable_DependencyDetailName", "Executable_LocateDependency",
                    "Executable_DependencyDetailImportsLink", "Executable_DependencyDetailFunctions", "Executable_DependencyDetailSplitter");
        Assert.IsFalse(Ids(view).Contains("Executable_DependencyDetailInspect"), "the file already open is not offered for inspecting again");

        detail.Width = new GridLength(420);
        Settle(window);
        page.SelectDependency(null);
        Settle(window);
        Assert.AreEqual(0, detail.Width.Value, "unpicked: the pane closes");

        var child = (DependencyNode)page.DependencyNodes[0].Children.First(c => c.Payload is DependencyNode { Path: not null }).Payload!;
        page.SelectDependency(child.Name);
        Settle(window);
        Assert.AreEqual(420, detail.Width.Value, "picked again: at the width it was dragged to");
        AssertDrawn(view, "a module picked", "Executable_DependencyDetailInspect");
        window.Close();
    });

    [TestMethod]
    public void ClosingThePage_LetsGoOfTheBinary() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(PeFixtures.Notepad);
        window.Close();

        view.Dispose();
        Assert.IsNull(page.Image, "the view lets go of the view-model, and it of the parse");
    });
}
