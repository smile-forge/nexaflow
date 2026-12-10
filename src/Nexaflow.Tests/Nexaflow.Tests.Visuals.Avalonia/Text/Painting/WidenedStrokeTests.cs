using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Painting;

/// <summary>An outline widened by a pen is what the pen inks tracing it: as far as its ends reach, and not across a dash's gaps.</summary>
[TestClass]
[CoversNode("visuals-text")]
public class WidenedStrokeTests
{
    private static ILayoutMedium Medium => AvaloniaMedium.OnThisThread;

    [TestMethod]
    public void AnOutlineWidenedByAPen_ReachesAsFarAsItsEnds_AndInksNoGap() => AvaloniaSession.Run(() =>
    {
        var line  = Medium.Line(new LayoutPoint(10, 10), new LayoutPoint(50, 10));
        var round = Medium.Widen(line, Medium.Stroke(null, 10, ends: new StrokeEnds(StrokeCap.Round, StrokeCap.Round)));
        var flat  = Medium.Widen(line, Medium.Stroke(null, 10));
        var dashed = Medium.Widen(line, Medium.Stroke(null, 2, [1, 1], new StrokeEnds(DashCap: StrokeCap.Flat)));

        Assert.AreEqual(5, round.Bounds.X, 0.5, "a round end reaches half the pen past it");
        Assert.AreEqual(10, flat.Bounds.X, 0.5, "a flat end stops where the line does");
        Assert.IsTrue(dashed.Contains(new LayoutPoint(11, 10)), "a dash is inked");
        Assert.IsFalse(dashed.Contains(new LayoutPoint(13, 10)), "and the gap after it is not");
    });

    [TestMethod]
    public void AnUnstrokedEdge_IsLeftOutOfWhatAPenInks() => AvaloniaSession.Run(() =>
    {
        // A data store: its top and bottom drawn, its sides not.
        var pen = Medium.Outline();
        pen.Begin(new LayoutPoint(0, 0), filled: true, closed: true);
        pen.LineTo(new LayoutPoint(40, 0), true, false);
        pen.LineTo(new LayoutPoint(40, 20), false, false);
        pen.LineTo(new LayoutPoint(0, 20), true, false);
        pen.LineTo(new LayoutPoint(0, 0), false, false);
        var store = pen.Close();

        var widened = Medium.Widen(store, 2);
        var grouped = Medium.Widen(Medium.Transformed(Medium.Group([store]), new LayoutMatrix(1, 0, 0, 1, 5, 5)), 2);

        Assert.IsTrue(widened.Contains(new LayoutPoint(20, 0)), "its top is inked");
        Assert.IsTrue(widened.Contains(new LayoutPoint(20, 20)), "and its bottom");
        Assert.IsFalse(widened.Contains(new LayoutPoint(40, 10)), "but not its right side");
        Assert.IsFalse(widened.Contains(new LayoutPoint(0, 10)), "nor its left");
        Assert.IsFalse(grouped.Contains(new LayoutPoint(45, 15)), "grouped and moved, its sides are left out still");
        Assert.IsTrue(store.Contains(new LayoutPoint(20, 10)), "and filled, it is all of it");
    });
}
