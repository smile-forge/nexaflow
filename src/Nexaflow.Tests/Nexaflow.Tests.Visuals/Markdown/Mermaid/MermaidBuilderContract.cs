using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Nexaflow.Markdown.Mermaid;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Markdown.Engine.Mermaid;
using Avalonia.Media;
using Nexaflow.Markdown.Ast;
using Nexaflow.Localization;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Visuals.Markdown.Mermaid;

/// <summary>
/// What every diagram's builder has to keep, checked the same way for each. A diagram's builder tests derive from this and
/// hand it the blocks it draws; every check here runs over them, and the tests the class adds itself are only about what that
/// diagram looks like.
///
/// <para>
/// The checks are the ones a reader relies on whatever the diagram: it draws — read, written in, wide and narrow — without
/// falling over; it keeps drawing while every character of it is typed; everything it draws stands for a stretch of what
/// was written; the words a caret can go into are the very characters written; and it is what the Markdown renderer shows.
/// Every block is read through the language its fence word names, by the engine — whose own pipeline refuses a stage that does
/// not hand back the characters it was given — so the stages the language offers are held here too.
/// </para>
/// </summary>
public abstract class MermaidBuilderContract
{
    /// <summary>What a builder that fell over says instead of drawing — see <c>ContentBuilder.Lay</c>.</summary>
    private static string FellOver => Str.Format("Text.Content.CouldNotSet", string.Empty);

    /// <summary>Blocks that draw every part of the diagram, and blocks half written — the record of what the builder draws.</summary>
    protected abstract IEnumerable<(string What, string Source)> Drawn { get; }

    /// <summary>The word a block of this diagram is fenced with, naming the language that reads it — its own, or <c>mermaid</c>, whose header names it.</summary>
    public virtual string Language => "mermaid";

    /// <summary>A block read as the engine reads it: parsed by its language and worked over by the stages the language offers.</summary>
    protected Nexaflow.Markdown.Ast.ContentReading Read(string source, bool writing = false) =>
        Laying.Read(Language, source, writing);

    /// <summary>Lays a block out as the shared renderer would.</summary>
    protected Laid Lay(string source, double room = 700, bool writing = false) =>
        Laying.Lay(Language, source, room, writing: writing);

    [TestMethod]
    public void EveryBlockDrawsReadOrWritten_WideOrNarrow() => VisualsSession.OnUi(() =>
    {
        foreach (var (what, source) in Drawn)
            foreach (var room in new[] { double.PositiveInfinity, 700, 240 })
                foreach (var writing in new[] { false, true })
                {
                    var laid = Lay(source, room, writing);
                    Assert.IsFalse(laid.Trouble.Any(diagnostic => diagnostic.Message.StartsWith(FellOver, StringComparison.Ordinal)),
                                   $"{what} (room {room}, writing {writing}): {string.Join(" | ", laid.Trouble.Select(d => d.Message))}");
                    Assert.IsTrue(laid.Size.Width > 0 && laid.Size.Height > 0, $"{what} (room {room}, writing {writing}) takes room");
                }
    });

    /// <summary>
    /// Whether the diagram fits whatever room it is given — reshaping itself to it as far as it can, and drawn smaller where it
    /// is still too wide (<c>MermaidBuilder.Reduced</c>). True for each diagram once it does.
    /// </summary>
    protected virtual bool FitsTheRoom => false;

    [TestMethod]
    public void EveryBlockIsNoWiderThanTheRoomItIsGiven() => VisualsSession.OnUi(() =>
    {
        if (!FitsTheRoom) Assert.Inconclusive($"{GetType().Name} does not fit itself to its room yet");

        foreach (var (what, source) in Drawn)
            foreach (var room in new[] { 700d, 240d })
            {
                var laid = Lay(source, room);
                Assert.IsTrue(laid.Size.Width <= room + 0.01, $"{what} is {laid.Size.Width:0.#} wide in a room {room} wide");
            }
    });

    [TestMethod]
    public void EveryBlockKeepsDrawingWhileItIsTyped() => VisualsSession.OnUi(() =>
    {
        foreach (var (what, source) in Drawn)
        {
            // Every character of a short block; of a long one, enough of them to cross every line half written.
            var stride = Math.Max(1, source.Length / 120);
            for (var length = 0; length <= source.Length; length += stride)
            {
                var laid = Lay(source[..length], writing: true);
                Assert.IsFalse(laid.Trouble.Any(diagnostic => diagnostic.Message.StartsWith(FellOver, StringComparison.Ordinal)),
                               $"{what}: after {length} character(s): {string.Join(" | ", laid.Trouble.Select(d => d.Message))}");
            }
        }
    });

    [TestMethod]
    public void EverythingDrawnStandsForWhatWasWritten() => VisualsSession.OnUi(() =>
    {
        foreach (var (what, source) in Drawn)
            foreach (var piece in Lay(source, writing: true).Root.SelfAndDescendants())
            {
                if (piece.Part is not { } part) continue;
                Assert.IsTrue(part.Start >= 0 && part.Start + part.Length <= source.Length,
                              $"{what}: a {piece.Kind} stands for {part.Start}+{part.Length}, outside the {source.Length} characters written");
            }
    });

    [TestMethod]
    public void WordsACaretGoesIntoAreTheCharactersWritten() => VisualsSession.OnUi(() =>
    {
        foreach (var (what, source) in Drawn)
            foreach (var piece in Lay(source, writing: true).Root.SelfAndDescendants())
            {
                if (piece is not { Words: { Maps: true } words, Part: { } part }) continue;
                Assert.AreEqual(source.Substring(part.Start, part.Length), words.Glyphs.Text,
                                $"{what}: a {piece.Kind} a caret goes into says what was written there");
            }
    });

    [TestMethod]
    public void ItIsWhatTheMarkdownRendererShows() => VisualsSession.OnUi(() =>
    {
        var (what, source) = Drawn.First();
        var element = Alone.Drawn(Language, source, AvaloniaStyles.Dark);

        Assert.IsInstanceOfType<NexaTextSurface>(element, $"{what}: drawn on the shared layout tree");

        var block = (NexaTextSurface)element;
        block.Measure(new Size(700, double.PositiveInfinity));
        block.Arrange(new Rect(block.DesiredSize));
        Assert.IsTrue(block.CapturePicture(new Avalonia.Size(double.MaxValue, double.MaxValue))!.PixelSize.Width > 0, $"{what}: and has a picture to copy");
    });

    // ── What a diagram's own tests ask of what it drew ──────────────────────

    /// <summary>Every piece of a kind that was drawn, in the order it was drawn.</summary>
    protected static List<LayoutPiece> Pieces(Laid laid, string kind) => [.. laid.Root.SelfAndDescendants().Where(piece => piece.Kind == kind)];

    /// <summary>What a piece stands for, as it was written — empty for a piece standing for nothing.</summary>
    protected static string Written(string source, ISourcePart? part) => part is null ? "" : source.Substring(part.Start, part.Length);

    /// <summary>The middle of what a piece takes up, which is where it is for the purposes of saying what is beside what.</summary>
    protected static Point Middle(Rect rect) => new(rect.X + (rect.Width / 2), rect.Y + (rect.Height / 2));

    /// <summary>The colour a piece is drawn in — the first fill under it — or null where nothing under it is filled.</summary>
    protected static Color? Fill(LayoutPiece piece) =>
        piece.SelfAndDescendants().SelectMany(inner => inner.Marks.ToArray()).OfType<GeometryMark>()
            .Select(mark => mark.Fill?.Brush()).OfType<ISolidColorBrush>().Select(brush => (Color?)brush.Color).FirstOrDefault();
}
