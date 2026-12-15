using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Prose;

/// <summary>
/// Finds what a markdown document's links can name by a definition, and says so (<see cref="LinkTargets"/>): every link definition
/// and abbreviation written in it. What a heading is called is the outline's (<see cref="WithOutline"/>).
///
/// <para>
/// <strong>A definition is put back where it was written.</strong> A definition is read for what it defines and not drawn, so
/// the parse holds what it was written as among the trivia between blocks (<see cref="MarkdownParser"/>). Each is read out of
/// that trivia here into a piece of its own — trivia still, which nothing draws — holding what it says.
/// </para>
/// <para>
/// <strong>Told what changed, it works over only the pieces the change reached</strong> (<see cref="SyntaxChange"/>): every other of
/// the tree's own pieces is what it made of that piece before, and what that piece defines is what it found there before, counted
/// from where the piece now stands — so what it says the document defines is the whole of it either way.
/// </para>
/// </summary>
/// <param name="targets">Where what the document defines is said, for the stages after this one and whatever shows it.</param>
/// <param name="memory">What it keeps of what it made, to follow a change from — none, and every tree is worked over whole.</param>
public sealed class WithTargets(LinkTargets targets, StageMemory? memory = null) : IAstStage
{
    /// <inheritdoc/>
    public string Name => "markdown:targets";

    /// <inheritdoc/>
    public ContentNode Run(ContentNode tree)
    {
        var made = new int[tree.Children.Count + 1];
        var parts = new List<ContentNode>(tree.Children.Count);
        var found = new List<Found>();
        var index = 0;

        foreach (var (piece, begins, counted) in tree.PartsPlaced(tree.Offset ?? 0, 0))
        {
            made[index] = parts.Count;
            Piece(piece, index++, begins, counted, parts, found);
        }

        made[^1] = parts.Count;
        return this.Reported(tree, SyntaxChange.Remade(tree, [.. parts]), made, found);
    }

    /// <summary>
    /// The tree worked over, told <paramref name="change"/> since the one it worked over last: each of its own pieces the change reached
    /// worked over again, and every other what it made of it before — saying in turn which of what it made it made again.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change) => memory is null
        ? new StagedTree(this.Run(tree), null)
        : memory.Staged(typeof(WithTargets), tree, change, this.Run,
                        (was, made) => memory.Recalled<Defining>(typeof(Defining), made) is { } kept ? this.Followed(tree, was, made, change!, kept) : null);

    /// <summary>
    /// What the stage made of a tree: for each of the tree's own pieces where what it made of it starts among what it made — and, past the
    /// last, how many it made — and every definition it found, by the piece holding it and counted from where that piece starts.
    /// </summary>
    private sealed record Defining(int[] Made, Found[] Found);

    /// <summary>A definition found in the tree's own piece <paramref name="Piece"/>, <paramref name="Into"/> characters past where that piece starts.</summary>
    private readonly record struct Found(int Piece, int Into, LinkTarget Target);

    /// <summary>
    /// <paramref name="tree"/> as <paramref name="change"/> leaves it, from <paramref name="was"/>, of which this made <paramref name="made"/>,
    /// keeping <paramref name="kept"/> — or null where the change says something it cannot follow.
    /// </summary>
    private StagedTree? Followed(ContentNode tree, ContentNode was, ContentNode made, SyntaxChange change, Defining kept)
    {
        if (kept.Made.Length != was.Children.Count + 1) return null;

        var changes = change.Children;
        var at = new int[tree.Children.Count + 1];
        var parts = new List<ContentNode>(made.Children.Count + 2);
        var found = new List<Found>(kept.Found.Length);
        var (index, next, grown, entry) = (0, 0, 0, 0);

        foreach (var (piece, begins, counted) in tree.PartsPlaced(tree.Offset ?? 0, 0))
        {
            while (next < changes.Count && index >= changes[next].At + changes[next].Inserted)
            {
                grown += changes[next].Inserted - changes[next].Removed;
                next++;
            }

            at[index] = parts.Count;
            var stood = next < changes.Count && index >= changes[next].At ? -1 : index - grown;

            if (stood < 0)
            {
                Piece(piece, index, begins, counted, parts, found);
            }
            else
            {
                // A piece the change did not reach is the one that stood there — anything else is a change nobody told.
                if (!ReferenceEquals(piece, was.Children[stood])) return null;

                for (var part = kept.Made[stood]; part < kept.Made[stood + 1]; part++) parts.Add(made.Children[part]);

                while (entry < kept.Found.Length && kept.Found[entry].Piece < stood) entry++;
                for (; entry < kept.Found.Length && kept.Found[entry].Piece == stood; entry++)
                {
                    var (_, into, target) = kept.Found[entry];
                    found.Add(new Found(index, into, target.At == begins + into ? target : target with { At = begins + into }));
                }
            }

            index++;
        }

        at[^1] = parts.Count;

        // What it made again, among what it made: each run the change made again, as the runs of pieces it made of it.
        var told = new ChildChange[changes.Count];
        grown = 0;
        for (var run = 0; run < changes.Count; run++)
        {
            var (start, removed, inserted) = (changes[run].At, changes[run].Removed, changes[run].Inserted);
            var stood = start - grown;

            told[run] = ChildChange.Spliced(at[start], kept.Made[stood + removed] - kept.Made[stood], at[start + inserted] - at[start]);
            grown += inserted - removed;
        }

        return new StagedTree(this.Reported(tree, SyntaxChange.Remade(tree, [.. parts]), at, found), new SyntaxChange(made, told));
    }

    /// <summary>
    /// <paramref name="made"/>, what was made of <paramref name="tree"/>, with what the document defines said, and what it was made with kept
    /// for the next tree to follow from.
    /// </summary>
    private ContentNode Reported(ContentNode tree, ContentNode made, int[] at, List<Found> found)
    {
        var defined = new LinkTarget[found.Count];
        for (var entry = 0; entry < defined.Length; entry++) defined[entry] = found[entry].Target;

        targets.Report(Reached(tree), defined);
        memory?.Keep(typeof(Defining), made, new Defining(at, [.. found]));

        return made;
    }

    /// <summary>
    /// One of the tree's own pieces, standing at <paramref name="begins"/>, worked over into <paramref name="parts"/>, and every definition in it
    /// put in <paramref name="found"/> as the <paramref name="index"/>th piece's.
    /// </summary>
    private static void Piece(ContentNode piece, int index, int begins, int counted, List<ContentNode> parts, List<Found> found)
    {
        var defined = new List<LinkTarget>();

        if (piece is { IsLeaf: true, Role: Roles.Trivia } && piece.Kind != Kinds.Unreached && Defined(piece, defined, begins) is { } read)
            parts.AddRange(read);
        else
            parts.Add(Worked(piece, defined, begins, counted));

        foreach (var target in defined) found.Add(new Found(index, target.At - begins, target));
    }

    /// <summary>
    /// What a <c>[text][name]</c> link's name is compared by: its words with every run of space made one space, case-folded — as
    /// CommonMark matches a link to its definition (<see cref="MarkdownLabels"/>).
    /// </summary>
    public static string Label(string name) => MarkdownLabels.Folded(name);

    /// <summary>How far into the document a tree reaches: to its end, or to where what is not read yet starts.</summary>
    private static int Reached(ContentNode tree)
    {
        foreach (var part in tree.Children)
            if (part.Kind == Kinds.Unreached && part.Offset is { } unread) return unread;

        return (tree.Offset ?? 0) + tree.Width;
    }

    /// <summary>A piece standing at <paramref name="stands"/> with every definition among its parts read out of the trivia they were held as.</summary>
    /// <param name="shift">Where the offsets of its parts count from.</param>
    private static ContentNode Worked(ContentNode node, List<LinkTarget> found, int stands, int shift)
    {
        if (node.IsLeaf || node.IsDerived || Elsewhere(node) || node.Kind == MarkdownKinds.Heading) return node;

        List<ContentNode>? parts = null;
        var at = 0;

        foreach (var (child, begins, counted) in node.PartsPlaced(stands, shift))
        {
            IReadOnlyList<ContentNode>? now = child is { IsLeaf: true, Role: Roles.Trivia } && child.Kind != Kinds.Unreached
                ? Defined(child, found, begins)
                : Worked(child, found, begins, counted) is var worked && !ReferenceEquals(worked, child) ? [worked] : null;

            if (now is null) parts?.Add(child);
            else
            {
                parts ??= [.. node.Children.Take(at)];
                parts.AddRange(now);
            }

            at++;
        }

        return parts is null ? node : node.With(parts);
    }

    /// <summary>
    /// Whether a piece is written in something whose characters say nothing markdown defines: another language a fence or a formula
    /// holds, code, raw HTML, front matter.
    /// </summary>
    private static bool Elsewhere(ContentNode node) =>
        node is BlockNode { Language: not MarkdownParser.Language }
        || node.Kind is MarkdownKinds.Code or MarkdownKinds.Html or MarkdownKinds.FrontMatter;



    // ── Definitions ──────────────────────────────────────────────────────────

    /// <summary>
    /// The trivia <paramref name="trivia"/> held, standing at <paramref name="stands"/>, with every definition in it a piece of its own — or
    /// null where it holds none.
    ///
    /// <para>
    /// Nothing but a definition is ever trivia beside the marks of the blocks holding it — a quote's <c>&gt;</c>, an item's
    /// bullet, the space between two blocks — so whatever reads as a definition where a line starts in it is one.
    /// </para>
    /// <para>
    /// Each piece says where it stands as the trivia did: counted as the pieces round it count, or — for trivia that is an origin saying no
    /// place of its own, following the piece before it — as an origin saying none too.
    /// </para>
    /// </summary>
    private static IReadOnlyList<ContentNode>? Defined(ContentNode trivia, List<LinkTarget> found, int stands)
    {
        var text = trivia.Text;
        var said = trivia.Offset;
        List<ContentNode>? parts = null;
        var taken = 0;

        for (var line = 0; line < text.Length;)
        {
            var start = Opening(text, line);

            if (Definition(text, start) is not { } definition)
            {
                var next = text.IndexOf('\n', line);
                line = next < 0 ? text.Length : next + 1;
                continue;
            }

            parts ??= [];
            if (start > taken) parts.Add(Gap(trivia, text[taken..start], said + taken));

            var written = ContentNode.Leaf(Kinds.Verbatim, text[start..definition.End], Roles.Body, offset: said is null ? 0 : said + start);
            var reference = said is null
                ? ContentNode.OriginBranch(MarkdownKinds.Reference, [written], Roles.Trivia)
                : ContentNode.Branch(MarkdownKinds.Reference, [written], Roles.Trivia, said + start);

            parts.Add(reference.Holding(definition.Kind, definition.Role, definition.Meaning));
            found.Add(new LinkTarget(definition.Kind, definition.Name, definition.Meaning, stands + start, definition.Title));

            line = taken = definition.End;
        }

        if (parts is null) return null;

        if (taken < text.Length) parts.Add(Gap(trivia, text[taken..], said + taken));

        return parts;
    }

    /// <summary>What a definition says: what it defines, by which name, and what that means.</summary>
    /// <param name="Kind">A link's definition, or an abbreviation's.</param>
    /// <param name="Role">What its meaning is hung on it as.</param>
    /// <param name="End">Where it ends: past the line it ends on.</param>
    private readonly record struct Said(string Kind, string Role, string Name, string Meaning, int End, string? Title = null);

    /// <summary>The definition written from <paramref name="at"/> on, or null where none is.</summary>
    private static Said? Definition(string text, int at)
    {
        if (at >= text.Length || text[at] is not ('[' or '*')) return null;

        // An abbreviation: *[HTML]: HyperText Markup Language — to the end of its line.
        if (text[at] == '*')
        {
            if (at + 1 >= text.Length || text[at + 1] != '[') return null;

            var shut = text.IndexOf(']', at + 2);
            var line = LineEnd(text, at);
            if (shut < 0 || shut + 1 >= line || text[shut + 1] != ':') return null;

            var name = text[(at + 2)..shut].Trim();
            if (name.Length == 0) return null;

            return new Said(MarkdownKinds.Abbreviation, Roles.Tip, name, text[(shut + 2)..line].Trim(), Ended(text, line));
        }

        // A link's — [name]: where "title" — read as the scan read it, over the lines it is written on: each from past the
        // marks of the blocks holding it. It goes where its address says, escapes and entities read.
        var lines = Lines(text, at);
        if (LinkDefinitions.Written(text, lines, 0) is not { } link) return null;

        var label = Label(MarkdownLinkSyntax.Between(text, lines, link.Label.From, link.Label.To));
        var meaning = MarkdownLinkSyntax.Unescaped(text[link.Destination.From..link.Destination.To]);

        // Its title is over the lines it is written on too, and means what it says with its escapes and entities read.
        var title = link.Title is { } titled ? MarkdownLinkSyntax.Unescaped(MarkdownLinkSyntax.Between(text, lines, titled.From, titled.To)) : null;

        return new Said(MarkdownKinds.Reference, Roles.Destination, label, meaning, Ended(text, lines[link.Last].To), title);
    }

    /// <summary>
    /// The lines from <paramref name="at"/> on, each from where what it says starts: the first from <paramref name="at"/>, each
    /// after it past its indentation and the quote marks a quote puts in front of it.
    /// </summary>
    private static List<(int From, int To)> Lines(string text, int at)
    {
        var lines = new List<(int From, int To)>();

        for (var start = at; ;)
        {
            var end = LineEnd(text, start);
            lines.Add((start, end));

            var next = Ended(text, end);
            if (next == end || next >= text.Length) return lines;

            start = next;
            while (start < text.Length && text[start] is ' ' or '\t' or '>') start++;
        }
    }

    /// <summary>
    /// Where what a line says starts: past its indentation and the marks of the blocks holding it — a quote's <c>&gt;</c>, a
    /// list item's bullet or number.
    /// </summary>
    private static int Opening(string text, int line)
    {
        var at = line;

        while (at < text.Length)
        {
            if (text[at] is ' ' or '\t' or '>') { at++; continue; }

            if (text[at] is '-' or '+' or '*' && at + 1 < text.Length && text[at + 1] is ' ' or '\t') { at += 2; continue; }

            var digits = at;
            while (digits < text.Length && char.IsAsciiDigit(text[digits])) digits++;

            if (digits > at && digits + 1 < text.Length && text[digits] is '.' or ')' && text[digits + 1] is ' ' or '\t')
            {
                at = digits + 2;
                continue;
            }

            break;
        }

        return at;
    }

    /// <summary>Where the line <paramref name="at"/> stands on ends, before its line break.</summary>
    private static int LineEnd(string text, int at)
    {
        var end = text.IndexOf('\n', at);
        if (end < 0) return text.Length;

        return end > at && text[end - 1] == '\r' ? end - 1 : end;
    }

    /// <summary>Past the line break at <paramref name="at"/>, where there is one.</summary>
    private static int Ended(string text, int at)
    {
        if (at < text.Length && text[at] == '\r') at++;
        if (at < text.Length && text[at] == '\n') at++;

        return at;
    }

    /// <summary>What falls between two definitions, held as the trivia it is — standing <paramref name="at"/>, or an origin following the piece before it where that says nothing.</summary>
    private static ContentNode Gap(ContentNode trivia, string text, int? at)
    {
        var kind = text.AsSpan().IsWhiteSpace() ? Kinds.Space : trivia.Kind;

        return at is { } stands ? ContentNode.Leaf(kind, text, Roles.Trivia, offset: stands) : ContentNode.OriginLeaf(kind, text, Roles.Trivia);
    }
}
