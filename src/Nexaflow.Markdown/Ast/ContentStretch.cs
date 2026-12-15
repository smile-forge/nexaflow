namespace Nexaflow.Markdown.Ast;

/// <summary>
/// A stretch of a reading a parse is asked for: read its characters from its first, and once <see cref="SoftMaxLength"/> characters
/// are behind, stop at the next place where nothing is left open — the end of whatever the reading is inside — saying where that was
/// (<see cref="ContentParse.Stopped"/>) and what it needs to carry on from there (<see cref="ContentParse.Resume"/>).
///
/// <para>
/// <strong>A window, not the document.</strong> The parser is handed the characters from where the stretch starts, a little past
/// its length, and every offset it hands back is from the stretch's first character — so what it reads is a unit with offsets of
/// its own, and nothing it read is rewritten when what is written before it moves. Where the stretch ends before anywhere to stop
/// and before the end of the reading (<see cref="Ends"/>), the parser says it needs more (<see cref="ContentParse.NeedsMore"/>)
/// and is handed one twice as long: a parser never learns how long the reading is, or whether it is a document or a body
/// written five deep inside one.
/// </para>
/// <para>
/// Where to stop is the parser's to say, because only it knows what is open: a markdown list, a fence, an RTF group. A container
/// longer than <see cref="SoftMaxLength"/> is read whole, so a stretch never ends part-way through one.
/// </para>
/// <para>
/// <strong>Held where they are.</strong> The characters are handed as the reading holds them (<see cref="Characters"/>), and copied
/// into one string only for a parser that asks for one (<see cref="Window"/>). Read again after a change, a stretch says what it was
/// read as before (<see cref="ReadBefore"/>) and where the change wrote (<see cref="WrittenSince"/>), so a parser of a long reading
/// read whole reads again only what the change reached, from the characters where they are, rather than every character copied.
/// </para>
/// </summary>
/// <param name="characters">The reading's characters, where they are held.</param>
/// <param name="from">Where the stretch starts in the reading — nought for the first stretch, which is all a parser may ask of it.</param>
/// <param name="length">How many characters it holds.</param>
/// <param name="ends">Whether the stretch runs to the end of the reading, so its end is the end of what is written.</param>
/// <param name="softMaxLength">How far to read before looking for somewhere to stop.</param>
/// <param name="resume">What the stretch before this one stopped in (<see cref="ContentParse.Resume"/>), or null for the first.</param>
public sealed class ContentStretch(IContentCharacters characters, int from, int length, bool ends, int softMaxLength, object? resume = null)
{
    /// <summary>The reading's characters, where they are held: the stretch is <see cref="Length"/> of them from <see cref="From"/>.</summary>
    public IContentCharacters Characters { get; } = characters;

    /// <summary>Where the stretch starts in the reading.</summary>
    public int From { get; } = from;

    /// <summary>How many characters it holds.</summary>
    public int Length { get; } = length;

    /// <summary>Whether the stretch runs to the end of the reading.</summary>
    public bool Ends { get; } = ends;

    /// <summary>How far to read before looking for somewhere to stop.</summary>
    public int SoftMaxLength { get; } = softMaxLength;

    /// <summary>What the stretch before this one stopped in, or null for the first.</summary>
    public object? Resume { get; } = resume;

    /// <summary>
    /// The stretch's characters as one string, its first at nought — copied out the first time it is asked for, for a parser that reads
    /// a copy. A parser reading a long reading again after a keystroke reads <see cref="Characters"/> where they are held instead.
    /// </summary>
    public string Window => _window ??= this.Characters.Slice(this.From, this.Length);

    private string? _window;

    /// <summary>What the unit read from where this stretch starts was read as before the change it is read again for — null where it is read for the first time.</summary>
    public ContentNode? ReadBefore { get; init; }

    /// <summary>
    /// Where that change wrote, counted from where the stretch starts in the characters as they stood before it: from, up to, and how
    /// many characters longer it left them — null where the stretch is read for the first time.
    /// </summary>
    public (int From, int To, int By)? WrittenSince { get; init; }

    /// <summary>
    /// The tree a parse that stopped short read the unit as (<see cref="ContentParse.ReadTo"/>), and where in it the parse stopped — handed back so it
    /// reads on from there, handing back that tree with more of it read and saying what it added (<see cref="ContentParse.Change"/>); null where the
    /// stretch is not read on.
    /// </summary>
    public (ContentNode Tree, int ReadTo)? ReadingOn { get; init; }

    /// <summary>
    /// Where <paramref name="now"/> was written over from <paramref name="before"/>, as <see cref="WrittenSince"/> says it: from the first character
    /// the two differ at, to where the characters both end with start in <paramref name="before"/>, and how much longer <paramref name="now"/> is —
    /// for a parse handed the whole of a document again, which is told nothing of what changed in it.
    /// </summary>
    public static (int From, int To, int By) Written(string before, string now)
    {
        var head = before.AsSpan().CommonPrefixLength(now);
        var shortest = Math.Min(before.Length, now.Length);

        var tail = 0;
        while (tail < shortest - head && before[before.Length - 1 - tail] == now[now.Length - 1 - tail]) tail++;

        return (head, before.Length - tail, now.Length - before.Length);
    }
}

/// <summary>
/// One unit of a reading, as it was read: how many characters it stands for, the state it was read from and the one it stopped
/// in, and its tree — every offset in it from the unit's own start, so it reads the same wherever the unit stands.
/// </summary>
/// <param name="Width">How many characters it stands for: from where it starts to where the next starts.</param>
/// <param name="Begun">What it was read from: the unit before's <see cref="Ended"/>.</param>
/// <param name="Ended">What it stopped in (<see cref="ContentParse.Resume"/>).</param>
/// <param name="Last">Whether it read to the end of the reading.</param>
/// <param name="Tree">What it read to: a block in the reading's language, standing for its characters and no others, from nought.</param>
public sealed record ContentUnit(int Width, object? Begun, object? Ended, bool Last, ContentNode Tree) : IContentWidth
{
    /// <summary>How long a window is asked for first, past the length the parse is asked to read before stopping.</summary>
    private const int Slack = 4096;

    /// <summary>Its tree where it was last placed, and where that was.</summary>
    private Placing? _placed;

    /// <summary>A copy, with nothing placed yet and no change told: a copy may hold another tree.</summary>
    private ContentUnit(ContentUnit original)
    {
        this.Width = original.Width;
        this.Begun = original.Begun;
        this.Ended = original.Ended;
        this.Last = original.Last;
        this.Tree = original.Tree;
        this.Bodies = original.Bodies;
        this.Skipped = original.Skipped;
        this.ReadTo = original.ReadTo;
    }

    /// <summary>
    /// The readings of the bodies it holds written in other languages, each at the place its holder starts in the unit, in order —
    /// those read so far: a body is read when something asks for it (<see cref="ContentBody"/>).
    /// </summary>
    public IReadOnlyList<(int At, ContentBody Body)> Bodies { get; init; } = [];

    /// <summary>
    /// Whether it is a stretch not read — not yet, or let go of since — standing for its characters only by how many there are: what a
    /// reading that can start at any line start (<see cref="ContentUnits.Skips"/>) leaves between the stretches it read where the reader was.
    /// </summary>
    public bool Skipped { get; init; }

    /// <summary>
    /// Where in it its parse stopped reading, short of its end, though its tree stands for every character of it (<see cref="ContentParse.ReadTo"/>) —
    /// what is past here is not read yet, and reading on reads on into it (<see cref="ContentUnits.ReadOn"/>) — or null where it is read to its end.
    /// </summary>
    public int? ReadTo { get; init; }

    /// <summary>
    /// What the parser changed in the tree the unit was read as before to make <see cref="Tree"/>, where it could say — null where it read the
    /// unit whole, or the tree is not the one it read with only the pieces it read again standing for their characters.
    /// </summary>
    public Pipeline.SyntaxChange? Change { get; init; }

    /// <summary>A stretch of <paramref name="width"/> characters not read, reaching the end of the reading where <paramref name="last"/> says.</summary>
    public static ContentUnit Skipping(int width, bool last) =>
        new(width, null, null, last, ContentNode.Leaf(Kinds.Unreached, string.Empty, Roles.Trivia)) { Skipped = true };

    /// <summary>The reading of the body held by the holder starting at <paramref name="at"/> in the unit, or null where none is read.</summary>
    public ContentBody? Body(int at)
    {
        foreach (var (held, body) in this.Bodies)
            if (held == at) return body;

        return null;
    }

    /// <summary>The same unit holding <paramref name="body"/> as the reading of the body held by the holder starting at <paramref name="at"/>.</summary>
    public ContentUnit Holding(int at, ContentBody body)
    {
        var bodies = new List<(int At, ContentBody Body)>(this.Bodies.Count + 1);
        var placed = false;

        foreach (var (held, kept) in this.Bodies)
        {
            if (!placed && held >= at)
            {
                bodies.Add((at, body));
                placed = true;
                if (held == at) continue;
            }

            bodies.Add((held, kept));
        }

        if (!placed) bodies.Add((at, body));

        return this with { Bodies = bodies };
    }

    private sealed record Placing(int Start, ContentNode Tree);

    /// <summary>
    /// Its tree, standing where the unit starts in the reading: <see cref="Tree"/> moved along by <paramref name="start"/> — worked
    /// out once for each place it is asked to stand, and kept while it stands there.
    /// </summary>
    public ContentNode Placed(int start)
    {
        if (start == 0) return this.Tree;
        if (_placed is { } placed && placed.Start == start) return placed.Tree;

        var tree = this.Tree.FurtherOn(start);
        _placed = new Placing(start, tree);

        return tree;
    }

    /// <summary>
    /// The unit of <paramref name="characters"/> starting at <paramref name="from"/>, read by <paramref name="parse"/> from
    /// <paramref name="begun"/>: handed a window a little past <paramref name="softMaxLength"/>, and one twice as long each time it
    /// says it needs more — and, read again after a change, told what the unit read from <paramref name="from"/> was read as before and
    /// where the change wrote (<paramref name="rereading"/>, counted from <paramref name="from"/>); or, read on where its parse stopped short
    /// (<paramref name="readingOn"/>), handed the rest of the reading with the tree it stopped in. A parse that stops short stands for the rest of
    /// the reading: the unit is its last.
    /// </summary>
    public static ContentUnit Read(Func<ContentStretch, ContentParse> parse, IContentCharacters characters, int from, int softMaxLength,
                                   object? begun, (ContentNode ReadBefore, int From, int To, int By)? rereading = null,
                                   (ContentNode Tree, int ReadTo)? readingOn = null)
    {
        var left = characters.Length - from;
        var length = readingOn is not null ? left : (int)Math.Min(left, (long)Math.Max(softMaxLength, 1) + Slack);

        while (true)
        {
            var ends = length == left;
            var read = parse(new ContentStretch(characters, from, length, ends, softMaxLength, begun)
            {
                ReadBefore = rereading?.ReadBefore,
                WrittenSince = rereading is { } change ? (change.From, change.To, change.By) : null,
                ReadingOn = readingOn,
            });

            if (read.NeedsMore && !ends)
            {
                length = (int)Math.Min(left, 2L * length);
                continue;
            }

            // A parse reading the characters where they are held may read past its window: a tree standing for the rest of the reading — read to
            // its end, or stopped short of it — is the reading's last unit.
            var toTheEnd = read.Stopped is null && (read.ReadTo is not null || read.Tree.Width == left);

            if (read.Stopped is null && !toTheEnd && !ends)
                throw new InvalidOperationException($"A windowed parse read to the end of a window short of the end, from {from}, and neither stopped nor said it needs more.");

            // Read as one unit, a reading is held as it was read; read a unit at a time, what a body holds stands for its characters — only in
            // what the parser says it read again, where it says, since every other piece is one the unit was read as before, standing already.
            var before = rereading?.ReadBefore ?? readingOn?.Tree;
            var told = read.Change is { } said && before is not null && ReferenceEquals(said.Before, before) ? said : null;
            var tree = softMaxLength == int.MaxValue ? read.Tree : Standing(read.Tree, characters, from, told?.Children);

        var width = read.Stopped ?? (toTheEnd ? left : length);

            return new ContentUnit(width, begun, read.Resume, read.Stopped is null, tree)
            {
                Change = told is not null || ReferenceEquals(tree, read.Tree) ? read.Change : null,
                ReadTo = read.ReadTo,
            };
        }
    }

    /// <summary>
    /// <paramref name="node"/> with every body standing for its characters in <paramref name="characters"/> rather than holding a copy of
    /// them: each leaf the parser made in the body role (<see cref="Roles.Body"/>) — a body another reading reads (<see cref="Kinds.Nested"/>),
    /// code read as written, a block's characters held as they were written. The unit was read from <paramref name="from"/>, and its offsets
    /// are its own. A language's own node, and a leaf with something to say, carry more than their characters and are kept as they were
    /// made. The characters are the version the unit was read from, which a unit kept through later changes still reads exactly as. Told
    /// <paramref name="changed"/>, what the parser changed among the root's children, only the pieces it names are walked.
    /// </summary>
    private static ContentNode Standing(ContentNode node, IContentCharacters characters, int from, IReadOnlyList<Pipeline.ChildChange>? changed) =>
        Standing(node, characters, from, node.Offset ?? 0, 0, changed);

    /// <summary>
    /// <paramref name="node"/>, standing at <paramref name="stands"/> in the unit and its offset counted from <paramref name="shift"/>, with
    /// every body in it standing for its characters (<see cref="Standing(ContentNode, IContentCharacters, int, IReadOnlyList{Pipeline.ChildChange})"/>)
    /// — every body, or, told <paramref name="changed"/> among its children, those in the children it names, the walk ending past the last.
    /// </summary>
    private static ContentNode Standing(ContentNode node, IContentCharacters characters, int from, int stands, int shift, IReadOnlyList<Pipeline.ChildChange>? changed)
    {
        if (node.IsLeaf)
            return node.Role == Roles.Body && !node.IsDerived && !node.Stands && node.Offset is { } at
                   && node.Trouble is null && node.Held is null && node.GetType() == typeof(ContentNode)
                ? ContentNode.Leaf(node.Kind, characters, from + stands, node.Width, node.Role, at)
                : node;

        var end = changed is null ? int.MaxValue : changed.Count == 0 ? 0 : changed[^1].At + changed[^1].Inserted;
        ContentNode[]? made = null;
        var index = 0;

        foreach (var (child, begins, counted) in node.PartsPlaced(stands, shift))
        {
            if (index >= end) break;

            var now = changed is null ? Standing(child, characters, from, begins, counted, null)
                : Pipeline.SyntaxChange.At(changed, index) is { } reached ? Standing(child, characters, from, begins, counted, reached.Within)
                : child;

            if (made is null && !ReferenceEquals(now, child))
            {
                made = new ContentNode[node.Children.Count];
                for (var before = 0; before < index; before++) made[before] = node.Children[before];
            }

            if (made is not null) made[index] = now;
            index++;
        }

        if (made is not null)
            for (var rest = index; rest < made.Length; rest++) made[rest] = node.Children[rest];

        return made is null ? node : node.With(made);
    }
}
