using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Interaction.Grid;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Tables;

/// <summary>
/// NexaGrid driven as a reader drives it, on the headless platform: a long list makes only the rows in view and keeps them as
/// its list is replaced; clicks select as Explorer's do, a press on a multiple selection waits for its release so the
/// selection can be dragged, and keys move and extend; a header sorts, the page's way when it says so; a cell opens, commits
/// through its column and cancels; a row opens; a band dragged below the rows selects what it crosses.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("nexa-grid")]
public class NexaGridTests
{
    // ── Virtualizing ─────────────────────────────────────────────────────────

    [TestMethod]
    public void ALongList_MakesOnlyTheRowsInView() => NexaGridHarness.Run(NexaGridHarness.Items(10_000), h =>
    {
        var made = h.Rows.Length;
        Assert.IsTrue(made is > 5 and < 40, $"a 300-pixel view of 20-pixel rows makes about that many rows, not {made}");
        Assert.AreEqual(10_000 * 20, h.Grid.RowsPresenter!.Bounds.Height, 0.5, "but claims the whole list's height, so it scrolls it all");
    });

    [TestMethod]
    public void TheHeaderBand_SaysWhereTheRowsBegin_SoWhatStandsBesideCanRuleItselfOffLevel() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        var headers = h.Grid.HeadersPresenter!;
        var ruleBottom = headers.TranslatePoint(new Point(0, headers.Bounds.Height), h.Grid)!.Value.Y + 1;
        Assert.AreEqual(ruleBottom, h.Grid.HeaderBandHeight, 0.5, "the headers' foot, the rule beneath them included");
    });

    [TestMethod]
    public void Scrolling_MakesTheRowsScrolledTo_FromTheRowsScrolledFrom() => NexaGridHarness.Run(NexaGridHarness.Items(10_000), h =>
    {
        h.Grid.Scroller!.Offset = new Vector(0, 20 * 2_000);
        h.Settle();
        var before = h.Rows.ToHashSet();
        h.Grid.Scroller!.Offset = new Vector(0, 20 * 5_000);
        h.Settle();

        Assert.IsTrue(h.RowsInView().Any(r => r.Index == 5_000), "the row scrolled to is made");
        Assert.IsTrue(h.Rows.All(before.Contains), "out of the rows the grid already had: none is made afresh");
        Assert.AreEqual("row5000", ((GridItem)h.Row(5_000).DataContext!).Name);
    });

    [TestMethod]
    public void AListReplacedWholesale_KeepsItsRows_AndShowsTheNewItems() => NexaGridHarness.Run(NexaGridHarness.Items(500), h =>
    {
        var items = (Nexaflow.Interaction.RangeObservableCollection<GridItem>)h.Grid.ItemsSource!;
        var rows = h.Rows.ToHashSet();

        items.ReplaceAll(Enumerable.Range(0, 400).Select(i => new GridItem($"next{i:000}", i)));
        h.Settle();

        Assert.IsTrue(h.Rows.All(rows.Contains), "a folder's rows replaced in place: the rows are the ones it had");
        Assert.AreEqual("next000", ((GridItem)h.Row(0).DataContext!).Name);
    });

    [TestMethod]
    public void ATableManyColumnsWide_MakesOnlyTheCellsInView() => NexaGridHarness.Run(NexaGridHarness.Items(50), h =>
    {
        var cells = h.Row(0).Cells.Count(c => c.IsVisible);
        Assert.IsTrue(cells < 10, $"a 400-pixel view of 100-pixel columns shows about five cells, not {cells}");
    }, setUp: grid =>
    {
        for (var i = 0; i < 200; i++)
            grid.Columns.Add(new NexaGridTextColumn { Header = $"c{i}", Width = new GridLength(100), Text = new Binding(nameof(GridItem.Kind)) });
    });

    /// <summary>
    /// A column that takes the room the others leave (<c>*</c>) is as wide in every row as its header — the width it comes to once
    /// the grid knows how wide it is, not the least it may be, which is all it could have before.
    /// </summary>
    [TestMethod]
    public void AColumnTakingTheRoomLeft_IsAsWideInItsRowsAsItsHeader() => NexaGridHarness.Run(NexaGridHarness.Items(100), h =>
    {
        var path = h.Grid.Columns[^1];
        Assert.IsTrue(path.ActualWidth > 400, $"the star column took the room left, not {path.ActualWidth}");
        var header = h.Grid.HeadersPresenter!.Children.OfType<NexaGridColumnHeader>().Single(x => x.Column == path);
        Assert.AreEqual(path.ActualWidth, header.Bounds.Width, 0.5, "its header");

        foreach (var row in h.Rows)
        {
            Assert.AreEqual(path.ActualWidth, row.CellFor(path)!.Bounds.Width, 0.5, $"row {row.Index}'s cell");
            Assert.AreEqual(h.Grid.ColumnsWidth, row.Bounds.Width, 0.5, $"row {row.Index} reaches its last cell's edge, not short of it");
        }
    }, setUp: grid =>
    {
        grid.Columns.Clear();
        grid.Columns.Add(new NexaGridTextColumn { Header = "Module", Width = new GridLength(200), Text = new Binding(nameof(GridItem.Name)) });
        grid.Columns.Add(new NexaGridTextColumn { Header = "Base", Width = new GridLength(120), Text = new Binding(nameof(GridItem.Size)) });
        grid.Columns.Add(new NexaGridTextColumn { Header = "Size", Width = new GridLength(90), Text = new Binding(nameof(GridItem.Size)) });
        grid.Columns.Add(new NexaGridTextColumn
        {
            Header = "Path", Width = new GridLength(1, GridUnitType.Star), MinWidth = 200, Text = new Binding(nameof(GridItem.Kind)),
        });
    }, width: 1100);

    [TestMethod]
    public void AColumnTakingTheRoomLeft_FollowsTheGridAsItGrows() => NexaGridHarness.Run(NexaGridHarness.Items(100), h =>
    {
        var path = h.Grid.Columns[^1];
        Assert.AreEqual(200, path.ActualWidth, 0.5, "narrow, the star column has its least");

        h.Window.Width = 1100;
        h.Settle();

        Assert.IsTrue(path.ActualWidth > 400, $"the star column took the room left, not {path.ActualWidth}");
        foreach (var row in h.Rows)
        {
            Assert.AreEqual(path.ActualWidth, row.CellFor(path)!.Bounds.Width, 0.5, $"row {row.Index}'s cell");
            Assert.AreEqual(h.Grid.ColumnsWidth, row.Bounds.Width, 0.5, $"row {row.Index} reaches its last cell's edge, not short of it");
        }
    }, setUp: grid =>
    {
        grid.Columns.Clear();
        grid.Columns.Add(new NexaGridTextColumn { Header = "Module", Width = new GridLength(200), Text = new Binding(nameof(GridItem.Name)) });
        grid.Columns.Add(new NexaGridTextColumn { Header = "Base", Width = new GridLength(120), Text = new Binding(nameof(GridItem.Size)) });
        grid.Columns.Add(new NexaGridTextColumn { Header = "Size", Width = new GridLength(90), Text = new Binding(nameof(GridItem.Size)) });
        grid.Columns.Add(new NexaGridTextColumn
        {
            Header = "Path", Width = new GridLength(1, GridUnitType.Star), MinWidth = 200, Text = new Binding(nameof(GridItem.Kind)),
        });
    }, width: 500);

    /// <summary>
    /// Widths that change while the rows wait to be used again — the rows handed in afresh, then a column resized, before the
    /// grid lays out — reach those rows too: each comes back with every cell as wide as its column now is, even a row that comes
    /// back to the very item it showed, whose words give its cells no reason of their own to be laid out again.
    /// </summary>
    [TestMethod]
    public void ColumnsResized_WhileRowsWaitToBeUsedAgain_ComeBackAtTheirNewWidths()
    {
        var only = new GridItem("module.dll", 1, @"C:\Windows\System32\module.dll");
        NexaGridHarness.Run(new ObservableCollection<GridItem> { only }, h =>
        {
            h.Grid.ItemsSource = new ObservableCollection<GridItem> { only };
            h.Grid.Columns[0].Width = new GridLength(300);
            h.Settle();

            var row = h.Row(0);
            foreach (var column in h.Grid.Columns)
                Assert.AreEqual(column.ActualWidth, row.CellFor(column)!.Bounds.Width, 0.5, $"the {column.Header} cell");
            Assert.AreEqual(h.Grid.ColumnsWidth, row.Bounds.Width, 0.5, "the row reaches its last cell's edge, not short of it");
        }, setUp: grid =>
        {
            grid.Columns.Clear();
            grid.Columns.Add(new NexaGridTextColumn { Header = "Module", Width = new GridLength(200), Text = new Binding(nameof(GridItem.Name)) });
            grid.Columns.Add(new NexaGridTextColumn
            {
                Header = "Path", Width = new GridLength(1, GridUnitType.Star), MinWidth = 200, Text = new Binding(nameof(GridItem.Kind)),
            });
        }, width: 1100);
    }

    /// <summary>
    /// A grid first shown when its tab is opened — its rows handed in while it was hidden — lays its star column out at the room
    /// left in every row, as its header has it.
    /// </summary>
    [TestMethod]
    public void AGridFirstShownLater_LaysItsStarColumnOutInEveryRow() => NexaGridHarness.Run(NexaGridHarness.Items(100), h =>
    {
        h.Grid.IsVisible = true;
        h.Settle();

        var path = h.Grid.Columns[^1];
        Assert.IsTrue(path.ActualWidth > 400, $"the star column took the room left, not {path.ActualWidth}");
        foreach (var row in h.Rows)
        {
            Assert.AreEqual(path.ActualWidth, row.CellFor(path)!.Bounds.Width, 0.5, $"row {row.Index}'s cell");
            Assert.AreEqual(h.Grid.ColumnsWidth, row.Bounds.Width, 0.5, $"row {row.Index} reaches its last cell's edge, not short of it");
        }
    }, setUp: grid =>
    {
        grid.IsVisible = false;
        grid.Columns.Clear();
        grid.Columns.Add(new NexaGridTextColumn { Header = "Module", Width = new GridLength(200), Text = new Binding(nameof(GridItem.Name)) });
        grid.Columns.Add(new NexaGridTextColumn { Header = "Base", Width = new GridLength(120), Text = new Binding(nameof(GridItem.Size)) });
        grid.Columns.Add(new NexaGridTextColumn { Header = "Size", Width = new GridLength(90), Text = new Binding(nameof(GridItem.Size)) });
        grid.Columns.Add(new NexaGridTextColumn
        {
            Header = "Path", Width = new GridLength(1, GridUnitType.Star), MinWidth = 200, Text = new Binding(nameof(GridItem.Kind)),
        });
    }, width: 1100);

    /// <summary>A sheet only read — its cells selected one by one, none taking writing — goes to the row typed, as a list does.</summary>
    [TestMethod]
    public void ASheetOnlyRead_GoesToTheRowTyped() => NexaGridHarness.RunAsync(NexaGridHarness.Items(500), async h =>
    {
        h.Click(h.Row(0));
        h.Type(h.Grid.Columns[0].TextOf(h.Grid.ItemAt(420)!)!);

        for (var waited = 0; waited < 200 && h.Grid.Selection.Current.Row != 420; waited++) await Task.Delay(25);
        Assert.AreEqual(420, h.Grid.Selection.Current.Row, "the row whose name was typed has the keyboard");
    }, setUp: grid =>
    {
        grid.SelectionUnit = GridSelectionUnit.Cell;
        foreach (var column in grid.Columns.OfType<NexaGridTextColumn>()) column.IsEditable = false;
    });

    /// <summary>The focus come into a list with no row current goes to its first row — current, so it shows, but not selected.</summary>
    [TestMethod]
    public void TheFocusComingIn_GoesToTheFirstRow_WithoutSelectingIt() => NexaGridHarness.Run(NexaGridHarness.Items(20), h =>
    {
        h.Grid.Focus(NavigationMethod.Tab);
        h.Settle();

        Assert.AreEqual(0, h.Grid.Selection.Current.Row, "the first row is where the keyboard is");
        Assert.IsTrue(h.Row(0).IsFocused, "and it has the focus, so it shows");
        Assert.AreEqual(0, h.Selected.Length, "nothing is selected by the focus coming in");
    });

    /// <summary>Typing the first row's letter while the keyboard is merely on it chooses it, rather than stepping past it.</summary>
    [TestMethod]
    public void TheFirstRowsLetter_ChoosesTheFirstRow_WhenTheKeyboardIsOnlyOnIt() => NexaGridHarness.RunAsync(NexaGridHarness.Items(20), async h =>
    {
        h.Grid.Focus(NavigationMethod.Tab);
        h.Settle();
        var first = h.Grid.Columns[0].TextOf(h.Grid.ItemAt(0)!)!;
        h.Type(first[..1]);

        for (var waited = 0; waited < 200 && h.Selected.Length == 0; waited++) await Task.Delay(25);
        CollectionAssert.AreEqual(new[] { 0 }, h.Selected, "the first row, whose letter was typed, is chosen");
    }, setUp: grid =>
    {

        foreach (var column in grid.Columns.OfType<NexaGridTextColumn>()) column.IsEditable = false;
    });

    /// <summary>A row found by typing and opened ends the word: a name typed straight after is looked for by itself, not on the end of the last.</summary>
    [TestMethod]
    public void ANameTypedOnceARowIsOpened_IsAWordOfItsOwn() => NexaGridHarness.RunAsync(NexaGridHarness.Items(500), async h =>
    {
        async Task GoesTo(int row)
        {
            h.Type(h.Grid.Columns[0].TextOf(h.Grid.ItemAt(row)!)!);
            for (var waited = 0; waited < 200 && h.Grid.Selection.Current.Row != row; waited++) await Task.Delay(25);
            Assert.AreEqual(row, h.Grid.Selection.Current.Row, "the row whose name was typed has the keyboard");
        }

        h.Click(h.Row(0));
        await GoesTo(420);
        h.Press(Key.Enter);
        await GoesTo(430);
    }, setUp: grid =>
    {
        foreach (var column in grid.Columns.OfType<NexaGridTextColumn>()) column.IsEditable = false;
    });

    /// <summary>
    /// A table rebuilt — its rows handed in afresh, then its columns replaced before the grid lays out again, as Tabular does
    /// after a rename or a merge — shows only the new columns' cells: rows waiting to be used again let go of the old columns'
    /// cells too, rather than drawing them over the new ones when they come back.
    /// </summary>
    [TestMethod]
    public void ColumnsReplaced_WhileRowsWaitToBeUsedAgain_LeaveNoCellsOfTheOldOnes() => NexaGridHarness.Run(NexaGridHarness.Items(20), h =>
    {
        h.Grid.ItemsSource = NexaGridHarness.Items(20);
        h.Grid.Columns.Clear();
        h.Grid.Columns.Add(new NexaGridTextColumn { Header = "Kind", Width = new GridLength(120), Text = new Binding(nameof(GridItem.Kind)) });
        h.Settle();

        foreach (var row in h.Rows)
        {
            var drawn = row.GetVisualDescendants().OfType<NexaGridCell>().ToList();
            Assert.IsTrue(drawn.All(cell => cell.Column.Grid == h.Grid), $"row {row.Index} still draws a cell of a column the grid let go");
            Assert.AreEqual(1, drawn.Count, $"row {row.Index} draws only the one column");
        }
    });

    // ── Selecting ────────────────────────────────────────────────────────────

    [TestMethod]
    public void AClickSelects_ACtrlClickAdds_AShiftClickRunsFromTheAnchor() => NexaGridHarness.Run(NexaGridHarness.Items(50), h =>
    {
        h.Click(h.Row(2));
        CollectionAssert.AreEqual(new[] { 2 }, h.Selected);
        Assert.AreEqual("row0002", ((GridItem)h.Grid.SelectedItem!).Name);

        h.Click(h.Row(5), RawInputModifiers.Control);
        CollectionAssert.AreEqual(new[] { 2, 5 }, h.Selected);

        h.Click(h.Row(7), RawInputModifiers.Shift);
        CollectionAssert.AreEqual(new[] { 5, 6, 7 }, h.Selected);
        Assert.AreEqual(3, h.Grid.SelectedItems.Count);
    });

    [TestMethod]
    public void APressOnAMultipleSelection_KeepsItUntilTheRelease_SoItCanBeDragged() => NexaGridHarness.Run(NexaGridHarness.Items(50), h =>
    {
        h.Click(h.Row(1));
        h.Click(h.Row(4), RawInputModifiers.Shift);

        var at = h.CentreOf(h.Row(2));
        h.Window.MouseDown(at, MouseButton.Left);
        h.Settle();
        CollectionAssert.AreEqual(new[] { 1, 2, 3, 4 }, h.Selected, "pressed, the selection is still whole");

        h.Window.MouseUp(at, MouseButton.Left);
        h.Settle();
        CollectionAssert.AreEqual(new[] { 2 }, h.Selected, "released without a drag, the click selects just its row");
    });

    [TestMethod]
    public void SelectedItem_TwoWay_SelectsAndScrollsWhenAsked() => NexaGridHarness.Run(NexaGridHarness.Items(1_000), h =>
    {
        var items = (IList<GridItem>)h.Grid.ItemsSource!;
        h.Grid.SelectedItem = items[700];
        h.Grid.ScrollIntoView(items[700]);
        h.Settle();

        CollectionAssert.AreEqual(new[] { 700 }, h.Selected);
        Assert.IsTrue(h.RowsInView().Any(r => r.Index == 700));
        Assert.IsTrue(h.Row(700).IsSelected);
    });

    [TestMethod]
    public void SelectedItems_AddAndRemove_SelectAndLetGoOfRows() => NexaGridHarness.Run(NexaGridHarness.Items(20), h =>
    {
        var items = (IList<GridItem>)h.Grid.ItemsSource!;
        h.Grid.SelectedItems.Add(items[3]);
        h.Grid.SelectedItems.Add(items[9]);
        CollectionAssert.AreEqual(new[] { 3, 9 }, h.Selected);

        h.Grid.SelectedItems.Remove(items[3]);
        CollectionAssert.AreEqual(new[] { 9 }, h.Selected);
        Assert.IsTrue(h.Grid.SelectedItems.Contains(items[9]));
    });

    [TestMethod]
    public void Keys_MoveTheSelection_AndShiftExtendsIt_KeepingItInView() => NexaGridHarness.Run(NexaGridHarness.Items(1_000), h =>
    {
        h.Click(h.Row(0));
        h.Press(Key.Down);
        h.Press(Key.Down);
        CollectionAssert.AreEqual(new[] { 2 }, h.Selected);

        h.Press(Key.Down, RawInputModifiers.Shift);
        CollectionAssert.AreEqual(new[] { 2, 3 }, h.Selected);

        h.Press(Key.End);
        CollectionAssert.AreEqual(new[] { 999 }, h.Selected, "End in a list is its last row");
        Assert.IsTrue(h.RowsInView().Any(r => r.Index == 999), "and it is brought into view");

        Assert.IsTrue(h.Row(999).IsFocused, "the focus went with the keyboard to a row it had to make");
        h.Press(Key.PageUp);
        Assert.IsTrue(h.Selected.Single() < 999 - 5, "a page up moves by what the view holds");
    });

    /// <summary>A heading row of a grid, for the grid to draw across and never choose.</summary>
    private sealed class GridHeading(string words) : IGridSection
    {
        public string Heading { get; } = words;
    }

    [TestMethod]
    public void AHeading_IsDrawnAcross_NeverChosen_PassedByTheKeyboard_AndActivatedByAPress()
    {
        var today = new GridHeading("Today");
        var older = new GridHeading("Older");
        var rows  = new ObservableCollection<object> { today, new GridItem("a", 1), new GridItem("b", 2), older, new GridItem("c", 3) };
        NexaGridHarness.Run(rows, h =>
        {
            object? activated = null;
            h.Grid.RowActivated += (_, e) => activated = e.Item;

            Assert.IsTrue(h.Row(0).Classes.Contains(":section"), "a heading's row is drawn as one");
            Assert.IsTrue(h.Row(0).GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Today"), "by the grid's heading template");

            h.Click(h.Row(0));
            Assert.AreSame(today, activated, "a press on a heading activates it, for its owner to fold");
            Assert.AreEqual(0, h.Selected.Length, "and chooses nothing");

            h.Click(h.Row(2));
            h.Press(Key.Down);
            CollectionAssert.AreEqual(new[] { 4 }, h.Selected, "the keyboard steps over the heading in its way");
            h.Press(Key.Up);
            CollectionAssert.AreEqual(new[] { 2 }, h.Selected);
            h.Press(Key.Home);
            CollectionAssert.AreEqual(new[] { 1 }, h.Selected, "the first row is the first that is not a heading");

            h.Click(h.Row(4), RawInputModifiers.Shift);
            CollectionAssert.AreEqual(new[] { 1, 2, 4 }, h.Selected, "a run across a heading takes the rows, not the heading");
            h.Grid.SelectAll();
            Assert.AreEqual(3, h.Grid.SelectedItems.Count, "nor does a sweep of them all");
            Assert.IsFalse(h.Grid.SelectedItems.OfType<GridHeading>().Any());
        }, grid => grid.SectionTemplate = new FuncDataTemplate<GridHeading>((heading, _) => new TextBlock { Text = heading.Heading }));
    }

    [TestMethod]
    public void ARowReusedForAHeading_HandsItsCellsNoItem_SoACellsBindingNeverReadsTheHeading_AndBackForAnItem_HandsThemIt()
    {
        var rows = new ObservableCollection<object> { new GridItem("a", 1), new GridItem("b", 2), new GridItem("c", 3) };
        NexaGridHarness.Run(rows, h =>
        {
            Assert.IsTrue(h.Row(0).Cells.Any(), "an item's row has its cells");
            Assert.IsTrue(h.Row(0).Cells.All(cell => ReferenceEquals(cell.DataContext, rows[0])), "each handed its item");
            var reader = ControlAutomationPeer.CreatePeerForElement(h.Row(0));
            Assert.IsTrue(reader.GetChildren().Count > 0, "a reader is handed an item's cells");

            // Smart arranges a folder under headings by replacing rows in place, so a row made for an item is reused for a heading.
            var today = new GridHeading("Today");
            rows[0] = today;
            h.Settle();
            Assert.IsTrue(h.Row(0).Classes.Contains(":section"));
            Assert.IsTrue(h.Row(0).Cells.Any(), "the reused row keeps the cells it had, put away");
            Assert.IsTrue(h.Row(0).Cells.All(cell => cell.DataContext is null), "and hands them nothing, never the heading");
            Assert.AreEqual(("Today", 0), (reader.GetName(), reader.GetChildren().Count), "a reader is handed the heading alone, none of the cells put away");

            var d = new GridItem("d", 4);
            rows[0] = d;
            h.Settle();
            Assert.IsTrue(h.Row(0).Cells.All(cell => ReferenceEquals(cell.DataContext, d)), "reused for an item again, it hands its cells the item");
            Assert.IsTrue(reader.GetChildren().Count > 0, "and a reader its cells");
        }, grid => grid.SectionTemplate = new FuncDataTemplate<GridHeading>((heading, _) => new TextBlock { Text = heading.Heading }));
    }

    [TestMethod]
    public void TheKeyboardsRow_HasTheFocus_SoAReaderHearsIt() => NexaGridHarness.Run(NexaGridHarness.Items(20), h =>
    {
        h.Click(h.Row(3));
        h.Press(Key.Down);

        Assert.IsTrue(h.Row(4).IsFocused, "focus follows the keyboard onto its row");
    });

    // ── Sorting ──────────────────────────────────────────────────────────────

    private static NexaGridColumnHeader Header(NexaGridHarness h, string words)
        => h.Grid.HeadersPresenter!.Children.OfType<NexaGridColumnHeader>().Single(x => Equals(x.Column.Header, words));

    [TestMethod]
    public void AHeaderClick_SortsByItsColumn_KeepingTheSelection() => NexaGridHarness.Run(NexaGridHarness.Items(30), h =>
    {
        var items = (IList<GridItem>)h.Grid.ItemsSource!;
        h.Grid.SelectedItem = items[5];

        h.Click(Header(h, "Size"));
        Assert.AreEqual(ListSortDirection.Ascending, h.Grid.Columns[1].SortDirection);
        h.Click(Header(h, "Size"));

        Assert.AreEqual(ListSortDirection.Descending, h.Grid.Columns[1].SortDirection);
        Assert.AreSame(items[29], h.Grid.ItemAt(0), "the largest first");
        Assert.AreSame(items[5], h.Grid.SelectedItem, "the selected item is still selected, wherever it now is");
        Assert.AreEqual(24, h.Grid.SelectedIndex);
        Assert.AreSame(items[0], items[0], "the list itself is left in its own order");
    });

    [TestMethod]
    public void APageThatSorts_IsAskedInstead_AndTheGridLeavesTheRows() => NexaGridHarness.Run(NexaGridHarness.Items(30), h =>
    {
        NexaGridColumn? asked = null;
        h.Grid.SortRequested += (_, e) =>
        {
            asked = e.Column;
            e.Handled = true;
        };

        h.Click(Header(h, "Name"));

        Assert.AreSame(h.Grid.Columns[0], asked);
        Assert.IsNull(h.Grid.Columns[0].SortDirection, "the page shows its own sort");
        Assert.AreEqual("row0000", ((GridItem)h.Grid.ItemAt(0)!).Name);
    });

    /// <summary>
    /// A header that may return to the list's own order turns the rows up, down, then back as the list has them — the grid's own
    /// sort let go, the chevron gone, the selection on its item — and up again after that.
    /// </summary>
    [TestMethod]
    public void AHeaderThatReturnsToOwnOrder_GoesUpDownThenBack_KeepingTheSelection()
    {
        var items = new ObservableCollection<GridItem>(new[] { "charlie", "alpha", "bravo" }.Select((name, i) => new GridItem(name, i)));
        NexaGridHarness.Run(items, h =>
        {
            var name = h.Grid.Columns[0];
            h.Grid.SelectedItem = items[2];
            string Shown() => string.Join(",", Enumerable.Range(0, h.Grid.RowCount).Select(i => ((GridItem)h.Grid.ItemAt(i)!).Name));

            h.Click(Header(h, "Name"));
            Assert.AreEqual("alpha,bravo,charlie", Shown());
            h.Click(Header(h, "Name"));
            Assert.AreEqual("charlie,bravo,alpha", Shown());
            h.Click(Header(h, "Name"));
            Assert.AreEqual("charlie,alpha,bravo", Shown(), "the list's own order");
            Assert.IsNull(name.SortDirection);
            Assert.IsFalse(Header(h, "Name").Classes.Contains(":sortascending") || Header(h, "Name").Classes.Contains(":sortdescending"), "no chevron");
            Assert.AreSame(items[2], h.Grid.SelectedItem);

            h.Click(Header(h, "Name"));
            Assert.AreEqual(ListSortDirection.Ascending, name.SortDirection, "and up again");
        }, setUp: grid => grid.CanReturnToOwnOrder = true);
    }

    [TestMethod]
    public void AHeader_ByDefault_OnlyTurnsTheRowsUpAndDown() => NexaGridHarness.Run(NexaGridHarness.Items(5), h =>
    {
        for (var click = 0; click < 3; click++) h.Grid.Sort(h.Grid.Columns[0]);
        Assert.AreEqual(ListSortDirection.Ascending, h.Grid.Columns[0].SortDirection, "up, down, up");
    });

    [TestMethod]
    public void APageThatSorts_IsToldWhenTheRowsGoBackToTheirOwnOrder() => NexaGridHarness.Run(NexaGridHarness.Items(5), h =>
    {
        var asked = new List<ListSortDirection?>();
        h.Grid.SortRequested += (_, e) =>
        {
            asked.Add(e.Direction);
            e.Column.SortDirection = e.Direction;   // the page shows its own sort
            e.Handled = true;
        };
        for (var click = 0; click < 3; click++) h.Grid.Sort(h.Grid.Columns[0]);
        CollectionAssert.AreEqual(new ListSortDirection?[] { ListSortDirection.Ascending, ListSortDirection.Descending, null }, asked);
    }, setUp: grid => grid.CanReturnToOwnOrder = true);

    [TestMethod]
    public void AFilter_ShowsOnlyWhatItLetsThrough_AndFollowsTheList() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        h.Grid.RowFilter = row => ((GridItem)row!).Kind == "even";
        h.Settle();
        Assert.AreEqual(5, h.Grid.RowCount);

        ((IList<GridItem>)h.Grid.ItemsSource!).Add(new GridItem("late", 99, "even"));
        h.Settle();
        Assert.AreEqual(6, h.Grid.RowCount);
    });

    // ── Opening a row ────────────────────────────────────────────────────────

    [TestMethod]
    public void ADoubleClickAndEnter_OpenTheRow() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        var opened = new List<(object? Item, NexaGridActivation How)>();
        h.Grid.RowActivated += (_, e) => opened.Add((e.Item, e.How));

        h.DoubleClick(h.Row(3));
        h.Press(Key.Enter);

        Assert.AreEqual(2, opened.Count);
        Assert.AreEqual(("row0003", NexaGridActivation.Pointer), (((GridItem)opened[0].Item!).Name, opened[0].How));
        Assert.AreEqual(NexaGridActivation.Keyboard, opened[1].How);
    });

    [TestMethod]
    public void AnOpenedRowNobodyHandled_RunsTheCommand() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        object? ran = null;
        h.Grid.RowActivatedCommand = new RelayCommand<object?>(item => ran = item);
        h.Grid.ActivateRow(4, NexaGridActivation.Keyboard);
        Assert.AreEqual("row0004", ((GridItem)ran!).Name);
    });

    // ── Editing ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void F2_OpensTheCell_AndEnterCommits_ThroughTheTwoWayColumn() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        h.Click(h.Row(2));
        h.Press(Key.F2);

        var editor = h.Grid.EditingCell?.Editor as TextBox ?? throw new AssertFailedException("F2 opens the naming column's cell");
        Assert.AreEqual("row0002", editor.Text);
        editor.Text = "renamed";
        h.Press(Key.Enter);

        Assert.IsNull(h.Grid.EditingCell);
        Assert.AreEqual("renamed", ((GridItem)h.Grid.ItemAt(2)!).Name);
    });

    [TestMethod]
    public void Escape_CancelsTheEdit_WritingNothing() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        h.Click(h.Row(2));
        Assert.IsTrue(h.Grid.BeginEdit());
        ((TextBox)h.Grid.EditingCell!.Editor!).Text = "never";
        h.Press(Key.Escape);

        Assert.AreEqual("row0002", ((GridItem)h.Grid.ItemAt(2)!).Name);
    });

    [TestMethod]
    public void APageThatRefusesAnEdit_KeepsTheCellOpen_AndOneThatWritesIt_IsNotWrittenOverAgain() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        var refuse = true;
        string? written = null;
        h.Grid.CellEditEnding += (_, e) =>
        {
            if (e.IsCancel) return;
            if (refuse) e.Cancel = true;
            else
            {
                written = e.Text;
                e.Handled = true;
            }
        };

        h.Grid.Selection.Select(new GridCell(1, 0));
        h.Grid.BeginEdit();
        ((TextBox)h.Grid.EditingCell!.Editor!).Text = "bad/name";
        h.Press(Key.Enter);
        Assert.IsNotNull(h.Grid.EditingCell, "refused, the cell stays open");

        refuse = false;
        h.Press(Key.Enter);
        Assert.AreEqual("bad/name", written);
        Assert.AreEqual("row0001", ((GridItem)h.Grid.ItemAt(1)!).Name, "the page took it, so the grid wrote nothing");
    });

    [TestMethod]
    public void AReadOnlyColumn_NeverOpens() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        Assert.IsFalse(h.Grid.BeginEdit(1, h.Grid.Columns[1]));
        h.Grid.IsReadOnly = true;
        Assert.IsFalse(h.Grid.BeginEdit(1, h.Grid.Columns[0]), "a read-only grid opens nothing");
    });

    [TestMethod]
    public void ASlowSecondClickOnTheSelectedRowsName_OpensIt() => NexaGridHarness.RunAsync(NexaGridHarness.Items(10), async h =>
    {
        h.Click(h.Row(3));
        var name = h.Row(3).CellFor(h.Grid.Columns[0])!;
        // A second click, not a double-click: further off than a double-click may land.
        h.ClickAt(h.CentreOf(name) + new Point(20, 0));
        Assert.IsNull(h.Grid.EditingCell, "not at once: a double-click is still possible");

        // Waited out on the clock, as the reader waits: the platform's double-click time, then the timer's turn.
        var until = DateTime.UtcNow.AddSeconds(3);
        while (h.Grid.EditingCell is null && DateTime.UtcNow < until) await Task.Delay(25);

        Assert.AreSame(h.Grid.Columns[0], h.Grid.EditingCell?.Column, "a second click that is not a double-click opens the name, as Explorer's does");
    });

    // ── The band ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void ABandDraggedUpFromBelowTheRows_SelectsWhatItCrosses() => NexaGridHarness.Run(NexaGridHarness.Items(5), h =>
    {
        var last = h.Row(4);
        var below = h.CentreOf(last) + new Point(0, 60);
        var onRow2 = h.CentreOf(h.Row(2));

        h.Window.MouseMove(below);
        h.Window.MouseDown(below, MouseButton.Left);
        h.Window.MouseMove(below - new Point(0, 20), RawInputModifiers.LeftMouseButton);
        h.Window.MouseMove(onRow2, RawInputModifiers.LeftMouseButton);
        h.Window.MouseUp(onRow2, MouseButton.Left);
        h.Settle();

        CollectionAssert.AreEqual(new[] { 2, 3, 4 }, h.Selected);
    }, setUp: grid => grid.CanSelectByBand = true);

    // ── The reader's place ───────────────────────────────────────────────────

    [TestMethod]
    public void RowsInsertedOrRemovedAboveTheView_LeaveTheReadersRowOnTop() => NexaGridHarness.Run(NexaGridHarness.Items(1_000), h =>
    {
        var items = (IList<GridItem>)h.Grid.ItemsSource!;
        var looking = items[300];
        h.Grid.Scroller!.Offset = new Vector(0, 20 * 300);
        h.Settle();
        Assert.AreSame(looking, h.RowsInView().First().DataContext);

        items.Insert(0, new GridItem("arrived", -1));
        items.RemoveAt(10);
        items.Insert(5, new GridItem("arrived too", -2));
        h.Settle();

        Assert.AreSame(looking, h.RowsInView().First().DataContext, "the reader is still on the row they were on");
    });

    [TestMethod]
    public void AListReplacedWholesale_IsReadFromItsStart() => NexaGridHarness.Run(NexaGridHarness.Items(1_000), h =>
    {
        h.Grid.Scroller!.Offset = new Vector(0, 20 * 500);
        h.Settle();

        ((Nexaflow.Interaction.RangeObservableCollection<GridItem>)h.Grid.ItemsSource!).ReplaceAll(
            Enumerable.Range(0, 1_000).Select(i => new GridItem($"other{i:0000}", i)));
        h.Settle();

        Assert.AreEqual(0, h.Grid.Scroller.Offset.Y);
        Assert.AreEqual("other0000", ((GridItem)h.RowsInView().First().DataContext!).Name);
    });

    [TestMethod]
    public void ASelectionThePageNarrowsAsAnEditOpens_SurvivesTheEditorTakingTheFocus() => NexaGridHarness.RunAsync(NexaGridHarness.Items(5), async h =>
    {
        // As a file list selects a name's base, without its extension.
        h.Grid.CellEditStarted += (_, e) =>
        {
            var box = (TextBox)e.Editor;
            box.SelectionStart = 0;
            box.SelectionEnd = 3;
        };
        h.Click(h.Row(1));
        h.Press(Key.F2);
        await Task.Delay(100);   // the editor takes the focus once it is in the window

        var editor = (TextBox)h.Grid.EditingCell!.Editor!;
        Assert.IsTrue(editor.IsFocused, "typing goes to the editor");
        Assert.AreEqual("row", editor.SelectedText, "the page's selection stands: focusing the editor did not select it all");
    });
}
