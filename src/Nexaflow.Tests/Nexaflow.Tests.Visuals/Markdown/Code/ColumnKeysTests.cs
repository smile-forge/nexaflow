using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Input;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Engine.Code;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine;
using Nexaflow.IO.Documents;

namespace Nexaflow.Tests.Visuals.Markdown.Code;

/// <summary>
/// Alt with Shift and the arrows, or with a drag, picks out a block of columns in code and text; typing writes on every line of it, and a
/// copy of it is said to be a block. Code past the colouring ceiling is shown as it is written, uncoloured.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("content-column-selection")]
public class ColumnKeysTests
{
    [TestMethod]
    public void AltShiftDown_PicksOutABlock_AndTypingWritesOnEveryLine() => UiThread.Run(() =>
    {
        var engine = Typed("one\ntwo\nsix\n", caret: 0);

        engine.Input(new ContentKey(EditingKey.Down, HeldKeys.Alt | HeldKeys.Shift));
        engine.Input(new ContentKey(EditingKey.Down, HeldKeys.Alt | HeldKeys.Shift));
        engine.Input(new ContentText("//"));

        Assert.AreEqual("//one\n//two\n//six\n", engine.WrittenSource.ToString());

        engine.Undo();
        Assert.AreEqual("one\ntwo\nsix\n", engine.WrittenSource.ToString(), "every line written at once is one step to take back");
    });

    [TestMethod]
    public void AltAndADrag_PicksOutTheColumnsDraggedOver() => UiThread.Run(() =>
    {
        var engine = Typed("abcdef\nghijkl\n", caret: 0);
        var first = engine.Laid.Root.CaretRect(1);
        var second = engine.Laid.Root.CaretRect("abcdef\n".Length + 4);

        engine.Input(new ContentPress(new LayoutPoint(first.X, first.Y + 1), 1, HeldKeys.Alt));
        engine.Input(new ContentDrag(new LayoutPoint(second.X, second.Y + 1)));
        engine.Input(new ContentRelease());

        Assert.AreEqual("bcd\nhij", engine.WrittenPicked().ReplaceLineEndings("\n"));
    });

    [TestMethod]
    public void ABlockCopied_IsItsLines_SaidToBeABlock() => UiThread.Run(() =>
    {
        var engine = Typed("abc\ndef\n", caret: 1);
        var copies = new Copies();
        engine.Events = copies;
        Block(engine, down: 1, right: 1);

        Assert.IsTrue(engine.Copied());

        var copy = copies.Made.Single();
        Assert.AreEqual("b\ne", ContentClipboard.PlainWords(copy).ReplaceLineEndings("\n"));
        Assert.IsTrue(copy.Column);
        Assert.IsTrue(ContentClipboard.Payload(copy).Contains(ContentClipboard.ColumnFormat));
    });

    [TestMethod]
    public void CodePastTheColouringCeiling_IsReadUncoloured() => UiThread.Run(() =>
    {
        var syntax = ContentEngine.Language("csharp").Syntax!;

        Assert.IsNotNull(syntax(ContentDocument.Of("class A { }")));
        Assert.IsNull(syntax(ContentDocument.Of(new string(' ', CodeSyntax.ColoursUpTo + 1))), "too long to colour: shown as written");
    });

    private const string Text = "alpha one\nbeta\ngamma three\n";

    [TestMethod]
    public void ABlock_PicksOutTheSameColumnsOfEveryLine_AsFarAsAShorterLineReaches() => UiThread.Run(() =>
    {
        var engine = Typed(Text, caret: 2);
        Block(engine, down: 2, right: 4);

        Assert.AreEqual("pha \nta\nmma ", engine.WrittenPicked().ReplaceLineEndings("\n"));
        Assert.IsInstanceOfType<ColumnRanges>(engine.State.Selected);
    });

    [TestMethod]
    public void Columns_AreCountedAsTheLineIsSet_ATabReachingItsStop() => UiThread.Run(() =>
    {
        var engine = Typed("\tx\n    y\n", caret: 1);
        Block(engine, down: 1, right: 1);

        Assert.AreEqual("x\ny", engine.WrittenPicked().ReplaceLineEndings("\n"), "a tab and four spaces both reach column four");
    });

    [TestMethod]
    public void WritingOverABlock_WritesOnEveryLine_FillingOutAShortLineOnlyWhereItIsWritten() => UiThread.Run(() =>
    {
        var engine = Typed(Text, caret: 6);
        Block(engine, down: 2, right: 0);
        engine.Input(new ContentText("|"));

        Assert.AreEqual("alpha |one\nbeta  |\ngamma |three\n", engine.WrittenSource.ToString());

        var block = (ColumnRanges)engine.State.Selected!;
        Assert.AreEqual((7, 7), (block.Low, block.High), "typing goes on writing on every line after what was written");
    });

    [TestMethod]
    public void PastingAsManyLinesAsTheBlockHas_PutsALineOnEachLine() => UiThread.Run(() =>
    {
        var engine = Typed("a\nb\nc\n", caret: 1);
        Block(engine, down: 2, right: 0);
        engine.Editor.Make(new ContentEditing.Paste("1\n2\n3", string.Empty));

        Assert.AreEqual("a1\nb2\nc3\n", engine.WrittenSource.ToString());
    });

    [TestMethod]
    public void BackspaceAndDelete_FromABlockOfNoWidth_TakeACharacterOnEveryLineThatHasOne() => UiThread.Run(() =>
    {
        var back = Typed("abc\nde\nfgh\n", caret: 2);
        Block(back, down: 2, right: 0);
        back.Input(new ContentKey(EditingKey.Back, HeldKeys.None));
        Assert.AreEqual("ac\nd\nfh\n", back.WrittenSource.ToString());

        var forward = Typed("abc\nde\nfgh\n", caret: 2);
        Block(forward, down: 2, right: 0);
        forward.Input(new ContentKey(EditingKey.Delete, HeldKeys.None));
        Assert.AreEqual("ab\nde\nfg\n", forward.WrittenSource.ToString(), "the short line has nothing after the block to take");
    });

    [TestMethod]
    public void TypingOnInABlock_JoinsWhatWasTyped_SoItIsTakenBackAsOne() => UiThread.Run(() =>
    {
        var engine = Typed(Text, caret: 0);
        Block(engine, down: 2, right: 0);
        engine.Input(new ContentText("/"));
        engine.Input(new ContentText("/"));

        Assert.AreEqual("//alpha one\n//beta\n//gamma three\n", engine.WrittenSource.ToString());

        engine.Undo();
        Assert.AreEqual(Text, engine.WrittenSource.ToString());
        Assert.IsInstanceOfType<ColumnRanges>(engine.State.Selected, "and the block stands where it was begun");
    });

    /// <summary>A block stretched from the caret <paramref name="down"/> lines and <paramref name="right"/> columns, by Alt with Shift and the arrows.</summary>
    private static void Block(ContentEngine engine, int down, int right)
    {
        for (var line = 0; line < down; line++) engine.Input(new ContentKey(EditingKey.Down, HeldKeys.Alt | HeldKeys.Shift));
        for (var column = 0; column < right; column++) engine.Input(new ContentKey(EditingKey.Right, HeldKeys.Alt | HeldKeys.Shift));
    }

    private static ContentEngine Typed(string text, int caret)
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark);
        engine.EditedDocument = new EditedDocument(text);
        engine.Show(new ShownAs(AvaloniaStyles.Dark) { Language = ContentLanguages.AsTyped });
        engine.Fit(400);
        engine.Apply(engine.State.MoveCaretTo(caret), notify: false);

        return engine;
    }

    /// <summary>What a page is told is copied, kept.</summary>
    private sealed class Copies : IContentEvents
    {
        public List<ContentCopy> Made { get; } = [];

        public Task<bool>? OnCopy(ContentCopy copy)
        {
            this.Made.Add(copy);
            return Task.FromResult(true);
        }

        public bool OnNavigate(string url) => false;

        public bool OnDoubleClick(ContentSelectionChange change) => false;

        public bool OnPaste() => false;

        public LayoutPicture? OnPicture(ContentPart block) => null;

        public bool OnBlockSave(ContentPart block) => false;

        public bool OnPage(bool up) => false;

        public bool OnBeforeChange(EditState from, ContentChange change) => true;

        public void OnSelect(ContentSelectionChange change)
        {
        }
    }
}
