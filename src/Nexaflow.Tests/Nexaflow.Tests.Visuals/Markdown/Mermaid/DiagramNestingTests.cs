using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Engine.Mermaid;
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Visuals.Markdown.Mermaid;

/// <summary>
/// Another language drawn inside a diagram's own: a node whose label is a fenced block is drawn as that block, and
/// what it drew is grafted rather than painted — so every piece of it still stands for the characters it was written
/// as, in the source that holds it.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("mermaid")]
public class DiagramNestingTests
{
    private const string Inner = "x^2 + y^2";
    private const string Src = "graph TD\n  a[\"```latex " + Inner + "\"] --> b[\"Next\"]\n";

    private static NexaTextSurface Drawn(string source)
    {
        var element = (NexaTextSurface)Alone.Drawn("mermaid", source, AvaloniaStyles.Dark);

        element.Measure(new Size(900, 900));
        element.Arrange(new Rect(0, 0, 900, 900));
        element.UpdateLayout();
        return element;
    }

    private static List<LayoutPiece> Pieces(NexaTextSurface element, string kind) =>
        [.. element.LaidOut.Root.SelfAndDescendants().Where(piece => piece.Kind == kind)];

    private static List<string> Words(NexaTextSurface element) =>
        [.. element.LaidOut.Root.SelfAndDescendants()
                   .Select(piece => piece.Words?.Glyphs.Text)
                   .OfType<string>()];

    [TestMethod]
    public void AFencedLabelIsDrawnAsTheLanguageItNames() => VisualsSession.OnUi(() =>
    {
        var element = Drawn(Src);
        var nested = Pieces(element, MermaidPiece.Nested).Single();

        Assert.IsTrue(nested.SelfAndDescendants().Count() > 1, "the formula's own layout was set down inside the node");
        Assert.IsFalse(Words(element).Any(said => said.Contains("```", StringComparison.Ordinal)),
                       "the fence is what the label is, not something drawn on it");
    });

    [TestMethod]
    public void WhatItDrewStandsForTheCharactersItWasWrittenAs() => VisualsSession.OnUi(() =>
    {
        var element = Drawn(Src);

        var from = Src.IndexOf(Inner, StringComparison.Ordinal);
        var to = from + Inner.Length;

        var inside = Pieces(element, MermaidPiece.Nested).Single()
            .SelfAndDescendants()
            .Where(piece => piece.Part is not null && piece.Sits() is { Length: > 0 })
            .ToList();

        Assert.IsTrue(inside.Count > 0, "a nested piece names the source it was drawn from");
        foreach (var piece in inside)
        {
            var sits = piece.Sits();
            Assert.IsTrue(sits.Start >= from && sits.End <= to,
                          $"{piece.Kind} sits at {sits.Start}..{sits.End}, outside the label at {from}..{to}");
        }
    });

    [TestMethod]
    public void AndItDoesSoThreeLanguagesDeepInADocument() => VisualsSession.OnUi(() =>
    {
        // The case the whole arrangement has to survive: a markdown document, holding a diagram, holding a
        // formula on one of its nodes. Three readings, each made from its own slice of source and told where
        // that slice begins — so what the formula drew has to name characters of the *document*, not of the
        // label and not of the diagram.
        const string document = "# Shapes\n\nSome words first.\n\n```mermaid\n" + Src + "```\n\nAnd words after.\n";

        var surface = Settled(document);

        var from = document.IndexOf(Inner, StringComparison.Ordinal);
        var to = from + Inner.Length;

        Assert.IsTrue(from > 0, "the formula is written somewhere in the document");

        var inside = surface.LaidOut.Root.SelfAndDescendants()
            .Where(piece => piece.Kind == MermaidPiece.Nested)
            .SelectMany(piece => piece.SelfAndDescendants())
            .Where(piece => piece.Part is not null && piece.Sits() is { Length: > 0 })
            .ToList();

        Assert.IsTrue(inside.Count > 0, "the formula drew pieces that stand for source");

        foreach (var piece in inside)
        {
            var sits = piece.Sits();

            Assert.IsTrue(sits.Start >= from && sits.Start + sits.Length <= to,
                          $"{piece.Kind} sits at {sits.Start}+{sits.Length}, outside the label at {from}..{to}");
        }

        // And sharply: the characters each piece stands for are the ones written there. Every glyph of the
        // formula is set by the typesetter rather than drawn from a run of words, so what says a piece is in
        // the right place is the source at its span and nothing else.
        var spans = inside.Select(piece => piece.Sits())
                          .Select(sits => (sits.Start, Said: document.Substring(sits.Start, sits.Length)))
                          .ToList();

        CollectionAssert.Contains(spans, (from, Inner), "one piece stands for the whole formula, where the document holds it");
        CollectionAssert.Contains(spans, (from, "x"), "and the x it opens with stands on the document's own x");
        CollectionAssert.Contains(spans, (from + Inner.IndexOf('+', StringComparison.Ordinal), "+"),
                                  "and the plus in the middle of it");
    });

    [TestMethod]
    public void AFormulaOnANodeIsAsWideAsTheFormulaRatherThanAsWideAsThePage() => VisualsSession.OnUi(() =>
    {
        // In a document a fenced diagram stands as a block, and what a label holds inherited that standing — so the
        // formula centred itself across the room the page gave the whole diagram and came back that wide, the node drawn
        // round it and the maths against its far edge. A label is a label: laid at its natural size, standing in a line,
        // as a document lays a formula in a sentence. Only a document shows it; laid on its own a diagram stands Alone
        // and the branch never runs.
        const string document = "# Shapes\n\n```mermaid\n" + Src + "```\n";

        var diagram = Settled(document).LaidOut.Root.SelfAndDescendants()
            .First(piece => piece.Kind == MermaidPiece.Diagram);

        Assert.IsTrue(diagram.Bounds.Width < 400,
                      $"the diagram is as wide as the two small boxes in it — not {diagram.Bounds.Width:N0} of the 900 the page gave it");
    });

    [TestMethod]
    public void ALabelPastedWithTheFenceThatClosedItIsStillThatLanguage() => VisualsSession.OnUi(() =>
    {
        // A block copied out of a document arrives with the fence that closed it. Nothing has to close a label's — what
        // holds the words does — but somebody pasting one means the same thing either way.
        const string closed = "graph TD\n a[\"```latex " + Inner + "```\"] --> b[\"Next\"]\n";

        var tree = Nexaflow.Markdown.Mermaid.Flowchart.FlowchartParser.Parse(closed);

        var body = tree.SelfAndDescendants().Single(node => node.Kind == Nexaflow.Markdown.Ast.Kinds.Nested);
        Assert.AreEqual(Inner, body.Text, "the formula is the formula, without the fence that closed it");

        Assert.AreEqual(closed, tree.Print(), "and the fence it was written with is still written");
        Assert.AreEqual(1, Pieces(Drawn(closed), MermaidPiece.Nested).Count, "and the label is drawn as the formula");
    });

    /// <summary>A whole document on a surface, measured and arranged as a reader is shown it.</summary>
    private static NexaTextSurface Settled(string markdown)
    {
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, Document = new EditedDocument(markdown) };

        surface.Measure(new Size(900, 2000));
        surface.Arrange(new Rect(0, 0, 900, 2000));
        surface.UpdateLayout();

        return surface;
    }

    [TestMethod]
    public void AnOrdinaryLabelIsStillJustWords() => VisualsSession.OnUi(() =>
    {
        var element = Drawn("graph TD\n  a[\"Plain\"] --> b[\"Next\"]\n");

        Assert.AreEqual(0, Pieces(element, MermaidPiece.Nested).Count);
        CollectionAssert.Contains(Words(element), "Plain");
    });

    [TestMethod]
    public void AFenceNamingALanguageNothingDrawsIsStillJustWords() => VisualsSession.OnUi(() =>
    {
        var element = Drawn("graph TD\n  a[\"```nosuchthing hello\"] --> b[\"Next\"]\n");

        Assert.AreEqual(0, Pieces(element, MermaidPiece.Nested).Count);
        CollectionAssert.Contains(Words(element), "```nosuchthing hello",
                                  "what nothing here draws is drawn as the words it is");
    });

    [TestMethod]
    public void TheSourceIsUntouchedByWhatIsDrawnInsideIt() => VisualsSession.OnUi(() =>
    {
        Assert.AreEqual(Src, Drawn(Src).Document.ToString());
    });

    [TestMethod]
    public void ItReachesTheInnerLanguagesOwnTreeAndNotThisOne() => VisualsSession.OnUi(() =>
    {
        var element = Drawn(Src);

        // What a piece stands for is a part of the formula's own parse tree — read by LaTeX's parser, not by
        // anything here — positioned where it was written in the document that holds it.
        var inside = Pieces(element, MermaidPiece.Nested).Single()
            .SelfAndDescendants()
            .Select(piece => piece.Part)
            .OfType<Nexaflow.Markdown.Ast.ISourcePart>()
            .ToList();

        Assert.IsTrue(inside.Count > 0);
        Assert.IsTrue(inside.All(part => part is not Nexaflow.Markdown.Ast.ContentPart { Kind: Nexaflow.Markdown.Ast.Kinds.Words }),
                      "none of it is a word of the flowchart — it is the formula's own tree");
    });

    [TestMethod]
    public void TheOuterTreeHoldsOneNodeSayingWhatIsInsideIt() => VisualsSession.OnUi(() =>
    {
        var block = Nexaflow.Markdown.Mermaid.MermaidBlock.Of(Nexaflow.Markdown.Mermaid.Flowchart.FlowchartParser.Parse(Src));

        var links = block.Reading.Root.SelfAndDescendants()
            .Where(part => Nexaflow.Markdown.Ast.ContentNested.Language(part) is not null)
            .ToList();

        Assert.AreEqual(1, links.Count, "one node for the block, never a parse of it into this tree");
        Assert.AreEqual(Src, block.Reading.Root.Print(), "and the outer tree still prints as it was written");

        var link = Nexaflow.Markdown.Ast.ContentLink.Of(links[0]);
        Assert.IsNotNull(link);
        Assert.AreEqual("latex", link!.Value.Language);
        Assert.AreEqual(Inner, link.Value.Source);
        Assert.AreEqual(Src.IndexOf(Inner, System.StringComparison.Ordinal), link.Value.At,
                        "and it says where that source begins in the document holding it");
    });

    [TestMethod]
    public void EveryDiagramThatDrawsALabelDrawsOneThatIsAnotherContent() => VisualsSession.OnUi(() =>
    {
        // Nothing here was taught about nesting: every diagram's words go through one place, so a label that is a
        // block of something else is drawn as that block wherever labels are drawn.
        foreach (var (what, source) in new[]
                 {
                     ("flowchart, unquoted", "graph TD\n  a[```latex " + Inner + "] --> b[Next]\n"),
                     ("class", "classDiagram\n  class A[\"```latex " + Inner + "\"]\n  A --> B\n"),
                     ("pie", "pie\n  \"```latex " + Inner + "\" : 3\n  \"Rest\" : 1\n"),
                 })
        {
            var element = Drawn(source);

            Assert.AreEqual(1, Pieces(element, MermaidPiece.Nested).Count, what);
            Assert.IsFalse(Words(element).Any(said => said.Contains("```", StringComparison.Ordinal)),
                           $"{what}: the fence is what the label is, not something drawn on it");
        }
    });

    [TestMethod]
    public void WordsAreOnlyAnotherContentWhereTheGrammarSaidSo() => VisualsSession.OnUi(() =>
    {
        // A state description is free text that no grammar has declared may hold another content, so a fence in it is
        // the characters it is. Nothing gets nesting by how its words happen to begin.
        var element = Drawn("stateDiagram-v2\n  s1 : ```latex " + Inner + "\n  s1 --> s2\n");

        Assert.AreEqual(0, Pieces(element, MermaidPiece.Nested).Count);
        Assert.IsTrue(Words(element).Any(said => said.Contains("```latex", StringComparison.Ordinal)));
    });

    [TestMethod]
    public void AWideBlockIsOneThingRatherThanBrokenIntoLines() => VisualsSession.OnUi(() =>
    {
        // A label wider than the wrapping width is broken into lines. A block of another language is not words, so
        // there is nothing in it to break — breaking a tune in half is not a smaller tune.
        const string wide = "a^2 + b^2 + c^2 + d^2 + e^2 + f^2 + g^2 + h^2 + i^2 + j^2 + k^2 + l^2";
        var element = Drawn("graph TD\n  a[\"```latex " + wide + "\"] --> b[\"Next\"]\n");

        Assert.AreEqual(1, Pieces(element, MermaidPiece.Nested).Count);
        Assert.IsFalse(Words(element).Any(said => said.Contains("a^2", StringComparison.Ordinal)),
                       "it was drawn as the formula it is, not re-broken into rows of its own characters");
    });
}
