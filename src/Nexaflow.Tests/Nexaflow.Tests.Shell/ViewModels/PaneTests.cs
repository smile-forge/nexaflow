using Microsoft.Extensions.Logging.Abstractions;

using Nexaflow.Shell.Services;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using Page = Nexaflow.Features.Common.Page;

namespace Nexaflow.Tests.Shell.ViewModels;

/// <summary>A pane's tabs: the newest in front and active, the next one taking over when the active tab closes, and moves clamped to
/// the strip.</summary>
[TestClass]
[CoversNode("chrome-content-area")]
public class PaneTests
{
    /// <summary>Page views for panes whose pages are never drawn.</summary>
    private static readonly PageViews Undrawn = new(new ViewRegistry(_ => null),
        (_, _) => throw new InvalidOperationException("a pane under test draws nothing"), NullLogger<PageViews>.Instance);

    private static Page MakePage(string title = "Page") => new() { Title = title };

    private static (Pane Pane, Page A, Page B) TwoPages()
    {
        var pane = new Pane(Undrawn);
        var a    = MakePage("A");
        var b    = MakePage("B");
        pane.Add(a);
        pane.Add(b);   // b at [0], active; a at [1]
        return (pane, a, b);
    }

    [TestMethod]
    public void Add_InsertsAtFrontAndActivates()
    {
        var (pane, _, b) = TwoPages();

        Assert.AreSame(b, pane.Pages[0]);
        Assert.AreSame(b, pane.ActivePage);
    }

    [TestMethod]
    public void Add_SetsIsActiveFlagOnNewPageAndClearsPrevious()
    {
        var (_, a, b) = TwoPages();

        Assert.IsTrue(b.IsActive);
        Assert.IsFalse(a.IsActive);
    }

    [TestMethod]
    public void Remove_WhenActive_ActivatesAdjacentPage()
    {
        var (pane, a, b) = TwoPages();

        pane.Remove(b);

        Assert.AreSame(a, pane.ActivePage);
        Assert.IsTrue(a.IsActive);
    }

    [TestMethod]
    public void Remove_LastPage_SetsActiveNull()
    {
        var pane = new Pane(Undrawn);
        var a    = MakePage();
        pane.Add(a);

        pane.Remove(a);

        Assert.IsNull(pane.ActivePage);
        Assert.AreEqual(0, pane.Pages.Count);
    }

    [TestMethod]
    public void Remove_UnknownPage_IsNoOp()
    {
        var pane = new Pane(Undrawn);
        pane.Add(MakePage());

        pane.Remove(MakePage("stranger"));

        Assert.AreEqual(1, pane.Pages.Count);
    }

    [TestMethod]
    public void Remove_NonActive_DoesNotChangeActivePage()
    {
        var (pane, a, b) = TwoPages();

        pane.Remove(a);

        Assert.AreSame(b, pane.ActivePage);
        Assert.AreEqual(1, pane.Pages.Count);
    }

    [TestMethod]
    public void BringToFront_MovesToIndex0WithoutChangingActive()
    {
        var (pane, a, _) = TwoPages();
        var c = MakePage("C");
        pane.Add(c);   // c[0], b[1], a[2]; c is active

        pane.BringToFront(a);

        Assert.AreSame(a, pane.Pages[0]);
        Assert.AreSame(c, pane.ActivePage);
    }

    [TestMethod]
    public void BringToFront_AlreadyAtFront_IsNoOp()
    {
        var (pane, _, b) = TwoPages();

        pane.BringToFront(b);

        Assert.AreSame(b, pane.Pages[0]);
        Assert.AreEqual(2, pane.Pages.Count);
    }

    [TestMethod]
    public void Move_ReordersPage()
    {
        var (pane, a, _) = TwoPages();
        pane.Add(MakePage("C"));   // c[0], b[1], a[2]

        pane.Move(a, 0);

        Assert.AreSame(a, pane.Pages[0]);
    }

    [TestMethod]
    public void Move_ClampsNegativeIndexToZero()
    {
        var (pane, a, _) = TwoPages();

        pane.Move(a, -99);

        Assert.AreSame(a, pane.Pages[0]);
    }

    [TestMethod]
    public void Move_ClampsTooLargeIndexToLast()
    {
        var (pane, _, b) = TwoPages();

        pane.Move(b, 99);

        Assert.AreSame(b, pane.Pages[^1]);
    }
}
