using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Nexaflow.Interaction.Grid;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Tables;

/// <summary>
/// What makes NexaGrid more than a list of rows: a sort or a filter handed to rows that order themselves; columns moved by a
/// header's drag or by keys, the cells sliding after them; rows moved the same way, the page carrying each move out; a row
/// found by typing its name; the selection copied as text a spreadsheet takes; a column fitted to its words; a row still being
/// read shown as such; and motion that follows the reader's own setting.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("nexa-grid")]
public class NexaGridDelightTests
{
    // ── Rows that order and filter themselves ────────────────────────────────

    /// <summary>A list that sorts and filters itself, as a window onto a file does: it says Reset when it has.</summary>
    private sealed class SelfOrdering : ObservableCollection<GridItem>, ISortableRows, IFilterableRows
    {
        private readonly List<GridItem> _own;

        public List<(string Key, bool Ascending)> Sorted { get; } = [];
        public int Restored { get; private set; }
        public Func<object?, bool>? Filter { get; private set; }

        public SelfOrdering(IEnumerable<GridItem> items) : base(items) => _own = [.. this];

        public void SortBy(string key, bool ascending)
        {
            Sorted.Add((key, ascending));
            var path = new MemberPath(key);
            var ordered = this.OrderBy(i => path.Read(i), Comparer<object?>.Create(MemberPath.CompareValues)).ToList();
            if (!ascending) ordered.Reverse();
            Refill(ordered);
        }

        public void RestoreOwnOrder()
        {
            Restored++;
            Refill(_own);
        }

        private void Refill(IEnumerable<GridItem> rows)
        {
            var copy = rows.ToList();
            Items.Clear();
            foreach (var item in copy) Items.Add(item);
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }

        public void FilterBy(Func<object?, bool>? shows) => Filter = shows;
    }

    [TestMethod]
    public void AListThatSortsItself_IsHandedTheSort_AndTheSelectionStaysOnItsItem()
    {
        var list = new SelfOrdering(Enumerable.Range(0, 20).Select(i => new GridItem($"row{i:0000}", i)));
        NexaGridHarness.Run(list, h =>
        {
            h.Grid.SelectedItem = list[3];
            var picked = list[3];
            h.Grid.Sort(h.Grid.Columns[1]);
            h.Grid.Sort(h.Grid.Columns[1]);

            CollectionAssert.AreEqual(new[] { ("Size", true), ("Size", false) }, list.Sorted);
            Assert.AreSame(list, h.Grid.Rows, "the grid shows the list itself, never a sorted copy of it");
            Assert.AreSame(picked, h.Grid.SelectedItem);
            Assert.AreEqual(ListSortDirection.Descending, h.Grid.Columns[1].SortDirection);
        });
    }

    [TestMethod]
    public void AListThatSortsItself_IsAskedForItsOwnOrder_OnTheThirdClick()
    {
        var list = new SelfOrdering(new[] { 3, 1, 2 }.Select(size => new GridItem($"row{size}", size)));
        NexaGridHarness.Run(list, h =>
        {
            var picked = list[1];
            h.Grid.SelectedItem = picked;
            for (var click = 0; click < 3; click++) h.Grid.Sort(h.Grid.Columns[1]);

            Assert.AreEqual(1, list.Restored);
            CollectionAssert.AreEqual(new[] { 3, 1, 2 }, list.Select(i => i.Size).ToArray(), "the list's own order");
            Assert.IsNull(h.Grid.Columns[1].SortDirection);
            Assert.AreSame(picked, h.Grid.SelectedItem, "the selection stays on its item");
        }, setUp: grid => grid.CanReturnToOwnOrder = true);
    }

    [TestMethod]
    public void AListThatFiltersItself_IsHandedTheFilter()
    {
        var list = new SelfOrdering(Enumerable.Range(0, 20).Select(i => new GridItem($"row{i:0000}", i)));
        NexaGridHarness.Run(list, h =>
        {
            Func<object?, bool> evens = row => ((GridItem)row!).Size % 2 == 0;
            h.Grid.RowFilter = evens;
            Assert.AreSame(evens, list.Filter);
            Assert.AreEqual(20, h.Grid.RowCount, "the list decides what it shows");
        });
    }

    [TestMethod]
    public void APathIsReadThroughEachStep_AndNothingWhereAStepHasNothing()
    {
        var path = new MemberPath("Name.Length");
        Assert.AreEqual(7, path.Read(new GridItem("row0001", 1)));
        Assert.IsNull(new MemberPath("Missing.Length").Read(new GridItem("x", 1)));
        Assert.IsNull(path.Read(null));
    }

    // ── Moving columns ───────────────────────────────────────────────────────

    private static NexaGridColumnHeader Header(NexaGridHarness h, string words)
        => h.Grid.HeadersPresenter!.Children.OfType<NexaGridColumnHeader>().Single(x => Equals(x.Column.Header, words));

    [TestMethod]
    public void AHeaderDraggedPastItsNeighbour_MovesItsColumn_AndSaysSo() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        var moved = new List<(int From, int To)>();
        h.Grid.ColumnMoved += (_, e) => moved.Add((e.From, e.To));

        var name = Header(h, "Name");
        var from = h.CentreOf(name);
        var past = h.CentreOf(Header(h, "Size")) + new Point(60, 0);
        h.Window.MouseDown(from, MouseButton.Left);
        h.Window.MouseMove(from + new Point(30, 0), RawInputModifiers.LeftMouseButton);
        h.Window.MouseMove(past, RawInputModifiers.LeftMouseButton);
        Assert.IsTrue(name.Classes.Contains(":dragging"), "the header lifts as it is dragged");
        h.Window.MouseUp(past, MouseButton.Left);
        h.Settle();

        Assert.AreEqual("Size,Name", string.Join(",", h.Grid.Columns.Select(c => (string)c.Header!)));
        CollectionAssert.AreEqual(new[] { (0, 1) }, moved);
        Assert.IsNull(h.Grid.Columns[1].SortDirection, "a drag is not a click: it did not sort");
    }, setUp: grid => grid.CanReorderColumns = true);

    [TestMethod]
    public void AHeaderDragCancelledWithEscape_LeavesTheColumnsAsTheyWere() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        h.Click(h.Row(0));
        var from = h.CentreOf(Header(h, "Name"));
        var past = h.CentreOf(Header(h, "Size")) + new Point(60, 0);
        h.Window.MouseDown(from, MouseButton.Left);
        h.Window.MouseMove(past, RawInputModifiers.LeftMouseButton);
        h.Press(Key.Escape);
        h.Window.MouseUp(past, MouseButton.Left);
        h.Settle();

        CollectionAssert.AreEqual(new[] { "Name", "Size" }, h.Grid.Columns.Select(c => (string)c.Header!).ToArray());
    }, setUp: grid => grid.CanReorderColumns = true);

    [TestMethod]
    public void CtrlShiftArrows_MoveTheKeyboardsColumn_AndAPageMayRefuse() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        h.Click(h.Row(1).CellFor(h.Grid.Columns[0])!);
        h.Press(Key.Right, RawInputModifiers.Control | RawInputModifiers.Shift);
        CollectionAssert.AreEqual(new[] { "Size", "Name" }, h.Grid.Columns.Select(c => (string)c.Header!).ToArray());
        Assert.AreEqual(1, h.Grid.Selection.Current.Column, "the keyboard went with its column");

        h.Grid.ColumnMoving += (_, e) => e.Cancel = true;
        h.Press(Key.Left, RawInputModifiers.Control | RawInputModifiers.Shift);
        CollectionAssert.AreEqual(new[] { "Size", "Name" }, h.Grid.Columns.Select(c => (string)c.Header!).ToArray());
    }, setUp: grid => grid.CanReorderColumns = true);

    // ── Moving rows ──────────────────────────────────────────────────────────

    [TestMethod]
    public void AltArrows_AskForTheKeyboardsRowToMove_AndThePagesMoveKeepsItSelected() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        var items = (ObservableCollection<GridItem>)h.Grid.ItemsSource!;
        h.Grid.RowMoveRequested += (_, e) =>
        {
            items.Move(e.From, e.To);
            e.Handled = true;
        };

        h.Click(h.Row(2));
        h.Press(Key.Down, RawInputModifiers.Alt);
        h.Press(Key.Down, RawInputModifiers.Alt);

        Assert.AreEqual("row0002", items[4].Name);
        Assert.AreSame(items[4], h.Grid.SelectedItem, "the moved row is still the one selected");
    }, setUp: grid => grid.CanReorderRows = true);

    [TestMethod]
    public void ARowDraggedBelowAnother_AsksToMoveThere_AndTheGridLeavesTheListAlone() => NexaGridHarness.Run(NexaGridHarness.Items(10), h =>
    {
        NexaGridRowMoveEventArgs? asked = null;
        h.Grid.RowMoveRequested += (_, e) => asked = e;

        var from = h.CentreOf(h.Row(1));
        var below3 = h.CentreOf(h.Row(3)) + new Point(0, 6);
        h.Window.MouseDown(from, MouseButton.Left);
        h.Window.MouseMove(from + new Point(0, 12), RawInputModifiers.LeftMouseButton);
        h.Window.MouseMove(below3, RawInputModifiers.LeftMouseButton);
        h.Window.MouseUp(below3, MouseButton.Left);
        h.Settle();

        Assert.IsNotNull(asked);
        Assert.AreEqual((1, 3), (asked.From, asked.To), "dropped below row 3, it lands where row 3 was");
        Assert.AreEqual("row0001", ((GridItem)h.Grid.ItemAt(1)!).Name, "unhandled, nothing moved");
    }, setUp: grid => grid.CanReorderRows = true);

    // ── Typing to find ───────────────────────────────────────────────────────

    [TestMethod]
    public void TypingAName_GoesToItsRow_AndALetterAgainStepsToTheNext()
    {
        var items = new ObservableCollection<GridItem>(
            new[] { "alpha", "bravo", "beta", "charlie", "bolt" }.Select((n, i) => new GridItem(n, i)));
        NexaGridHarness.Run(items, h =>
        {
            h.Click(h.Row(0));
            h.Type("b");
            Assert.AreEqual("bravo", ((GridItem)h.Grid.SelectedItem!).Name);
            h.Type("b");
            Assert.AreEqual("beta", ((GridItem)h.Grid.SelectedItem!).Name, "the same letter again steps on");

            Thread.Sleep(1100);   // past the pause that ends a word
            h.Type("ch");
            Assert.AreEqual("charlie", ((GridItem)h.Grid.SelectedItem!).Name);
        });
    }

    // ── Copying ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void TheSelection_CopiesAsTabSeparatedText_ARowALine() => NexaGridHarness.RunAsync(NexaGridHarness.Items(10), async h =>
    {
        h.Grid.Selection.Select(new GridCell(2, 0));
        h.Grid.Selection.ExtendTo(new GridCell(3, 0));
        Assert.AreEqual($"row0002\t2{Environment.NewLine}row0003\t3", await h.Grid.SelectionAsTextAsync());
    });

    [TestMethod]
    public void SelectedCells_CopyTheBlockTheySpan_AnUnpickedCellLeftEmpty() => NexaGridHarness.RunAsync(NexaGridHarness.Items(10), async h =>
    {
        h.Grid.SelectionUnit = GridSelectionUnit.Cell;
        h.Grid.Selection.Select(new GridCell(1, 0));
        h.Grid.Selection.Toggle(new GridCell(2, 1));
        Assert.AreEqual($"row0001\t{Environment.NewLine}\t2", await h.Grid.SelectionAsTextAsync());
    });

    [TestMethod]
    public void AValueWithATabOrALineBreak_StaysOneField()
    {
        var items = new ObservableCollection<GridItem> { new("two\tparts\r\nand lines", 1) };
        NexaGridHarness.RunAsync(items, async h =>
        {
            h.Grid.SelectedIndex = 0;
            Assert.AreEqual("two parts and lines\t1", await h.Grid.SelectionAsTextAsync());
        });
    }

    // ── Fitting a column ─────────────────────────────────────────────────────

    [TestMethod]
    public void AColumnFitted_IsAsWideAsItsWidestWords()
    {
        var items = new ObservableCollection<GridItem> { new("short", 1), new("a much, much longer name than the column holds", 2) };
        NexaGridHarness.Run(items, h =>
        {
            var name = h.Grid.Columns[0];
            Assert.AreEqual(160, name.ActualWidth, 0.5);
            h.Grid.AutoFit(name);
            h.Settle();
            Assert.IsTrue(name.ActualWidth > 200, $"fitted to its longest name, not {name.ActualWidth}");
            Assert.IsTrue(name.Width.IsAbsolute);
        }, width: 800);
    }

    // ── A row still being read ───────────────────────────────────────────────

    [TestMethod]
    public void ARowWithNoItemYet_ShowsAPlaceholder_NotBlankCells()
    {
        var items = new ObservableCollection<GridItem?> { new("here", 1), null, new("also here", 3) };
        NexaGridHarness.Run(items, h =>
        {
            var pending = h.Row(1);
            Assert.IsTrue(pending.Classes.Contains(":pending"));
            Assert.IsTrue(pending.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Placeholder").IsVisible);
            Assert.IsFalse(h.Row(0).Classes.Contains(":pending"));
        });
    }

    // ── Motion ───────────────────────────────────────────────────────────────

    [TestMethod]
    public void Motion_FollowsTheReadersSetting_Live() => NexaGridHarness.Run(NexaGridHarness.Items(5), h =>
    {
        Border Wash() => h.Row(0).GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Wash");
        Assert.IsNull(Wash().Transitions, "the harness has motion off: the wash snaps");

        try
        {
            MotionPolicy.Enabled = true;
            h.Settle();
            Assert.IsTrue(Wash().Transitions is { Count: > 0 }, "on, the wash fades");
        }
        finally
        {
            MotionPolicy.Enabled = false;
        }
        h.Settle();
        Assert.IsTrue(Wash().Transitions is null or { Count: 0 }, "and off again, live");
    });

    [TestMethod]
    public void ARowJoinsTheGridAsItsItem_NeverAsWhateverTheGridStandsFor()
    {
        // A row is its item's: a style or binding on the row reads the item, and a row still waiting for one reads nothing. Made new, it
        // must not stand for the grid's own data context — the page's view-model — even for the moment before its item arrives.
        var page = new object();
        var seen = new List<object?>();
        using var watch = StyledElement.DataContextProperty.Changed.AddClassHandler<NexaGridRow>((row, _) => seen.Add(row.DataContext));

        NexaGridHarness.Run(NexaGridHarness.Items(5), h =>
        {
            Assert.IsTrue(h.Rows.Length > 0, "rows were made");
            CollectionAssert.DoesNotContain(seen, page, "no row ever stood for the grid's data context");
        }, setUp: grid => grid.DataContext = page);
    }
}
