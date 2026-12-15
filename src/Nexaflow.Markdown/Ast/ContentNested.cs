namespace Nexaflow.Markdown.Ast;

/// <summary>
/// Content written in another language inside this one: a fenced block of a document, a formula in a sentence, a tune on a
/// flowchart node.
///
/// <para>
/// The parser reading the outer content holds it as a <see cref="BlockNode"/> in the language it names — its delimiters as
/// trivia, and a <see cref="Kinds.Nested"/> body holding the characters as written (<see cref="Roles.Body"/>). What they say is
/// the other language's to read, and it reads them only when a builder asks the engine to lay them out: what comes back is a
/// layout, put wherever the builder wants it. So no tree ever holds another language's nodes, and no builder ever sees one.
/// </para>
/// <para>
/// <strong>What a body holds is not always one stretch of the document.</strong> A fence written in a quote has the quote's
/// <c>&gt;</c> in front of every line, and one written in a list item the item's indentation: those marks are the containers',
/// held in the body as trivia between the lines that are the language's own. The language is handed its own characters
/// (<see cref="ContentSpace"/>) and nothing else, and what it reads is given the marks back where they stand
/// (<see cref="Spliced"/>), so every piece of it still names the characters it was written as in the document.
/// </para>
/// </summary>
public static class ContentNested
{
    /// <summary>
    /// The word naming the language <paramref name="node"/> holds content written in, or null where it holds none — a fence naming no
    /// language holds its characters as written, in none.
    /// </summary>
    public static string? Language(ContentNode node) =>
        node is BlockNode { Language.Length: > 0 } block && node.Children.Any(child => child.Kind == Kinds.Nested) ? block.Language : null;

    /// <inheritdoc cref="Language(ContentNode)"/>
    public static string? Language(ContentPart part) => Language(part.Node);

    /// <summary>
    /// Every part holding content written in another language, from <paramref name="part"/> up the tree — the innermost first.
    /// Each is the whole of what that language is written in, its delimiters and all.
    /// </summary>
    public static IEnumerable<ContentPart> Holders(ContentPart? part)
    {
        for (var holder = part; holder is not null; holder = holder.Parent)
            if (Language(holder) is not null && holder.Part(Roles.Body) is not null) yield return holder;
    }

    /// <summary>
    /// The stretch of the document a body's own characters stand in: from where the body starts to the last of them, the line ending
    /// that closes its last line left out — that belongs to the line the closing delimiter stands on, and written into, it would carry
    /// what was typed onto the delimiter's line and the delimiter would no longer close anything. The marks a container put in front
    /// of a line are inside the stretch where the body runs over several lines (<see cref="ContentSpace"/>). Found from the end of the
    /// body, without reading what it holds.
    /// </summary>
    public static (int Start, int Length) Own(ContentPart body) => (body.Start, OwnEnd(body.Node));

    /// <summary>
    /// How far a body's own characters reach from where it starts: to the end of the last of them, the line ending closing it left out
    /// (<see cref="Own(ContentPart)"/>).
    /// </summary>
    public static int OwnEnd(ContentNode body) => Math.Max(Ends(body, body.Width), 0);

    /// <summary>
    /// The characters of a body that are the other language's own — what its parser is handed: every line written in it, without the
    /// marks a container put in front of each, and without the line ending closing the last (<see cref="Own(ContentPart)"/>).
    /// </summary>
    public static string Own(ContentNode body)
    {
        var written = Written(body);

        return written.EndsWith("\r\n", StringComparison.Ordinal) ? written[..^2]
             : written.EndsWith('\n') ? written[..^1]
             : written;
    }

    /// <summary>What a body holds in its language, its closing line ending and all: the whole of it where it is one run of characters.</summary>
    private static string Written(ContentNode body)
    {
        if (body.IsLeaf) return body.Text;

        var said = new System.Text.StringBuilder(body.Width);

        foreach (var leaf in body.Leaves())
            if (leaf.Role != Roles.Trivia) said.Append(leaf.Text);

        return said.ToString();
    }

    /// <summary>
    /// Where the last of the language's own characters under <paramref name="node"/> ends — <paramref name="end"/> being where the node
    /// ends — the line ending closing it left out; or -1 where it holds none of them.
    /// </summary>
    private static int Ends(ContentNode node, int end)
    {
        if (node.IsLeaf)
        {
            if (node.IsDerived || node.Role == Roles.Trivia || node.Width == 0) return -1;

            var closing = node.Width >= 2 && node.CharacterAt(node.Width - 1) == '\n' && node.CharacterAt(node.Width - 2) == '\r' ? 2
                        : node.CharacterAt(node.Width - 1) == '\n' ? 1
                        : 0;

            return end - closing;
        }

        for (var index = node.Children.Count - 1; index >= 0; index--)
        {
            var child = node.Children[index];
            if (Ends(child, end) is var found and >= 0) return found;

            end -= child.Width;
        }

        return -1;
    }

    /// <summary>
    /// What a language read of a body's own characters (<paramref name="read"/>), given back the marks the body holds between its
    /// lines (<paramref name="space"/>): each put in where it stands among the characters read — a piece standing over the place cut
    /// in two round it — and every piece saying where it now stands. So the reading prints as the stretch of the document the body's
    /// own characters stand in (<see cref="Own(ContentPart)"/>), and positioned from where the body starts, every part names the
    /// characters it was written as. A body that is one stretch of the document is handed back as it was read.
    /// </summary>
    public static ContentNode Spliced(ContentNode read, ContentSpace space) => Spliced(read, space, 0, space.Length);

    /// <summary>
    /// <paramref name="read"/> — what a body's own characters from <paramref name="from"/> up to <paramref name="to"/> were read to, its
    /// offsets counted from <paramref name="from"/> — with every mark <paramref name="space"/> puts in front of a run starting there put back
    /// where it stands: so it names the holder's characters from where that stretch starts among them (<see cref="ContentSpace.HolderFrom"/>).
    /// A unit of a body read a stretch at a time is placed so, on its own.
    /// </summary>
    public static ContentNode Spliced(ContentNode read, ContentSpace space, int from, int to)
    {
        var cuts = space.Marks(from, to).Select(cut => (cut.At - from, cut.Mark)).ToList();
        if (cuts.Count == 0) return read;

        // The marks go in against offsets throughout, which every piece then says counting from the top.
        read = read.WithoutOrigins();

        var splice = new Splice(cuts, read.Offset ?? 0);
        var at = 0;
        var made = splice.Pieces(read, ref at);
        var rest = splice.Rest();

        if (made is [{ IsLeaf: false } whole]) return rest.Count == 0 ? whole : whole.With([.. whole.Children, .. rest], whole.Offset);

        return ContentNode.Branch(read.Kind, [.. made, .. rest], read.Role, read.Offset);
    }

    /// <summary>Marks put back into a reading of a body's own characters, in the order they stand.</summary>
    private sealed class Splice(List<(int At, ContentNode Mark)> cuts, int origin)
    {
        private readonly bool[] _placed = new bool[cuts.Count];

        /// <summary>What <paramref name="node"/> comes to with the marks standing inside it put in — <paramref name="at"/> being where it starts among the characters read, moved on past it.</summary>
        public List<ContentNode> Pieces(ContentNode node, ref int at)
        {
            if (node.IsDerived) return [node];

            var start = node.Offset is { } offset ? offset - origin : at;

            if (node.IsLeaf)
            {
                at = start + node.Width;
                return this.Leaf(node, start);
            }

            var children = new List<ContentNode>(node.Children.Count);
            var inside = start;

            foreach (var child in node.Children) children.AddRange(this.Pieces(child, ref inside));

            at = Math.Max(start + node.Width, inside);
            return [node.With(children, node.Offset is null ? null : this.Before(start))];
        }

    /// <summary>
        /// A piece standing for characters, cut wherever a mark stands inside it with the mark between the halves — and one standing
        /// where it starts put in front of it.
        /// </summary>
        private List<ContentNode> Leaf(ContentNode leaf, int start)
        {
            var end = start + leaf.Width;
            List<ContentNode>? made = null;
            var cut = start;

            for (var index = 0; index < cuts.Count && leaf.Width > 0; index++)
            {
                var (place, mark) = cuts[index];
                if (_placed[index] || place < start || place >= end) continue;

                made ??= [];
                if (place > cut) made.Add(leaf.With(leaf.Text[(cut - start)..(place - start)], this.After(cut)).As(Roles.Element));

                made.Add(mark.With(mark.Text, origin + place + this.Shift(place, inclusive: false)));
                _placed[index] = true;
                cut = place;
            }

            if (made is null) return [leaf.Offset is null ? leaf : leaf.With(leaf.Text, this.After(start))];

            made.Add(leaf.With(leaf.Text[(cut - start)..], this.After(cut)).As(Roles.Element));

            // Still one piece to whatever holds it, of the kind it was and what it was to it — a body cut round a mark is still the
            // body — with the halves and the mark inside, as a run written over a container's lines is.
            return [ContentNode.Branch(leaf.Kind, made, leaf.Role, this.Before(start))];
        }

        /// <summary>Whatever marks no piece was standing over, to go at the end — where the characters read stop short of them.</summary>
        public List<ContentNode> Rest()
        {
            var rest = new List<ContentNode>();

            for (var index = 0; index < cuts.Count; index++)
                if (!_placed[index])
                {
                    var (place, mark) = cuts[index];
                    rest.Add(mark.With(mark.Text, origin + place + this.Shift(place, inclusive: false)));
                    _placed[index] = true;
                }

            return rest;
        }

        /// <summary>Where a piece starting at <paramref name="at"/> now stands, past every mark put in at or before it.</summary>
        private int After(int at) => origin + at + this.Shift(at, inclusive: true);

        /// <summary>Where a piece starting at <paramref name="at"/> now stands, the marks it begins with included.</summary>
        private int Before(int at) => origin + at + this.Shift(at, inclusive: false);

        /// <summary>How many characters of marks stand in front of <paramref name="at"/> — those put in exactly there too, where asked.</summary>
        private int Shift(int at, bool inclusive)
        {
            var by = 0;

            for (var index = 0; index < cuts.Count; index++)
            {
                var place = cuts[index].At;
                if (place < at || (inclusive && place == at && _placed[index])) by += cuts[index].Mark.Text.Length;
            }

            return by;
        }
    }

    /// <summary>Whether the stretch from <paramref name="start"/> to <paramref name="end"/> lies inside a body's own characters.</summary>
    public static bool Holds(ContentPart body, int start, int end)
    {
        var (from, length) = Own(body);
        return from <= start && end <= from + length;
    }
}

/// <summary>What a parser hands back: the tree, a block in the language it read (<see cref="BlockNode"/>).</summary>
public sealed record ContentParse(ContentNode Tree)
{
    public static ContentParse Of(ContentNode tree) => new(tree);

    /// <summary>
    /// Where a reading asked to stop softly stopped (<see cref="ContentStretch"/>) — where the next stretch starts — or null
    /// where it read to the end of the source.
    /// </summary>
    public int? Stopped { get; init; }

    /// <summary>
    /// What the parser needs to carry on reading from <see cref="Stopped"/> as though it had never stopped, compared by value: two
    /// readings that stop in equal states read the same from there on. Null where nothing is carried.
    /// </summary>
    public object? Resume { get; init; }

    /// <summary>
    /// Whether a windowed parse came to the end of the window it was handed (<see cref="ContentStretch"/>) with nowhere to stop
    /// yet, short of the end of the reading — what it read is to be thrown away, and the stretch read again from a longer window.
    /// </summary>
    public bool NeedsMore { get; init; }

    /// <summary>
    /// What the parser changed in the tree it read before to make this one, where it read again only what a change reached and can say
    /// where — null where it read the whole of it, or cannot say.
    /// </summary>
    public Pipeline.SyntaxChange? Change { get; init; }

    /// <summary>
    /// Where, counted from where the stretch it was handed starts, a parse asked to stop softly stopped reading short of the end of the reading
    /// though nowhere it could hand on to another unit — inside a document's text, whose blocks are one tree — or null where it read all it stands for.
    /// The tree stands for every character to the end of the reading all the same: what is past here is held as not read yet (<see cref="Kinds.Unreached"/>),
    /// inside whatever stands open round it, and is read on from here when the parse is handed this tree again (<see cref="ContentStretch.ReadingOn"/>).
    /// </summary>
    public int? ReadTo { get; init; }
}
