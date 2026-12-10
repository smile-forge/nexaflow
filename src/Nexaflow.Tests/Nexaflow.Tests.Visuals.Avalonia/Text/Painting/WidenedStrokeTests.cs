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
}
