using Avalonia;
using Avalonia.Controls;
using Nexaflow.Markdown.Mermaid.Flowchart;
using Nexaflow.Markdown.Prose;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Prose;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// In-page links (<see cref="MarkdownAnchors"/>): every heading carries a GitHub-style id, a <c>#id</c> link is resolved
/// by the surface it sits in — scrolling to the heading — and is never handed to the host or the shell, while any other
/// relative link stays inert. UI category: text is set on an STA thread; no window opens.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("md-anchor-links")]
public class MarkdownAnchorTests
{
    private const string Doc =
        "# Intro\n\n[Go to searching](#searching) or [the web](https://example.com/x).\n\n" +
        "## Opening and closing help\n\nText.\n\n## Searching\n\nText.\n\n## Searching\n\nAgain.\n";

    [TestMethod]
    public void Headings_CarryGitHubStyleIds_ARepeatNumbered() => VisualsSession.OnUi(() =>
    {
        var (engine, laid) = Laying.LaidBy(ContentLanguages.MarkdownLanguage, Doc, 640, AvaloniaStyles.Dark);

        foreach (var id in new[] { "intro", "opening-and-closing-help", "searching", "searching-1" })
            Assert.IsTrue(engine.Sought(laid, id).Exists, $"a heading answers to #{id}");

        Assert.IsTrue(engine.Sought(laid, "Searching").Exists, "an anchor matches whatever its case");
        Assert.IsFalse(engine.Sought(laid, "searching-2").Exists, "and there are only as many as were written");
        Assert.IsFalse(engine.Sought(laid, "nowhere").Exists);
    });

    [TestMethod]
    public void AnInPageLink_IsTheViewsToResolve_NeverTheHosts() => VisualsSession.OnUi(() =>
    {
        var view = new ShownEngine(Doc, room: 640);
        var handed = view.Navigated;

        Press(view, "Go to searching");
        Assert.AreEqual(0, handed.Count, "a bare #anchor means nothing outside the document");

        Press(view, "the web");
        CollectionAssert.AreEqual(new[] { "https://example.com/x" }, handed.ToList(), "any other link is still the host's");
    });

    [TestMethod]
    public void AClickLinesAddressIsHungOnTheNodeItNames() => VisualsSession.OnUi(() =>
    {
        // Mermaid lets the address be written on a line of its own, so nothing where the node is written says where it leads. The
        // chart's own reading of itself puts the two together, and puts it there as a link — which is what lets whoever draws a
        // link, and whoever follows one, do it the same way in every language.
        var read = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, "flowchart").Read("graph TD\n  a[\"A\"] --> b[\"B\"]\n  click a \"https://example.com\"\n");

        var node = read.Root.SelfAndDescendants()
            .Where(part => MarkdownLinks.Goes(part.Node) == "https://example.com")
            .ToList();

        Assert.IsTrue(node.Count > 0, "the node a click line names says where it leads");
        Assert.IsFalse(node.Any(part => part.Kind == FlowchartKinds.Click),
            "and the line that said so is not itself the thing that leads there");
    });

    [TestMethod]
    public void PressingAChartsNodeGoesWhereItsClickLineSaid() => VisualsSession.OnUi(() =>
    {
        var view = new ShownEngine("```mermaid\nflowchart LR\n  a[\"Apples\"] --> b[\"Bananas\"]\n  click a href \"https://example.com/a\"\n```\n", room: 640);
        var handed = view.Navigated;

        Press(view, "Bananas");
        Assert.AreEqual(0, handed.Count, "a node no click line names leads nowhere");

        Press(view, "Apples");
        CollectionAssert.AreEqual(new[] { "https://example.com/a" }, handed.ToList(), "and one it names is followed like any other link");
    });

    [TestMethod]
    public void ScrollToAnchor_FindsItsHeading_AndSaysWhenThereIsNone() => VisualsSession.OnUi(() =>
    {
        var view = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };

        view.Document.Load(Doc);

        Assert.IsTrue(view.ScrollToAnchor("opening-and-closing-help"));
        Assert.IsTrue(view.ScrollToAnchor("Opening-And-Closing-Help"), "an anchor matches whatever its case");
        Assert.IsFalse(view.ScrollToAnchor("nowhere"));
    });

    /// <summary>Presses the words of a link on the page.</summary>
    private static void Press(ShownEngine view, string words)
    {
        var piece = view.Laid.Root.SelfAndDescendants()
            .First(one => one.Words is { } said && said.Glyphs.Text.Contains(words));

        view.BeginPointerSelect(new Point(piece.Bounds.X + (piece.Bounds.Width / 2), piece.Bounds.Y + (piece.Bounds.Height / 2)));
        view.EndPointerSelect();
    }

    [TestMethod]
    public void ARelativeLinkThatIsNotAnAnchor_StaysInert() => VisualsSession.OnUi(() =>
    {
        var view = new ShownEngine("[notes](notes.md)\n", room: 640);
        Press(view, "notes");

        Assert.AreEqual(0, view.Navigated.Count, "nothing to navigate to, so nothing is handed to the host");
    });
}
