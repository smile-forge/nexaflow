using System.Reflection;
using System.Text;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Tabular.Templates;
using Nexaflow.Features.Tabular.ViewModels;
using Nexaflow.Features.Tabular.Views;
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
/// The table page as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names carries its
/// AutomationId; the grid lists a place for every row, headed by a "#" column and a header per column; a header's funnel picks its column
/// out, and the filter it opens narrows the rows to those it lets through; a header click orders a small file, up, down and back; a large
/// file is read a window at a time wherever the view goes; and closing the page lets go of the file.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("tabular-grid")]
public class TabularViewTests
{
    private const string Parts = """
        id,name,price,in_stock
        1,Widget,9.99,true
        2,Gadget,19.50,false
        3,Gizmo,4.00,yes
        4,Sprocket,12.34,no
        5,Cog,7.77,true
        6,Lever,3.50,false
        7,Pulley,8.10,true
        8,Spring,1.25,no

        """;

    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("tabularview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Sample(string content = Parts, string name = "parts.csv")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        // As the shell's own does: the work is handed to the UI thread, wherever it was asked from — the row count asks from its own.
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => Dispatcher.UIThread.InvokeAsync(call.Arg<Action>()).GetTask());
        shell.RunOnUiAsync(Arg.Any<Func<Task<bool>>>()).Returns(call => Dispatcher.UIThread.InvokeAsync(call.Arg<Func<Task<bool>>>()));
        return shell;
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
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Waits — by the clock, since the reads are real file IO off the UI thread — until <paramref name="done"/> holds.</summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var waited = 0; waited < 200 && !done(); waited++)
        {
            await Task.Delay(25);
            Settle(window);
        }
        Assert.IsTrue(done(), because);
    }

    /// <summary>The page over <paramref name="path"/>, shown and read.</summary>
    private static async Task<(TabularViewModel Page, TabularView View, Window Window, NexaGrid Grid)> OpenAsync(string path)
    {
        var page   = new TabularViewModel(path, Shell(), VirtualFileSystem.Instance, Substitute.For<IAIService>(), new TabularTemplatesConfig());
        var view   = new TabularView(page);
        var window = Show(view);
        await page.Ready;
        Settle(window);
        await Until(window, () => page.Window.Count > 0, "the first window is read");
        return (page, view, window, Named<NexaGrid>(view, "Tabular_Grid"));
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static TabularGridColumn Column(NexaGrid grid, string header) =>
        grid.Columns.OfType<TabularGridColumn>().Single(c => c.Model.Header == header);

    private static string? Cell(NexaGrid grid, int place, string header) => Column(grid, header).TextOf(grid.ItemAt(place));

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(TabularView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(TabularViewModel));

    [TestMethod]
    public void ShowingThePage_DrawsEveryControlItsJourneyNames_AndAPlaceForEveryRow() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, grid) = await OpenAsync(Sample());

        var ids = Ids(view);
        foreach (var id in new[] { "TabularView", "Tabular_ShapeLabel", "Tabular_TemplateThis", "Tabular_ApplyTemplate", "Tabular_Grid",
                                   "Tabular_ColumnFilter", "Tabular_ColumnHeader", "Tabular_RowCount" })
            Assert.IsTrue(ids.Contains(id), $"{id} is drawn");
        Assert.IsFalse(ids.Contains("Tabular_ShownRows"), "every row is shown, so nothing says how many are left");

        Assert.AreEqual(5, grid.Columns.Count, "a \"#\" column, then one for each of the file's");
        CollectionAssert.AreEqual(new[] { "id", "name", "price", "in_stock" },
                                  grid.Columns.OfType<TabularGridColumn>().Select(c => c.Model.Header).ToArray());
        Assert.AreEqual(8, grid.RowCount, "a place for every row");
        Assert.AreEqual("Widget", Cell(grid, 0, "name"));
        Assert.AreEqual("1", grid.Columns[0].TextOf(grid.ItemAt(0)), "the \"#\" column counts from one");
        Assert.IsTrue(page.IsSmallMode && grid.Columns.OfType<TabularGridColumn>().All(c => c.IsSortable), "a small file sorts by any column");
        window.Close();
    });

    [TestMethod]
    [CoversNode("tabular-column-select")]
    [CoversNode("tabular-filter-string")]
    public void AFunnel_PicksItsColumnOut_AndTheFilterItOpens_NarrowsTheRows() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, grid) = await OpenAsync(Sample());

        var funnel = view.GetVisualDescendants().OfType<ToggleButton>()
            .Where(t => AutomationProperties.GetAutomationId(t) == "Tabular_ColumnFilter")
            .ElementAt(1);   // the name column's
        ((IToggleProvider)ControlAutomationPeer.CreatePeerForElement(funnel)).Toggle();
        Settle(window);

        Assert.IsTrue(page.Columns[1].IsSelected, "the funnel picks its column out");
        Assert.IsTrue(page.IsFilterPanelOpen);
        var text = Named<TextBox>(view, "Tabular_FilterText");

        text.Text = "zmo";
        await Until(window, () => grid.RowCount == 1, "the rows narrow to those the filter lets through");
        await Until(window, () => grid.ItemAt(0) is not null, "the row is read");
        Assert.AreEqual("Gizmo", Cell(grid, 0, "name"));
        Assert.IsTrue(Ids(view).Contains("Tabular_ShownRows"), "the status bar says how many rows are left");

        text.Text = string.Empty;
        await Until(window, () => grid.RowCount == 8, "clearing the filter shows every row again");
        window.Close();
    });

    [TestMethod]
    [CoversNode("tabular-sort")]
    public void AHeaderClick_OrdersASmallFile_UpThenDownThenBack() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, grid) = await OpenAsync(Sample());
        var price = Column(grid, "price");

        void Click()
        {
            grid.Sort(price);
            Settle(window);
        }

        Click();
        await Until(window, () => Cell(grid, 0, "name") == "Spring", "up: the cheapest first");
        Click();
        await Until(window, () => Cell(grid, 0, "name") == "Gadget", "down: the dearest first");
        Click();
        await Until(window, () => Cell(grid, 0, "name") == "Widget", "then back to the file's order");
        Assert.IsNull(price.SortDirection, "and the header says it is not ordered");
        window.Close();
    });

    [TestMethod]
    [CoversNode("tabular-windowed-load")]
    public void ALargeFile_IsReadAWindowAtATime_WhereverTheViewGoes() => HeadlessShell.RunAsync(async () =>
    {
        var rows = new StringBuilder("name,age,city\n");
        for (var i = 0; i < 5000; i++) rows.Append($"person{i},{i % 90},town number {i} padded out a bit\n");
        var (page, view, window, grid) = await OpenAsync(Sample(rows.ToString(), "people.csv"));

        Assert.IsFalse(page.IsSmallMode, "precondition: the file is read a window at a time");
        await Until(window, () => page.KnownRowCount == 5000 && grid.RowCount == 5000, "the grid has a place for every row once counted");
        Assert.IsNull(grid.ItemAt(4999), "the last row is not read until the view goes there");

        grid.ScrollIntoView(4999);
        await Until(window, () => grid.ItemAt(4999) is not null, "the window is read where the view went");
        Assert.AreEqual("person4999", Cell(grid, 4999, "name"));
        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("tabular-windowed-load")]
    public void ALargeFile_IsNeverWalked_ByScrolling_TypingToFind_OrCopying() => HeadlessShell.RunAsync(async () =>
    {
        var rows = new StringBuilder("name,age,city\n");
        for (var i = 0; i < 20_000; i++) rows.Append(i == 17_321 ? "needle,1,Reykjavik\n" : $"person{i},{i % 90},town number {i} padded out a bit\n");
        var (page, view, window, grid) = await OpenAsync(Sample(rows.ToString(), "people.csv"));
        await Until(window, () => grid.RowCount == 20_000 && page.KnownRowCount == 20_000, "every row has a place once counted");

        // Far down: the window there is read, and only the places made were asked for.
        grid.ScrollIntoView(15_000);
        await Until(window, () => grid.ItemAt(15_000) is not null, "the window is read where the view went");
        Assert.IsTrue(page.Rows.UnreadLookups < 1_000, $"the grid asked for {page.Rows.UnreadLookups} rows not read — it walked the list");

        // Typing finds the row in the file, not among the rows read.
        grid.Focus();
        Assert.IsTrue(grid.FindByTyping("needle"), "a typed name is looked for");
        await Until(window, () => grid.Selection.Current.Row == 17_321, "the row the name begins is found in the file");
        await Until(window, () => grid.ItemAt(17_321) is not null, "and read");

        // A copy of rows far from any window read reads them through the list, none blank.
        grid.Selection.Select(new Nexaflow.Interaction.Grid.GridCell(1_000, 0));
        grid.Selection.ExtendTo(new Nexaflow.Interaction.Grid.GridCell(2_999, 0));
        var copied = (await grid.SelectionAsTextAsync())!.Split(Environment.NewLine);
        Assert.AreEqual(2_000, copied.Length, "every row selected is copied");
        StringAssert.Contains(copied[0], "person1000");
        StringAssert.Contains(copied[^1], "person2999");
        Assert.IsTrue(copied.All(line => line.Contains("person")), "no row is copied blank");
    // The grid looks each row of what it copies up before reading those not read through the list; a walk would look up all 20,000.
        Assert.IsTrue(page.Rows.UnreadLookups < 10_000, $"the grid asked for {page.Rows.UnreadLookups} rows not read — it walked the list");
        window.Close();
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("tabular-column-actions")]
    public void AHeader_OffersTheColumnsActions() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, grid) = await OpenAsync(Sample());

        var menu = Column(grid, "name").HeaderContextMenu;
        Assert.IsNotNull(menu, "a right-click on a header opens the column's menu");
        var actions = page.ActionsFor(page.Columns[1]);
        CollectionAssert.IsSubsetOf(new[] { "Rename column…", "Merge with previous", "Filter this column", "Split by", "Evaluate as" },
                                    actions.Select(a => a.Header).ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("tabular-search")]
    public void ARowASearchFound_IsBroughtIntoView_AndWashed() => HeadlessShell.RunAsync(async () =>
    {
        var rows = new StringBuilder("name,age,city\n");
        for (var i = 0; i < 400; i++) rows.Append(i == 300 ? "needle,1,Reykjavik\n" : $"person{i},{i % 90},town {i}\n");
        var (page, view, window, grid) = await OpenAsync(Sample(rows.ToString(), "people.csv"));

        await page.SearchAsync(SearchSyntax.ParseRequest("needle"), display: true, default);
        await Until(window, () => grid.RowAt(300) is not null, "the view goes to the row found");


    var found = grid.RowAt(300)!;
        var item = (TabularRowViewModel)found.DataContext!;
        Assert.IsTrue(item.IsSearchHit, $"the page marks the row it found: {item.AbsoluteIndex}");
    Assert.IsTrue(TabularRowMarks.GetIsSearchHit(found), "the row's mark follows its item — a row the grid used before for another");
    Assert.IsTrue(TabularRowMarks.GetIsAlternate(grid.RowAt(301)!), "every other row is shaded, there too");
        Assert.IsTrue(found.TryFindResource("Search.RowWash", found.ActualThemeVariant, out var wash));
        Assert.AreSame(wash, found.Background, "the row found is washed");
        Assert.AreNotSame(wash, grid.RowAt(299)?.Background, "the rest are not");
        window.Close();
    });

    [TestMethod]
    public void ClosingThePage_LetsGoOfTheFile() => HeadlessShell.RunAsync(async () =>
    {
        var path = Sample();
        var (_, view, window, _) = await OpenAsync(path);

        view.Dispose();
        window.Close();

        File.Delete(path);
        Assert.IsFalse(File.Exists(path), "the file is free once the page has closed");
    });
}
