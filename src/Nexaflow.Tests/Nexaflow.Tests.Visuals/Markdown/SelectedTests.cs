using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Input;

using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// What is picked out is said to the page, whatever it is — words, a note in a tune, a box in a flowchart — through the one
/// routed event, with what each thing picked out stands for and the language it is written in.
/// </summary>
[TestClass]
[TestCategory("UI")]
[DoNotParallelize]
[CoversNode("markdown-text")]
public class SelectedTests
{
    private const string Chart =
        """
        ```mermaid
        ---
        config:
          nexaflow:
            defaultExpansion: 1
        ---
        graph TD
          root["Root"] --> child["Child"]
          child --> hidden["Hidden"]
        ```

        """;

    [TestMethod]
    public void PickingOutWordsSaysWhichWords() => VisualsSession.OnUi(() =>
    {
        var (surface, told) = Shown("Hello brave world\n");

        surface.Select(6, 5);

        var pick = told.Last().Picked.Single();
        Assert.AreEqual("brave", pick.Text);
        Assert.AreEqual((6, 5), (pick.Start, pick.Length));
        Assert.IsNull(pick.Language, "words written in the document itself are markdown's");
    });

    [TestMethod]
    public void PickingOutABoxInAFlowchartSaysWhichNode() => VisualsSession.OnUi(() =>
    {
        // The press is the engine's to take; what it picks out is said to whatever shows the content, as a page beside it hears it.
        var surface = new ShownEngine(Chart, room: 900);
        var told = surface.Selected;

        var box = surface.Laid.Root.SelfAndDescendants().First(piece => piece.Acts?.Select?.Target == "child");
        var middle = new Point(box.Bounds.X + (box.Bounds.Width / 2), box.Bounds.Y + (box.Bounds.Height / 2));

        surface.BeginPointerSelect(middle, KeyModifiers.Control);
        surface.EndPointerSelect();

        var pick = told.Last().Picked.Single(one => one.Id is not null);
        Assert.AreEqual("child", pick.Id, "the node the drawing calls it");
        Assert.AreEqual("mermaid", pick.Language);
    });

    [TestMethod]
    public void PickingOutANoteSaysItIsWrittenInTheTunesLanguage() => VisualsSession.OnUi(() =>
    {
        const string tune = "```abc\nX:1\nL:1/4\nK:C\nCDEF|\n```\n";
        var (surface, told) = Shown(tune);

        surface.Select(tune.IndexOf("CDEF", System.StringComparison.Ordinal), 1);

        var pick = told.Last().Picked.First();
        Assert.AreEqual("abc", pick.Language);
        Assert.IsNotNull(pick.Part, "and what it stands for in the tune as read");
    });

    [TestMethod]
    public void LettingGoOfWhatWasPickedOutIsSaidToo() => VisualsSession.OnUi(() =>
    {
        var (surface, told) = Shown("Hello brave world\n");

        surface.Select(6, 5);
        surface.Editor.MoveCaretTo(surface.Editor.Caret);

        Assert.IsTrue(told.Last().IsEmpty, "a page showing detail beside the document hears that nothing is chosen");
    });

    /// <summary><paramref name="markdown"/> on a surface, laid out, and every Selected it raises, in order.</summary>
    private static (NexaTextSurface Surface, List<ContentSelectionChange> Told) Shown(string markdown)
    {
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, IsReadOnly = false };
        var told = new List<ContentSelectionChange>();

        surface.Selected += (_, e) => told.Add(e.Change);
        surface.Document.Load(markdown);

        surface.Measure(new Size(900, 900));
        surface.Arrange(new Rect(0, 0, 900, 900));
        surface.UpdateLayout();

        return (surface, told);
    }
}
