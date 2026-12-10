using System.Linq;
using Avalonia;
using Avalonia.Media;
using Nexaflow.Markdown.Ast;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Engine.Mermaid;
using Nexaflow.Markdown.Engine.Mermaid.Pie;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.Markdown.Mermaid.Pie;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Visuals.Markdown.Mermaid;

/// <summary>
/// A <c>pie</c> block drawn on the shared layout tree: a wedge per slice standing for the line it was written on, its
/// share written on it, and a legend whose value is the number itself.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("pie")]
public class PieBuilderTests : MermaidBuilderContract
{
    private const string Pets = "pie showData\n  title Pets\n  \"Dogs\" : 30\n  \"Cats\" : 10";

    protected override IEnumerable<(string What, string Source)> Drawn =>
    [
        ("pets", Pets),
        ("a donut with its legend on top, a slice picked out and colours of its own",
            "---\nconfig:\n  pie:\n    donutHole: 0.4\n    legendPosition: top\n    highlightSlice: Cats\n  themeVariables:\n    pie1: \"#ff0000\"\n    pieOuterStrokeWidth: 3\n---\npie\n  \"Dogs\" : 30\n  \"Cats\" : 10\n  \"Birds\" : 5"),
        ("slices still being written, and one worth nothing", "pie showData\n  \"Dogs\" : \n  \"\" : 3\n  \"Cats\" : -1\n  \"#quot;Quoted#quot;\" : 2"),
        ("one slice", "pie\n  \"All\" : 1"),
        ("a slice worth nought", "pie showData\n  \"Done\" : 3\n  \"Faulted\" : 0"),
        ("nothing but nought", "pie\n  \"None\" : 0"),
        ("nothing to draw", "pie\n  \"None\" : lots"),
    ];

    private static Laid Build(string source, double room = 700) =>
        Laying.Lay("mermaid", source, room);

    [TestMethod]
    public void EverySliceIsAWedgeStandingForTheLineItWasWrittenOn() => VisualsSession.OnUi(() =>
    {
        var laid = Build(Pets);
        var wedges = Pieces(laid, PiePiece.Wedge).ToList();

        Assert.AreEqual(2, wedges.Count);
        CollectionAssert.AreEqual(new[] { "\"Dogs\" : 30", "\"Cats\" : 10" },
                                  wedges.Select(wedge => Written(Pets, wedge.Part)).ToArray());

        Assert.IsTrue(wedges.All(wedge => wedge.Region is not null), "a wedge stands in its own shape, not its box");
    });

    [TestMethod]
    public void APressOnAWedgeMeansThatSliceAndNotItsNeighbour() => VisualsSession.OnUi(() =>
    {
        var laid = Build(Pets);
        var wedges = Pieces(laid, PiePiece.Wedge).ToList();

        var shared = 0;

        foreach (var wedge in wedges)
        {
            var others = wedges.Where(other => other.At != wedge.At).ToList();

            foreach (var point in Points(wedge.Bounds))
            {
                if (!wedge.Region!.Contains(point - wedge.Anchor)) continue;

                Assert.AreEqual(wedge.Sits().Start, laid.PieceAt(point).Selectable().Sits().Start,
                                $"a press at {point} in {Written(Pets, wedge.Part)} came back as something else");

                // The whole point of a wedge standing in its shape: the boxes overlap, so a box would answer this
                // press with whichever slice happened to be asked first.
                if (others.Any(other => other.Bounds.Contains(point))) shared++;
            }
        }

        Assert.IsTrue(shared > 0, "the wedges' boxes overlap, or this proves nothing");
    });

    /// <summary>Points across a rectangle, a few pixels apart — somewhere to press.</summary>
    private static IEnumerable<LayoutPoint> Points(LayoutRect where)
    {
        for (var x = where.X + 4; x < where.Right; x += 9)
            for (var y = where.Y + 4; y < where.Bottom; y += 9)
                yield return new LayoutPoint(x, y);
    }

    [TestMethod]
    public void AWedgeItsShareAndItsLegendRowAllStandForTheOneSlice() => VisualsSession.OnUi(() =>
    {
        var laid = Build(Pets);
        var dogs = Pets.IndexOf("\"Dogs\"", System.StringComparison.Ordinal);

        // Choosing the slice covers everything drawn for it, wherever it was drawn.
        var washed = laid.Root.RangeRects(dogs, "\"Dogs\" : 30".Length).Count
                     + laid.Root.RangeRegions(dogs, "\"Dogs\" : 30".Length).Count;

        Assert.IsTrue(washed >= 3, $"the wedge, its share and its legend row, but {washed} were washed");

        foreach (var kind in new[] { PiePiece.Wedge, PiePiece.Share, MermaidPiece.Key })
            Assert.IsTrue(Pieces(laid, kind).Any(piece => piece.Sits().Start == dogs), $"no {kind} stands for the slice");
    });

    [TestMethod]
    public void TheValueInTheLegendIsTheNumberItself() => VisualsSession.OnUi(() =>
    {
        var laid = Build(Pets);
        var values = Pieces(laid, PiePiece.Value).ToList();

        CollectionAssert.AreEqual(new[] { "30", "10" }, values.Select(value => Written(Pets, value.Part)).ToArray());
        Assert.IsTrue(values.All(value => value.Words is { Maps: true }), "so the caret can stand between its digits");

        Assert.IsTrue(Pieces(laid, PiePiece.Share).All(share => share.Words is { Maps: false }),
                      "where a share is worked out, and has nowhere to put one");
    });

    [TestMethod]
    public void ABackslashNInWhatIsWrittenBreaksTheLine() => VisualsSession.OnUi(() =>
    {
        var said = Lay("pie\n  \"Dogs\\nand cats\" : 3\n  \"Fish\" : 1").Root.SelfAndDescendants()
            .Where(piece => piece.Words is not null)
            .Select(piece => piece.Words!.Glyphs.Text)
            .ToList();

        Assert.IsTrue(said.Contains("Dogs\nand cats"), "set as two lines: " + string.Join(" | ", said));
    });

    [TestMethod]
    public void WithoutShowDataTheLegendSaysOnlyWhatEachSliceIsAndItsShare() => VisualsSession.OnUi(() =>
    {
        var laid = Build("pie\n  \"Dogs\" : 30\n  \"Cats\" : 10");

        Assert.AreEqual(0, Pieces(laid, PiePiece.Value).Count());
        Assert.AreEqual(2, Pieces(laid, PiePiece.Label).Count());
    });

    [TestMethod]
    public void TheFrontMattersColoursAreWhatTheSlicesAreDrawnIn() => VisualsSession.OnUi(() =>
    {
        var laid = Build("---\nconfig:\n  themeVariables:\n    pie1: \"#ff0000\"\n---\npie\n  \"Dogs\" : 30\n  \"Cats\" : 10");
        var wedges = Pieces(laid, PiePiece.Wedge).ToList();

        Assert.AreEqual(Color.FromRgb(0xFF, 0, 0), Fill(wedges[0]));
        Assert.AreNotEqual(Color.FromRgb(0xFF, 0, 0), Fill(wedges[1]),
                           "the second takes the theme's, since nothing was written for it");
    });

    [TestMethod]
    public void ASliceTheConfigPicksOutIsPulledOutOfTheChart() => VisualsSession.OnUi(() =>
    {
        var plain = Build(Pets);
        var picked = Build("---\nconfig:\n  pie:\n    highlightSlice: Dogs\n---\n" + Pets);

        var before = Pieces(plain, PiePiece.Wedge).First().Bounds;
        var after = Pieces(picked, PiePiece.Wedge).First().Bounds;

        // Dogs is three quarters of the chart from twelve o'clock, so the middle of it points down and to the right.
        Assert.IsTrue(after.X > before.X && after.Y > before.Y, "out along its own middle");
    });

    [TestMethod]
    public void TheDonutHoleIsNoPartOfAnySlice() => VisualsSession.OnUi(() =>
    {
        var laid = Build("---\nconfig:\n  pie:\n    donutHole: 0.5\n---\n" + Pets);
        var wedges = Pieces(laid, PiePiece.Wedge).ToList();

        // The middle of the chart is the middle of everything the wedges cover together.
        var across = wedges.Select(wedge => wedge.Bounds).Aggregate(LayoutRect.Union);
        var middle = new LayoutPoint(across.X + (across.Width / 2), across.Y + (across.Height / 2));

        Assert.IsFalse(wedges.Any(wedge => wedge.Region!.Contains(middle - wedge.Anchor)),
                       "the hole belongs to none of them");
    });

    [TestMethod]
    public void TheLegendGoesWhereTheFrontMatterAsks() => VisualsSession.OnUi(() =>
    {
        var right = Build(Pets);
        var left = Build("---\nconfig:\n  pie:\n    legendPosition: left\n---\n" + Pets);

        Assert.IsTrue(Pieces(right, MermaidPiece.Legend).Single().Bounds.X > Pieces(right, PiePiece.Wedge).First().Bounds.X);
        Assert.IsTrue(Pieces(left, MermaidPiece.Legend).Single().Bounds.X < Pieces(left, PiePiece.Wedge).First().Bounds.X);
    });

    [TestMethod]
    public void InARoomTooNarrowForBothTheLegendGoesUnderTheChart() => VisualsSession.OnUi(() =>
    {
        var wide = Build(Pets, room: 700);
        var narrow = Build(Pets, room: 260);

        Assert.IsTrue(Pieces(wide, MermaidPiece.Legend).Single().Bounds.Left > Pieces(wide, PiePiece.Wedge).First().Bounds.Right,
                      "beside the chart, where there is room for it");

        Assert.IsTrue(Pieces(narrow, MermaidPiece.Legend).Single().Bounds.Top >= Pieces(narrow, PiePiece.Wedge).First().Bounds.Bottom - 1,
                      "and under it where there is not");

        Assert.IsTrue(narrow.Size.Width <= 260, $"the chart is fitted into the room it was given, and took {narrow.Size.Width}");
    });

    [TestMethod]
    public void ASliceWorthNoughtHasItsRowInTheLegendButNoWedge() => VisualsSession.OnUi(() =>
    {
        var laid = Build("pie\n  \"Done\" : 3\n  \"Faulted\" : 0");

        Assert.AreEqual(1, Pieces(laid, PiePiece.Wedge).Count(), "nought is no part of the chart");
        Assert.AreEqual(2, Pieces(laid, MermaidPiece.Key).Count(), "but it is still in the legend");
        Assert.AreEqual(2, Pieces(laid, MermaidPiece.Swatch).Count(), "in a colour of its own");
        Assert.IsFalse(laid.Trouble.Any(), "and nothing is wrong with it");
    });

    [TestMethod]
    public void APieWorthNoughtAltogetherIsItsOutlineAndItsLegend() => VisualsSession.OnUi(() =>
    {
        var laid = Build("pie\n  \"None\" : 0");

        Assert.AreEqual(0, Pieces(laid, PiePiece.Wedge).Count());
        Assert.AreEqual(1, Pieces(laid, MermaidPiece.Key).Count(), "a chart with its legend, not its source");
        Assert.IsFalse(Pieces(laid, LayoutText.SourceKind).Any());
    });

    [TestMethod]
    public void APieOfNothingWorthDrawingIsShownAsItWasWritten() => VisualsSession.OnUi(() =>
    {
        const string source = "pie\n  \"Dogs\" : lots";
        var laid = Build(source);

        Assert.IsTrue(Pieces(laid, LayoutText.SourceKind).Any(), "the lines are on the page");
        Assert.AreEqual(0, Pieces(laid, PiePiece.Wedge).Count());
        StringAssert.Contains(laid.Trouble.Single().Message, "not a number");
    });

    [TestMethod]
    public void ItDispatchesThroughTheDiagramRenderer() => VisualsSession.OnUi(() =>
    {
        var content = VisualsSession.Staged((NexaTextSurface)Alone.Drawn("mermaid", Pets, AvaloniaStyles.Dark));

        content.Measure(new Size(700, double.PositiveInfinity));
        Assert.IsTrue(content.DesiredSize.Width > 0 && content.DesiredSize.Height > 0);
        Assert.AreEqual(0, content.LaidOut.Trouble.Count);
    });

    [TestMethod]
    public void TheTitleIsSetOverTheChart() => VisualsSession.OnUi(() =>
    {
        var laid = Build(Pets);
        var title = Pieces(laid, MermaidPiece.Title).Single();

        Assert.AreEqual("Pets", Written(Pets, title.Part));
        Assert.IsTrue(title.Bounds.Bottom <= Pieces(laid, PiePiece.Wedge).First().Bounds.Top + 0.001);
    });

    [TestMethod]
    public void TheTitleIsSetAtTheSizeTheFrontMatterAsks() => VisualsSession.OnUi(() =>
    {
        var plain = Pieces(Build(Pets), MermaidPiece.Title).Single().Bounds;
        var big = Pieces(Build("---\nconfig:\n  themeVariables:\n    pieTitleTextSize: 30\n---\n" + Pets), MermaidPiece.Title).Single().Bounds;

        Assert.IsTrue(big.Height > plain.Height * 1.5, $"pieTitleTextSize 30 sets it bigger: {big.Height} against {plain.Height}");
    });

    [TestMethod]
    public void AWedgeTooThinForItsShareSaysTheSliceWhilePointedAt_AndOneWithItsShareSaysNothing() => VisualsSession.OnUi(() =>
    {
        const string written = "pie\n \"Big\" : 96\n \"Small\" : 4";

        var wedges = Pieces(Build(written), PiePiece.Wedge);
        Assert.IsNull(wedges[0].Tip, "its share is drawn on it, so it has nothing more to say");
        Assert.AreEqual("Small\n4%", wedges[1].Tip, "what it is called and its share, which it has no room to show");

        Assert.AreEqual("Small\n4\n4%", Pieces(Build("pie showData\n \"Big\" : 96\n \"Small\" : 4"), PiePiece.Wedge)[1].Tip,
                        "and what it is worth, where values are shown");
    });
}
