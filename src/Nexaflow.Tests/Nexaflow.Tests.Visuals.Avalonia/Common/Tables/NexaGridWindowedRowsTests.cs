using System.Collections;
using System.Collections.Specialized;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Nexaflow.Interaction.Grid;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Tables;

/// <summary>
/// A window onto more rows than a list can hold — two billion, as a large dataset has — holding a few and making the rest as they
/// are read. Every read through the list is counted, and a walk of it fails the test outright.
/// </summary>
internal class WindowedGridRows(int count) : IList, INotifyCollectionChanged, IWindowedRows
{
    /// <summary>How many rows it holds from the start, as a window first opened at the top does.</summary>
    public const int Held = 150;

    private readonly Dictionary<int, GridItem> _held = Enumerable.Range(0, Held).ToDictionary(i => i, ItemFor);

    /// <summary>A row's item, which knows its own row.</summary>
    public static GridItem ItemFor(int row) => new($"row{row:0000000000}", row);

    /// <summary>How many rows have been read through the list's indexer.</summary>
    public int Reads { get; private set; }

    /// <summary>Each run of rows a copy asked the list to read.</summary>
    public List<(int First, int Count)> RangesRead { get; } = [];

    /// <summary>The list reads the window at <paramref name="row"/>, and hands back its item.</summary>
    public GridItem Hold(int row) => _held[row] = ItemFor(row);

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    protected void SayReset() => CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));

    public virtual ValueTask<IReadOnlyList<object?>> ReadRowsAsync(int first, int count, CancellationToken ct)
    {
        RangesRead.Add((first, count));
        return new ValueTask<IReadOnlyList<object?>>([.. Enumerable.Range(first, count).Select(row => (object?)ItemFor(row))]);
    }

    public object? this[int index]
    {
        get
        {
            Reads++;
            return _held.GetValueOrDefault(index);
        }
        set => throw new NotSupportedException();
    }

    public int Count => count;

    // The list knows where an item is: it carries its row.
    public int IndexOf(object? value) => value is GridItem item && _held.TryGetValue(item.Size, out var held) && ReferenceEquals(held, item) ? item.Size : -1;

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public IEnumerator GetEnumerator() => throw new AssertFailedException("the grid walked a list holding a window of its rows");

    public void CopyTo(Array array, int index) => throw new AssertFailedException("the grid copied a list holding a window of its rows");

    public bool IsReadOnly => true;
    public bool IsFixedSize => true;
    public bool IsSynchronized => false;
    public object SyncRoot => this;
    public int Add(object? value) => throw new NotSupportedException();
    public void Clear() => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value) => throw new NotSupportedException();
    public void RemoveAt(int index) => throw new NotSupportedException();
}

/// <summary>A window that finds a row by how its name begins itself, answering where it is told to.</summary>
internal sealed class FindingWindowedGridRows(int count) : WindowedGridRows(count), IFindableRows
{
    public List<(string Key, string Prefix, int From)> Searches { get; } = [];

    public int Answer { get; set; } = -1;

    public Task<int> FindRowAsync(string key, string prefix, int from, CancellationToken ct)
    {
        Searches.Add((key, prefix, from));
        return Task.FromResult(Answer);
    }
}

/// <summary>A window that orders itself, saying Reset when it has.</summary>
internal sealed class SortingWindowedGridRows(int count) : WindowedGridRows(count), ISortableRows
{
    public List<(string Key, bool Ascending)> Sorted { get; } = [];

    public void SortBy(string key, bool ascending)
    {
        Sorted.Add((key, ascending));
        SayReset();
    }

    public int Restored { get; private set; }

    public void RestoreOwnOrder()
    {
        Restored++;
        SayReset();
    }
}

/// <summary>A window whose reads, after the first run, wait until the copy asking for them is stopped — a slow file.</summary>
internal sealed class SlowWindowedGridRows(int count) : WindowedGridRows(count)
{
    public override async ValueTask<IReadOnlyList<object?>> ReadRowsAsync(int first, int count, CancellationToken ct)
    {
        if (RangesRead.Count > 0) await Task.Delay(Timeout.Infinite, ct);
        return await base.ReadRowsAsync(first, count, ct);
    }
}

/// <summary>
/// NexaGrid over rows it does not hold: a window onto two billion, or a long list it walks a slice at a time. Nothing it does —
/// showing, placing an item, ordering, typing to find, copying — walks a window; a copy too large asks before going on.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("nexa-grid-windowed-rows")]
public class NexaGridWindowedRowsTests
{
    private const int TwoBillion = int.MaxValue;

    /// <summary>More than a screenful or two of rows would read, far fewer than a walk would.</summary>
    private const int ScreenfulsOfReads = 500;

    private static void AssertReadOnlyWhatIsShown(WindowedGridRows rows)
        => Assert.IsTrue(rows.Reads < ScreenfulsOfReads, $"{rows.Reads} rows read through the list, for what a screen shows");

    // ── Showing and finding a place ─────────────────────────────────────────

    [TestMethod]
    public void AWindowOntoTwoBillionRows_ShowsAndScrolls_ReadingOnlyWhatItShows()
    {
        var rows = new WindowedGridRows(TwoBillion);
        NexaGridHarness.Run(rows, h =>
        {
            Assert.AreEqual(TwoBillion, h.Grid.RowCount);
            h.Grid.ScrollIntoView(1_500_000_000);
            h.Settle();

            Assert.IsNotNull(h.Grid.RowAt(1_500_000_000), "the row scrolled to is made");
            AssertReadOnlyWhatIsShown(rows);
        });
    }

    [TestMethod]
    public void AnItemFarDown_IsPlacedByTheListItself_NotByAWalk()
    {
        var rows = new WindowedGridRows(TwoBillion);
        NexaGridHarness.Run(rows, h =>
        {
            h.Grid.SelectedItem = rows.Hold(1_000_000_000);

            Assert.AreEqual(1_000_000_000, h.Grid.SelectedIndex);
            AssertReadOnlyWhatIsShown(rows);
        });
    }

    [TestMethod]
    public void RowsSizedToTheirContent_TwoBillionLong_CostOnlyWhatIsMeasured()
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var rows = new RowExtents(double.NaN);
        rows.Reset(TwoBillion);
        rows.Measured(0, 30);               // the first row measured sets what every other is taken for
        rows.Measured(1_000_000_000, 50);   // twenty taller
        rows.Measured(5, 10);               // twenty shorter

        Assert.AreEqual(30.0 * 6 - 20, rows.Top(6), 1e-6);
        Assert.AreEqual(30.0 * 1_000_000_001, rows.Top(1_000_000_001), 1e-3, "the taller and the shorter cancel out below both");
        Assert.AreEqual(30.0 * TwoBillion, rows.Total, 1e-3);
        Assert.AreEqual(1_000_000_000, rows.IndexAt(rows.Top(1_000_000_000) + 40), "inside the taller row");
        Assert.IsTrue(GC.GetAllocatedBytesForCurrentThread() - before < 1_000_000, "no slot for every row");
    }

    // ── Ordering and filtering ──────────────────────────────────────────────

    [TestMethod]
    public void AWindowThatCannotOrderItself_IsLeftInItsOrder()
    {
        var rows = new WindowedGridRows(TwoBillion);
        NexaGridHarness.Run(rows, h =>
        {
            h.Grid.Sort(h.Grid.Columns[0]);
            h.Grid.RowFilter = _ => false;

            Assert.IsNull(h.Grid.Columns[0].SortDirection, "only the list could order rows it does not hold");
            Assert.IsNotInstanceOfType<RowProjection>(h.Grid.Rows, "the grid shows the list itself, never a projection of it");
            Assert.AreEqual(TwoBillion, h.Grid.RowCount, "nor filters it");
            AssertReadOnlyWhatIsShown(rows);
        });
    }

    [TestMethod]
    public void EveryRowSelected_StaysSelected_ThroughTheListsOwnSort_WithoutNamingEachItem()
    {
        var rows = new SortingWindowedGridRows(TwoBillion);
        NexaGridHarness.Run(rows, h =>
        {
            h.Grid.SelectAll();
            h.Grid.Sort(h.Grid.Columns[1]);

            CollectionAssert.AreEqual(new[] { ("Size", true) }, rows.Sorted);
            Assert.AreEqual(TwoBillion, h.Grid.Selection.Rows.Count);
            AssertReadOnlyWhatIsShown(rows);
        });
    }

    // ── Typing to find ──────────────────────────────────────────────────────

    [TestMethod]
    public void TypingInAWindow_AsksTheListToFind_AndGoesWhereItSays()
    {
        var rows = new FindingWindowedGridRows(TwoBillion) { Answer = 1_750_000_000 };
        NexaGridHarness.Run(rows, h =>
        {
            h.Click(h.Row(0));
            h.Type("row17");

            CollectionAssert.AreEqual(new[] { ("Name", "row17", 0) }, rows.Searches, "asked by the naming column's sort key");
            Assert.AreEqual(1_750_000_000, h.Grid.Selection.Current.Row);
            Assert.IsNotNull(h.Grid.RowAt(1_750_000_000), "and brought into view");
            AssertReadOnlyWhatIsShown(rows);
        });
    }

    [TestMethod]
    public void TypingInAWindowThatCannotFind_LooksNowhere()
    {
        var rows = new WindowedGridRows(TwoBillion);
        NexaGridHarness.Run(rows, h =>
        {
            h.Click(h.Row(0));
            h.Type("r");

            Assert.AreEqual(0, h.Grid.Selection.Current.Row);
            AssertReadOnlyWhatIsShown(rows);
        });
    }

    // Asked of the grid directly: the test platform's typing runs every job queued before it returns, which would time the
    // whole search rather than the slice the window waits for.
    [TestMethod]
    public void TypingInALongListTheGridHolds_NeverHoldsTheWindow_AndStillFindsTheRow()
        => NexaGridHarness.RunAsync(NexaGridHarness.Items(200_000), async h =>
        {
            h.Click(h.Row(0));
            var typing = Stopwatch.StartNew();
            Assert.IsTrue(h.Grid.FindByTyping("row199999"));
            var held = typing.Elapsed;
            Assert.AreEqual(0, h.Grid.Selection.Current.Row, "the search goes on after the letters are taken");

            for (var waited = 0; waited < 400 && h.Grid.Selection.Current.Row == 0; waited++) await Task.Delay(25);
            Assert.AreEqual(199_999, h.Grid.Selection.Current.Row);
            Assert.IsTrue(held < TimeSpan.FromMilliseconds(100), $"the letters held the window {held.TotalMilliseconds:0} ms");
        });

    // ── Copying ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void ACopiedColumn_ReadsItsRowsThroughTheList_NoneLeftBlank()
    {
        var rows = new WindowedGridRows(2_000);
        NexaGridHarness.RunAsync(rows, async h =>
        {
            h.Grid.SelectionUnit = GridSelectionUnit.Column;
            h.Grid.Selection.Select(new GridCell(0, 0));

            var lines = (await h.Grid.SelectionAsTextAsync())!.Split(Environment.NewLine);

            Assert.AreEqual(2_000, lines.Length);
            Assert.AreEqual(WindowedGridRows.ItemFor(1_999).Name, lines[^1], "a row the list had not read is read, not left blank");
            Assert.AreEqual(2_000, rows.RangesRead.Sum(r => r.Count));
            AssertReadOnlyWhatIsShown(rows);
        });
    }

    /// <summary>How long a test waits on a copy it has answered: far past what one takes, so a lost answer fails rather than hangs.</summary>
    private static readonly TimeSpan Answered = TimeSpan.FromSeconds(10);

    private static Button StripButton(NexaGridHarness h, string name)
        => h.Grid.CopyStrip!.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);

    private static TextBlock StripWords(NexaGridHarness h)
        => h.Grid.CopyStrip!.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_CopyWords");

    /// <summary>Waits until the copy's strip asks whether to go on.</summary>
    private static async Task Asked(NexaGridHarness h)
    {
        for (var waited = 0; waited < 200 && !StripButton(h, "PART_CopyGoOn").IsVisible; waited++) await Task.Delay(10);
        Assert.IsTrue(h.Grid.CopyStrip!.IsVisible && StripButton(h, "PART_CopyGoOn").IsVisible, "past its limit, the copy asks in its strip");
        h.Settle();   // laid out, as the window draws it before anyone can press it
    }

    [TestMethod]
    public void ACopyPastItsLimit_AsksInItsStrip_AndStoppedThere_CopiesNothing()
        => NexaGridHarness.RunAsync(NexaGridHarness.Items(1_000), async h =>
        {
            h.Grid.CopyByteLimit = 1_000;
            h.Grid.SelectAll();

            var gathering = h.Grid.SelectionAsTextAsync();
            await Asked(h);
            StringAssert.Contains(StripWords(h).Text, 1_000.ToString("N0"), "it says how many rows the copy goes down");
            h.Click(StripButton(h, "PART_CopyStop"));

            Assert.IsNull(await gathering.WaitAsync(Answered), "not the part gathered before the question, which would pass for the whole");
            Assert.IsFalse(h.Grid.CopyStrip!.IsVisible);
        });

    [TestMethod]
    public void ACopyPastItsLimit_ToldToCopyAll_CopiesEveryRow()
        => NexaGridHarness.RunAsync(NexaGridHarness.Items(1_000), async h =>
        {
            h.Grid.CopyByteLimit = 1_000;
            h.Grid.SelectAll();

            var gathering = h.Grid.SelectionAsTextAsync();
            await Asked(h);
            h.Click(StripButton(h, "PART_CopyGoOn"));

            Assert.AreEqual(1_000, (await gathering.WaitAsync(Answered))!.Split(Environment.NewLine).Length);
            Assert.IsFalse(StripButton(h, "PART_CopyGoOn").IsVisible, "asked once, and the question put away");
        });

    [TestMethod]
    public void ACopyPastItsLimit_IsAnsweredFromTheKeyboard_EnterGoesOn_EscapeStops()
        => NexaGridHarness.RunAsync(NexaGridHarness.Items(1_000), async h =>
        {
            h.Grid.CopyByteLimit = 1_000;
            h.Click(h.Row(0));
            h.Grid.SelectAll();

            var going = h.Grid.SelectionAsTextAsync();
            await Asked(h);
            h.Press(Key.Enter);
            Assert.AreEqual(1_000, (await going.WaitAsync(Answered))!.Split(Environment.NewLine).Length);

            var stopping = h.Grid.SelectionAsTextAsync();
            await Asked(h);
            h.Press(Key.Escape);
            Assert.IsNull(await stopping.WaitAsync(Answered));
        });

    [TestMethod]
    public void ALongCopy_SaysHowFarItHasGot_AndEscapeStopsIt()
    {
        var rows = new SlowWindowedGridRows(10_000);
        NexaGridHarness.RunAsync(rows, async h =>
        {
            h.Grid.CanCopyRows = true;
            h.Click(h.Row(0));
            h.Grid.SelectAll();

            var copying = h.Grid.CopySelectionAsync();
            await Task.Delay(600);
            var strip = h.Grid.CopyStrip!;
            Assert.IsTrue(strip.IsVisible, "a copy past a moment shows its strip");
            var words = strip.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_CopyWords");
            Assert.AreEqual(Str.Format("Common.Grid.CopyingFormat", 512L, 10_000L), words.Text);

            h.Press(Key.Escape);
            Assert.IsFalse(await copying.WaitAsync(Answered), "stopped, nothing reached the clipboard");
            Assert.IsFalse(strip.IsVisible);
        });
    }
}
