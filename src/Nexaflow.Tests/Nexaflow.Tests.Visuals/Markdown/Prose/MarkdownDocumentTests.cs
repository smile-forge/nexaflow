using System.Linq;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Prose;

namespace Nexaflow.Tests.Visuals.Markdown.Prose;

/// <summary>
/// Writing into a markdown document that is drawn rather than typed out: what taking back a character means where the
/// character is not on the screen, and what pressing a tick means.
/// </summary>
[TestClass]
[CoversNode("markdown-text")]
public class MarkdownDocumentTests
{
    // ── Backspace at the end of a line shows the line ───────────────────────

    [TestMethod]
    public void BackspaceAtTheEndOfATitleShowsTheLineAsItWasWritten()
    {
        // The hashes are not on the screen, so there is nothing there to take back. What a reader at the end of a
        // title is reaching for is the markup.
        var shown = Erase("# Title\n\nwords\n", caret: 7);

        Assert.AreEqual(0, shown?.Raw?.Start);
        Assert.AreEqual(7, shown?.Raw?.End);
    }

    [TestMethod]
    public void AShownLineIsDrawnAsItsCharacters()
    {
        var state = Erase("# Title\n\nwords\n", caret: 7)!;
        var laid = Laying.Lay(ContentLanguages.MarkdownLanguage, state.Document.ToString(), 480, shown: state.Raw);

        var source = laid.Root.SelfAndDescendants().Where(piece => piece.Kind == LayoutText.SourceKind).ToList();

        Assert.AreEqual(1, source.Count);
        Assert.AreEqual("# Title", source[0].Words!.Glyphs.Text);
    }

    [TestMethod]
    public void BackspaceAtTheEndOfALineThatIsDrawnAsItselfTakesBackACharacter()
    {
        // Nothing hidden on it, so the key means what it always means and the element is left to do it.
        Assert.IsNull(Erase("plain words\n", caret: 11));
    }

    [TestMethod]
    public void BackspaceInTheMiddleOfALineTakesBackACharacter()
    {
        Assert.IsNull(Erase("# Title\n", caret: 4));
    }

    [TestMethod]
    public void BackspaceAtTheEndOfAWordSetHeavyShowsTheMarksRoundIt()
    {
        Assert.IsNotNull(Erase("a **bold** word\n", caret: 15)?.Raw);
    }

    [TestMethod]
    public void AShownLineIsTextToItsEndsAndNoFurther()
    {
        var state = WrittenState.Of("# Title\n", 0, null, new RawZone(0, 7));
        var content = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, ContentLanguages.MarkdownLanguage);

        // At its start there is nothing of it left to take, so the key stops rather than eating the line before it.
        Assert.IsNotNull(ContentEngine.Edited(EditKind.Erasing, string.Empty, Land(content, state)));

        // Anywhere inside it, it is ordinary text.
        Assert.IsNull(ContentEngine.Edited(EditKind.Erasing, string.Empty, Land(content, state with { State = state.State with { Caret = 4 } })));
    }

    [TestMethod]
    public void TypingIntoAShownLineKeepsItShown()
    {
        var state = WrittenState.Of("# Title\n", 7, null, new RawZone(0, 7));
        var content = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, ContentLanguages.MarkdownLanguage);

        var typed = ContentEngine.Edited(EditKind.Typing, "!", Land(content, state)) is { } change ? state.OnceRewritten(change, ContentLanguages.Markdown) : null;

        Assert.AreEqual("# Title!\n", typed?.Document.ToString());
        Assert.AreEqual(8, typed?.Raw?.End);
    }

    [TestMethod]
    public void DeleteIsLeftAloneEntirely()
    {
        var content = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, ContentLanguages.MarkdownLanguage);
        var state = WrittenState.Of("# Title\n", 7);

        Assert.IsNull(ContentEngine.Edited(EditKind.Deleting, string.Empty, Land(content, state)));
    }

    // ── Ticking ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void TickingWritesTheTickIntoTheSource() => UiThread.Run(() =>
        Assert.AreEqual("- [x] to do\n", Pressed("- [ ] to do\n", box: 0).Markdown));

    [TestMethod]
    public void TickingSomethingAlreadyTickedTakesItBack() => UiThread.Run(() =>
        Assert.AreEqual("- [ ] done\n", Pressed("- [x] done\n", box: 0).Markdown));

    [TestMethod]
    public void ADocumentOnlyBeingReadIsNotWrittenByAPress() => UiThread.Run(() =>
        Assert.AreEqual("- [ ] to do\n", Pressed("- [ ] to do\n", box: 0, readOnly: true).Markdown));

    [TestMethod]
    public void TheBoxPressedIsTheOneThatGetsWritten() => UiThread.Run(() =>
    {
        const string source = "- [ ] to do\n- [x] done\n";

        Assert.AreEqual("- [x] to do\n- [x] done\n", Pressed(source, box: 0).Markdown);
        Assert.AreEqual("- [ ] to do\n- [ ] done\n", Pressed(source, box: 1).Markdown);
    });

    [TestMethod]
    public void TickingIsAnEditTheDocumentIsToldOf() => UiThread.Run(() =>
    {
        var told = 0;

        Pressed("- [ ] to do\n", box: 0, before: element => element.Engine.SourceChanged += (_, _) => told++);

        Assert.AreEqual(1, told, "whoever follows the document hears of it, as of any other edit");
    });

    // ── What a word says when the pointer rests on it ───────────────────────

    [TestMethod]
    public void AnAbbreviationSaysWhatItStandsForWhilePointedAt() => UiThread.Run(() =>
    {
        var element = Laid("*[HTML]: HyperText Markup Language\n\nHTML is a thing\n");
        var word = element.Laid.Root.SelfAndDescendants().First(piece => piece.Words?.Glyphs.Text == "HTML");

        element.PointerAt(Middle(word));

        Assert.AreEqual("HyperText Markup Language", element.Saying);
    });

    [TestMethod]
    public void AndWordsThatStandForNothingElseSayNothing() => UiThread.Run(() =>
    {
        var element = Laid("*[HTML]: HyperText Markup Language\n\nHTML is a thing\n");
        var abbreviation = element.Laid.Root.SelfAndDescendants().First(piece => piece.Words?.Glyphs.Text == "HTML");
        var plain = element.Laid.Root.SelfAndDescendants().First(piece => piece.Words?.Glyphs.Text.Contains("is a thing") == true);

        element.PointerAt(Middle(abbreviation));
        element.PointerAt(Middle(plain));

        Assert.IsNull(element.Saying, "moving off the word takes what it said away");
    });

    [TestMethod]
    public void ThePointerIsABarOnlyOverWriting() => UiThread.Run(() =>
    {
        var element = Laid("Short.\n\n> quoted\n\n```cs\nvar x = 1;\n```\n\nEnd.\n");

        foreach (var words in new[] { "Short.", "quoted", "End." })
        {
            var piece = element.Laid.Root.SelfAndDescendants().First(one => one.Words?.Glyphs.Text == words);

            Assert.AreEqual(PointerShape.Text, element.PointerAt(Middle(piece)), $"over '{words}'");
            Assert.AreEqual(PointerShape.Arrow,
                            element.PointerAt(new Avalonia.Point(piece.Bounds.Right + 80, piece.Bounds.Y + (piece.Bounds.Height / 2))),
                            $"on the blank page beside '{words}'");
        }
    });

    [TestMethod]
    public void ADocumentOfNothingButLineEndingsStillHasSomewhereForTheCaret() => UiThread.Run(() =>
    {
        var element = Laid("\n\n");

        element.TakeCaret(1);

        Assert.IsFalse(element.Laid.Root.CaretRect(element.Caret).IsEmpty);
    });

    private static ShownEngine Laid(string source) => new(source, room: 480);

    private static Avalonia.Point Middle(LayoutPiece piece) =>
        new(piece.Bounds.X + (piece.Bounds.Width / 2), piece.Bounds.Y + (piece.Bounds.Height / 2));

    /// <summary>A document laid out, and its <paramref name="box"/>th task box pressed as a reader presses it.</summary>
    private static ShownEngine Pressed(string source, int box, bool readOnly = false, System.Action<ShownEngine>? before = null)
    {
        var element = new ShownEngine(source, readOnly: readOnly, room: 480);
        before?.Invoke(element);

        var tick = element.Laid.Root.SelfAndDescendants().Where(piece => piece.Kind == LayoutPieces.Tick).ElementAt(box);

        element.BeginPointerSelect(new Avalonia.Point(tick.Bounds.X + (tick.Bounds.Width / 2), tick.Bounds.Y + (tick.Bounds.Height / 2)));
        element.EndPointerSelect();

        return element;
    }

    // ── Reading the answers ─────────────────────────────────────────────────

    private static WrittenState? Erase(string source, int caret)
    {
        var content = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, ContentLanguages.MarkdownLanguage);

        var state = WrittenState.Of(source, caret);

        return ContentEngine.Edited(EditKind.Erasing, string.Empty, Land(content, state)) is { } erased ? state.OnceRewritten(erased, ContentLanguages.Markdown) : null;
    }

    private static Landing Land(ContentEngine engine, WrittenState state) =>
        new(state.State, engine.Lay(state.Document, AvaloniaStyles.Dark, 480, readOnly: false, state.State), null);
}
