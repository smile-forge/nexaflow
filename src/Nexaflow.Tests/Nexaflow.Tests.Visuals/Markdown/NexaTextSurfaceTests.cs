using System.Collections.Generic;
using System.Linq;
using Avalonia;

using Avalonia.Input;
using Nexaflow.Interaction;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Prose;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using KeyModifiers = Avalonia.Input.KeyModifiers;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// The whole document on one page: what a search turned up, where a reference leads, and what the host is
/// asked to do.
///
/// <para>
/// <strong>One element, not one per block.</strong> The prose, the diagrams and the tunes are all pieces of
/// a single laid tree, so a search looks in one place and a drag runs from a word into a chart with nothing
/// forwarding gestures between controls.
/// </para>
/// </summary>
[TestClass]
[TestCategory("UI")]
[DoNotParallelize]
[CoversNode("markdown-text")]
public class NexaTextSurfaceTests
{
    private const string Doc =
        "# Getting Started\n\nSome words about chrome.\n\n"
        + "```mermaid\npie\n  \"chrome\" : 40\n  \"firefox\" : 12\n```\n\n"
        + "## Notes\n\n1. one\n1. two\n1. three\n";

    [TestMethod]
    public void ASearchLooksInOnePlaceAndFindsWhatIsInsideADiagramToo() => VisualsSession.OnUi(() =>
    {
        var surface = Shown(Doc);

        Assert.AreEqual(2, surface.Find("chrome"), "once in the prose and once inside the chart");
        Assert.AreEqual(0, surface.At, "and it goes to the first straight away");
    });

    [TestMethod]
    public void AndFindsWhatIsOnlyDrawnAsWellAsWhatIsWritten() => VisualsSession.OnUi(() =>
    {
        // Every item was numbered 1. and the page says 1. 2. 3. — and the chart says 23.1%, which nobody
        // wrote either. Both are things a reader can see and neither is anywhere in the source.
        var surface = Shown(Doc);

        Assert.AreEqual(0, MarkdownFind.Every(Doc, "3.").Count, "nowhere does the source say it");

        var found = surface.Find("3.");

        Assert.IsTrue(found >= 1, "the marker drawn for the third item, at least");
        Assert.IsTrue(surface.Found.All(place => !Doc.Substring(place.Start, place.Length).Contains("3.")),
            "and every one of them stands for characters that say something else");
    });

    [TestMethod]
    public void SteppingThroughThemComesBackRoundBothWays() => VisualsSession.OnUi(() =>
    {
        var surface = Shown(Doc);
        surface.Find("chrome");

        Assert.IsTrue(surface.Next());
        Assert.AreEqual(1, surface.At);

        Assert.IsTrue(surface.Next());
        Assert.AreEqual(0, surface.At, "past the last is the first again");

        Assert.IsTrue(surface.Previous());
        Assert.AreEqual(1, surface.At, "and before the first is the last");
    });

    [TestMethod]
    public void AndStoppingIsARepaintWithNothingToPutBack() => VisualsSession.OnUi(() =>
    {
        // Nothing in the tree was changed to mark a hit, so there is no state to get out of step with the
        // document — which is why a search survives the document being written in.
        var surface = Shown(Doc);
        surface.Find("chrome");

        surface.Stop();

        Assert.AreEqual(0, surface.Found.Count);
        Assert.AreEqual(-1, surface.At);
        Assert.AreEqual(0, surface.Editor.Found.Places.Count);
    });

    [TestMethod]
    public void AndASearchThatFindsNothingSaysSoWithoutGoingAnywhere() => VisualsSession.OnUi(() =>
    {
        var surface = Shown(Doc);

        Assert.AreEqual(0, surface.Find("nothing says this"));
        Assert.AreEqual(-1, surface.At);
        Assert.IsFalse(surface.Next());
    });

    [TestMethod]
    public void ShowingSomethingElseTakesTheSearchWithIt() => VisualsSession.OnUi(() =>
    {
        var surface = Shown(Doc);
        surface.Find("chrome");

        surface.Document.Load("Something else entirely.\n");

        Assert.AreEqual(0, surface.Found.Count, "a search is about a document, and this is a different one");
        StringAssert.Contains(surface.Markdown, "Something else");
    });

    [TestMethod]
    public void AReferenceLeadsBackToWhatItNamedAfterTheDocumentHasMovedOn() => VisualsSession.OnUi(() =>
    {
        var surface = Shown(Doc);

        Assert.IsTrue(surface.GoTo(ContentPath.Read("list/item#2")));
        Assert.IsTrue(surface.GoTo(ContentPath.Read("heading:notes")));

        // And as far as it still goes, where it no longer goes all the way.
        Assert.IsTrue(surface.GoTo(ContentPath.Read("list/item#40")));
        Assert.IsFalse(surface.GoTo(ContentPath.Read("nothing-is-called-this")));
    });

    [TestMethod]
    public void ALineNumberGoesToWhatWasDrawnForThatLine() => VisualsSession.OnUi(() =>
    {
        var surface = Shown(Doc);

        Assert.IsTrue(surface.GoTo(1));
        Assert.IsTrue(surface.GoTo(3));

        // A line inside a fence is a few pixels of a picture, so what is brought into view is the picture.
        Assert.IsTrue(surface.GoTo(7));

        Assert.IsTrue(surface.GoTo(900), "and a line that is no longer there lands at the end rather than throwing");
    });

    [TestMethod]
    public void CopyingIsSomethingTheHostIsAskedToDo() => VisualsSession.OnUi(() =>
    {
        // Whether text copies is the page's. The surface says what would be copied and asks; it does not reach out and put
        // it anywhere.
        var surface = Shown(Doc);
        var asked = new List<ContentCopy>();
        surface.Copying += (_, e) => { asked.Add(e.Copy); e.Placed = Task.FromResult(true); };

        Picked(surface);
        Assert.IsTrue(surface.Pressed(Key.C, KeyModifiers.Control), "Ctrl+C was taken");

        Assert.AreEqual(1, asked.Count);
        StringAssert.Contains(asked[0].Markdown, "firefox", "with what would go on the clipboard already worked out");
        Assert.IsFalse(asked[0].Markdown.Contains("Getting Started", StringComparison.Ordinal), "the block chosen, not the document");
    });

    [TestMethod]
    public void AndWhereNoPageAnswers_NothingIsCopied() => VisualsSession.OnUi(() =>
    {
        var surface = Shown(Doc);
        var asked = 0;
        surface.Copying += (_, _) => asked++;

        Picked(surface);

        Assert.IsFalse(surface.Pressed(Key.C, KeyModifiers.Control), "Ctrl+C was taken with nobody to place the copy");
        Assert.AreEqual(1, asked, "and the page was still asked");
    });

    /// <summary>Picks out the whole of the diagram, which is what makes a copy of it a copy of that block.</summary>
    private static void Picked(NexaTextSurface surface)
    {
        var fence = Doc.IndexOf("```mermaid", StringComparison.Ordinal);

        surface.Select(fence, Doc.IndexOf("```\n", fence + 3, StringComparison.Ordinal) + 4 - fence);
    }

    [TestMethod]
    public void CopyingADiagramCarriesThePictureAsWellAsTheLinesItIsWrittenAs() => VisualsSession.OnUi(() =>
    {
        // Pasted into a document the picture is what was wanted; pasted into an editor the lines are. Both go, and whatever
        // takes the copy chooses — nobody means to paste a chart as the word "pie" and a pair of numbers.
        var surface = Shown(Doc);
        var asked = new List<ContentCopy>();
        surface.Copying += (_, e) => { asked.Add(e.Copy); e.Handled = true; };

        Picked(surface);
        surface.Pressed(Key.C, KeyModifiers.Control);

        Assert.IsNotNull(asked[0].Picture, "the picture the diagram draws");
        StringAssert.Contains(asked[0].Markdown, "firefox", "and the lines it is written as");
        Assert.IsTrue(ContentClipboard.Payload(asked[0]).Contains(DragKinds.Image), "both of them on the clipboard");
    });

    [TestMethod]
    public void AHostThatRefusesAChangeKeepsEveryWordItHad() => VisualsSession.OnUi(() =>
    {
        // A host may own what is written — a document somebody else is saving, a field being checked as it is typed in. It is
        // asked before anything is written rather than told afterwards, so a refusal costs nothing to undo.
        var surface = Shown("Words.\n");
        surface.IsReadOnly = false;
        surface.MoveCaretTo("Words.".Length);

        surface.Typed("!");
        StringAssert.Contains(surface.Document.ToString(), "!", "with nobody refusing, it is written");

        var asked = 0;
        surface.Changing += (_, e) => { asked++; e.Refused = true; };

        var before = surface.Document.ToString();
        surface.Typed("?");

        Assert.AreEqual(1, asked, "asked once, before writing");
        Assert.AreEqual(before, surface.Document.ToString(), "and the refusal left every word as it was");
    });

    [TestMethod]
    public void AndCopyingCodeCarriesNoPicture() => VisualsSession.OnUi(() =>
    {
        // The same answer that leaves a code fence's Save button off leaves its picture off here.
        const string source = "```csharp\nvar x = 1;\n```\n\nWords.\n";
        var surface = Shown(source);
        var asked = new List<ContentCopy>();
        surface.Copying += (_, e) => { asked.Add(e.Copy); e.Handled = true; };

        surface.Select(0, source.IndexOf("```\n", 3, StringComparison.Ordinal) + 4);
        surface.Pressed(Key.C, KeyModifiers.Control);

        Assert.IsNull(asked[0].Picture);
        StringAssert.Contains(asked[0].Markdown, "var x = 1;", "the code, which is the best copy of code there is");
        Assert.IsFalse(ContentClipboard.Payload(asked[0]).Contains(DragKinds.Image));
    });

    [TestMethod]
    public void TwoPressesOnABlockShowItAsItWasWritten() => VisualsSession.OnUi(() =>
    {
        var surface = new ShownEngine("# Title\n\nSome **bold** words.\n", room: 640);

        surface.PointerDoubleClick(Middle(surface, "bold"));

        Assert.AreEqual((9, 20), surface.ShownAsWritten, "the paragraph, without the line ending that closes it");
        Assert.IsTrue(surface.Laid.Root.SelfAndDescendants().Any(piece => piece.Words?.Glyphs.Text == "Some **bold** words."),
                      "drawn as its characters");
        Assert.IsTrue(surface.Current.Caret is >= 9 and <= 29, "the caret is in it");
    });

    [TestMethod]
    public void AndItIsDrawnAgainOnceTheCaretLeavesIt() => VisualsSession.OnUi(() =>
    {
        var surface = new ShownEngine("# Title\n\nSome **bold** words.\n", room: 640);
        surface.PointerDoubleClick(Middle(surface, "bold"));

        surface.TakeCaret(2);

        Assert.IsNull(surface.ShownAsWritten);
    });

    [TestMethod]
    public void EveryKindOfBlockOpensWholeAndIsDrawnAgainOnceTheCaretLeaves() => VisualsSession.OnUi(() =>
    {
        (string Block, string Word)[] blocks =
        [
            ("# Title words\n", "Title"),
            ("> quoted words\n> more\n", "quoted"),
            ("- item words\n- two\n", "item"),
            ("| a | b |\n|---|---|\n| cell | d |\n", "cell"),
            ("```cs\nvar x = 1;\n```\n", "var"),
            ("> [!NOTE]\n> alert words\n", "alert"),
            ("Term\n:   described words\n", "described"),
        ];

        foreach (var (block, word) in blocks)
        {
            var source = "Intro.\n\n" + block + "\nOutro.\n";
            var surface = new ShownEngine(source, room: 640);

            surface.PointerDoubleClick(Middle(surface, word));

            Assert.AreEqual((8, block.TrimEnd('\n').Length), surface.ShownAsWritten, $"{block.Trim()}: the whole of it, opened");
            Assert.IsTrue(surface.Laid.Root.SelfAndDescendants().Any(piece => piece.Words?.Glyphs.Text == block.TrimEnd('\n')),
                          $"{block.Trim()}: drawn as the characters it was written as, marks and all");

            surface.TakeCaret(source.Length - 2);

            Assert.IsNull(surface.ShownAsWritten, $"{block.Trim()}: drawn again once the caret leaves it");
        }
    });

    [TestMethod]
    public void EscapeDrawsABlockAgainAndKeepsWhatWasWrittenInIt() => VisualsSession.OnUi(() =>
    {
        var surface = new ShownEngine("Some **bold** words.\n", room: 640);
        surface.PointerDoubleClick(Middle(surface, "bold"));
        surface.Type('!');

        Assert.IsTrue(surface.Pressed(Key.Escape, KeyModifiers.None));
        Assert.IsNull(surface.ShownAsWritten);
        StringAssert.Contains(surface.Document.ToString(), "!", "what was typed stays typed");
    });

    [TestMethod]
    public void AndTwoPressesInABlockAlreadyShownAreLeftToPickOutAWord() => VisualsSession.OnUi(() =>
    {
        var surface = new ShownEngine("Some **bold** words.\n", room: 640);

        surface.PointerDoubleClick(Middle(surface, "bold"));
        Assert.IsNotNull(surface.ShownAsWritten, "the first two presses opened it");

        surface.PointerDoubleClick(Middle(surface, "bold"));

        Assert.IsTrue(surface.SelectionLength > 0, "and the second two picked a word out of it instead");
    });

    [TestMethod]
    public void AndNothingIsShownAsWrittenWhereTheDocumentIsOnlyRead() => VisualsSession.OnUi(() =>
    {
        var surface = new ShownEngine("Some **bold** words.\n", readOnly: true, room: 640);

        surface.PointerDoubleClick(Middle(surface, "bold"));

        Assert.IsNull(surface.ShownAsWritten);
    });

    // ── Reading the answers ─────────────────────────────────────────────────

    [TestMethod]
    public void ADiagramWrittenInAlone_GivenNoWidth_IsLaidAtAPagesWidth_UnlessItsWidthIsUnlimited() => VisualsSession.OnUi(() =>
    {
        var chart = "flowchart LR\n" + string.Concat(Enumerable.Range(0, 9).Select(at => $"  n{at}[Step {at}] --> n{at + 1}[Step {at + 1}]\n"));

        var page = VisualsSession.Staged(new NexaTextSurface { WrittenIn = "mermaid", Document = new EditedDocument(chart) });
        page.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        var unlimited = VisualsSession.Staged(new NexaTextSurface { WrittenIn = "mermaid", Document = new EditedDocument(chart), UnlimitedWidth = true });
        unlimited.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        Assert.IsTrue(page.DesiredSize.Width <= 700, $"given no width, it is fitted to the room a page is set in: {page.DesiredSize.Width}");
        Assert.IsTrue(unlimited.DesiredSize.Width > 700, $"with its width unlimited it is laid at its own size: {unlimited.DesiredSize.Width}");
        Assert.IsFalse(unlimited.LaidOut.Root.SelfAndDescendants().Any(piece => piece.Kind == Nexaflow.Markdown.Mermaid.MermaidPiece.Reduced),
                       "and so is not drawn smaller");
    });

    private static NexaTextSurface Shown(string markdown, ILayoutActions? host = null)
    {
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, Host = host, Document = new EditedDocument(markdown) };

        surface.Measure(new Size(640, 2000));
        surface.Arrange(new Rect(0, 0, 640, 2000));
        surface.UpdateLayout();

        return surface;
    }

    [TestMethod]
    public void TheCaretWalksFromProseIntoAFormulaAndOutTheOtherSide() => VisualsSession.OnUi(() =>
    {
        // The formula is pieces of the same laid tree as the words either side of it, so the arrow steps into it as
        // it steps from one word to the next: one walk, each step further on, with nothing handing the caret over.
        const string document = "Area $x^2$ of it.\n";
        var surface = Shown(document);
        var opens = document.IndexOf('$');
        var closes = document.LastIndexOf('$');

        surface.TakeCaret(0);

        var walked = new List<int> { surface.Caret };
        for (var step = 0; step < 100 && surface.Pressed(Key.Right, KeyModifiers.None); step++) walked.Add(surface.Caret);

        Assert.IsTrue(walked.Contains(opens + 1), $"into the formula's first character: {string.Join(",", walked)}");
        Assert.IsTrue(walked.Contains(closes + 1), $"and out again past its last: {string.Join(",", walked)}");
        CollectionAssert.AreEqual(walked.OrderBy(at => at).ToList(), walked, "each step further on than the last");
    });

    /// <summary>
    /// The middle of whatever piece shows <paramref name="words"/>, which is where a pointer resting on it
    /// would be.
    /// </summary>
    /// <remarks>
    /// Give it something short. A run is one piece of one line set one way, and a stretch of code is split
    /// into a piece per token the moment a grammar has read it — so a phrase that was one run a moment ago is
    /// six of them once the colouring lands.
    /// </remarks>
    private static Point Middle(NexaTextSurface surface, string words)
    {
        var piece = surface.LaidOut.Root.SelfAndDescendants()
            .First(one => one.Words is { } said && said.Glyphs.Text.Contains(words));

        return new Point(piece.Bounds.X + (piece.Bounds.Width / 2), piece.Bounds.Y + (piece.Bounds.Height / 2));
    }

    private static Point Middle(ShownEngine shown, string words)
    {
        var piece = shown.Laid.Root.SelfAndDescendants()
            .First(one => one.Words is { } said && said.Glyphs.Text.Contains(words));

        return new Point(piece.Bounds.X + (piece.Bounds.Width / 2), piece.Bounds.Y + (piece.Bounds.Height / 2));
    }

    private sealed class Host(List<LayoutAct> asked) : ILayoutActions
    {
        public bool Invoke(LayoutAct act)
        {
            asked.Add(act);

            return true;
        }

        public IReadOnlyList<LayoutIntent> Menu(LayoutAct act) => [];
    }

    [TestMethod]
    public void APageReadAsWhatItDrawsIsSearchedAndQuotedAsItsWords() => VisualsSession.OnUi(() =>
    {
        var surface = new NexaTextSurface { WrittenIn = RtfParser.Language, Document = new EditedDocument(@"{\rtf1\pard Keep the {\b paragraph} here.\par}") };

        surface.Measure(new Size(640, 2000));
        surface.Arrange(new Rect(0, 0, 640, 2000));
        surface.UpdateLayout();

        Assert.AreEqual(0, surface.Find("pard"), "a control word is nothing a reader can see");
        Assert.AreEqual(1, surface.Find("paragraph"));
        Assert.AreEqual("Keep the paragraph here.", surface.Preview(0), "quoted as it reads, not as it is written");
    });
}
