using System.IO;
using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.ProductManager.Graph.ViewModels;
using Nexaflow.Features.ProductManager.Graph.Views;
using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Features.ProductManager.Views;
using Nexaflow.Services.Initiatives.Graph.Model;
using Nexaflow.Services.Initiatives.Graph.Store;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Trees;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The product pages as the Avalonia shell draws them, on the shell's own application and themes, over a real product folder:
/// the Product page paints its sunburst in the theme's colours and shows the root's tiles or a node's properties, its cards
/// open over it, the restructure tree lists the whole product; the Integrity page lists the broken links and offers the
/// picker its row needs; the graph viewer draws its neighbourhood and a click on a node selects it; and every control a
/// journey names carries its AutomationId.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("product-ui")]
public class ProductViewsTests
{
    private string _root = string.Empty;

    [TestInitialize]
    public void Setup() => _root = TestTemp.CreateSubdirectory("product-views-").FullName;

    [TestCleanup]
    public void Teardown()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>Alpha (faulted, with a tests concern and a broken code link) and Beta (a broken markdown link), over two files.</summary>
    private ProductStore Seed()
    {
        Write("src/Widget.cs", "namespace Demo;\n\npublic class Widget\n{\n    public void Spin() { }\n}\n");
        Write("docs/guide.md", "# Guide\n\n## Usage\n");

        var store = new ProductStore(_root);
        store.Initialize("Views Product");
        store.SaveProduct(new ProductDocument
        {
            Product = "Views Product",
            Concerns = [new ConcernDef { Name = "tests", IsDefault = true }, new ConcernDef { Name = "docs" }],
        });
        store.SaveTree(new Dictionary<string, ProductNode>
        {
            ["alpha"] = new()
            {
                Title = "Alpha", Status = Status.Faulted, Note = "leaks",
                Concerns = [new ConcernLink { Tag = "tests", Status = Status.Should }],
                Snaplinks = [new Snaplink { Type = "code", Doc = "src/Missing.cs", Class = "Missing" }],
            },
            ["beta"] = new()
            {
                Title = "Beta", Status = Status.Done,
                Snaplinks = [new Snaplink { Type = "markdown", Doc = "docs/guide.md", TitlePath = ["No such heading"] }],
            },
        });
        return store;
    }

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>A shell whose background queue runs a task at once, as the page's scan would finish.</summary>
    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.When(s => s.QueueBackgroundTask(Arg.Any<IBackgroundTask>(), Arg.Any<Action<bool>?>(), Arg.Any<CancellationToken>()))
             .Do(call =>
             {
                 var ok = true;
                 try { call.Arg<IBackgroundTask>().RunAsync(CancellationToken.None).GetAwaiter().GetResult(); }
                 catch { ok = false; }
                 call.Arg<Action<bool>?>()?.Invoke(ok);
             });
        return shell;
    }

    private static Window Show(Control view, ThemeOption theme = ThemeOption.Dark)
    {
        new ThemeManager(Application.Current!).Apply(theme);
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
    }

    /// <summary>Runs the dispatcher until <paramref name="done"/> holds — for a page that loads off the UI thread and comes back
    /// to it, which blocking the test's thread on would never let finish.</summary>
    private static void Pump(Window window, Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!done() && DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Settle(window);
        Assert.IsTrue(done(), "the page finished what it was loading");
    }

    private static T Named<T>(Window window, string automationId) where T : Control =>
        ((Control)window.Content!).GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Window window) =>
        ((Control)window.Content!).GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static Color Token(Window window, string key) =>
        window.TryFindResource(key, window.ActualThemeVariant, out var found) && found is ISolidColorBrush b ? b.Color : default;

    [TestMethod]
    public void EachView_DrawsItsModel()
    {
        static Type[] Drawn(Type view) => [.. view.GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType)];

        CollectionAssert.Contains(Drawn(typeof(ProductView)), typeof(ProductViewModel));
        CollectionAssert.Contains(Drawn(typeof(ProductIntegrityView)), typeof(ProductIntegrityViewModel));
        CollectionAssert.Contains(Drawn(typeof(ProductSearchView)), typeof(ProductSearchViewModel));
        CollectionAssert.Contains(Drawn(typeof(ProductViewletView)), typeof(ProductViewletViewModel));
        CollectionAssert.Contains(Drawn(typeof(GraphView)), typeof(GraphViewModel));
    }

    [TestMethod]
    [CoversNode("product-sunburst")]
    public void TheProductPage_PaintsItsSunburstInTheTheme_AndShowsTheRootOrTheNode() => HeadlessShell.Run(() =>
    {
        var store = Seed();
        var page = new ProductViewModel(store, new ProductGit(_root), _root, Shell());
        var view = new ProductView(page);
        var window = Show(view);

        CollectionAssert.IsSubsetOf(
            new[] { "Product_VersionMenu", "Product_Sunburst", "Product_RootWidget", "Product_AttentionRow" },
            Ids(window).ToArray());
        Assert.IsFalse(Ids(window).Contains("Product_StatusCycle"), "the root shows its tiles, not a node's properties");

        var sunburst = Named<SunburstControl>(window, "Product_Sunburst");
        Assert.AreEqual(2, sunburst.Root!.Children.Count, "the first ring is the two top-level nodes");
        var alpha = sunburst.Root.Children.Single(c => c.Id == "alpha");
        Assert.AreEqual(Token(window, "Status.Faulted"), ((ISolidColorBrush)alpha.StatusFill!).Color, "a status marker in its theme colour");
        Assert.AreEqual(Token(window, "Surface2Brush"), ((ISolidColorBrush)sunburst.Root.Fill).Color, "the centre is neutral");

        page.NavigateTo("alpha");
        Settle(window);
        CollectionAssert.IsSubsetOf(
            new[] { "Product_StatusCycle", "Product_ConcernCycle", "Product_ConcernRemove", "Product_ConcernAttach",
                    "Product_NodeAttach", "Product_AddConcern" },
            Ids(window).ToArray());
        Assert.IsFalse(Ids(window).Contains("Product_RootWidget"));

        // The status pill follows the theme's own token for the node's status.
        var pill = Named<Button>(window, "Product_StatusCycle");
        Assert.AreEqual(Token(window, "Status.Faulted"), ((ISolidColorBrush)pill.Background!).Color);

        // A light theme repaints the sunburst from that theme's tokens.
        new ThemeManager(Application.Current!).Apply(ThemeOption.Light);
        Settle(window);
        Assert.AreEqual(Token(window, "Surface2Brush"), ((ISolidColorBrush)sunburst.Root!.Fill).Color);

        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("product-settings")]
    [CoversNode("product-restructure")]
    [CoversNode("product-snaplink-picker")]
    public void TheCards_OpenOverThePage_AndRestructureListsTheWholeProduct() => HeadlessShell.Run(() =>
    {
        var store = Seed();
        var page = new ProductViewModel(store, new ProductGit(_root), _root, Shell());
        var view = new ProductView(page);
        var window = Show(view);

        page.ShowSettingsCommand.Execute(null);
        Settle(window);
        CollectionAssert.IsSubsetOf(
            new[] { "Product_SettingsSave", "Product_SettingsCancel", "Product_SettingsNewConcern", "Product_SettingsConcernAdd",
                    "Product_SettingsConcernRemove" },
            Ids(window).ToArray());
        page.CancelSettingsCommand.Execute(null);

        page.ShowTakeSnapshotCommand.Execute(null);
        Settle(window);
        CollectionAssert.IsSubsetOf(new[] { "Product_SnapshotTake", "Product_SnapshotCancel" }, Ids(window).ToArray());
        page.CancelTakeSnapshotCommand.Execute(null);

        page.ShowRestructureCommand.Execute(null);
        Settle(window);
        CollectionAssert.IsSubsetOf(new[] { "Product_RestructureDone", "Product_RestructureCloseX" }, Ids(window).ToArray());
        var tree = ((Control)window.Content!).GetVisualDescendants().OfType<NexaTree>().First(t => t.Name == "RestructureTree");
        Assert.AreEqual(3, tree.Rows!.Rows.Count, "the product, then its two nodes, open");

        // Dropping Beta on Alpha moves it under Alpha — what the drag ends in.
        Assert.IsTrue(page.ReparentNode("beta", "alpha"));
        Settle(window);
        Assert.AreEqual("alpha", new ProductStore(_root).Load().Nodes["beta"].Parent);
        Assert.AreEqual(1, page.SunburstRoot!.Children.Count, "the sunburst follows");
        page.CloseRestructureCommand.Execute(null);

        page.NavigateTo("alpha");
        Settle(window);
        page.EditNodeSnaplinksCommand.Execute(null);
        Settle(window);
        CollectionAssert.IsSubsetOf(
            new[] { "Product_SnaplinksClose", "Product_SnaplinksCloseX", "Product_SnaplinkOpen", "Product_SnaplinkRemove",
                    "Product_SnaplinkAddPicked" },
            Ids(window).ToArray());
        var files = ((Control)window.Content!).GetVisualDescendants().OfType<NexaTree>().First(t => t.Name == "PickerTree");
        Assert.IsTrue(files.Rows!.Rows.Any(r => r.Node is FileNode { Name: "docs" }), "the picker lists the product's folders");

        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("product-integrity")]
    public void TheIntegrityPage_ListsTheBrokenLinks_AndOffersWhatEachRowNeeds() => HeadlessShell.Run(() =>
    {
        var store = Seed();
        var page = new ProductIntegrityViewModel(store, _root, Shell());
        var view = new ProductIntegrityView(page);
        var window = Show(view);

        Assert.AreEqual(2, page.IssueCount, "the scan ran: one broken code link, one broken heading");
        CollectionAssert.IsSubsetOf(
            new[] { "Integrity_Revalidate", "Integrity_Filter", "Integrity_IssueList", "Integrity_ApplyFix", "Integrity_OpenTarget",
                    "Integrity_OpenNode", "Integrity_RemoveLink" },
            Ids(window).ToArray());
        Assert.AreEqual(2, Named<ListBox>(window, "Integrity_IssueList").ItemCount);

        page.SelectedIssue = page.Issues.OfType<IntegrityIssueItem>().Single(i => i.IsMarkdown);
        Settle(window);
        Assert.IsTrue(Ids(window).Contains("Integrity_MdDrop"), "a markdown link offers its file's headings");
        Assert.IsFalse(Ids(window).Contains("Integrity_CodeDrop"));
        Assert.IsTrue(Named<Button>(window, "Integrity_MdDrop").IsEffectivelyEnabled, "guide.md has headings to offer");

        page.SelectedIssue = page.Issues.OfType<IntegrityIssueItem>().Single(i => i.IsCode);
        Settle(window);
        Assert.IsTrue(Ids(window).Contains("Integrity_CodeDrop"));
        Assert.IsTrue(Ids(window).Contains("Integrity_FileDrop"));

        page.Filter = "Beta";
        Settle(window);
        Assert.AreEqual(1, Named<ListBox>(window, "Integrity_IssueList").ItemCount, "the filter narrows the list");

        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("product-search-page")]
    public void TheSearchPage_SaysWhenThereIsNoGraph() => HeadlessShell.Run(() =>
    {
        Seed();
        var page = new ProductSearchViewModel(_root, "Widget", Shell());
        var window = Show(new ProductSearchView(page));
        Pump(window, () => page.IsLoaded);   // the page runs the query it was opened with

        CollectionAssert.IsSubsetOf(
            new[] { "ProductSearchView", "ProductSearch_Query", "ProductSearch_Run", "ProductSearch_Status", "ProductSearch_Results" },
            Ids(window).ToArray());
        StringAssert.Contains(page.StatusText, "No knowledge graph");
        window.Close();
    });

    [TestMethod]
    [CoversNode("product-graph")]
    [CoversNode("graph-canvas")]
    [CoversNode("graph-segments")]
    public void TheGraphViewer_DrawsTheNeighbourhood_AndAClickSelectsANode() => HeadlessShell.Run(() =>
    {
        var graph = new KnowledgeGraph
        {
            Nodes =
            [
                new GraphNode { Id = "product:root", Type = NodeType.Product, Label = "Root", Community = 0 },
                new GraphNode { Id = "file:a.cs", Type = NodeType.File, Label = "a.cs", FilePath = "a.cs", Community = 0 },
                new GraphNode { Id = "file:b.cs", Type = NodeType.File, Label = "b.cs", FilePath = "b.cs", Community = 1 },
            ],
            Edges =
            [
                new GraphEdge { Source = "product:root", Target = "file:a.cs", Relationship = EdgeRelationship.References },
                new GraphEdge { Source = "product:root", Target = "file:b.cs", Relationship = EdgeRelationship.References },
            ],
        };
        var path = Path.Combine(_root, ".product", "graph.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        GraphArchive.Write(path, new GraphSnapshot { Graph = graph });

        var page = new GraphViewModel(path, shell: Shell());
        var view = new GraphView(page);
        var window = Show(view);
        Pump(window, () => page.IsLoaded && page.Nodes.Count == 3);   // the view loads the graph once it is shown

        CollectionAssert.IsSubsetOf(
            new[] { "GraphView", "Graph_ResetView", "Graph_Back", "Graph_ResetFocus", "Graph_Depth", "Graph_MinConfidence",
                    "Graph_SegmentsToggle", "Graph_ShowAllSegments" },
            Ids(window).ToArray());
        Assert.AreEqual(3, page.Nodes.Count);
        Assert.AreEqual(2, page.Communities.Count, "the rail lists both communities");

        var canvas = ((Control)window.Content!).GetVisualDescendants().OfType<GraphCanvas>().Single();
        Assert.AreSame(page, canvas.Scene);
        var b = page.Nodes.Single(n => n.Id == "file:b.cs");
        b.X = b.Tx; b.Y = b.Ty;
        Assert.AreSame(b, canvas.NodeAt(new Point(b.CenterX, b.CenterY)), "the canvas finds the node under a point");

        // A click on it, at the view the surface shows: pressed and released on the spot.
        var surface = ((Control)window.Content!).GetVisualDescendants().OfType<PanZoomSurface>().Single();
        var at = canvas.TranslatePoint(new Point(b.CenterX, b.CenterY), window)!.Value;
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Settle(window);
        Assert.AreEqual("file:b.cs", page.SelectedNode?.Id, "a click selects the node, and the neighbourhood re-centres on it");
        Assert.IsTrue(Ids(window).Contains("Graph_OpenInCode"), "a node with a file behind it offers to open it");
        Assert.IsTrue(surface.View.Scale > 0);

        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("product-viewlet")]
    public void TheViewlet_SaysHowFarAlongTheProductIs() => HeadlessShell.Run(() =>
    {
        Seed();
        var model = new ProductViewletViewModel(Shell(), _root);
        var window = Show(new ProductViewletView(model));

        Assert.IsTrue(Ids(window).Contains("Product_ViewletOpen"));
        StringAssert.Contains(model.Summary, "2 nodes");
        window.Close();
    });
}
