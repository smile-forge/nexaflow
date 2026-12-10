using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Mermaid;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Mermaid;

/// <summary>
/// A connector's line in each curve a diagram's front matter can ask for, asked of the route a layered layout hands over — down,
/// across, and down again into the head: rounded corners keep to the route and go straight into the head, a spline keeps inside its
/// corners, a hand-drawn line passes through every point and leaves and arrives head on, and the front matter names each.
/// </summary>
[TestClass]
[CoversNode("mermaid-connector-curves")]
public class ConnectorPathTests
{
    private static readonly LayoutPoint[] Route = [new(0, 0), new(0, 50), new(100, 50), new(100, 91)];

    [TestMethod]
    public void RoundedCorners_KeepToTheRoute_AndRunStraightIntoTheHead()
    {
        var along = Walked(ConnectorCurve.Rounded);

        Assert.IsTrue(along.Where(at => at.Y > 60).All(at => Math.Abs(at.X - 100) < 0.01), "straight down into the head");
        Assert.IsTrue(along.Where(at => at.Y < 40).All(at => Math.Abs(at.X) < 0.01), "straight down out of what it leaves");
        Assert.IsTrue(along.All(at => at.X is >= -0.01 and <= 100.01 && at.Y is >= -0.01 and <= 91.01), "never past a corner");
        Assert.IsFalse(along.Any(at => Near(at, new LayoutPoint(0, 50)) || Near(at, new LayoutPoint(100, 50))), "each corner turned short of its point");
        Assert.AreEqual(2, ConnectorPath.Of(Route, ConnectorCurve.Rounded).Count(stretch => stretch.First is not null), "an arc at each of its two corners");
    }

    [TestMethod]
    public void ASpline_KeepsInsideItsCorners_AndEndsWhereTheRouteDoes()
    {
        var along = Walked(ConnectorCurve.Spline);

        Assert.IsTrue(along.All(at => at.X is >= -0.01 and <= 100.01), "it never bows past a corner");
        Assert.IsTrue(Near(along[^1], Route[^1]), "it ends where the route does");
    }

    [TestMethod]
    public void AHandDrawnLine_PassesThroughEveryPoint_AndLeavesAndArrivesHeadOn()
    {
        var stretches = ConnectorPath.Of(Route, ConnectorCurve.Hand);

        CollectionAssert.AreEqual(Route.Skip(1).ToArray(), stretches.Select(stretch => stretch.To).ToArray(), "through every point of the route");
        Assert.AreEqual(0, stretches[0].First!.Value.X, 1e-9, "it leaves along its first run");
        Assert.AreEqual(100, stretches[^1].Second!.Value.X, 1e-9, "and comes into the head along its last");
    }

    [TestMethod]
    public void AStraightLine_IsTheRoute()
        => CollectionAssert.AreEqual(Route.Skip(1).ToArray(), ConnectorPath.Of(Route, ConnectorCurve.Straight).Select(stretch => stretch.To).ToArray());

    [TestMethod]
    public void TheFrontMatter_NamesTheCurve_RoundedWhereItNamesNone()
    {
        Assert.AreEqual(ConnectorCurve.Rounded, ConnectorCurves.Read(MermaidConfig.Read(null), "flowchart"), "rounded where nothing is asked");
        Assert.AreEqual(ConnectorCurve.Spline, ConnectorCurves.Read(MermaidConfig.Read("config:\n  flowchart:\n    curve: basis"), "flowchart"));
        Assert.AreEqual(ConnectorCurve.Straight, ConnectorCurves.Read(MermaidConfig.Read("config:\n  state:\n    curve: linear"), "state"));
        Assert.AreEqual(ConnectorCurve.Hand, ConnectorCurves.Read(MermaidConfig.Read("config:\n  look: handDrawn"), "mindmap"), "a hand-drawn look draws by hand");
        Assert.AreEqual(ConnectorCurve.Spline, ConnectorCurves.Read(MermaidConfig.Read("config:\n  look: handDrawn\n  mindmap:\n    curve: basis"), "mindmap"), "a curve named beats the look");
        Assert.AreEqual(ConnectorCurve.Rounded, ConnectorCurves.Named("stepBefore", ConnectorCurve.Rounded), "a curve with none of its own here is the diagram's");
        Assert.AreEqual(ConnectorCurve.Spline, ConnectorCurves.Read(MermaidConfig.Read(null), "mindmap", ConnectorCurve.Spline), "a diagram's own curve where nothing is asked");
        Assert.AreEqual(ConnectorCurve.Hand, ConnectorCurves.Read(MermaidConfig.Read("config:\n  look: handDrawn"), "mindmap", ConnectorCurve.Spline), "which a hand-drawn look still draws by hand");
    }

    /// <summary>The line walked a unit at a time: every point it comes to, curves sampled as they are drawn.</summary>
    private static List<LayoutPoint> Walked(ConnectorCurve curve)
    {
        var walked = new List<LayoutPoint> { Route[0] };
        var at = Route[0];
        foreach (var stretch in ConnectorPath.Of(Route, curve))
        {
            for (var t = 0.02; t <= 1.0001; t += 0.02)
            {
                var s = 1 - t;
                walked.Add(stretch switch
                {
                    { Second: { } b, First: { } a } => new LayoutPoint((s * s * s * at.X) + (3 * s * s * t * a.X) + (3 * s * t * t * b.X) + (t * t * t * stretch.To.X),
                                                                       (s * s * s * at.Y) + (3 * s * s * t * a.Y) + (3 * s * t * t * b.Y) + (t * t * t * stretch.To.Y)),
                    { First: { } q } => new LayoutPoint((s * s * at.X) + (2 * s * t * q.X) + (t * t * stretch.To.X), (s * s * at.Y) + (2 * s * t * q.Y) + (t * t * stretch.To.Y)),
                    _ => new LayoutPoint(at.X + ((stretch.To.X - at.X) * t), at.Y + ((stretch.To.Y - at.Y) * t)),
                });
            }
            at = stretch.To;
        }
        return walked;
    }

    private static bool Near(LayoutPoint a, LayoutPoint b) => Math.Abs(a.X - b.X) < 0.01 && Math.Abs(a.Y - b.Y) < 0.01;
}
