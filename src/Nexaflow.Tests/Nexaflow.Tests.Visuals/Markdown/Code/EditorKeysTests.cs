using System.Linq;
using Avalonia.Input;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Code;

/// <summary>
/// The keys a text editor has that move and take out by words — and the view of the document a page holds, standing where the engine
/// showing it stands and moving it when the page asks.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("content-editor")]
public class EditorKeysTests
{
    [TestMethod]
    public void CtrlRight_GoesAWordAlong_AndCtrlLeftBack() => UiThread.Run(() =>
    {
        var engine = Typed("int count = total;", caret: 0);

        engine.Input(new ContentKey(EditingKey.Right, HeldKeys.Control));
        Assert.AreEqual(4, engine.State.Caret);

        engine.Input(new ContentKey(EditingKey.Right, HeldKeys.Control));
        engine.Input(new ContentKey(EditingKey.Left, HeldKeys.Control));
        Assert.AreEqual(4, engine.State.Caret);
    });

    [TestMethod]
    public void CtrlShiftRight_PicksOutAWordAtATime() => UiThread.Run(() =>
    {
        var engine = Typed("alpha beta gamma", caret: 0);

        engine.Input(new ContentKey(EditingKey.Right, HeldKeys.Control | HeldKeys.Shift));
        engine.Input(new ContentKey(EditingKey.Right, HeldKeys.Control | HeldKeys.Shift));

        Assert.AreEqual("alpha beta ", engine.WrittenPicked());
    });

    [TestMethod]
    public void CtrlBackspace_TakesOutTheWordBefore_AndCtrlDeleteTheOneAfter() => UiThread.Run(() =>
    {
        var engine = Typed("alpha beta gamma", caret: 11);

        engine.Input(new ContentKey(EditingKey.Back, HeldKeys.Control));
        Assert.AreEqual("alpha gamma", engine.WrittenSource.ToString());

        engine.Input(new ContentKey(EditingKey.Delete, HeldKeys.Control));
        Assert.AreEqual("alpha ", engine.WrittenSource.ToString());

        engine.Undo();
        Assert.AreEqual("alpha gamma", engine.WrittenSource.ToString(), "each was a step of its own to take back");
    });

    [TestMethod]
    public void CtrlB_InText_WritesNoMarks() => UiThread.Run(() =>
    {
        var engine = Typed("plain words", caret: 5);

        engine.Input(new ContentKey(EditingKey.B, HeldKeys.Control));

        Assert.AreEqual("plain words", engine.WrittenSource.ToString(), "text has no way to say strong, so nothing is written");
    });

    [TestMethod]
    public void CtrlB_InMarkdown_MakesWhatIsPickedOutStrong() => UiThread.Run(() =>
    {
        var engine = Typed("Some words here.", caret: 0, language: null);
        engine.Apply(engine.State.Select(5, 5), notify: false);

        engine.Input(new ContentKey(EditingKey.B, HeldKeys.Control));

        Assert.AreEqual("Some **words** here.", engine.WrittenSource.ToString());
    });

    [TestMethod]
    public void TheViewOfTheDocument_StandsWhereTheEngineDoes() => UiThread.Run(() =>
    {
        var engine = Typed("one two three", caret: 0);
        var editor = engine.Editor;
        var moved = 0;
        editor.CaretMoved += (_, _) => moved++;

        engine.Input(new ContentKey(EditingKey.Right, HeldKeys.Control));

        Assert.AreEqual(4, editor.Caret);
        Assert.AreEqual(1, moved);
    });

    [TestMethod]
    public void WhatAPageAsksOfTheView_IsMadeByTheEngine() => UiThread.Run(() =>
    {
        var engine = Typed("one two three", caret: 0);

        engine.Editor.Select(4, 3);
        Assert.AreEqual("two", engine.WrittenPicked());

        engine.Editor.ReplaceSelection("2");
        Assert.AreEqual("one 2 three", engine.WrittenSource.ToString());

        engine.Undo();
        Assert.AreEqual("one two three", engine.WrittenSource.ToString(), "what the page wrote was one step to take back");
    });

    [TestMethod]
    public void AViewHandedOver_KeepsTheCaretThePagePutThere() => UiThread.Run(() =>
    {
        var document = new EditedDocument("first second");
        var editor = new ContentEditor(document);
        editor.MoveCaretTo(6);

        var engine = Typed("ignored", caret: 0);
        engine.Editor = editor;

        Assert.AreEqual("first second", engine.WrittenSource.ToString());
        Assert.AreEqual(6, engine.State.Caret);
        Assert.IsTrue(editor.IsShown);
    });

    private static ContentEngine Typed(string text, int caret, string? language = ContentLanguages.AsTyped)
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, language ?? ContentLanguages.MarkdownLanguage);
        engine.EditedDocument = new EditedDocument(text);
        engine.Show(new ShownAs(AvaloniaStyles.Dark) { WrapsLines = language is not null });
        engine.Fit(400);
        engine.Apply(engine.State.MoveCaretTo(caret), notify: false);

        return engine;
    }
}
