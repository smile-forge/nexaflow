using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Nexaflow.Interaction.Grid;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Tables;

/// <summary>
/// What a grid decides without drawing anything: which indexes are selected and how that follows the list, where each row
/// stands when only some were ever measured, how wide each column is drawn, where a key lands, and the rows as filtered and
/// sorted. These are the ways such a grid goes wrong — a selection that drifts onto the wrong rows when one is inserted above
/// it, a scroll position that jumps when a tall row comes into view, a star column squeezed to nothing, a sort that shuffles
/// equal rows, a filter that says Reset for every change.
/// </summary>
[TestClass]
[CoversNode("nexa-grid")]
public class GridModelTests
{
    // ── IndexRanges ──────────────────────────────────────────────────────────

    [TestMethod]
    public void Ranges_MergeWhatTouches_AndCountEveryIndexOnce()
    {
        var set = new IndexRanges();
        set.Add(1, 2);
        set.Add(3, 4);
        set.Add(10);
        set.Add(2, 3);

        CollectionAssert.AreEqual(new[] { new IndexRange(1, 4), new IndexRange(10, 10) }, set.Runs.ToArray());
        Assert.AreEqual(5, set.Count);
    }

    [TestMethod]
    public void Ranges_RemovingInsideARun_SplitsIt()
    {
        var set = new IndexRanges();
        set.Add(0, 9);
        set.Remove(4, 5);

        CollectionAssert.AreEqual(new[] { new IndexRange(0, 3), new IndexRange(6, 9) }, set.Runs.ToArray());
        Assert.AreEqual(8, set.Count);
    }

    [TestMethod]
    public void Ranges_FollowAnInsertAbove_AndARemovalThatClosesTheGap()
    {
        var set = new IndexRanges();
        set.Add(5, 6);
        set.Add(9);
        set.Inserted(0, 2);
        CollectionAssert.AreEqual(new[] { new IndexRange(7, 8), new IndexRange(11, 11) }, set.Runs.ToArray(), "everything moves down");

        set.Removed(9, 2);
        CollectionAssert.AreEqual(new[] { new IndexRange(7, 9) }, set.Runs.ToArray(), "the row after the removed two moved up to meet the run");
    }

    [TestMethod]
    public void Ranges_AnInsertInsideARun_IsNotSelected()
    {
        var set = new IndexRanges();
        set.Add(0, 3);
        set.Inserted(2, 1);

        Assert.IsFalse(set.Contains(2), "a row arriving inside a selection did not ask to be selected");
        Assert.IsTrue(set.Contains(4));
    }

    // ── RowExtents ───────────────────────────────────────────────────────────

    [TestMethod]
    public void FixedRows_AreExactArithmetic()
    {
        var rows = new RowExtents(28);
        rows.Reset(1_000_000);

        Assert.AreEqual(28_000_000, rows.Total);
        Assert.AreEqual(28 * 500_000, rows.Top(500_000));
        Assert.AreEqual(500_000, rows.IndexAt(28 * 500_000 + 3));
    }

    [TestMethod]
    public void MeasuredRows_CorrectOnlyWhatComesAfterThem()
    {
        var rows = new RowExtents(double.NaN);
        rows.Reset(100);
        rows.Measured(0, 20);    // sets the estimate every unmeasured row is taken for
        rows.Measured(5, 50);

        Assert.AreEqual(20, rows.Estimate);
        Assert.AreEqual(100, rows.Top(5), "rows above the tall one stand where they were");
        Assert.AreEqual(150, rows.Top(6), "the rows below it move down by what it added");
        Assert.AreEqual(100 * 20 + 30, rows.Total);
        Assert.AreEqual(5, rows.IndexAt(149));
        Assert.AreEqual(6, rows.IndexAt(150));
    }

    [TestMethod]
    public void MeasuredRows_KeepTheirMeasureAcrossAnInsertAbove()
    {
        var rows = new RowExtents(double.NaN);
        rows.Reset(10);
        rows.Measured(0, 20);
        rows.Measured(3, 60);
        rows.Inserted(0, 2);

        Assert.AreEqual(60, rows.Height(5), "the tall row is now two further down, and still tall");
        Assert.AreEqual(20, rows.Height(3));
    }

    // ── GridSelection ────────────────────────────────────────────────────────

    private static GridSelection Rows(int count, GridSelectionMode mode = GridSelectionMode.Extended)
    {
        var selection = new GridSelection { Mode = mode };
        selection.RowsReset(count);
        selection.ColumnsReset(3);
        return selection;
    }

    [TestMethod]
    public void AClick_SelectsJustThat_ACtrlClickAdds_AShiftClickRunsFromTheAnchor()
    {
        var selection = Rows(20);
        selection.Select(new GridCell(2, 0));
        selection.Toggle(new GridCell(5, 0));
        Assert.AreEqual(2, selection.Rows.Count);

        selection.ExtendTo(new GridCell(8, 0));
        CollectionAssert.AreEqual(new[] { 5, 6, 7, 8 }, selection.Rows.Indexes().ToArray(), "Shift redraws from the anchor, the last Ctrl-click");

        selection.ExtendTo(new GridCell(3, 0), adding: true);
        CollectionAssert.AreEqual(new[] { 3, 4, 5, 6, 7, 8 }, selection.Rows.Indexes().ToArray());
    }

    [TestMethod]
    public void SingleMode_HoldsOneWhateverTheGesture()
    {
        var selection = Rows(10, GridSelectionMode.Single);
        selection.Select(new GridCell(1, 0));
        selection.Toggle(new GridCell(4, 0));
        selection.ExtendTo(new GridCell(7, 0));
        selection.SelectAll();

        CollectionAssert.AreEqual(new[] { 7 }, selection.Rows.Indexes().ToArray());
    }

    [TestMethod]
    public void TheSelection_FollowsItsRows_AsRowsAreInsertedRemovedAndMoved()
    {
        var selection = Rows(10);
        selection.Select(new GridCell(4, 0));
        selection.Toggle(new GridCell(6, 0));

        selection.RowsInserted(0, 1);
        CollectionAssert.AreEqual(new[] { 5, 7 }, selection.Rows.Indexes().ToArray());
        Assert.AreEqual(7, selection.Current.Row, "the keyboard moves with its row");

        selection.RowsRemoved(5, 1);
        CollectionAssert.AreEqual(new[] { 6 }, selection.Rows.Indexes().ToArray(), "a removed row leaves the selection");

        selection.RowMoved(6, 0);
        CollectionAssert.AreEqual(new[] { 0 }, selection.Rows.Indexes().ToArray());
    }

    [TestMethod]
    public void AReset_ForgetsEverything_AndSaysSoOnce()
    {
        var selection = Rows(10);
        selection.Select(new GridCell(3, 1));
        var raised = 0;
        selection.Changed += (_, _) => raised++;

        selection.RowsReset(50);

        Assert.IsTrue(selection.IsEmpty);
        Assert.IsTrue(selection.Current.IsNone);
        Assert.AreEqual(1, raised);
    }

    [TestMethod]
    public void ADeferredBatch_IsOneChange()
    {
        var selection = Rows(100);
        var raised = 0;
        selection.Changed += (_, _) => raised++;

        using (selection.Defer())
            for (var i = 0; i < 50; i++) selection.AddRow(i);

        Assert.AreEqual(1, raised);
        Assert.AreEqual(50, selection.Rows.Count);
    }

    [TestMethod]
    public void Cells_AToggledCellLeavesTheBlockAroundIt()
    {
        var selection = new GridSelection { Unit = GridSelectionUnit.Cell };
        selection.RowsReset(5);
        selection.ColumnsReset(5);
        selection.Select(new GridCell(0, 0));
        selection.ExtendTo(new GridCell(2, 2));
        selection.Toggle(new GridCell(1, 1));

        Assert.IsFalse(selection.IsCellSelected(1, 1));
        foreach (var (row, column) in new[] { (0, 0), (0, 2), (1, 0), (1, 2), (2, 1), (2, 2) })
            Assert.IsTrue(selection.IsCellSelected(row, column), $"({row},{column}) stays");
    }

    [TestMethod]
    public void Columns_AreSelectedByIndex_AndARowResetLeavesThem()
    {
        var selection = new GridSelection { Unit = GridSelectionUnit.Column };
        selection.ColumnsReset(6);
        selection.RowsReset(0);
        selection.Select(new GridCell(-1, 1));
        selection.ExtendTo(new GridCell(-1, 3));
        selection.RowsReset(1000);

        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, selection.Columns.Indexes().ToArray(),
            "a window of rows read afresh says nothing about which columns were picked");
    }

    // ── GridNavigation ───────────────────────────────────────────────────────

    [TestMethod]
    public void Keys_LandInsideTheGrid()
    {
        var from = new GridCell(5, 1);
        Assert.AreEqual(new GridCell(4, 1), GridNavigation.Target(from, GridMove.Up, 10, 3, 4, byRow: false));
        Assert.AreEqual(new GridCell(8, 1), GridNavigation.Target(from, GridMove.PageDown, 10, 3, 4, byRow: false), "a page keeps one row of the last in view");
        Assert.AreEqual(new GridCell(9, 1), GridNavigation.Target(new GridCell(8, 1), GridMove.PageDown, 10, 3, 4, byRow: false));
        Assert.AreEqual(new GridCell(0, 1), GridNavigation.Target(from, GridMove.RowStart, 10, 3, 4, byRow: true), "Home in a list is its first row");
        Assert.AreEqual(new GridCell(5, 0), GridNavigation.Target(from, GridMove.RowStart, 10, 3, 4, byRow: false), "and in a sheet its row's first cell");
        Assert.AreEqual(new GridCell(6, 0), GridNavigation.Target(new GridCell(5, 2), GridMove.Next, 10, 3, 4, byRow: false), "Tab wraps to the next row");
        Assert.AreEqual(new GridCell(9, 2), GridNavigation.Target(new GridCell(9, 2), GridMove.Next, 10, 3, 4, byRow: false), "and stops at the last cell");
    }

    [TestMethod]
    public void TheFirstKey_PutsTheKeyboardOnTheFirstRow()
        => Assert.AreEqual(new GridCell(0, 0), GridNavigation.Target(GridCell.None, GridMove.Down, 10, 3, 4, byRow: true));

    // ── ColumnWidths ─────────────────────────────────────────────────────────

    [TestMethod]
    public void StarColumns_ShareWhatTheFixedOnesLeave_ByWeight()
    {
        var widths = ColumnWidths.Resolve([ColumnSpec.Pixels(100), ColumnSpec.Star(1), ColumnSpec.Star(3)], 500);
        CollectionAssert.AreEqual(new double[] { 100, 100, 300 }, widths);
    }

    [TestMethod]
    public void AStarColumnHeldByItsMinimum_LeavesTheRestToTheOthers()
    {
        var widths = ColumnWidths.Resolve([ColumnSpec.Star(1, min: 280), ColumnSpec.Star(1)], 400);
        Assert.AreEqual(280, widths[0]);
        Assert.AreEqual(120, widths[1], 0.001);
    }

    [TestMethod]
    public void WithNoRoom_StarColumnsAreAsNarrowAsTheyMayBe_AndTheGridScrolls()
    {
        var widths = ColumnWidths.Resolve([ColumnSpec.Pixels(600), ColumnSpec.Star(2, min: 160)], 400);
        CollectionAssert.AreEqual(new double[] { 600, 160 }, widths);
    }

    [TestMethod]
    public void TheColumnsInView_AreThoseAnyPartOfWhichIsShown()
    {
        var offsets = ColumnWidths.Offsets([100, 100, 100, 100]);
        Assert.AreEqual(new IndexRange(1, 2), ColumnWidths.Visible(offsets, 150, 250));
        Assert.IsNull(ColumnWidths.Visible(offsets, 400, 500));
    }

    // ── RowProjection ────────────────────────────────────────────────────────

    private sealed record Row(string Name, int Size);

    [TestMethod]
    public void ASort_IsStable_AndAnInsertLandsWhereItSorts()
    {
        var source = new ObservableCollection<Row> { new("b", 2), new("a", 1), new("c", 2), new("d", 1) };
        using var shown = new RowProjection(source, order: new MemberPath(nameof(Row.Size)).Comparer(ascending: true));
        CollectionAssert.AreEqual(new[] { "a", "d", "b", "c" }, shown.Cast<Row>().Select(r => r.Name).ToArray(), "equal sizes keep the list's order");

        var said = new List<NotifyCollectionChangedEventArgs>();
        shown.CollectionChanged += (_, e) => said.Add(e);
        source.Add(new Row("e", 1));

        CollectionAssert.AreEqual(new[] { "a", "d", "e", "b", "c" }, shown.Cast<Row>().Select(r => r.Name).ToArray());
        Assert.AreEqual(NotifyCollectionChangedAction.Add, said.Single().Action, "an insert is an insert, not a Reset");
        Assert.AreEqual(2, said.Single().NewStartingIndex);
    }

    [TestMethod]
    public void AFilter_SaysEachChangeAtItsShownPlace()
    {
        var source = new ObservableCollection<Row> { new("a", 1), new("b", 2), new("c", 3), new("d", 4) };
        using var shown = new RowProjection(source, filter: row => ((Row)row!).Size % 2 == 0);
        var said = new List<NotifyCollectionChangedEventArgs>();
        shown.CollectionChanged += (_, e) => said.Add(e);

        source.RemoveAt(0);   // not shown: nothing to say
        source.RemoveAt(2);   // "d", shown second

        Assert.AreEqual(1, said.Count);
        Assert.AreEqual(NotifyCollectionChangedAction.Remove, said[0].Action);
        Assert.AreEqual(1, said[0].OldStartingIndex);
        CollectionAssert.AreEqual(new[] { "b" }, shown.Cast<Row>().Select(r => r.Name).ToArray());
    }

    [TestMethod]
    public void AMoveInTheListsOwnOrder_IsAMoveHereToo()
    {
        var source = new ObservableCollection<Row> { new("a", 1), new("b", 2), new("c", 3) };
        using var shown = new RowProjection(source, filter: _ => true);
        var said = new List<NotifyCollectionChangedEventArgs>();
        shown.CollectionChanged += (_, e) => said.Add(e);

        source.Move(0, 2);

        Assert.AreEqual(NotifyCollectionChangedAction.Move, said.Single().Action);
        CollectionAssert.AreEqual(new[] { "b", "c", "a" }, shown.Cast<Row>().Select(r => r.Name).ToArray());
    }

    // ── MarqueeRange ─────────────────────────────────────────────────────────

    [TestMethod]
    public void ABandBelowTheRows_StartsOnePastTheEnd_AndCoversTheTailDraggedUp()
    {
        var rows = new RowExtents(20);
        rows.Reset(10);

        Assert.AreEqual(10, MarqueeRange.IndexAt(rows, 250), "below the last row is one past the end, not the last row");
        Assert.AreEqual(new IndexRange(7, 9), MarqueeRange.Resolve(10, MarqueeRange.IndexAt(rows, 145), 10));
        Assert.IsNull(MarqueeRange.Resolve(10, 10, 10), "a band drawn wholly below the rows covers nothing");
    }

    [TestMethod]
    public void ABandCoversTheRunBetweenItsEnds_WhicheverWayItWasDragged()
    {
        Assert.AreEqual(new IndexRange(2, 6), MarqueeRange.Resolve(6, 2, 10));
        Assert.AreEqual(new IndexRange(2, 6), MarqueeRange.Resolve(2, 6, 10));
        Assert.AreEqual(new IndexRange(0, 9), MarqueeRange.Resolve(-3, 40, 10), "neither end runs off the list");
    }
}
