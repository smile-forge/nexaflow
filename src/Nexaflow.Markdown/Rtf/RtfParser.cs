using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Rtf;

/// <summary>
/// Reads an RTF document into the tree a document is drawn from — the same paragraphs, tables, links and pictures
/// markdown is read into, so the same builder sets it.
///
/// <para>
/// <strong>The parser only copies.</strong> Every character of the source is a leaf at the offset it was read from, so the
/// tree prints back as exactly what was written. What RTF spells as formatting — a <c>\b</c>, a <c>\fs28</c>, a colour
/// table — is machinery, kept and never drawn; what it comes to is hung underneath the words it applies to
/// (<see cref="Prose.TextLook"/>, <see cref="Prose.ParagraphLook"/>), the way any language hangs what it worked out.
/// </para>
/// <para>
/// <strong>Formatting is a state, not a structure.</strong> RTF switches bold on and off as it goes rather than putting
/// it round anything, so the tree is not shaped by the source's groups: each paragraph holds its words in the order they
/// were written, every run of words set one way gathered under one look.
/// </para>
/// <para>
/// Nothing is refused. RTF readers are told to skip what they do not know, so a destination this does not draw is read
/// past, and a group left open at the end is closed there.
/// </para>
/// </summary>
public sealed class RtfParser : SourceParser
{
    /// <summary>The word naming what a document is written in — what its root says it is (<see cref="BlockNode"/>).</summary>
    public const string Language = "rtf";

    /// <summary>
    /// A parse for one document, which hands back what it read last time while the document is the same — so laying it out
    /// again, as a page does whenever its room changes, reads none of it again and keeps every picture it already decoded — and,
    /// once it has changed, reads again only from the nearest block before the change, saying which blocks it read again.
    /// </summary>
    public static Func<string, ContentParse> Parsing()
    {
        string? last = null;
        ContentParse? read = null;

        return source =>
        {
            if (read is not null && last is not null)
            {
                if (string.Equals(source, last, StringComparison.Ordinal)) return read with { Change = new SyntaxChange(read.Tree, []) };

                var written = ContentStretch.Written(last, source);
                last = source;

                return read = RtfReading.Again(source, null, read.Tree, written, int.MaxValue, ends: true)
                              ?? new RtfReading(source, keeping: true).Read();
            }

            last = source;

            return read = new RtfReading(source, keeping: true).Read();
        };
    }

    /// <summary><paramref name="source"/> — the document's bytes, one character to each — as the blocks it is drawn as.</summary>
    public static ContentNode Parse(string? source) => new RtfReading(source ?? string.Empty).Read().Tree;

    /// <summary>
    /// A parse for one large document read a stretch at a time (<see cref="ContentStretch"/>): each stretch read on from where the
    /// one before it stopped, in what that one stopped in, and stopped at the end of the first paragraph past its length that
    /// leaves nothing open but the groups round the text — so the stretches together read exactly as the whole document does. A
    /// stretch read again after a change is read again only from the nearest block before the change (<see cref="ContentStretch.ReadBefore"/>).
    /// </summary>
    public static Func<ContentStretch, ContentParse> Windowed() =>
        stretch => stretch.ReadBefore is { } before && stretch.WrittenSince is { } written
                   && RtfReading.Again(stretch.Window, stretch.Resume as RtfResume, before, written, stretch.SoftMaxLength, stretch.Ends) is { } again
            ? again
            : new RtfReading(stretch.Window, 0, stretch.Resume as RtfResume, keeping: true).Read(stretch.SoftMaxLength, stretch.Ends);

    /// <summary>
    /// The words of an RTF document as plain text — what a reader of it reads, for whatever wants its words without drawing
    /// them: a paragraph to a line, the cells of a row apart by tabs, its codes decoded and none of its machinery.
    /// </summary>
    public static string Text(string? source)
    {
        var text = new System.Text.StringBuilder();
        Blocks(Parse(source), text);

        return text.ToString().TrimEnd('\n');

        static void Blocks(ContentNode holder, System.Text.StringBuilder text)
        {
            foreach (var block in holder.Children)
            {
                if (block.IsDerived || block.Role == Roles.Trivia) continue;

                switch (block.Kind)
                {
                    case Prose.MarkdownKinds.Table:
                        foreach (var row in block.Children.Where(part => part.Kind == Prose.MarkdownKinds.Row))
                        {
                            var first = true;
                            foreach (var cell in row.Children.Where(part => part.Kind == Prose.MarkdownKinds.Cell))
                            {
                                if (!first) text.Append('\t');
                                first = false;

                                var inside = new System.Text.StringBuilder();
                                Blocks(cell.Part(Roles.Body) ?? cell, inside);
                                text.Append(inside.ToString().TrimEnd('\n').Replace('\n', ' '));
                            }

                            text.Append('\n');
                        }

                        break;

                    case Prose.MarkdownKinds.Paragraph:
                        Words(block.Part(Roles.Body) ?? block, text);
                        text.Append('\n');
                        break;
                }
            }
        }

        static void Words(ContentNode piece, System.Text.StringBuilder text)
        {
            if (piece.IsDerived || piece.Role is Roles.Silent or Roles.Name or Roles.Open or Roles.Close or Roles.Trivia) return;

            switch (piece.Kind)
            {
                case Prose.MarkdownKinds.Encoded: text.Append(piece.Fact(Prose.MarkdownRoles.Decoded)?.Held as string); return;
                case Prose.MarkdownKinds.Tab: text.Append('\t'); return;
                case Prose.MarkdownKinds.Break: text.Append('\n'); return;
                case Prose.MarkdownKinds.Image: return;
                case Prose.MarkdownKinds.Word: text.Append(piece.Text); return;
            }

            foreach (var child in piece.Children) Words(child, text);
        }
    }

    /// <summary>The root parser of <paramref name="source"/>, shown as <paramref name="reading"/> says: it holds the source, and writes every change to it.</summary>
    public RtfParser(ContentDocument source, SourceReading reading) : base(source, reading)
    {
    }

    /// <inheritdoc/>
    protected override ContentChange? AsSpelled(ContentChange change) => RtfSpelling.Spell(change);

    /// <summary>
    /// The source read whole, as one unit: read again, after a change, from the nearest block before where it was written
    /// (<see cref="ContentStretch.ReadBefore"/>, <see cref="ContentStretch.WrittenSince"/>), and read from nothing the first time.
    /// </summary>
    protected override Func<ContentStretch, ContentParse> WholeParse() =>
        static stretch => stretch.ReadBefore is { } before && stretch.WrittenSince is { } written
                          && RtfReading.Again(stretch.Window, null, before, written, int.MaxValue, ends: true) is { } again
            ? again
            : new RtfReading(stretch.Window, keeping: true).Read();

    /// <summary>What the document is counted as for a footer — the words and paragraphs it draws — kept for the version counted.</summary>
    private (long Version, SourceStats Stats)? _counted;

    /// <summary>
    /// The words and paragraphs the document draws: read from its drawn text once asked, and kept until it changes — so a footer asking once a run
    /// of changes has settled pays for one reading, not one a key.
    /// </summary>
    public override SourceStats Stats(int caret)
    {
        if (_counted is { } counted && counted.Version == this.Source.Version) return counted.Stats;

        var stats = WordsAndLines.OfDrawn(Text(this.Source.ToString()));
        _counted = (this.Source.Version, stats);
        return stats;
    }
}

/// <summary>What a piece of RTF source is that markdown has no word for: the machinery round the words.</summary>
public static class RtfKinds
{
    /// <summary><c>\b</c>, <c>\par</c> — a control word.</summary>
    public const string Control = "rtf-control";

    /// <summary><c>\~</c>, <c>\*</c> — a control symbol.</summary>
    public const string Symbol = "rtf-symbol";

    /// <summary><c>\'e9</c> — a byte spelled in hex.</summary>
    public const string Hex = "rtf-hex";

    /// <summary>Characters in a destination nothing draws: a font's name, a picture's bytes.</summary>
    public const string Data = "rtf-data";

    /// <summary>Bytes a <c>\bin</c> said follow it.</summary>
    public const string Binary = "rtf-binary";

    /// <summary>
    /// The control words between two blocks, or before the first and after the last — a group's braces, a font table, a
    /// row's definition — held together as the trivia they are.
    /// </summary>
    public const string Between = "rtf-between";

    /// <summary>A cell another one was merged over: written, and drawn as part of the one covering it.</summary>
    public const string Merged = "rtf-merged";
}
