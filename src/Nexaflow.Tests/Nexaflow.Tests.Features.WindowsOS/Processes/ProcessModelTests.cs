using System.Collections.Generic;
using System.Linq;
using Nexaflow.Features.Processes.Models;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Processes;

/// <summary>
/// What the Processes pages mean by their samples, without a page: the tree and the PIDs a snapshot makes new or gone, the order
/// and the filter it is laid out by, the minute of history a sparkline draws and the ceiling it is drawn to, the CPU loads the list
/// colours, the priority classes in words, and the keyed lists the details page reconciles in place.
/// </summary>
[TestClass]
public class ProcessModelTests
{
    private static ProcessSample S(int pid, int parent, string name, double cpu = 0, System.DateTime? started = null) =>
        new() { Pid = pid, ParentPid = parent, Name = name, CpuPercent = cpu, StartTime = started };

    private static ProcessSnapshot Snap(params ProcessSample[] samples) => new() { Processes = samples };

    // ── ProcessTree ───────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("processes-reconcile")]
    public void ASnapshot_SaysWhichPidsAreNew_AndWhichAreGone()
    {
        var tree = new ProcessTree();
        var first = tree.Take(Snap(S(1, 0, "a"), S(2, 0, "b")));
        CollectionAssert.AreEquivalent(new[] { 1, 2 }, first.Fresh.ToArray());

        var second = tree.Take(Snap(S(2, 0, "b"), S(3, 0, "c")));
        CollectionAssert.AreEqual(new[] { 3 }, second.Fresh.ToArray());
        CollectionAssert.AreEqual(new[] { 1 }, second.Gone.ToArray());
        Assert.AreEqual(2, tree.Count);
    }

    [TestMethod]
    [CoversNode("processes-reconcile")]
    public void APidTakenByALaterProcess_IsNew()
    {
        var tree = new ProcessTree();
        tree.Take(Snap(S(7, 0, "old", started: new System.DateTime(2026, 1, 1))));

        var change = tree.Take(Snap(S(7, 0, "new", started: new System.DateTime(2026, 1, 2))));

        CollectionAssert.AreEqual(new[] { 7 }, change.Fresh.ToArray(), "another start time on the same PID is another process");
        Assert.AreEqual("new", tree.Find(7)?.Name);
    }

    [TestMethod]
    [CoversNode("processes-tree-build")]
    public void AParentLink_ThatWouldCloseALoop_IsDropped()
    {
        var tree = new ProcessTree();
        tree.Take(Snap(S(1, 2, "a"), S(2, 1, "b"), S(3, 3, "self"), S(4, 1, "child")));

        CollectionAssert.AreEquivalent(new[] { 1, 2, 3 }, tree.Roots.ToArray(), "a cycle and a self-parent are roots");
        Assert.AreEqual(1, tree.ParentOf(4));
        CollectionAssert.AreEqual(new[] { 4 }, tree.ChildrenOf(1).ToArray());
        Assert.IsTrue(tree.HasChildren(1));
    }

    [TestMethod]
    [CoversNode("tree-vs-list")]
    public void TheLayout_WalksOpenBranches_InOrder_AndGoesFlatWhileFiltered()
    {
        var tree = new ProcessTree();
        tree.Take(Snap(S(1, 0, "root", cpu: 1), S(2, 1, "low", cpu: 2), S(3, 1, "high", cpu: 9), S(4, 0, "other", cpu: 5)));
        var byCpu = ProcessOrder.Default;

        var shut = tree.Lay(asTree: true, ProcessFilter.None, byCpu, _ => false);
        CollectionAssert.AreEqual(new[] { 4, 1 }, shut.Select(p => p.Pid).ToArray(), "roots busiest first, branches shut");

        var open = tree.Lay(asTree: true, ProcessFilter.None, byCpu, pid => pid == 1);
        CollectionAssert.AreEqual(new[] { 4, 1, 3, 2 }, open.Select(p => p.Pid).ToArray(), "children in the same order, under their parent");
        CollectionAssert.AreEqual(new[] { 0, 0, 1, 1 }, open.Select(p => p.Depth).ToArray());

        var filtered = tree.Lay(asTree: true, ProcessFilter.Typed("o"), byCpu, _ => false);
        CollectionAssert.AreEqual(new[] { 4, 2, 1 }, filtered.Select(p => p.Pid).ToArray(),
            "a filter lists every match flat — 'low' is found though its branch is shut");
        Assert.IsTrue(filtered.All(p => p.Depth == 0));
    }

    // ── ProcessOrder ──────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("process-columns")]
    public void AColumn_ReadsItsOwnWayFirst_AndAgainTurnsIt()
    {
        var byName = ProcessOrder.Default.By(nameof(ProcessSample.Name));
        Assert.IsTrue(byName.Ascending, "words A to Z");
        Assert.IsFalse(byName.By(nameof(ProcessSample.Name)).Ascending, "the same header again turns it");
        Assert.IsFalse(byName.By(nameof(ProcessSample.WorkingSet)).Ascending, "amounts biggest first");

        var tie = new ProcessOrder(nameof(ProcessSample.CpuPercent), Ascending: true);
        Assert.IsTrue(tie.Compare(S(1, 0, "a"), S(2, 0, "b")) < 0, "the PID breaks a tie");
    }

    // ── ProcessFilter ─────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("filter")]
    public void TheFilter_MatchesFiveFields_AndAPinOrAQueryOutranksTheWords()
    {
        var sample = new ProcessSample { Pid = 42, ParentPid = 0, Name = "app.exe", Company = "Contoso", Description = "Tool", Path = @"C:\Apps\app.exe" };

        Assert.IsTrue(ProcessFilter.Typed("conto").Matches(sample), "company, case-blind");
        Assert.IsTrue(ProcessFilter.Typed("42").Matches(sample), "the PID");
        Assert.IsTrue(ProcessFilter.Typed(@"\apps\").Matches(sample), "the path");
        Assert.IsFalse(ProcessFilter.Typed("nothing").Matches(sample));
        Assert.IsFalse(ProcessFilter.Typed("  ").IsActive, "blank words narrow nothing");

        Assert.IsFalse(ProcessFilter.Pinned(new HashSet<int> { 7 }).Matches(sample), "a pin is exactly its PIDs");
        Assert.IsTrue(ProcessFilter.Query(SearchSyntax.ParseRequest("contoso")).Matches(sample), "a query as the parser means it");
    }

    // ── SampleHistory ─────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("system-gauges")]
    public void TheHistory_KeepsItsLastSamples_AndItsCeilingCoversThePeak()
    {
        var history = new SampleHistory(capacity: 3);
        foreach (var v in new[] { 1d, 2, 3, 4 }) history.Push(v);
        CollectionAssert.AreEqual(new[] { 2d, 3, 4 }, history.Values.ToArray(), "the oldest drops off");
        Assert.AreEqual(5, history.PercentCeiling(), "a quiet process is drawn to 5%");

        history.Push(30);
        Assert.AreEqual(50, history.PercentCeiling());

        var before = history.Values;
        history.Push(1);
        Assert.AreNotSame(before, history.Values, "a chart's list is never changed under it");
    }

    // ── CpuLoads, PriorityChoice ──────────────────────────────────────────────

    [TestMethod]
    [CoversNode("process-columns")]
    public void ACpuFigure_HasALoad_AndIdleReadsBlank()
    {
        Assert.AreEqual(CpuLoad.Normal, CpuLoads.Of(14.9));
        Assert.AreEqual(CpuLoad.Busy, CpuLoads.Of(15));
        Assert.AreEqual(CpuLoad.Heavy, CpuLoads.Of(50));
        Assert.AreEqual("", CpuLoads.Text(0.04));
        Assert.AreEqual("12.5", CpuLoads.Text(12.5));
    }

    [TestMethod]
    [CoversNode("set-priority")]
    public void EveryPriorityClass_HasWords()
    {
        var all = PriorityChoice.All();
        CollectionAssert.AreEqual(PriorityChoice.Names.ToArray(), all.Select(c => c.Value).ToArray());
        Assert.IsTrue(all.All(c => c.Label.Length > 0));
        Assert.AreEqual("Below normal", PriorityChoice.LabelOf("BelowNormal"));
    }

    // ── KeyedRows ─────────────────────────────────────────────────────────────

    private sealed record Item(string Key, int Value);

    [TestMethod]
    [CoversNode("threads")]
    public void KeyedRows_KeepWhatIsStillThere_AndShowThroughTheFilterAndOrder()
    {
        var rows = new KeyedRows<Item>(i => i.Key);
        rows.Take([new Item("a", 1), new Item("b", 2), new Item("c", 3)]);
        var b = rows.All[1];

        rows.Take([new Item("b", 2), new Item("c", 30), new Item("d", 4)]);
        CollectionAssert.AreEqual(new[] { "b", "c", "d" }, rows.All.Select(i => i.Key).ToArray());
        Assert.AreSame(b, rows.All[0], "an unchanged item keeps its instance");
        Assert.AreEqual(30, rows.All[1].Value, "a changed one is replaced in place");

        rows.Filter(i => i.Value > 3);
        rows.Order((x, y) => y.Value.CompareTo(x.Value));
        CollectionAssert.AreEqual(new[] { "c", "d" }, rows.Shown.Select(i => i.Key).ToArray());

        rows.Take([new Item("d", 4), new Item("e", 50)]);
        CollectionAssert.AreEqual(new[] { "e", "d" }, rows.Shown.Select(i => i.Key).ToArray(), "a new tick is shown through the same filter and order");
    }
}
