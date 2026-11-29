using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Visuals.Text.Markdown;
using ContentElement = Nexaflow.Visuals.Text.Editing.ContentElement;
using Nexaflow.Markdown.Engine.Mermaid.Mindmap;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Visuals.Markdown.Mermaid;

/// <summary>
/// Writing in a mindmap through the editor that hosts it: a node's title — on any of its lines where it wraps — is the
/// characters written, so a press puts the caret among them and a keystroke changes the mindmap.
/// </summary>
[TestClass]
[TestCategory("Desktop")]
[DoNotParallelize]
[CoversNode("mindmap-writing")]
public class MindmapEditingTests : MermaidEditing
{
    private const string Plan = "mindmap\n  root((Nexaflow))\n    Markdown\n      id4[Extensions that cover every case anybody could think of writing]";

    /// <inheritdoc/>
    protected override string Source => Plan;

    [TestMethod]
    public void TypingInTheRootsTitleABareOnesAndEachLineOfAWrappedOneChangesThem() => UiThread.Run(() =>
        InADocument((editor, chart) =>
        {
            Assert.IsFalse(chart.IsReadOnly, "a mindmap's words are written in");

            PressPast(chart, "Nexaflow");
            Write(editor, "!");
            PressPast(chart, "Markdown");
            Write(editor, "s");

            // The long title wraps: a press at the end of its last line writes there.
            var lines = chart.Laid.Root.SelfAndDescendants().Where(piece => piece is { Kind: "Title", Words.Maps: true } && piece.Part!.Start > chart.Source.IndexOf("id4[", StringComparison.Ordinal)).ToList();
            var one = chart.Laid.Root.SelfAndDescendants().Where(piece => piece.Kind == "Title").Min(piece => piece.Bounds.Height);
            Assert.IsTrue(lines[^1].Bounds.Height > one * 1.5, "the long title wraps");
            chart.BeginPointerSelect(new Point(lines[^1].Bounds.Right - 1, lines[^1].Bounds.Bottom - (one / 2)));
            chart.EndPointerSelect();
            Write(editor, "?");

            StringAssert.Contains(chart.Source, "root((Nexaflow!))", chart.Source);
            StringAssert.Contains(chart.Source, "    Markdowns\n", chart.Source);
            StringAssert.Contains(chart.Source, "of writing?]", chart.Source);
            Assert.AreEqual(0, chart.Diagnostics.Count, string.Join(" | ", chart.Diagnostics.Select(diagnostic => diagnostic.Message)));
        }));

    [TestMethod]
    public void ABracketTypedIntoABareIdWritesItAsATitleInQuotes()
    {
        const string source = "mindmap\n  root((r))\n    Origins";
        var id = MermaidStaged.Read(source).SelfAndDescendants().First(part => part.Kind == Kinds.Words && part.Text == "Origins");
        var writing = MindmapEdits.Escaping(id, id.End, "(")!.Value;

        Assert.AreEqual("mindmap\n  root((r))\n    [\"Origins(\"]", MermaidStaged.Written(source, writing));
    }
}



