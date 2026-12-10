using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// The document written in somewhere else — the raw half of a page showing it twice — and taken here as an edit of the same
/// document: a step that can be taken back here, and a search that goes on finding what it found. A different document is
/// still a different document, with nothing of the last one kept.
/// <para>Interactive desktop only — the editor builds its document during a render pass.</para>
/// </summary>
[TestClass]
[TestCategory("Desktop")]
[DoNotParallelize]
[CoversNode("markdown-block-undo")]
public class EditsFromElsewhereTests
{
    private const string Doc = "A zebra up top.\n\nThen some words.\n\nA zebra further down.\n";

    [TestMethod]
    public void AnEditWrittenElsewhere_IsAStepThatCanBeTakenBackHere() =>
        VisualsSession.OnUi(() => MarkdownEditorHarness.Run(Doc, editor =>
        {
            editor.Write(ContentChange.Write(Doc.IndexOf("some words", StringComparison.Ordinal), "some words".Length, "some more words"));

            StringAssert.Contains(editor.Document.ToString(), "some more words");
            Assert.IsTrue(editor.CanUndo, "it is a step, not another document");

            editor.Undo();
            Assert.AreEqual(Doc, editor.Document.ToString());
        }));

    [TestMethod]
    public void AndKeysWrittenOneAfterAnotherThereAreOneStep() =>
        VisualsSession.OnUi(() => MarkdownEditorHarness.Run(Doc, editor =>
        {
            var at = Doc.IndexOf("words", StringComparison.Ordinal);

            foreach (var key in "many ")
                editor.Write(ContentChange.Write(at++, 0, key.ToString()));

            StringAssert.Contains(editor.Document.ToString(), "some many words");

            editor.Undo();
            Assert.AreEqual(Doc, editor.Document.ToString(), "typed in one place, taken back at once");
        }));

    [TestMethod]
    public void ASearch_GoesOnFindingWhatItFound_WithTheOneLookedAtWhereItWent() =>
        VisualsSession.OnUi(() => MarkdownEditorHarness.Run(Doc, editor =>
        {
            Assert.AreEqual(2, editor.Find("zebra"));
            editor.Next();   // the second, further down
            var second = editor.Found[editor.At].Start;

            var written = "A zebra written in above.\n\n" + Doc;
            editor.Write(ContentChange.Write(0, 0, "A zebra written in above.\n\n"));

            Assert.AreEqual(3, editor.Found.Count, "the one written in is found too");
            Assert.AreEqual(second + "A zebra written in above.\n\n".Length, editor.Found[editor.At].Start,
                "and the one looked at is still the one it was, where it went");
            Assert.AreEqual("zebra", written.Substring(editor.Found[editor.At].Start, 5));
        }));

    [TestMethod]
    public void ADifferentDocument_KeepsNothingOfTheLast() =>
        VisualsSession.OnUi(() => MarkdownEditorHarness.Run(Doc, editor =>
        {
            editor.Find("zebra");
            editor.Write(ContentChange.Write(Doc.Length, 0, "\nMore.\n"));

            editor.Document.Load("Another document altogether, with a zebra in it.\n");
            editor.UpdateLayout();

            Assert.AreEqual(0, editor.Found.Count, "nothing found in the last one is looked at in this one");
            Assert.IsFalse(editor.CanUndo, "and nothing of it can be taken back into this one");
        }));
}
