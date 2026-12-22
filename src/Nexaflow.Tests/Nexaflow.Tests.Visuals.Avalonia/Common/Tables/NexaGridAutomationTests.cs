using System.ComponentModel;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Tables;

/// <summary>
/// NexaGrid as UI Automation reads it, through the peers a screen reader and the UI journeys go through: the grid scrolls and
/// reports its selection; its header items sort; its rows are direct data-item children named by their naming column, which
/// are selected — and brought into view when they are — and invoked; its cells are named by their value, and an editable one
/// takes a new value. A row off screen is reached as a virtualizing list makes it: by scrolling the grid until it is made.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("nexa-grid")]
public class NexaGridAutomationTests
{
    private static AutomationPeer Peer(Control control) => ControlAutomationPeer.CreatePeerForElement(control);

    private static AutomationPeer[] RowPeers(NexaGrid grid)
        => [.. Peer(grid).GetChildren().Where(p => p.GetAutomationControlType() == AutomationControlType.DataItem)];

    [TestMethod]
    public void TheGrid_IsADataGridThatScrollsAndSelects_WithItsHeaderAndThenItsRowsAsChildren() => NexaGridHarness.Run(NexaGridHarness.Items(100), h =>
    {
        var grid = Peer(h.Grid);
        Assert.AreEqual(AutomationControlType.DataGrid, grid.GetAutomationControlType());
        Assert.IsNotNull(grid.GetProvider<IScrollProvider>());
        Assert.IsNotNull(grid.GetProvider<ISelectionProvider>());

        var children = grid.GetChildren();
        Assert.AreEqual(AutomationControlType.Header, children[0].GetAutomationControlType(), "the header band first");
        var headers = children[0].GetChildren();
        CollectionAssert.AreEqual(new[] { "Name", "Size" }, headers.Select(p => p.GetName()).ToArray());
        Assert.IsTrue(headers.All(p => p.GetAutomationControlType() == AutomationControlType.HeaderItem));

        Assert.IsTrue(children.Skip(1).All(p => p.GetAutomationControlType() == AutomationControlType.DataItem),
            "then the rows, each a direct child, as a list's items are");
        Assert.AreEqual("row0000", children[1].GetName(), "a row is named by its naming column");
    });

    [TestMethod]
    public void ScrollingALongList_ThroughItsScrollPattern_MakesTheRowsThere() => NexaGridHarness.Run(NexaGridHarness.Items(10_000), h =>
    {
        var scroll = Peer(h.Grid).GetProvider<IScrollProvider>()!;
        Assert.IsTrue(scroll.VerticallyScrollable);
        Assert.AreEqual(0, scroll.VerticalScrollPercent, 0.01);

        scroll.SetScrollPercent(-1, 50);
        h.Settle();
        Assert.AreEqual(50, scroll.VerticalScrollPercent, 0.5);
        Assert.IsTrue(RowPeers(h.Grid).Any(p => p.GetName() == "row5000"), "the middle of the list is in the tree once scrolled to");

        // Down a page at a time, as FindInFileList walks a folder for a name below the fold.
        scroll.SetScrollPercent(-1, 0);
        h.Settle();
        var pages = 0;
        while (!RowPeers(h.Grid).Any(p => p.GetName() == "row0100") && pages++ < 50)
        {
            scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeIncrement);
            h.Settle();
        }
        Assert.IsTrue(pages < 50, "paging down reaches the row");
    });

    [TestMethod]
    public void SelectingARowOffScreen_SelectsIt_AndBringsItIntoView() => NexaGridHarness.Run(NexaGridHarness.Items(1_000), h =>
    {
        // A row just past the bottom of the view: made, as the grid makes a few beyond each edge, but not in view.
        var offScreen = h.Rows.Where(r => !h.RowsInView().Contains(r)).OrderBy(r => r.Index).Last();
        var row = Peer(offScreen);

        row.GetProvider<ISelectionItemProvider>()!.Select();
        h.Settle();

        Assert.IsTrue(row.GetProvider<ISelectionItemProvider>()!.IsSelected);
        CollectionAssert.AreEqual(new[] { offScreen.Index }, h.Selected);
        Assert.IsTrue(h.RowsInView().Contains(offScreen), "a row selected through UI Automation is brought into view");
        Assert.AreEqual(1, Peer(h.Grid).GetProvider<ISelectionProvider>()!.GetSelection().Count);
    });

    [TestMethod]
    public void ARowFoundByScrolling_IsSelectedAndAddedTo_ThroughItsSelectionItem() => NexaGridHarness.Run(NexaGridHarness.Items(1_000), h =>
    {
        Peer(h.Grid).GetProvider<IScrollProvider>()!.SetScrollPercent(-1, 80);
        h.Settle();
        var far = RowPeers(h.Grid)[3];
        var next = RowPeers(h.Grid)[4];

        far.GetProvider<ISelectionItemProvider>()!.Select();
        next.GetProvider<ISelectionItemProvider>()!.AddToSelection();
        h.Settle();
        Assert.AreEqual(2, h.Selected.Length);

        next.GetProvider<ISelectionItemProvider>()!.RemoveFromSelection();
        Assert.AreEqual(1, h.Selected.Length);
        Assert.AreSame(Peer(h.Grid).GetProvider<ISelectionProvider>(), far.GetProvider<ISelectionItemProvider>()!.SelectionContainer);
    });

    [TestMethod]
    public void InvokingARow_OpensIt_AsADoubleClickDoes() => NexaGridHarness.Run(NexaGridHarness.Items(20), h =>
    {
        NexaGridRowEventArgs? opened = null;
        h.Grid.RowActivated += (_, e) => opened = e;

        RowPeers(h.Grid)[2].GetProvider<IInvokeProvider>()!.Invoke();

        Assert.AreEqual("row0002", ((GridItem)opened!.Item!).Name);
        Assert.AreEqual(NexaGridActivation.Automation, opened.How);
    });

    [TestMethod]
    public void Cells_AreNamedByTheirValue_InColumnOrder_AndAnEditableOneTakesANewValue() => NexaGridHarness.Run(NexaGridHarness.Items(20), h =>
    {
        var cells = RowPeers(h.Grid)[1].GetChildren();
        CollectionAssert.AreEqual(new[] { "row0001", "1" }, cells.Select(c => c.GetName()).ToArray());

        var name = cells[0].GetProvider<IValueProvider>()!;
        var size = cells[1].GetProvider<IValueProvider>()!;
        Assert.IsFalse(name.IsReadOnly);
        Assert.IsTrue(size.IsReadOnly, "a column that does not edit reports it");

        name.SetValue("set by a reader");
        h.Settle();
        Assert.AreEqual("set by a reader", ((GridItem)h.Grid.ItemAt(1)!).Name);
        Assert.IsNull(h.Grid.EditingCell, "the value is committed, not left open");
    });

    /// <summary>A row read once and then given other columns hands a reader the cells it shows now, not the ones it let go.</summary>
    [TestMethod]
    public void ARowsCells_AreThoseOfTheColumnsItHasNow() => NexaGridHarness.Run(NexaGridHarness.Items(20), h =>
    {
        var row = RowPeers(h.Grid)[1];
        Assert.AreEqual(2, row.GetChildren().Count);

        var name = h.Grid.Columns[0];
        h.Grid.Columns.Remove(name);
        h.Settle();
        CollectionAssert.AreEqual(new[] { "1" }, RowPeers(h.Grid)[1].GetChildren().Select(c => c.GetName()).ToArray());

        h.Grid.Columns.Insert(0, name);
        h.Settle();
        CollectionAssert.AreEqual(new[] { "row0001", "1" }, RowPeers(h.Grid)[1].GetChildren().Select(c => c.GetName()).ToArray());
    });

    [TestMethod]
    public void InvokingAHeader_SortsByItsColumn() => NexaGridHarness.Run(NexaGridHarness.Items(20), h =>
    {
        var size = Peer(h.Grid).GetChildren()[0].GetChildren()[1];
        size.GetProvider<IInvokeProvider>()!.Invoke();
        size.GetProvider<IInvokeProvider>()!.Invoke();
        h.Settle();

        Assert.AreEqual(ListSortDirection.Descending, h.Grid.Columns[1].SortDirection);
        Assert.AreEqual("row0019", RowPeers(h.Grid)[0].GetName());
    });

    [TestMethod]
    public void AHeaderTakesItsAutomationId_FromItsColumn() => NexaGridHarness.Run(NexaGridHarness.Items(3), h =>
    {
        var header = Peer(h.Grid).GetChildren()[0].GetChildren()[0];
        Assert.AreEqual("Test_Column_Name", header.GetAutomationId());
    }, setUp: grid => global::Avalonia.Automation.AutomationProperties.SetAutomationId(grid.Columns[0], "Test_Column_Name"));

    /// <summary>
    /// Every element under the grid names as its parent the element that lists it — as UI Automation walks the tree both ways, up
    /// from a focused row as well as down from the window, and a row claimed by two parents is two trees it refuses to read.
    /// </summary>
    [TestMethod]
    public void EveryElementUnderTheGrid_NamesAsItsParentTheElementThatListsIt() => NexaGridHarness.Run(NexaGridHarness.Items(200), h =>
    {
        h.Click(h.Row(2));

        // Asked upward first, as a client does from the focused row: its visual ancestors must not take it from the grid.
        var row = Peer(h.Row(2));
        Assert.AreSame(Peer(h.Grid), row.GetParent(), "a row's parent is the grid");
        Assert.AreSame(Peer(h.Grid), Peer(h.Grid.HeadersPresenter!).GetParent(), "the header band's parent is the grid");
        Assert.AreSame(row, row.GetChildren()[0].GetParent(), "a cell's parent is its row");

        var checkedCount = 0;
        void Walk(AutomationPeer parent)
        {
            foreach (var child in parent.GetChildren())
            {
                Assert.AreSame(parent, child.GetParent(), $"{child.GetAutomationControlType()} '{child.GetName()}' is listed by one parent and names another");
                checkedCount++;
                Walk(child);
            }
        }
        Walk(Peer(h.Grid));
        Assert.IsTrue(checkedCount > 50, "the walk reached the rows and their cells");
    });

    /// <summary>
    /// A list scrolled to its end, put away and shown again — its tab left and come back to — scrolls back to its top when UI
    /// Automation asks, as a search for a name near the top does; and leaves the other direction alone when it says -1.
    /// </summary>
    [TestMethod]
    public void AListShownAgain_ScrollsBackToItsTop_WhenAsked() => NexaGridHarness.Run(NexaGridHarness.Items(1_000), h =>
    {
        var scroll = Peer(h.Grid).GetProvider<IScrollProvider>()!;
        scroll.SetScrollPercent(-1, 100);
        h.Settle();
        Assert.IsTrue(h.RowsInView().Any(r => r.Index == 999));

        // As the sweep leaves it: the last file opened selected, so its row is the keyboard's and stays made.
        RowPeers(h.Grid).Single(p => p.GetName() == "row0995").GetProvider<ISelectionItemProvider>()!.Select();
        h.Settle();

        // The tab left and come back to: the page taken out of the window and put back.
        var grid = h.Grid;
        h.Window.Content = null;
        h.Settle();
        h.Window.Content = grid;
        h.Settle();

        // The tab shown again gives the page the focus, which goes on to the keyboard's row, as a reader would want.
        grid.Focus();
        h.Settle();
        Assert.IsTrue(h.Row(995).IsFocused, "the focus came back to the keyboard's row");

        scroll.SetScrollPercent(-1, 0);
        h.Settle();
        Assert.AreEqual(0, scroll.VerticalScrollPercent, 0.5, $"the view went back to the top; it is at {scroll.VerticalScrollPercent}");
        Assert.IsTrue(RowPeers(h.Grid).Any(p => p.GetName() == "row0001"), "and the rows there are in the tree");
    });

    /// <summary>
    /// The rows scrolled to are in the tree the moment the scroll returns — as a screen reader, or a search, scrolls and reads
    /// straight after, with no layout pass between.
    /// </summary>
    [TestMethod]
    public void TheRowsScrolledTo_AreInTheTree_TheMomentTheScrollReturns() => NexaGridHarness.Run(NexaGridHarness.Items(1_000), h =>
    {
        var scroll = Peer(h.Grid).GetProvider<IScrollProvider>()!;
        scroll.SetScrollPercent(-1, 100);
        Assert.IsTrue(RowPeers(h.Grid).Any(p => p.GetName() == "row0999"), "at the end, at once");

        scroll.SetScrollPercent(-1, 0);
        Assert.IsTrue(RowPeers(h.Grid).Any(p => p.GetName() == "row0001"), "back at the top, at once");

        scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeIncrement);
        var view = h.Grid.Scroller!.Viewport.Height;
        var firstOnNextPage = (int)(view / 20) + 1;
        Assert.IsTrue(RowPeers(h.Grid).Any(p => p.GetName() == $"row{firstOnNextPage:0000}"), "a page down, at once");
    });

    /// <summary>
    /// A jump to the top lands at the top. The rows the jump hands on to other items are not taken for anchors while they still
    /// stand where they were, which would have the scroll viewer shift the view back to keep one of them still.
    /// </summary>
    [TestMethod]
    public void AJumpToTheTop_LandsAtTheTop_FromPartWayDown() => NexaGridHarness.Run(NexaGridHarness.Items(45), h =>
    {
        var scroll = Peer(h.Grid).GetProvider<IScrollProvider>()!;
        foreach (var from in new[] { 12.0, 4.0, 60.0, 100.0 })
        {
            scroll.SetScrollPercent(-1, from);
            h.Settle();

            // As the sample sweep leaves it: the row it opened last selected through UI Automation, and focused.
            var opened = RowPeers(h.Grid)[RowPeers(h.Grid).Length / 2];
            opened.GetProvider<ISelectionItemProvider>()!.Select();
            opened.SetFocus();
            h.Settle();

            scroll.SetScrollPercent(-1, 0);
            Assert.AreEqual(0, scroll.VerticalScrollPercent, 0.01, $"from {from}%, at once");
            h.Settle();
            Assert.AreEqual(0, scroll.VerticalScrollPercent, 0.01, $"from {from}%, and still there once laid out");
            Assert.IsTrue(RowPeers(h.Grid).Any(p => p.GetName() == "row0000"));
        }
    }, setUp: grid => grid.RowHeight = 28, height: 690);

    [TestMethod]
    public void AJumpToTheTop_StaysThere_WhenTheGridTakesFocusAsItJumps() => NexaGridHarness.Run(NexaGridHarness.Items(45), h =>
    {
        var scroll = Peer(h.Grid).GetProvider<IScrollProvider>()!;
        scroll.SetScrollPercent(-1, 100);
        h.Settle();
        var opened = RowPeers(h.Grid).Single(p => p.GetName() == "row0040");   // well below where the top of the list leaves the view
        opened.GetProvider<ISelectionItemProvider>()!.Select();
        h.Settle();

        // A page shown again hands its focus back to the grid, and is told to jump before the grid has passed it on to its row.
        h.Grid.Focus();
        scroll.SetScrollPercent(-1, 0);
        h.Settle();

        Assert.AreEqual(0, scroll.VerticalScrollPercent, 0.01, "the focus going on to the current row pulled the view back to it");
        Assert.IsTrue(h.Grid.IsKeyboardFocusWithin, "the grid kept the keyboard");
    }, setUp: grid => grid.RowHeight = 28, height: 690);
}
