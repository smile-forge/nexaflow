using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Hdf5.Models;
using Nexaflow.Features.Hdf5.ViewModels;
using Nexaflow.Features.Hdf5.Views;
using Nexaflow.Interaction.Grid;
using Nexaflow.IO.Common;
using Nexaflow.IO.Hdf5;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Trees;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The HDF5 page as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names carries
/// its AutomationId, the tree shows the file and a selection reaches the content pane, a dataset's grid holds a row for every row of
/// the table with only the window read, scrolling reads the window where the grid now is, the slice bar's box holds a dimension at the
/// index typed, the drawer closes and opens at the width it was dragged to, and closing the page lets go of the file.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("hdf5-ui")]
public class Hdf5ViewTests
{
    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        return shell;
    }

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
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Waits on real file reads, off the UI thread, by the clock — turning the dispatcher between looks.</summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var waited = 0; waited < 100 && !done(); waited++)
        {
            await Task.Delay(30);
            Settle(window);
        }
        Assert.IsTrue(done(), because);
    }

    /// <summary>The page over the sample, at <paramref name="node"/>, shown and settled.</summary>
    private static async Task<(Hdf5ViewModel Page, Hdf5View View, Window Window)> OpenAsync(string? node = null)
    {
        var page = new Hdf5ViewModel(TestSampleData.Path("hdf5", "experiment.h5"), node, Shell(), VirtualFileSystem.Instance,
                                     new Hdf5SourceCache(TimeSpan.Zero));
        var view = new Hdf5View(page);
        var window = Show(view);
        await Until(window, () => page.Loaded.IsCompleted && page.ShowTask is { IsCompleted: true }, "the file opens and its first selection shows");
        Settle(window);
        return (page, view, window);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    /// <summary>A toggle pressed as UI Automation presses it — what a click and a journey both do.</summary>
    private static void Press(ToggleButton toggle) => ((IToggleProvider)ControlAutomationPeer.CreatePeerForElement(toggle)).Toggle();

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(Hdf5View).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(Hdf5ViewModel));

    [TestMethod]
    [CoversNode("hdf5-object-tree")]
    public void Opening_DrawsTheTreeTheGroupAndTheDrawer_WithEveryIdTheJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();

        var ids = Ids(view);
        foreach (var id in new[] { "Hdf5View", "Hdf5_Tree", "Hdf5_TreeFilter", "Hdf5_DetailsToggle", "Hdf5_GroupSummary",
                                   "Hdf5_ObjectDetails", "Hdf5_Attributes", "Hdf5_AttributeFilter" })
            Assert.IsTrue(ids.Contains(id), $"{id} is drawn");
        Assert.IsFalse(ids.Contains("Hdf5_Table"), "a group shows its members, not a table");

        var tree = Named<NexaTree>(view, "Hdf5_Tree");
        var root = tree.GetVisualDescendants().OfType<NexaTreeItem>().First();
        Assert.AreEqual("experiment.h5", AutomationProperties.GetName(root), "a tree row is named by its object for UI Automation");
        Assert.IsTrue(root.IsExpanded, "the root opens with the file");
        Assert.AreSame(page.Roots[0], tree.SelectedNode, "the root is selected");
        window.Close();
    });

    [TestMethod]
    [CoversNode("hdf5-data-table")]
    [CoversNode("hdf5-windowing")]
    public void ADataset_IsAGridOfEveryRow_OnlyTheWindowRead_AndScrollingReadsWhereTheGridIs() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync("/measurements/counter");

        var grid = Named<NexaGrid>(view, "Hdf5_Table");
        var table = page.Table!;
        Assert.AreEqual(2000, grid.RowCount, "a row for every row of the dataset");
        CollectionAssert.AreEqual(new[] { "#", "counter" }, grid.Columns.Select(c => c.Header).ToArray(), "the index leads the values");
        Assert.AreEqual("5", grid.Columns[1].TextOf(grid.ItemAt(5)), "a read row's cell is its value");
        Assert.IsNull(grid.ItemAt(1500), "a row past the window waits to be read");

        grid.ScrollIntoView(1500);
        await Until(window, () => grid.ItemAt(1500) is Hdf5TableRow, "scrolling there reads the window around it");
        Assert.AreEqual("1500", grid.Columns[1].TextOf(grid.ItemAt(1500)));
        Assert.IsTrue(table.Rows.Held.Count <= Hdf5TableRows.MaxRuns && table.Rows.Held.All(r => r.Count <= Hdf5TableViewModel.WindowSize),
            "only a few runs of rows are held, never the dataset");
        window.Close();
    });

    [TestMethod]
    [CoversNode("hdf5-data-table")]
    public void TypingAnIndex_GoesToItsRow_AndACopyReadsTheRowsNotYetRead() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync("/measurements/counter");
        var grid = Named<NexaGrid>(view, "Hdf5_Table");
        var rows = page.Table!.Rows;

        // Typing digits goes to the row of that index, reckoned rather than searched, and the rows there are read.
        grid.Focus();
        Assert.IsTrue(grid.FindByTyping("1777"), "a dataset's grid finds a row by its index");
        await Until(window, () => grid.Selection.Current.Row == 1777 && rows.Holds(1777, 1777), "the row typed is selected and read");
        Assert.AreEqual("1777", grid.Columns[1].TextOf(grid.ItemAt(1777)));

        // The keyboard's cell, taken to the last row, is kept drawn there while the screen stays at 1777: the grid wants both, and
        // both are read and stay read — rather than one read undoing the other, back and forth.
        grid.Selection.Select(new GridCell(0, 1));
        grid.Selection.ExtendTo(new GridCell(1999, 1));
        await Until(window, () => rows.Holds(1999, 1999) && rows.Holds(1777, 1777) && !page.Table.IsReading,
            "the screen's rows and the keyboard's row are both read");
        var held = rows.Held;
        for (int turn = 0; turn < 10; turn++)
        {
            await Task.Delay(20);
            Settle(window);
        }
        CollectionAssert.AreEqual(held.ToArray(), rows.Held.ToArray(), "what is held stays put once the grid has what it wants");
        Assert.IsFalse(page.Table.IsReading, "nothing goes on being read");
        Assert.IsFalse(rows.Holds(0, 1999), "most of the column is not read");

        // A column copied whole reads the rows no run holds, through the list, holding none of them.
        var text = await grid.SelectionAsTextAsync();
        var lines = text!.Split(Environment.NewLine);
        Assert.AreEqual(2000, lines.Length, "every row of the column is copied");
        Assert.AreEqual("0", lines[0]);
        Assert.AreEqual("1999", lines[^1]);
        Assert.IsFalse(lines.Any(string.IsNullOrEmpty), "no row is copied blank for not having been read");
        CollectionAssert.AreEqual(held.ToArray(), rows.Held.ToArray(), "the copy reads through the list, leaving what is held as it was");
        window.Close();
    });

    [TestMethod]
    [CoversNode("hdf5-slice-bar")]
    public void TheSliceBar_HoldsADimension_AtTheIndexTypedInItsBox() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync("/measurements/frames");

        var ids = Ids(view);
        foreach (var id in new[] { "Hdf5_Table", "Hdf5_SliceRowAxis", "Hdf5_SliceColAxis", "Hdf5_SliceIndex0", "Hdf5_SliceIndexBox0" })
            Assert.IsTrue(ids.Contains(id), $"{id} is drawn");

        var grid = Named<NexaGrid>(view, "Hdf5_Table");
        Assert.AreEqual(17, grid.Columns.Count, "the index, then a column per index of the last dimension");

        Named<NumericUpDown>(view, "Hdf5_SliceIndexBox0").Value = 2;
        Settle(window);
        Assert.AreEqual(2, page.Table!.Slice.FixedIndices[0].Index, "the box holds the dimension where it was typed");
        Assert.AreEqual(2, Named<Slider>(view, "Hdf5_SliceIndex0").Value, "and the slider follows");

        var expected = ((2 * 256 + 2 * 16 + 3) % 1000).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Until(window, () => grid.Columns[4].TextOf(grid.ItemAt(2)) == expected, "the window is read again at the new index");
        Assert.AreEqual(16, grid.RowCount, "the rows stay where they were");
        window.Close();
    });

    [TestMethod]
    [CoversNode("hdf5-slice-bar")]
    public void WideData_ShowsTheColumnWindow() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync("/measurements/matrix");

        Assert.IsTrue(Ids(view).Contains("Hdf5_ColumnOffset"), "wider data than the grid lays out shows the column window");
        Assert.AreEqual((int)Hdf5SliceViewModel.ColumnWindow + 1, Named<NexaGrid>(view, "Hdf5_Table").Columns.Count);
        window.Close();
    });

    [TestMethod]
    [CoversNode("hdf5-details-toggle")]
    public void TheDrawer_Closes_AndOpensAgainAtTheWidthItWasDraggedTo() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync("/measurements/temperature");
        Assert.IsTrue(Ids(view).Contains("Hdf5_StorageDetails"), "a dataset shows how it is stored");

        var panes = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "Panes");
        var drawer = panes.ColumnDefinitions[4];
        drawer.Width = new GridLength(400);
        Settle(window);

        var toggle = Named<ToggleButton>(view, "Hdf5_DetailsToggle");
        Press(toggle);
        Settle(window);
        Assert.IsFalse(page.DetailsOpen);
        Assert.IsFalse(Ids(view).Contains("Hdf5_AttributeFilter"), "the drawer is closed");
        Assert.AreEqual(0, drawer.ActualWidth, "and gives its room to the content");

        Press(toggle);
        Settle(window);
        Assert.IsTrue(Ids(view).Contains("Hdf5_AttributeFilter"), "the drawer is open again");
        Assert.AreEqual(400, drawer.Width.Value, "at the width it was dragged to");
        window.Close();
    });

    [TestMethod]
    public void ClosingThePage_LetsGoOfTheFile() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync("/measurements/temperature");
        window.Close();

        view.Dispose();
        Assert.IsNull(page.Source, "the view lets go of the view-model, and it of the file");
        Assert.IsNull(page.Table);
    });
}
