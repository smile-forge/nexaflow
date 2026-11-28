using System;

using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Visuals.Text.Markdown;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// Typing into a document as it is drawn: a press puts the caret among the words and a key writes there — straight into
/// the source at the offset the words were set from, with nothing reconstructed from what was drawn.
///
/// <para>
/// <strong>What these guard against.</strong> Typing into a drawn document once meant working the source back out of the
/// drawing, which drifted wherever the drawing normalised whitespace — "A font viewer. " landed as "AAfontnviewer." — and
/// could rewrite a construct it did not understand into one it did. Every run of words now names the characters it was
/// set from, so an edit lands exactly where the caret is and nothing it did not touch is written again.
/// </para>
/// </summary>
[TestClass]
[TestCategory("Desktop")]
[DoNotParallelize]
[CoversNode("markdown-inline-editor")]
public class DocumentTypingTests
{
    [TestMethod]
    public void TypingMidParagraphLandsExactlyAtTheCaret_OnTheSameDocument() => UiThread.Run(() =>
    {
        const string original = "A live Process Explorer. An installed-apps manager.";

        MarkdownEditorHarness.Run(original, editor =>
        {
            var drawn = editor.Shown;

            MarkdownEditorHarness.PlaceCaret(editor, original.IndexOf("An installed", StringComparison.Ordinal));
            MarkdownEditorHarness.Type(editor, "A font viewer. ");

            Assert.AreEqual("A live Process Explorer. A font viewer. An installed-apps manager.", editor.Document.ToString());
            Assert.AreSame(drawn, editor.Shown, "the same document, written in — nothing swapped under the reader");
        });
    });

    [TestMethod]
    public void WhatIsTypedStaysWhatWasTyped() => UiThread.Run(() =>
        MarkdownEditorHarness.Run("Some plain text here.", editor =>
        {
            MarkdownEditorHarness.PlaceCaret(editor, "Some ".Length);
            MarkdownEditorHarness.Type(editor, "**bold**");

            // Typing never makes formatting: the asterisks are written so that they read as the asterisks typed.
            Assert.AreEqual(@"Some \*\*bold\*\*plain text here.", editor.Document.ToString());
        }));

    [TestMethod]
    public void TypingBesideSomethingSetHeavyLeavesItAsItWas() => UiThread.Run(() =>
        MarkdownEditorHarness.Run("A **bold** word.", editor =>
        {
            MarkdownEditorHarness.PlaceCaret(editor, 0);
            MarkdownEditorHarness.Type(editor, "Yes, ");

            Assert.AreEqual("Yes, A **bold** word.", editor.Document.ToString());
        }));

    [TestMethod]
    public void TypingInAParagraphOfSeveralLinesLandsWhereTheCaretIs() => UiThread.Run(() =>
        MarkdownEditorHarness.Run("line one\nline two", editor =>
        {
            MarkdownEditorHarness.PlaceCaret(editor, 0);
            MarkdownEditorHarness.Type(editor, "X");

            Assert.AreEqual("Xline one\nline two", editor.Document.ToString());
        }));

    [TestMethod]
    public void NothingTheCaretDidNotTouchIsWrittenAgain() => UiThread.Run(() =>
    {
        // Constructs with more than one spelling, or none this renderer draws as they were written: a rewrite through
        // anything that understood them would normalise them, and none of them may move.
        string[] kept =
        [
            "H~2~O subscript.",
            "Some ==marked== text.",
            "Alt __bold__ delimiters.",
            "Nested ***both*** markers.",
            "Inline `code span` text.",
            "A [link](https://example.com/docs) mid-sentence.",
            "Strike ~~this~~ out.",
            "snake_case_names stay literal.",
            "Parens (and such) & ampersands.",
        ];

        foreach (var line in kept)
            MarkdownEditorHarness.Run("Start. " + line, editor =>
            {
                MarkdownEditorHarness.PlaceCaret(editor, "Start".Length);
                MarkdownEditorHarness.Type(editor, "ed");

                Assert.AreEqual("Started. " + line, editor.Document.ToString(), line);
            });
    });

    [TestMethod]
    [CoversNode("markdown-context-menu")]
    public void MarkdownOffersABlockInEveryLanguageThereIsOneToStartIn_EachDrawnAsItsIcon() => UiThread.Run(() =>
        MarkdownEditorHarness.Run("Below:\n\nAfter.\n", editor =>
        {
            var adds = Ribbon(editor, "Below").Controls.OfType<MiniRibbonChoice>().Single(choice => choice.Id == "insert").Options;

            CollectionAssert.AreEqual(ContentLanguages.Insertable.Select(language => language.DisplayName?.Invoke() ?? language.Name).ToArray(),
                                      adds.Select(option => option.Name).ToArray(), "one for each language, in the table's order");
            Assert.IsTrue(adds.All(option => option.Shape is WpfShape { Geometry: { IsFrozen: true } shape } && !shape.IsEmpty()), "each drawn as its icon");
        }));

    [TestMethod]
    [CoversNode("markdown-context-menu")]
    public void ChoosingOneWritesItsBlockAfterTheParagraph_WithTheCaretAtTheEndOfItsLastLine() => UiThread.Run(() =>
        MarkdownEditorHarness.Run("Below:\n\nAfter.\n", editor =>
        {
            var ribbon = Ribbon(editor, "Below");
            Press(ribbon, Inserting);
            Press(ribbon, Inserting + ".pie");

            Assert.AreEqual("Below:\n\n" + Pie + "\n\nAfter.\n", editor.Document.ToString());
            Assert.AreEqual("Below:\n\n".Length + Pie.LastIndexOf("\n```", System.StringComparison.Ordinal), editor.Shown.Current.Caret,
                "the caret where the block goes on being written");
            Assert.AreEqual(0, MarkdownEditorHarness.Block(editor).Diagnostics.Count, "and the block reads");
        }));

    [TestMethod]
    [CoversNode("markdown-context-menu")]
    public void AtTheEndOfTheDocumentTheBlockEndsIt() => UiThread.Run(() =>
        MarkdownEditorHarness.Run("Only words", editor =>
        {
            var ribbon = Ribbon(editor, "Only");
            Press(ribbon, Inserting);
            Press(ribbon, Inserting + ".pie");

            Assert.AreEqual("Only words\n\n" + Pie + "\n", editor.Document.ToString());
        }));

    /// <summary>The pie's block to start from, as it is written into a document.</summary>
    private const string Pie = "```mermaid\npie\n    title Pets\n    \"Dogs\" : 40\n```";

    /// <summary>The ribbon a right-click on the words <paramref name="over"/> opens.</summary>
    private static DiagramRibbon Ribbon(NexaTextSurface editor, string over)
    {
        var at = editor.Document.ToString().IndexOf(over, System.StringComparison.Ordinal);
        var box = editor.Shown.Laid.Root.SelfAndDescendants().Last(piece => piece.Words is not null && piece.Sits().Start <= at && at < piece.Sits().End).Bounds;

        var ribbon = editor.Shown.BuildRibbon(new Point(box.X + (box.Width / 2), box.Y + (box.Height / 2))) as DiagramRibbon;
        Assert.IsNotNull(ribbon, "a right-click opens the ribbon");
        return ribbon!;
    }

    /// <summary>What the ribbon's one button every block to start drops down from is found by.</summary>
    private const string Inserting = "Diagram_Ribbon_insert";

    /// <summary>Presses the ribbon's button a journey finds by <paramref name="id"/>.</summary>
    private static void Press(DiagramRibbon ribbon, string id)
    {
        var button = Logical(ribbon).OfType<Button>().Single(button => AutomationProperties.GetAutomationId(button) == id);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        MarkdownEditorHarness.Pump();
    }

    private static IEnumerable<DependencyObject> Logical(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var further in Logical(child)) yield return further;
        }
    }
}
