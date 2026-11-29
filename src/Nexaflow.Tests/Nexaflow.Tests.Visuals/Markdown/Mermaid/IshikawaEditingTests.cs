using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Visuals.Text.Markdown;
using ContentElement = Nexaflow.Visuals.Text.Editing.ContentElement;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Visuals.Markdown.Mermaid;

/// <summary>
/// Writing in an ishikawa diagram through the editor that hosts it: the event, a boxed cause and a cause further in are the
/// characters written, so a press puts the caret among them and a keystroke changes the diagram.
/// </summary>
[TestClass]
[TestCategory("Desktop")]
[DoNotParallelize]
[CoversNode("ishikawa-writing")]
public class IshikawaEditingTests : MermaidEditing
{
    private const string Photo = "ishikawa-beta\n  Blurry Photo\n  Process\n    Out of focus\n      Wrong mode\n  User\n    Shaky hands";

    /// <inheritdoc/>
    protected override string Source => Photo;

    [TestMethod]
    public void TypingInTheEventACauseAndACauseFurtherInChangesThem() => UiThread.Run(() =>
        InADocument((editor, diagram) =>
        {
            Assert.IsFalse(diagram.IsReadOnly, "an ishikawa diagram's words are written in");

            PressPast(diagram, "Blurry Photo");
            Write(editor, "s");
            PressPast(diagram, "Process");
            Write(editor, "es");
            PressPast(diagram, "Out of focus");
            Write(editor, "!");
            PressPast(diagram, "Wrong mode");
            Write(editor, "?");

            StringAssert.Contains(diagram.Source, "  Blurry Photos\n  Processes\n    Out of focus!\n      Wrong mode?\n", diagram.Source);
            Assert.AreEqual(0, diagram.Diagnostics.Count);
            StringAssert.Contains(editor.Document.ToString(), "Out of focus!", "and so does the document");
        }));
}
