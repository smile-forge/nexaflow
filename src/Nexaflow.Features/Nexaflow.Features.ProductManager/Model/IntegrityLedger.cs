using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;
using Nexaflow.Syntax;

namespace Nexaflow.Features.ProductManager.Model;

/// <summary>
/// The Integrity page's model: the live tree, the last saved scan report and the test-coverage manifest, and every repair
/// the page makes to them — re-pointing a broken link and re-checking just that one, removing it, adding a link a test
/// declared, re-pointing or clearing a stale <c>ast</c>. Each repair writes the tree and the report back, so the next
/// reader of either (the Product page's integrity tile, the assistant's tools, nfi) sees it.
/// </summary>
public sealed class IntegrityLedger(ProductStore store, string productRoot)
{
    public string ProductRoot { get; } = productRoot;

    public ProductState State { get; private set; } = new();

    public IntegrityReport Report { get; private set; } = new();

    public TestCoverageManifest? Coverage { get; private set; }

    /// <summary>When the saved report was made, or null for a product never validated.</summary>
    public DateTime? Validated => Report.Generated is { } g && DateTime.TryParse(g, out var when) ? when : null;

    /// <summary>Reads the tree, the saved report and the coverage manifest as they are on disk now.</summary>
    public void Reload()
    {
        State    = store.Load();
        Report   = store.LoadIntegrity() ?? new IntegrityReport();
        Coverage = store.LoadTestCoverage();
    }

    /// <summary>The live link each reported issue still names, by position — null where the tree moved under the report.</summary>
    public IReadOnlyList<Snaplink?> LiveLinks() => IntegrityBinder.Bind(State, Report.Issues);

    /// <summary>The tests that declare a node the tree has not linked to them, or a node id the tree no longer has.</summary>
    public IReadOnlyList<CoverageAdvisory> CoverageAdvisories() => TestCoverageReconciler.Reconcile(State, Coverage).Advisories;

    /// <summary>A full scan's report becomes the one on record.</summary>
    public void Adopt(IntegrityReport scanned)
    {
        Report = scanned;
        store.SaveIntegrity(Report);
    }

    /// <summary>
    /// Writes the tree with <paramref name="live"/> as edited and checks that one link. Still broken, the issue is carried to
    /// the new target and diagnosis — a report left holding the old target would no longer bind to the live link, and its row
    /// would go read-only; sound or uncheckable, the issue leaves the report.
    /// </summary>
    public LinkCheck Recheck(IntegrityIssue issue, Snaplink live)
    {
        store.SaveTree(State.Nodes);

        var check = SnaplinkValidator.CheckLink(live, ProductRoot);
        if (check.Verdict is LinkVerdict.Sound or LinkVerdict.Unverifiable)
        {
            Resolve(issue);
            return check;
        }

        issue.Link   = live;
        issue.Kind   = check.Kind;
        issue.Detail = check.Detail!;
        store.SaveIntegrity(Report);
        return check;
    }

    /// <summary>Takes a broken link off its node (and the list it hung in, once empty) and out of the report.</summary>
    public bool RemoveLink(IntegrityIssue issue, Snaplink live)
    {
        if (!State.Nodes.TryGetValue(issue.NodeId, out var node)) return false;
        if (IntegrityBinder.LinkList(node, issue.Concern) is not { } list) return false;

        var removedAt = list.IndexOf(live);
        if (removedAt < 0) return false;
        list.RemoveAt(removedAt);

        if (list.Count == 0)
        {
            if (issue.Concern is null) node.Snaplinks = null;
            else if (node.Concerns?.FirstOrDefault(c => c.Tag == issue.Concern) is { } concern) concern.Snaplinks = null;
        }

        // The list just got shorter — keep the other reported indices on it describing the real tree.
        IntegrityBinder.ReindexAfterRemoval(Report, issue, removedAt);
        store.SaveTree(State.Nodes);
        Resolve(issue);
        return true;
    }

    /// <summary>
    /// Turns a "declared but unlinked" advisory into a <c>tests</c> snaplink on its node. The link points at a real, compiled
    /// test, so an unassessed (<c>should</c>) tests concern becomes <c>done</c>; a deliberate status is left alone. Null when
    /// the advisory cannot be added; otherwise whether the concern was promoted to done.
    /// </summary>
    public bool? AddDeclaredLink(CoverageAdvisory advisory)
    {
        if (!advisory.CanAdd || !State.Nodes.TryGetValue(advisory.NodeId, out var node)) return null;

        var tests = node.Concerns?.FirstOrDefault(c => c.Tag == TestCoverageReconciler.TestsConcern);
        if (tests is null)
        {
            tests = new ConcernLink { Tag = TestCoverageReconciler.TestsConcern, Status = Status.Should };
            (node.Concerns ??= []).Add(tests);
        }
        (tests.Snaplinks ??= []).Add(advisory.ToSnaplink());

        var promoted = tests.Status == Status.Should;
        if (promoted) tests.Status = Status.Done;

        store.SaveTree(State.Nodes);
        return promoted;
    }

    /// <summary>
    /// Acts on a stale <c>ast</c>: re-points it at the path the scan found, or — with none — clears the value, which resolved
    /// to nothing. False when the tree moved under the report; the rescan settles that one.
    /// </summary>
    public bool FixAst(SnaplinkAdvisory advisory)
    {
        if (!State.Nodes.TryGetValue(advisory.NodeId, out var node)) return false;

        var list = IntegrityBinder.LinkList(node, advisory.Concern);
        if (list is null || advisory.Index < 0 || advisory.Index >= list.Count) return false;

        var link = list[advisory.Index];
        if (link.Ast != advisory.Current) return false;

        link.Ast = advisory.Suggestion is { Length: > 0 } suggestion ? suggestion : null;
        store.SaveTree(State.Nodes);

        Report.Advisories.Remove(advisory);
        store.SaveIntegrity(Report);
        return true;
    }

    /// <summary>Why a link could not be checked, in terms the reader can act on.</summary>
    public static string WhyUnverifiable(Snaplink link) =>
        link.Doc is { Length: > 0 } doc && TreeSitterLanguages.ForFile(doc) is null
            ? Str.Format("ProductManager.Integrity.Notify.UnparsedReasonFormat", Path.GetExtension(doc))
            : Str.Get("ProductManager.Integrity.Notify.UnreadableReason");

    private void Resolve(IntegrityIssue issue)
    {
        Report.Issues.Remove(issue);
        store.SaveIntegrity(Report);
    }
}
