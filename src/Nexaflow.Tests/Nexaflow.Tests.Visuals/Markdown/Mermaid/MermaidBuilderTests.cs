using System.Linq;
using Avalonia;
using Avalonia.Media;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Engine.Mermaid;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Layout.Mermaid;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Visuals.Markdown.Mermaid;

/// <summary>
/// The drawing end every Mermaid diagram shares: a diagram drawn at the origin is framed under its title with whatever
/// could not be read set beneath it, and a block whose header names no type is shown as written with the reason.
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("mermaid-builder")]
public class MermaidBuilderTests
{
    /// <summary>The clear air between the card's edge and what is drawn on it — see DiagramSheet.</summary>
    private const double Pad = 12;
    [TestMethod]
    public void AFrontMatterTitleIsSetOverTheDiagram_AndCarriesWhatWasWrittenForIt() => VisualsSession.OnUi(() =>
    {
        const string source = "---\ntitle: Pets\n---\npie\n  \"Dogs\" : 1";
        var laid = Box.Build(source);

        var title = Pieces(laid, MermaidPiece.Title).Single();
        Assert.AreEqual("Pets", Text(source, title.Part));

        var box = Pieces(laid, Box.Kind).Single();
        Assert.IsTrue(box.Bounds.Top >= title.Bounds.Bottom, "the diagram starts under its title");
        Assert.AreEqual(0, laid.Trouble.Count);
    });

    [TestMethod]
    public void WithNoTitleTheDiagramIsAtTheTop() => VisualsSession.OnUi(() =>
    {
        var laid = Box.Build("pie\n  \"Dogs\" : 1");

        // At the top of the card, which every diagram is drawn on — see DiagramSheet.Card.
        Assert.IsFalse(Pieces(laid, MermaidPiece.Title).Any());
        Assert.AreEqual(laid.Root.Bounds.Top + Pad, Pieces(laid, Box.Kind).Single().Bounds.Top, 0.001);
        Assert.AreEqual(new LayoutSize(Box.Width + (Pad * 2), Box.Height + (Pad * 2)), laid.Size);
    });

    [TestMethod]
    public void TheWholeBlockIsOnePieceStandingForAllOfIt() => VisualsSession.OnUi(() =>
    {
        const string source = "pie\n  \"Dogs\" : 1";
        var root = Box.Build(source).Root;

        Assert.AreEqual(MermaidPiece.Diagram, root.Kind);
        Assert.AreEqual(source, Text(source, root.Part));
    });

    [TestMethod]
    public void WhatCouldNotBeReadIsShownAsWritten_MarkedWhereItIs_AndWhySaidBeneath() => VisualsSession.OnUi(() =>
    {
        const string source = "pie\n  %%{init: never closed\n  \"Dogs\" : 1";
        var laid = Box.Build(source);

        Assert.IsTrue(laid.ShowsSource, "what could not be read cannot be put right in a drawing, so the block is shown as written");
        var trouble = laid.Trouble.Single();
        Assert.AreEqual("%%{init: never closed", source.Substring(trouble.Start, trouble.Length), "marked where it is");

        var reason = Pieces(laid, SourceShown.Reason).Single();
        Assert.IsTrue(reason.Bounds.Top > Pieces(laid, LayoutText.SourceKind).Single().Bounds.Bottom - 5, "and why, right beneath it");
        Assert.IsTrue(laid.Size.Height >= reason.Bounds.Bottom - 0.001, "inside the room the block takes");
    });

    [TestMethod]
    public void SomethingWrongThatIsTypedIntoWhereItIsDrawnIsMarkedThere_WhileTheBlockIsWrittenIn() => VisualsSession.OnUi(() =>
    {
        const string source = "pie\n  %%{init: never closed\n  \"Dogs\" : 1";

        var written = Typing.Build(source, isReadOnly: false);
        Assert.IsFalse(written.ShowsSource, "drawn, since what is wrong is typed into where it is drawn");
        Assert.AreEqual("%%{init: never closed", source.Substring(written.Trouble.Single().Start, written.Trouble.Single().Length), "and marked there");

        Assert.IsTrue(Typing.Build(source, isReadOnly: true).ShowsSource, "where it cannot be written in, it is shown as written");
    });

    /// <summary>
    /// A diagram of a test's own, made the way every diagram's builder is: the kit's words and the kit's sheet, and a drawing of its
    /// own laid on the sheet.
    /// </summary>
    private abstract class Sheeted : ContentBuilder
    {
        protected Sheeted(string source, bool isReadOnly)
            : base(Laying.Read("pie", source), new EditState(source.Length), AvaloniaStyles.Dark, isReadOnly, AvaloniaMedium.OnThisThread, Laying.Hosting)
        {
            Words = new DiagramText(Reading, State, Style, Medium, part => Nested(part, double.PositiveInfinity, LayoutStanding.Inline));
            Sheet = new DiagramSheet(State, Style, Medium, isReadOnly, Words, AsSource);
        }

        protected DiagramText Words { get; }

        private DiagramSheet Sheet { get; }

        protected abstract LayoutSize Draw(MermaidBlock block, LayoutBuilder build);

        protected override Laid? Build()
        {
            Sheet.Start(Room);

            var block = MermaidBlock.Of(Reading);
            var drawing = new LayoutBuilder(Medium);
            var body = Draw(block, drawing);

            return Sheet.Laid(block, drawing, body, (block.Title, block.TitleSays, block.TitleAsWritten));
        }

        protected override LayoutCharacters Characters => DiagramSheet.Characters(Style);
    }

    /// <summary>A diagram that draws every part it was told is wrong as words the reader types into.</summary>
    private sealed class Typing(string source, bool isReadOnly) : Sheeted(source, isReadOnly)
    {
        public static Laid Build(string source, bool isReadOnly) => new Typing(source, isReadOnly).Lay(700);

        protected override LayoutSize Draw(MermaidBlock block, LayoutBuilder build)
        {
            var top = 0.0;
            foreach (var wrong in block.Reading.Root.SelfAndDescendants().Where(part => part.Trouble is not null))
            {
                var words = Words.Written(wrong, null, 12, Style.Text);
                words.Set(build, new LayoutPoint(0, top), "Wrong");
                top += words.Height;
            }

            return new LayoutSize(200, Math.Max(top, 1));
        }
    }

    [TestMethod]
    public void ADiagramThatThrowsIsShownAsWrittenWithTheReason() => VisualsSession.OnUi(() =>
    {
        var laid = Box.Build("pie", fail: true);

        Assert.IsTrue(laid.ShowsSource);
        StringAssert.Contains(laid.Trouble.Single().Message, "drew nothing");
    });

    [TestMethod]
    public void AHeaderNamingNoTypeDispatchesToTheBlockAsWritten() => VisualsSession.OnUi(() =>
    {
        const string source = "---\ntitle: T\n---\nwibble TD\n  a --> b";
        var content = VisualsSession.Staged((NexaTextSurface)Alone.Drawn("mermaid", source, AvaloniaStyles.Dark));

        content.Measure(new Size(600, double.PositiveInfinity));
        Assert.IsTrue(content.DesiredSize.Width > 0 && content.DesiredSize.Height > 0);

        var trouble = content.LaidOut.Trouble.Single();
        Assert.AreEqual("wibble", source.Substring(trouble.Start, trouble.Length), "the wave is under the word that named nothing");
    });

    [TestMethod]
    public void AnUnknownDiagramShowsEveryCharacter_AndSaysWhy() => VisualsSession.OnUi(() =>
    {
        const string source = "---\ntitle: T\n---\nwibble TD\n  a --> b";
        var laid = Laying.Lay("mermaid", source);

        var shown = Pieces(laid, LayoutText.SourceKind).Single();
        Assert.AreEqual(source, Text(source, shown.Part));
        Assert.IsFalse(Pieces(laid, MermaidPiece.Title).Any(), "its front matter is on the page already, title and all");
        Assert.AreEqual(1, Pieces(laid, SourceShown.Reason).Count(), "and why, under it");
    });

    [TestMethod]
    public void AKnownDiagramNeverReachesTheUnknownBuilder() => VisualsSession.OnUi(() =>
    {
        // Every diagram a builder is named for is drawn on the shared layout tree — a drawing, not its own characters —
        // including a flowchart asking for nodes that fold, which is something the tree itself now does.
        foreach (var source in new[]
                 {
                     "pie\n  \"A\" : 1",
                     "C4Context\n  Person(a, \"A\")",
                     "---\nconfig:\n  nexaflow:\n    collapsed:\n      - b\n---\nflowchart TD\n  a --> b",
                 })
        {
            var drawn = (NexaTextSurface)Alone.Drawn("mermaid", source, AvaloniaStyles.Dark);
            Assert.IsFalse(drawn.LaidOut.Root.SelfAndDescendants().Any(piece => piece.Kind == LayoutText.SourceKind), source);
        }
    });

    private static IEnumerable<LayoutPiece> Pieces(Laid laid, string kind) =>
        laid.Root.SelfAndDescendants().Where(piece => piece.Kind == kind);

    private static string Text(string source, Nexaflow.Markdown.Ast.ISourcePart? part) =>
        part is null ? "" : source.Substring(part.Start, part.Length);

    /// <summary>A diagram that is one box of a known size — what the frame is tested around.</summary>
    private sealed class Box(string source, bool fail) : Sheeted(source, isReadOnly: true)
    {
        public const string Kind = "Box";
        public const double Width = 120;
        public const double Height = 80;

        public static Laid Build(string source, bool fail = false) => new Box(source, fail).Lay(700);

        protected override LayoutSize Draw(MermaidBlock block, LayoutBuilder build)
        {
            if (fail) throw new System.InvalidOperationException("the diagram drew nothing");

            build.Open(Kind);
            build.Draw(new RuleMark(new LayoutRect(0, 0, Width, Height), Style.TextMuted));
            build.Close();
            return new LayoutSize(Width, Height);
        }
    }
}
