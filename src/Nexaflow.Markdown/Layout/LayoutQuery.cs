using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Markdown.Layout;

/// <summary>
/// What a pointer, a caret and a selection mean, answered by descending the layout tree rather than
/// inferring it from a flattened list of rectangles and source ranges. Pure arithmetic — <see cref="LayoutRect"/>
/// and <see cref="LayoutPoint"/> need no STA thread, fonts or desktop, so this is testable against built trees
/// alone. Anything visiting every piece descends with <see cref="LayoutPiece.Placed"/> rather than reading
/// <see cref="LayoutPiece.Bounds"/> in a loop, since geometry is relative and a climb-to-root per piece is free
/// on the way down but costly done after the fact.
/// </summary>
public static class LayoutQuery
{
    /// <summary>Rounding slack — two edges within this of each other are treated as touching.</summary>
    private const double Hair = 0.5;

    // ── Pointer ─────────────────────────────────────────────────────────────

    /// <summary>
    /// The ink under <paramref name="point"/>, found by descending. Where nothing is under it — the blank
    /// margin above a formula, the gap between two terms — the nearest ink wins, because a press has to
    /// mean something.
    /// </summary>
    public static LayoutPiece PieceAt(this LayoutPiece root, LayoutPoint point)
    {
        var deepest = Deepest(root, point);
        return deepest.Exists ? deepest : Nearest(root, point);
    }

    /// <summary>
    /// Whether a press at <paramref name="point"/> would be writing — on something a caret stands in, or in the gap between
    /// two letters of a line — rather than on drawing nobody types into, or on empty space. Answers for what is under the
    /// point, not what a press would reach for: empty space still finds the nearest thing, but a pointer there should not
    /// say the space itself is writable. The gap tolerance keeps a pointer moving along tightly-set formula letters from
    /// flickering to an arrow between every pair.
    /// </summary>
    /// <param name="writing">The least distance round something written that still counts as writing.</param>
    public static bool Writable(this LayoutPiece root, LayoutPoint point, double writing)
    {
        var on = false;
        var near = false;

        // Inside a card another language drew on, only what is on the card says whether the pointer is over writing: the page
        // round it has nothing to say about a diagram's empty corner.
        var card = Card(root, point);

        // Nothing further off than the most any piece inside reaches for counts: half its own height, and never under the reach
        // asked for — and a piece is no taller than everything round it.
        foreach (var (piece, where) in PlacedNear(root, reach => Holds(reach, point, Math.Max(Math.Max(reach.Height / 2, writing), Hair))))
        {
            if (where.Width <= 0 || where.Height <= 0) continue;

            // Inside a construct that is itself somewhere to write — a formula, a fraction between its bar and what is over it —
            // is inside the writing. A diagram is not one: its lines are, and the card they are drawn on takes no caret.
            if (!piece.IsLeaf)
            {
                near |= piece.Part is { Length: > 0 } && piece.Stops != LayoutStops.None && (!card.Exists || Within(piece, card))
                        && point.X >= where.Left - writing && point.X <= where.Right + writing
                        && point.Y >= where.Top && point.Y <= where.Bottom;
                continue;
            }

            // Written in when it takes a caret itself and so does what it stands for: a slice's swatch stands for its row, which
            // takes none, and a hole stands for nothing and is exactly where the caret goes.
            var resolved = piece.Stands() ? piece : piece.Selectable();
            var writes = piece.Stops != LayoutStops.None && resolved is { Exists: true, Stops: not LayoutStops.None };

            if (Contains(where, point) && Inside(piece, point))
            {
                if (writes) return true;
                on = true;
            }
            else if (writes)
            {
                // Half a letter's height round it, which is the line it stands on: the letters of a formula are boxes of
                // different heights set a hair apart, and the space over a short one is still the line.
                var around = Math.Max(writing, where.Height / 2);
                near |= point.X >= where.Left - around && point.X <= where.Right + around
                        && point.Y >= where.Top - around && point.Y <= where.Bottom + around;
            }
        }

        return near && !on;
    }

    /// <summary>The innermost card under a point: a piece standing for something written that takes no caret itself.</summary>
    private static LayoutPiece Card(LayoutPiece root, LayoutPoint point)
    {
        var card = default(LayoutPiece);

        foreach (var (piece, where) in PlacedNear(root, reach => reach.Contains(point)))
            if (!piece.IsLeaf && piece.Stops == LayoutStops.None && piece.Part is { Length: > 0 } && where.Contains(point))
                card = piece;

        return card;
    }

    /// <summary>Whether a piece is the card or inside it.</summary>
    private static bool Within(LayoutPiece piece, LayoutPiece card)
    {
        for (var at = piece; at.Exists; at = at.Parent)
            if (at == card) return true;

        return false;
    }

    /// <summary>
    /// The source offset a press at <paramref name="point"/> means: the near end of whatever it landed on,
    /// so pressing the left half of a note puts the caret before it and the right half after it.
    /// </summary>
    /// <remarks>
    /// The near end rather than the start, because a caret is a place between things and a press is a
    /// reader saying which side of one they want to be on. Always the start would make it impossible to
    /// get past the last note of a tune by clicking.
    /// </remarks>
    public static int OffsetAt(this LayoutPiece root, LayoutPoint point)
    {
        var under = Deepest(root, point);

        // A press beside a row of text — past its end, before its start — means that row, however near a longer row above comes.
        if (!under.Exists && AlongRow(root, point) is { } along) return along;

        if ((under.Exists ? under : Nearest(root, point)) is not { Exists: true } piece) return root.Sits().Start;

        // Inside a run of text the press means the letter it landed on rather than the nearer end of the whole run.
        if (piece is { Words: { Maps: true } words, Part: { } inside })
            return inside.Start + words.WrittenAt(Local(piece, point));

        var at = piece.Sits();
        if (at.Length <= 0) return at.Start;

        var where = piece.Bounds;
        return point.X <= where.X + (where.Width / 2) ? at.Start : at.End;
    }

    /// <summary>
    /// Where a press level with a row of text means: the place in the run nearest it across, between two letters — or null where no run
    /// of text is level with it, and the nearest ink, wherever it is, is what the press means.
    /// </summary>
    private static int? AlongRow(LayoutPiece root, LayoutPoint point)
    {
        (LayoutPiece Piece, double Off)? nearest = null;

        foreach (var (piece, where) in LevelWith(root, point.Y))
        {
            // A run slid out of the box it is set in is not there to be pressed.
            if (piece.Words is not { Maps: true } || ToUncut(piece, where, point) is null) continue;

            var off = point.X < where.Left ? where.Left - point.X : Math.Max(0, point.X - where.Right);
            if (nearest is null || off < nearest.Value.Off) nearest = (piece, off);
        }

        return nearest is { Piece: { Words: { } words, Part: { } part } run } ? part.Start + words.WrittenAt(Local(run, point)) : null;
    }

    /// <summary>
    /// The innermost piece taking in <paramref name="point"/> that slides sideways (<see cref="LayoutSlide"/>), what it says of its sliding,
    /// and where the point is in its own frame — what a sideways turn of the wheel, or a hold of its bar, slides. Null where nothing there does.
    /// </summary>
    public static (LayoutPiece Piece, LayoutSlide Slide, LayoutPoint Within)? SlideAt(this LayoutPiece root, LayoutPoint point)
    {
        (LayoutPiece Piece, LayoutSlide Slide, LayoutPoint Within)? found = null;

        // Parents first, so the last that takes the point in is the innermost.
        foreach (var (piece, where) in PlacedNear(root, reach => Contains(reach, point)))
            if (piece.Acts?.Slide is { } slide && Contains(where, point)) found = (piece, slide, Local(piece, point));

        return found;
    }

    /// <summary>
    /// The innermost piece that slides sideways (<see cref="LayoutSlide"/>) holding <paramref name="offset"/>, what it says of its sliding, and
    /// how far across its own frame the caret at that offset stands — what has to slide for the place to show. Null where nothing that slides
    /// holds it.
    /// </summary>
    public static (LayoutPiece Piece, LayoutSlide Slide, double Across)? SlideHolding(this LayoutPiece root, int offset)
    {
        var caret = root.CaretRect(offset);
        if (caret.IsEmpty) return null;

        (LayoutPiece Piece, LayoutSlide Slide, double Across)? found = null;
        var middle = new LayoutPoint(caret.X, caret.Y + (caret.Height / 2));

        foreach (var piece in SittingIn(root, offset, offset))
            if (piece.Acts?.Slide is { } slide && piece.Part is { } part && offset >= part.Start && offset <= part.End())
                found = (piece, slide, Local(piece, middle).X);

        return found;
    }

    /// <summary>Every leaf a caret stands in that is level with <paramref name="y"/> on the page, and where it stands: a row of what is set there.</summary>
    private static IEnumerable<(LayoutPiece Piece, LayoutRect Where)> LevelWith(LayoutPiece root, double y)
    {
        foreach (var (piece, where) in PlacedNear(root, reach => reach.Top - Hair <= y && y <= reach.Bottom + Hair))
        {
            if (piece.Children.Count > 0 || where.IsEmpty || y < where.Top || y > where.Bottom) continue;
            if (piece.Words is not { Maps: true } && !(piece.Stands() && piece.Stops != LayoutStops.None)) continue;

            yield return (piece, where);
        }
    }

    /// <summary>
    /// The drawn thing under the point. Only leaves are candidates, since blank space inside a container
    /// belongs to nobody — a press in the gap between two terms should not fall back to the start of the
    /// whole line. Containers are never used to narrow the search: a container's extent is a typesetting
    /// measurement (the height/depth it reserves on its line), not a bounding box of what it draws, so a
    /// subscript below its operator can sit outside the very piece that holds it.
    /// </summary>
    private static LayoutPiece Deepest(LayoutPiece root, LayoutPoint point)
    {
        var best = default(LayoutPiece);
        var bestRank = (Named: -1, Depth: -1);

        foreach (var (piece, where) in PlacedNear(root, reach => Contains(reach, point)))
        {
            if (piece.Children.Count > 0) continue;              // draws nothing itself
            if (where.Width <= 0 || where.Height <= 0) continue; // spacing
            if (!Contains(where, point) || !Inside(piece, point)) continue;

            // Named by the source, or else part of the drawing of whatever encloses it — a fraction's bar,
            // a radical's sign, the letters a macro expands to — in which case the press means that. A
            // hole names a place of its own without covering any characters, and pointing at one means
            // it rather than the construct around it.
            var resolved = piece.Stands() ? piece : NamedAncestor(piece);
            if (!resolved.Exists) continue;

            // Where several overlap, one that holds a place beats one that does not, because it is the
            // more specific answer; between equals, the deeper. Neither is a matter of which is smaller
            // on the page — that only ever settled it by luck.
            var rank = (Named: piece.Stands() ? 1 : 0, Depth: piece.Depth);
            if (rank.CompareTo(bestRank) <= 0) continue;

            bestRank = rank;
            best = resolved;
        }

        return best;
    }

    /// <summary>
    /// The first thing a selection could hold, climbing from here: this piece if the source named it,
    /// otherwise the nearest ancestor it did. What a reader points at (a glyph, a stem) usually names
    /// nothing on its own; what they mean is the smallest written thing it is part of.
    /// </summary>
    public static LayoutPiece Selectable(this LayoutPiece piece) =>
        piece.Part is { Length: > 0 } ? piece : NamedAncestor(piece);

    /// <summary>
    /// The run of text a source offset falls in, or nothing — what makes a caret between two letters of a label
    /// possible without a piece per letter. See <see cref="LayoutWords"/>. Where a run ends at the offset and the next
    /// starts there on the row beneath — a line broken onto rows a piece each — the offset is the start of that row, as
    /// it is where one run is broken onto several.
    /// </summary>
    public static LayoutPiece WordsAt(this LayoutPiece root, int offset)
    {
        var found = default(LayoutPiece);

        foreach (var piece in SittingIn(root, offset, offset))
        {
            if (piece is not { Words.Maps: true } || piece.Part is not { Length: > 0 } part || offset < part.Start || offset > part.End()) continue;
            if (!found.Exists) found = piece;

            if (part.Start == offset && found.Part!.End() == offset && piece.Bounds.Top >= found.Bounds.Bottom - Hair) return piece;
            if (found.Part!.End() != offset) return found;
        }

        return found;
    }

    /// <summary>
    /// The words at <paramref name="offset"/> drawn other than as they are written, yet written in — a value as its format sets it — or
    /// nothing. A caret come into them is shown them as written; <see cref="WordsAt"/> finds the words drawn as they are written.
    /// </summary>
    public static LayoutPiece RestatedAt(this LayoutPiece root, int offset)
    {
        foreach (var piece in SittingIn(root, offset, offset))
            if (piece is { Words: { Maps: false, Writes: true } } && piece.Part is { Length: > 0 } part
                && offset >= part.Start && offset <= part.End())
                return piece;

        return default;
    }

    /// <summary>
    /// A point of the content as a whole, in one piece's own frame: past its anchor, and back through however it — and whatever
    /// holds it — is turned or scaled.
    /// </summary>
    private static LayoutPoint Local(LayoutPiece piece, LayoutPoint point) => piece.Frame.Back(point);

    /// <summary>A rectangle of a piece's own frame, where it is drawn: turned and scaled as the piece and what holds it are, then past its anchor.</summary>
    private static LayoutRect Page(LayoutPiece piece, LayoutRect rect) => piece.Frame.Out(rect);

    /// <summary>
    /// One step from here along an axis — the next thing to select when a selection grows that way, or
    /// nothing when there is nothing that way. Taken on the run that orders this piece (<see cref="LayoutPiece.Along"/>)
    /// when it's on one; a piece on no run steps on the tree that draws it instead (sideways to the next
    /// sibling, vertically to the nearest thing on the row above/below) — a run only overrides what the
    /// drawing would otherwise say, e.g. that a syllable belongs with its verse rather than the note above it.
    /// Deliberately one step and no more, so nothing has to hold what a run <em>is</em> — a lyric can carry
    /// on across systems, a maths block stop at its own edge, a diagram stay inside its subtree.
    /// </summary>
    public static LayoutPiece Step(this LayoutPiece piece, bool vertical, bool forward)
    {
        if (piece.RunOn(vertical) >= 0) return piece.Along(vertical, forward).Selectable();

        return vertical ? Stacked(piece, forward) : Beside(piece, forward);
    }


    /// <summary>The sibling one place along, climbed to the first thing the source named.</summary>
    private static LayoutPiece Beside(LayoutPiece piece, bool forward)
    {
        var previous = default(LayoutPiece);
        var take = false;

        foreach (var sibling in piece.Parent.Children)
        {
            if (take) return sibling.Selectable();
            if (sibling == piece)
            {
                if (!forward) return previous.Exists ? previous.Selectable() : default;
                take = true;
            }

            previous = sibling;
        }

        return default;
    }

    /// <summary>
    /// A step up or down taken on the tree that draws things, for content with no run of its own: the row
    /// above or below within whatever holds this, and the thing on it nearest to where this one starts.
    /// <para>
    /// Nearest by column rather than first on the row, because moving down a line is meant to keep your
    /// place across it — the same rule the caret follows through a fraction.
    /// </para>
    /// </summary>
    private static LayoutPiece Stacked(LayoutPiece piece, bool forward)
    {
        if (!piece.Parent.Exists) return default;

        var rows = piece.Parent.Rows();
        var mine = rows.FindIndex(row => row.Any(p => p == piece));
        if (mine < 0) return default;

        var to = mine + (forward ? 1 : -1);
        if (to < 0 || to >= rows.Count) return default;

        var from = piece.Bounds.X;
        foreach (var candidate in rows[to].OrderBy(p => Math.Abs(p.Bounds.X - from)))
            if (candidate.Selectable() is { Exists: true } named) return named;

        return default;
    }

    /// <summary>The nearest thing containing this piece that the source actually named.</summary>
    private static LayoutPiece NamedAncestor(LayoutPiece piece)
    {
        foreach (var up in piece.Ancestors())
            if (up.Part is { Length: > 0 }) return up;
        return default;
    }

    /// <summary>
    /// What a piece draws that no part of the source named: a fraction's bar, a radical's sign, a beam
    /// between two notes. The walk stops at anything with a name of its own, because that piece's innards
    /// are its own business rather than this one's decoration.
    /// </summary>
    private static IEnumerable<LayoutPiece> Decoration(LayoutPiece piece)
    {
        foreach (var child in piece.Children)
        {
            if (child.Part is { Length: > 0 }) continue;

            if (child.Children.Count > 0)
                foreach (var deeper in Decoration(child)) yield return deeper;
            else if (child.Bounds.Width > 0 && child.Bounds.Height > 0)
                yield return child;
        }
    }

    /// <summary>
    /// The ink nearest the point, for a press that landed on nothing: between two note heads, in the air over
    /// a bar, past the last note on a line. Something holding selectable things of its own (a beamed group) is
    /// the last resort, not the first — its rectangle covers the notes it joins, so a press between two heads
    /// would otherwise tie with the group and dragging along a run flickered between note and group at every
    /// gap. A group is gotten by covering it, not by aiming between its members. Ties among equals go to the
    /// deeper piece, so a press inside a bar means the note it landed on rather than the bar around it.
    /// </summary>
    private static LayoutPiece Nearest(LayoutPiece root, LayoutPoint point)
    {
        var alone = Nearest(root, point, alone: true);
        return alone.Exists ? alone : Nearest(root, point, alone: false);
    }

    /// <param name="alone">
    /// Whether to consider only pieces holding no other selectable piece — the things a reader points at,
    /// as opposed to the things they cover.
    /// </param>
    /// <remarks>
    /// Nearest first: what holds the ink is opened in order of how near anything inside it could be (<see cref="LayoutIndex"/>),
    /// so once something has been landed on, nothing further off than it is opened at all — a press in a long document measures
    /// the blocks round it, not every glyph above it. A tie still goes to the deeper piece and then to the one drawn first, which
    /// is what reading every piece in order settled it as.
    /// </remarks>
    private static LayoutPiece Nearest(LayoutPiece root, LayoutPoint point, bool alone)
    {
        if (root.Tree is null) return default;

        var best = default(LayoutPiece);
        var bestDistance = double.MaxValue;
        var bestDepth = -1;
        var bestAt = default(LayoutPiece);

        var open = new PriorityQueue<Opening, double>();
        var first = Opening.Of(root);
        open.Enqueue(first, DistanceTo(first.Reach(root.At), point));

        // A run of siblings opens into its pieces, a piece into what it holds and a tree put down here into what its top holds,
        // nearest first however deep; only a leaf is measured.

        while (open.TryDequeue(out var opening, out var nearest))
        {
            if (nearest > bestDistance) break;

            if (!opening.IsLeaf)
            {
                foreach (var (inside, reach, _) in opening.Opened()) open.Enqueue(inside, DistanceTo(reach, point));
                continue;
            }

            var piece = opening.Piece;

            if (alone && Holds(piece)) continue;

            // What the press would mean, by the same rule a direct hit already uses: the first thing above the
            // ink that names source. Ink with nothing above it — a staff line, a barcode's bars — is drawing
            // nobody can pick, and letting it win put the caret wherever that drawing reported itself as
            // sitting: a press between two notes landed on a staff line and took the caret up into the title.
            var resolved = piece.Selectable();
            if (!resolved.Exists) continue;

            // The box round what a piece stands in is a floor on the distance to the shape inside it, and the box
            // costs nothing to measure while the shape has to be flattened first — which is the whole cost of this
            // scan. So a piece whose box is already further off than the best so far is skipped by arithmetic, and
            // once anything has been landed on squarely nothing else is flattened at all.
            var where = opening.Where;
            var around = piece.Region is { } shape ? piece.Frame.Out(shape.Bounds) : where;
            var floor = DistanceTo(around, point);
            if (floor > bestDistance) continue;

            var distance = piece.Region is null ? floor : DistanceTo(piece, point);
            if (distance > bestDistance) continue;

            if (ToUncut(piece, where, point) is not { } cut) continue;
            distance = Math.Max(distance, cut);
            if (distance > bestDistance) continue;

            var depth = piece.Depth;
            if (distance == bestDistance && (depth < bestDepth || (depth == bestDepth && Drawn(piece, bestAt) > 0))) continue;

            bestDistance = distance;
            bestDepth = depth;
            bestAt = piece;
            best = resolved;
        }

        return best;
    }

    /// <summary>Whether this piece holds a selectable piece of its own — whether it is a group.</summary>
    public static bool Holds(this LayoutPiece piece)
    {
        var self = true;
        foreach (var inside in piece.SelfAndDescendants())
        {
            if (self) { self = false; continue; }
            if (inside.Part is { Length: > 0 }) return true;
        }

        return false;
    }

    /// <summary>Every piece of ink the rectangle touches — the shape it stands in, for a piece that stands in one.</summary>
    public static IReadOnlyList<LayoutPiece> PiecesIn(this LayoutPiece root, LayoutRect area) =>
        [.. PlacedNear(root, reach => reach.IntersectsWith(area))
                .Where(p => p.Piece.IsLeaf && p.Where.IntersectsWith(area) && Touches(p.Piece, area))
                .Select(p => p.Piece)];

    // ── Selection ───────────────────────────────────────────────────────────

    /// <summary>
    /// Grows a set of pieces to the largest whole constructs it covers: wherever every piece of ink under one
    /// is selected, that one is selected instead. This is where well-formedness comes from — a piece's source
    /// range is what the parser built it from, so a selection can be a fraction or a matrix row but never a
    /// numerator plus a stray closing brace.
    /// </summary>
    public static IReadOnlyList<LayoutPiece> Promote(IEnumerable<LayoutPiece> pieces)
    {
        var chosen = new HashSet<LayoutPiece>(pieces.Where(p => p.Part is { Length: > 0 }));
        if (chosen.Count == 0) return [];

        bool grew;
        do
        {
            grew = false;
            // The nearest ancestor the source named, not merely the next one up. A typesetter wraps things
            // in boxes of its own — a script's row, a denominator's row — and promoting into one of those
            // would yield a selection standing for no part of the text at all.
            foreach (var parent in chosen.Select(NamedAncestor).Where(p => p.Exists).Distinct().ToList())
            {
                // Covered, not merely present: a child promoted into a piece of its own on an earlier pass
                // is still covered by it, and requiring literal membership would stop promotion one level
                // short — a fraction's numerator would become a piece and the fraction never would.
                // Given up on at the first leaf that is not: a selection inside one block names the document above it, and
                // whether the document is covered is answered by its first line rather than by every glyph in it.
                var ink = new List<LayoutPiece>();
                var whole = true;
                foreach (var leaf in parent.Leaves())
                {
                    if (!chosen.Contains(leaf) && !leaf.Ancestors().Any(chosen.Contains)) { whole = false; break; }
                    ink.Add(leaf);
                }

                if (!whole || ink.Count == 0) continue;

                // What the piece draws for itself has to be covered too, and since nothing names it that
                // can only be asked of the page: a fraction's bar sits among its numerator and
                // denominator, so a selection of both passes over it, while a radical's sign sits before
                // its contents and a selection inside them does not. Without this, selecting a radicand
                // would grow into the whole root — the piece of the root that is not the radicand having
                // never been asked about.
                // The ink's hull is the same whatever piece of decoration is asked about, so it is gathered once, where there is any.
                var hull = default(LayoutRect?);
                if (!Decoration(parent).All(d => Among(d.Bounds, hull ??= Hull(ink)))) continue;

                foreach (var covered in parent.SelfAndDescendants()) chosen.Remove(covered);
                chosen.Add(parent);
                grew = true;
            }
        }
        while (grew);

        // Drop anything already inside something else in the set, so a range is never counted twice.
        return [.. chosen.Where(p => !p.Ancestors().Any(chosen.Contains)).OrderBy(p => p.Sits().Start)];
    }

    /// <summary>
    /// The source ranges a set of pieces stands for, merged and in order. More than one, because a matrix
    /// column is a real selection and is not contiguous in the source.
    /// </summary>
    public static IReadOnlyList<(int Start, int Length)> Ranges(IEnumerable<LayoutPiece> pieces) =>
        Merge(pieces.Select(p => p.Part).OfType<ISourcePart>().Where(p => p.Length > 0).Select(p => (p.Start, p.Length)));

    /// <summary>Ranges in order, with touching and overlapping ones folded together.</summary>
    public static IReadOnlyList<(int Start, int Length)> Merge(IEnumerable<(int Start, int Length)> ranges)
    {
        var ordered = ranges.Where(r => r.Length > 0)
            .Select(r => (Start: r.Start, End: r.Start + r.Length))
            .OrderBy(r => r.Start)
            .ToList();
        if (ordered.Count == 0) return [];

        var merged = new List<(int Start, int End)> { ordered[0] };
        foreach (var (start, end) in ordered.Skip(1))
        {
            var last = merged[^1];
            if (start <= last.End) merged[^1] = (last.Start, Math.Max(last.End, end));
            else merged.Add((start, end));
        }

        return [.. merged.Select(r => (r.Start, r.End - r.Start))];
    }

    // ── Caret ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Works out everywhere a caret may rest, in the order the right arrow visits them. Asked once per tree
    /// (<see cref="LayoutTree.Places"/> keeps the answer). Read off what the builders declared and nothing
    /// else — a piece says which of its edges a caret may stand against (<see cref="LayoutPiece.Stops"/>), so a
    /// script finishing where its term finishes gets both a raised half-height place and a back-on-the-line
    /// one; that's why a place is a piece rather than a bare offset. Ordered innermost-first at each offset,
    /// trailing edges before leading ones, with places that would draw as the same mark collapsed to one —
    /// so the reader never presses an arrow twice for a caret that doesn't appear to move.
    /// </summary>
    // Every piece as it is drawn, the top of each tree put down among them too: no question meets a mounted tree's top as a piece, but
    // where a caret may rest at its edges is its tree's, as it is where a tree of mounts puts its places together (MountedList).
    internal static IReadOnlyList<CaretPlace> PlacesIn(LayoutPiece root) => Declared(SelfAndDrawn(root));

    /// <summary>
    /// Where a caret may rest against <paramref name="pieces"/> — walked parents first — in the order the right arrow visits them: each
    /// piece's stops, sorted by where in the source they are, two that coincide on the page kept once.
    /// </summary>
    internal static List<CaretPlace> Declared(IEnumerable<LayoutPiece> pieces)
    {
        var declared = new List<(int Offset, int Edge, int Depth, int Order, LayoutPiece Piece)>();

        foreach (var piece in pieces)
        {
            if (!piece.Stands()) continue;

            var at = piece.Sits();
            if (piece.Stops.HasFlag(LayoutStops.After)) declared.Add((at.End, 0, piece.Depth, declared.Count, piece));
            if (piece.Stops.HasFlag(LayoutStops.Before)) declared.Add((at.Start, 1, piece.Depth, declared.Count, piece));
        }

        // Ties go in the order the pieces were walked: a sort that left them as it found them would give the same places for the same
        // pieces however much else stood in the list, and the places after them are kept or dropped by which comes first.
        declared.Sort((a, b) =>
            a.Offset != b.Offset ? a.Offset.CompareTo(b.Offset)
            : a.Edge != b.Edge ? a.Edge.CompareTo(b.Edge)
            : a.Depth != b.Depth ? b.Depth.CompareTo(a.Depth)
            : a.Order.CompareTo(b.Order));

        var places = new List<CaretPlace>();
        foreach (var (offset, edge, _, _, piece) in declared)
        {
            var place = new CaretPlace(piece, Trailing: edge == 0);
            if (places.Count > 0 && places[^1].Offset == offset && Drawn(places[^1], place)) continue;

            places.Add(place);
        }

        return places;
    }

    /// <summary><paramref name="root"/> and everything it holds as it is drawn (<see cref="LayoutPiece.DrawnChildren"/>), parents first.</summary>
    private static IEnumerable<LayoutPiece> SelfAndDrawn(LayoutPiece root)
    {
        yield return root;

        var walking = new Stack<LayoutPiece.PieceDrawn.Enumerator>();
        walking.Push(root.DrawnChildren.GetEnumerator());

        while (walking.Count > 0)
        {
            var along = walking.Pop();
            if (!along.MoveNext()) continue;

            var piece = along.Current;
            walking.Push(along);

            yield return piece;
            walking.Push(piece.DrawnChildren.GetEnumerator());
        }
    }

    /// <summary>
    /// Whether a place would be drawn as the mark already standing there, and so is not a second place.
    /// Two rules for two different causes of two places at one offset: trailing edges nest (a script inside
    /// a term inside a row all finish at the same character, and height is what tells them apart, so it must
    /// match exactly), while a leading edge is a boundary between siblings where only the column matters —
    /// without the split, <c>12g</c> would offer two overlapping places between the 2 and the g, since the g
    /// has a descender.
    /// </summary>
    internal static bool Drawn(CaretPlace already, CaretPlace next)
    {
        var (standing, coming) = (already.CaretRect(), next.CaretRect());

        return next.Trailing ? Coincide(standing, coming) : Math.Abs(standing.X - coming.X) <= Hair;
    }

    /// <summary>Whether two bars would be drawn as the same mark, and so are one place.</summary>
    private static bool Coincide(LayoutRect a, LayoutRect b) =>
        Math.Abs(a.X - b.X) <= Hair && Math.Abs(a.Y - b.Y) <= Hair && Math.Abs(a.Height - b.Height) <= Hair;

    /// <summary>
    /// Where and how tall to draw the caret: against the ink of the piece it stands on, which is what makes
    /// it shrink and rise inside an exponent and take the numerator's height in a fraction.
    /// </summary>
    public static LayoutRect CaretRect(this CaretPlace place) => Bar(place.Against, place.Trailing);

    /// <summary>
    /// Which stop is at an offset: the innermost, or the outermost for a caret arriving from outside the
    /// content with everything here behind it. -1 when nothing declares a stop there — which is the ordinary
    /// case straight after an edit, where the caret lands wherever the text was cut.
    /// </summary>
    public static int StopAt(this LayoutPiece root, int offset, bool outermost = false)
    {
        var places = Index(root);
        var first = FirstAt(places, offset);
        if (first >= places.Count || places[first].Offset != offset) return -1;
        if (!outermost) return first;

        var last = first;
        while (last + 1 < places.Count && places[last + 1].Offset == offset) last++;

        return last;
    }

    /// <summary>
    /// Which stop a press means: the one at the offset it landed on, nearest by column. -1 when there is
    /// nowhere to stand at all.
    /// <para>
    /// One offset can be several stops on the page — after a note and before the next are the same character
    /// boundary drawn a hand's width apart — so the press also has to say which of them it meant.
    /// </para>
    /// </summary>
    public static int StopNear(this LayoutPiece root, LayoutPoint point)
    {
        var places = Index(root);
        var offset = root.OffsetAt(point);
        var best = -1;

        for (var at = FirstAt(places, offset); at < places.Count && places[at].Offset == offset; at++)
        {
            if (best < 0) { best = at; continue; }

            if (Math.Abs(places[at].CaretRect().X - point.X) < Math.Abs(places[best].CaretRect().X - point.X) - Hair)
                best = at;
        }

        return best;
    }

    /// <summary>Everywhere a caret may rest, from the tree that worked it out — see <see cref="LayoutTree.Places"/>.</summary>
    private static IReadOnlyList<CaretPlace> Index(LayoutPiece root) => root.Tree?.Places ?? [];

    /// <summary>
    /// The first of <paramref name="places"/> at or past <paramref name="offset"/> — their count where none is. Found by halving,
    /// since the places are in the order of their offsets (<see cref="PlacesIn"/>), and a long document has tens of thousands.
    /// </summary>
    private static int FirstAt(IReadOnlyList<CaretPlace> places, int offset)
    {
        var (low, high) = (0, places.Count);

        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (places[middle].Offset < offset) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    /// <summary>
    /// Where to draw the caret at an offset, whether or not anything stands there. Beside the nearest
    /// drawing when nothing does, rather than at the origin — which is the ordinary case straight after an
    /// edit, where the caret lands wherever the text was cut.
    /// </summary>
    public static LayoutRect CaretRect(this LayoutPiece root, int offset)
    {
        // A caret inside a run of text stands between two of its letters, which only the run can say.
        if (root.WordsAt(offset) is { Words: { } words, Part: { } written } run)
            return Page(run, words.Caret(words.LettersBefore(offset - written.Start)));

        if (root.StopAt(offset) is >= 0 and var stop) return Index(root)[stop].CaretRect();

        // Only what a caret may rest against. A wedge of a pie is drawn from a whole line of source and takes no
        // caret, so a bar drawn against one would be as tall as the chart.
        LayoutPiece before = default, after = default;
        foreach (var piece in root.Leaves())
        {
            if (piece.Stops == LayoutStops.None) continue;

            var at = piece.Sits();
            if (at.End <= offset && (!before.Exists || at.End > before.Sits().End)) before = piece;
            if (at.Start >= offset && (!after.Exists || at.Start < after.Sits().Start)) after = piece;
        }

        if (before.Exists) return Bar(before, trailing: true);
        if (after.Exists) return Bar(after, trailing: false);

        // Nothing in it can be written in, so there is no caret to draw rather than one as tall as whatever is there.
        return LayoutRect.Empty;
    }

    /// <summary>
    /// The caret at <paramref name="offset"/> where the words it stands in may be drawn more than once — a header or a footer, drawn on every page —
    /// drawn in the copy standing nearest <paramref name="near"/> down the content: where the reader last saw it, so it stays on the page they are
    /// writing on. Only copies of the words <see cref="WordsAt"/> finds there compete — where two runs of words meet, at a line's end, the one it
    /// finds is meant — and anywhere no words draw the offset, the caret is drawn as <see cref="CaretRect(LayoutPiece, int)"/> draws it.
    /// </summary>
    public static LayoutRect CaretRect(this LayoutPiece root, int offset, double near)
    {
        if (root.WordsAt(offset) is not { Words: { } found, Part: { } meant } chosen) return root.CaretRect(offset);

        var best = Page(chosen, found.Caret(found.LettersBefore(offset - meant.Start)));
        var distance = Math.Abs(best.Y - near);

        foreach (var piece in SittingIn(root, offset, offset))
        {
            if (piece == chosen || piece is not { Words: { Maps: true } words } || piece.Part is not { } part
                || part.Start != meant.Start || part.Length != meant.Length)
                continue;

            var at = Page(piece, words.Caret(words.LettersBefore(offset - part.Start)));
            if (!at.IsEmpty && Math.Abs(at.Y - near) < distance) (best, distance) = (at, Math.Abs(at.Y - near));
        }

        return best;
    }

    private static LayoutRect Bar(LayoutPiece against, bool trailing)
    {
        var where = against.Bounds;
        if (where.IsEmpty) return new LayoutRect(0, 0, 0, 1);

        return new LayoutRect(trailing ? where.Right : where.X, where.Y, 0, Math.Max(where.Height, 1));
    }

    /// <summary>
    /// Where a caret may rest, ascending — the offsets of the places, with the several at one offset counted
    /// once. What snapping an arbitrary offset onto the content works from.
    /// </summary>
    public static IReadOnlyList<int> CaretStops(this LayoutPiece root) => root.Tree?.Stops ?? [];

    /// <summary>
    /// The first place in the document that stands wholly below <paramref name="above"/>, wherever across the page
    /// it is. -1 where nothing does.
    ///
    /// <para>
    /// What a page answers when asked where it stands, and both halves of it matter. The nearest thing to the
    /// top-left corner is not it: a centred diagram node is as much on the top row as a paragraph's first word, and
    /// taking the nearest named the paragraph above instead. Nor is anything the line merely crosses: a page comes
    /// to rest wherever the reader lets go of it, so the last line of the paragraph above is usually still half on
    /// the page, and answering with that paragraph has a second showing of the document display the whole of what
    /// this one has all but scrolled past.
    /// </para>
    /// </summary>
    public static int StopBelow(this LayoutPiece root, double above)
    {
        var places = Index(root);
        var from = 0;

        // A tree made of the trees it mounts stacks them down the page in the order their places come, so no place of a tree ending above
        // is the first below: only the places from the first reaching down that far are looked at.
        if (places is MountedList<CaretPlace> mounted && root.Tree is { } tree && root.At == 0)
        {
            from = places.Count;

            // A run of the holder's own stands for no one piece, so the search starts there rather than judge it.
            for (var part = 0; part < mounted.Parts; part++)
            if (mounted.PieceOf(part) is not (>= 0 and var piece) || new LayoutPiece(tree, piece).Bounds.Bottom >= above - Hair)
                {
                    from = mounted.StartOf(part);
                    break;
                }
        }

        for (var index = from; index < places.Count; index++)
        {
            var where = places[index].Against.Bounds;

            if (!where.IsEmpty && where.Top >= above - Hair) return places[index].Offset;
        }

        return -1;
    }

    /// <summary>
    /// The last place in the document that starts at or above <paramref name="below"/>, wherever across the page it is. -1 where none does.
    ///
    /// <para>
    /// What ends a stretch near the screen. The first place below it will not do: what is laid of a long file is only what has been looked
    /// at, so the first place below the screen can be the end of the file, shown once, with everything between still unread — and a stretch
    /// ended there takes in all of it.
    /// </para>
    /// </summary>
    public static int StopAbove(this LayoutPiece root, double below)
    {
        var places = Index(root);
        var to = places.Count;

        // A tree made of the trees it mounts stacks them down the page in the order their places come, so no place of a tree starting below is
        // the last above: only the places up to the last tree starting that far up are looked at.
        if (places is MountedList<CaretPlace> mounted && root.Tree is { } tree && root.At == 0)
        {
            to = 0;

            // A run of the holder's own stands for no one piece, so the search ends there rather than judge it.
            for (var part = mounted.Parts - 1; part >= 0; part--)
            if (mounted.PieceOf(part) is not (>= 0 and var piece)
                || new LayoutPiece(tree, piece).Bounds is { IsEmpty: false } bounds && bounds.Top <= below + Hair)
                {
                    to = part + 1 < mounted.Parts ? mounted.StartOf(part + 1) : places.Count;
                    break;
                }
        }

        for (var index = to - 1; index >= 0; index--)
        {
            var where = places[index].Against.Bounds;

            if (!where.IsEmpty && where.Top <= below + Hair) return places[index].Offset;
        }

        return -1;
    }



    /// <summary>
    /// The first stop past an offset, or -1 at the edge — the host's cue to move the caret out of this content
    /// and into whatever surrounds it. For a caret standing where no stop is (left behind by a stretch shown as
    /// its own characters): it arrows through a character at a time and then has to rejoin the declared places.
    /// A caret already at one steps by index instead, and needs none of this.
    /// </summary>
    public static int StopPast(this LayoutPiece root, int offset, bool forward)
    {
        var places = Index(root);

        if (forward)
        {
            var past = FirstAt(places, offset + 1);
            return past < places.Count ? past : -1;
        }

        return FirstAt(places, offset) - 1;
    }

    /// <summary>
    /// The caret stop on the row above or below — how it crosses a fraction bar or leaves a script. Structural,
    /// not geometric: by pixels alone a <c>+</c> beside a fraction starts fractionally lower than the numerator
    /// and would beat the denominator the reader meant, so this walks up to the nearest ancestor with rows and
    /// steps within it instead.
    /// </summary>
    public static int? StepVertical(this LayoutPiece root, int offset, bool up)
    {
        // Whatever the caret is actually standing against here, innermost — which is the first place at the offset, the
        // order the index is already in. Between two letters of a run there is no place, and the run is what it stands in.
        var stop = root.StopAt(offset);
        var from = stop < 0 ? root.WordsAt(offset) : Index(root)[stop].Against;
        if (!from.Exists) return null;
        var fromX = root.CaretRect(offset).X;

        // The row of each level up is the one holding the child the walk came up through — known as it climbs, so nothing below is searched.
        var through = from;
        foreach (var ancestor in from.Ancestors())
        {
            var holding = through;
            through = ancestor;

            var rows = ancestor.Rows();
            if (rows.Count < 2) continue;

            var mine = rows.FindIndex(r => r.Contains(holding));
            if (mine < 0) continue;

            // Walk outwards past any row with nowhere in it to stand. A fraction lays out as numerator, bar, denominator —
            // three rows — and the bar is not somewhere a caret can stand, so down from the numerator has to mean the
            // denominator; a pie's wedges are a row between its title and a legend set under them.
            var step = up ? -1 : 1;
            for (var target = mine + step; target >= 0 && target < rows.Count; target += step)
                if (Landing(rows[target], ancestor, fromX, up) is { } landing) return landing;
        }

        return null;
    }

    /// <summary>
    /// Where the row the caret at <paramref name="offset"/> stands on starts or ends — what Home and End go to: the near or far end of what
    /// is set level with the caret, among everything a caret stands in there, between two letters where that is inside a run of text. Asked
    /// of the row rather than of a point past the page's edge, which lands on whatever is nearest that point — a longer line above, or the
    /// box round a fence. Null where nothing a caret stands in is level with it.
    /// </summary>
    public static int? RowEdge(this LayoutPiece root, int offset, bool end)
    {
        var caret = root.CaretRect(offset);
        if (caret.IsEmpty) return null;

        var middle = caret.Y + (caret.Height / 2);
        (int Offset, double X)? edge = null;

        foreach (var (piece, where) in LevelWith(root, middle))
        {
            if (Edge(piece, where, middle, end) is not { } place) continue;

            // Further along wins; level, the later place for the end and the earlier for the start.
            if (edge is { } best && (end ? place.X < best.X || (place.X == best.X && place.Offset <= best.Offset)
                                         : place.X > best.X || (place.X == best.X && place.Offset >= best.Offset))) continue;

            edge = place;
        }

        return edge?.Offset;
    }

    /// <summary>
    /// The near or far end of what <paramref name="piece"/>, standing at <paramref name="where"/>, sets on the row level with
    /// <paramref name="middle"/>, and how far across the page that is: for a run broken onto several rows, the end of that row of it.
    /// </summary>
    private static (int Offset, double X)? Edge(LayoutPiece piece, LayoutRect where, double middle, bool end)
    {
        if (piece is not { Words: { Maps: true } words, Part: { } part })
            return end ? (piece.Sits().End, where.Right) : (piece.Sits().Start, where.Left);

        if (words.Length == 0) return (part.Start, where.Left);

        var index = words.IndexAt(Local(piece, new LayoutPoint(end ? where.Right + 1 : where.Left - 1, middle)));
        var letter = end ? words.Covers(index - 1, index) : words.Covers(index, index + 1);
        if (letter.IsEmpty) return null;

        var across = piece.Frame.Out(letter);
        return (part.Start + (end ? words.WrittenTo(index) : words.WrittenFrom(index)), end ? across.Right : across.Left);
    }

    /// <summary>
    /// Where a caret moving up or down into <paramref name="row"/> lands: on the line of it nearest the one it left, at the
    /// place on that line nearest the column it was in — between two letters, where that is inside a run of text. Null
    /// where the row has nowhere to stand.
    /// </summary>
    /// <param name="within">What the row is a row of. Something standing for the whole of it is no place inside it.</param>
    private static int? Landing(List<LayoutPiece> row, LayoutPiece within, double column, bool up)
    {
        var standing = row
            .SelectMany(piece => piece.Leaves())
            .Where(piece => piece.Stands() && piece.Stops != LayoutStops.None)
            .Where(piece => within.Sits().Length == 0 || piece.Sits().Length < within.Sits().Length)
            .ToList();

        if (standing.Count == 0) return null;

        // A row can hold several lines — a legend beside a chart is one row of the diagram — and moving down means the
        // first of them, not whichever comes nearest the column.
        var nearest = up ? standing.MaxBy(piece => piece.Bounds.Bottom) : standing.MinBy(piece => piece.Bounds.Top);
        var line = standing.Where(piece => piece.Bounds.Top < nearest.Bounds.Bottom - Hair
                                           && nearest.Bounds.Top < piece.Bounds.Bottom - Hair);

        // Both ends of each landing candidate are on offer, and the nearest to where the caret already stands wins — moving
        // down a line keeps your place across it, so a caret after the numerator arrives after the denominator rather than
        // jumping in front of it. A run offers the place between its letters under the column.
        return line
            .SelectMany(piece => piece is { Words: { Maps: true } words, Part: { } part }
                ? new[] { (Offset: part.Start + words.WrittenTo(words.IndexAt(Local(piece, new LayoutPoint(column, piece.Bounds.Top)).X)),
                           X: Math.Clamp(column, piece.Bounds.Left, piece.Bounds.Right)) }
                : new[] { (Offset: piece.Sits().Start, X: piece.Bounds.X), (Offset: piece.Sits().End, X: piece.Bounds.Right) })
            .OrderBy(place => Math.Abs(place.X - column))
            .ThenBy(place => place.Offset)
            .Select(place => (int?)place.Offset)
            .FirstOrDefault();
    }

    // ── Structure ───────────────────────────────────────────────────────────

    /// <summary>
    /// This piece's children grouped into visual rows, top to bottom. A fraction has two, a matrix has
    /// one per line, and an ordinary run of terms has one.
    /// </summary>
    public static List<List<LayoutPiece>> Rows(this LayoutPiece piece)
    {
        // Each child measured once — a tree of mounted trees composes a child's bounds from its frames on every ask — and taken in order down
        // the page, so a child can only join a row still open above it: one whose lowest child reaches past its top. Rows closed by then never
        // reach anything later, so a step through a document laid a long way is one pass over its children, not one per pair of them.
        var placed = new List<(LayoutPiece Piece, LayoutRect Where)>();
        foreach (var child in piece.Children)
            if (child.Bounds is { Height: > 0 } where) placed.Add((child, where));

        placed.Sort((a, b) => a.Where.Y.CompareTo(b.Where.Y));

        var rows = new List<List<(LayoutPiece Piece, LayoutRect Where)>>();
        var open = new List<(int Row, double Bottom)>();

        foreach (var (child, where) in placed)
        {
            open.RemoveAll(row => row.Bottom - Hair <= where.Top);

            // The first row begun that it overlaps, as its own height says.
            var joined = open.FindIndex(row => where.Top < row.Bottom - Hair);
            if (joined < 0)
            {
                rows.Add([(child, where)]);
                open.Add((rows.Count - 1, where.Bottom));
                continue;
            }

            var (index, bottom) = open[joined];
            rows[index].Add((child, where));
            open[joined] = (index, Math.Max(bottom, where.Bottom));
        }

        var laid = new List<List<LayoutPiece>>(rows.Count);
        foreach (var row in rows)
        {
            row.Sort((a, b) => a.Where.X.CompareTo(b.Where.X));
            laid.Add(row.ConvertAll(placedChild => placedChild.Piece));
        }

        return laid;
    }

    // ── LayoutShape helpers ────────────────────────────────────────────────────

    /// <summary>
    /// Whether something sits amongst a set of pieces — inside their <see cref="Hull"/> — rather than beside them. Its centre decides, not its
    /// edges: a fraction's bar overhangs the numerator and denominator it separates, and is still between
    /// them.
    /// </summary>
    private static bool Among(LayoutRect bounds, LayoutRect hull)
    {
        if (hull.IsEmpty) return false;

        var centre = new LayoutPoint(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        return Contains(hull, centre);
    }

    /// <summary>What a set of pieces covers together on the page: the least rectangle round all of them.</summary>
    private static LayoutRect Hull(IEnumerable<LayoutPiece> pieces)
    {
        var hull = LayoutRect.Empty;
        foreach (var piece in pieces) hull = LayoutRect.Union(hull, piece.Bounds);

        return hull;
    }

    private static bool Contains(LayoutRect bounds, LayoutPoint point) =>
        point.X >= bounds.X - Hair && point.X <= bounds.Right + Hair
        && point.Y >= bounds.Y - Hair && point.Y <= bounds.Bottom + Hair;

    /// <summary>Whether a point is inside a rectangle grown by <paramref name="by"/> all round.</summary>
    private static bool Holds(LayoutRect bounds, LayoutPoint point, double by) =>
        point.X >= bounds.X - by && point.X <= bounds.Right + by
        && point.Y >= bounds.Y - by && point.Y <= bounds.Bottom + by;

    /// <summary>
    /// Whether a press lands in what a piece stands in, once its box has said it might: the shape it occupies, for a piece
    /// that occupies one, and otherwise the box that already said yes — and in what every clip round it leaves of it.
    /// </summary>
    private static bool Inside(LayoutPiece piece, LayoutPoint point) =>
        (piece.Region is not { } region || region.Contains(Local(piece, point))) && Uncut(piece, point);

    /// <summary>
    /// Whether a point is inside the clip of a piece and of everything holding it — whether anything of the piece is painted
    /// there at all. See <see cref="LayoutPaint.Clip"/>.
    /// </summary>
    private static bool Uncut(LayoutPiece piece, LayoutPoint point)
    {
        for (var at = piece; at.Exists; at = at.Parent)
            if (at.Painting?.Clip is { } clip && !clip.Contains(Local(at, point))) return false;

        return true;
    }

    /// <summary>
    /// How far a point is from what the clips round a piece leave of it, squared like the distance to a box: nought where no
    /// clip cuts it or the point is inside every one, the furthest clip's distance where it is not, and null where a clip cuts
    /// the piece away entirely — what is not painted is not there to be nearest to.
    ///
    /// <para>
    /// The furthest clip, rather than the shape the clips and the piece leave between them: that is a boolean of shapes worked
    /// out for every piece a press passes, where this is a measurement of each. It is never more than the true distance, and is
    /// the true one wherever the piece reaches the clip's edge nearest the press — which is what a piece cut by a clip does.
    /// </para>
    /// </summary>
    private static double? ToUncut(LayoutPiece piece, LayoutRect where, LayoutPoint point)
    {
        var furthest = 0d;

        for (var at = piece; at.Exists; at = at.Parent)
        {
            if (at.Painting?.Clip is not { } clip) continue;
            if (!where.IntersectsWith(Page(at, clip.Bounds))) return null;

            if (!clip.Contains(Local(at, point))) furthest = Math.Max(furthest, DistanceTo(at, clip, point));
        }

        return furthest;
    }

    /// <summary>Whether a rectangle reaches what a piece stands in — see <see cref="Inside"/>.</summary>
    private static bool Touches(LayoutPiece piece, LayoutRect area) =>
        OnPage(piece) is not { } region || region.Touches(area);

    /// <summary>
    /// The shape <paramref name="piece"/> stands in, where it stands on the page — moved along by <paramref name="by"/>, for a page drawn from
    /// somewhere other than its top, with the move worked into where the shape is placed rather than laid over it after.
    /// </summary>
    public static LayoutShape? OnPage(this LayoutPiece piece, LayoutVector by = default) =>
        piece.Region is { } region ? (piece.Frame with { Anchor = piece.Frame.Anchor + by }).Out(region, piece.Tree!.Medium) : null;

    /// <summary>
    /// Whether <paramref name="at"/> is in <paramref name="piece"/> rather than merely nearest it.
    ///
    /// <para>
    /// A press between shapes means the nearer one however far off it is, which is what makes a diagram's nodes easy to
    /// hit and what <c>PieceAt</c> answers with — in an empty corner of a drawing it still names the node across the
    /// page. But that press landed on nothing anybody drew, and whatever shows the content may have its own use for it:
    /// a viewport pans from there.
    /// </para>
    /// </summary>
    public static bool Squarely(this LayoutPiece piece, LayoutPoint at) =>
        piece.Exists && piece.Bounds.Contains(at) && Inside(piece, at);

    /// <summary>
    /// How far a point is from the shape a piece stands in, squared like the distance to a box: nought inside it, and
    /// otherwise the way to the nearest edge of its outline.
    /// </summary>
    private static double DistanceTo(LayoutPiece piece, LayoutPoint point) => DistanceTo(piece, piece.Region!, point);

    /// <summary>
    /// How far a point of the page is from a shape said in a piece's own frame, squared like the distance to a box. Measured on
    /// the page, so a shape inside something drawn smaller is as far off as it looks rather than as it was laid out; a shape
    /// only moved there is asked in its own frame, which costs nothing to put it in.
    /// </summary>
    private static double DistanceTo(LayoutPiece piece, LayoutShape shape, LayoutPoint point)
    {
        var frame = piece.Frame;
        var medium = piece.Tree!.Medium;
        return frame.Shaped is null ? DistanceTo(medium, shape, point - frame.Anchor) : DistanceTo(medium, frame.Out(shape, medium), point);
    }

    /// <summary>
    /// How far a point is from a shape, both in the shape's own frame, squared like the distance to a box: nought inside it,
    /// and otherwise the way to the nearest edge of its outline.
    /// </summary>
    private static double DistanceTo(ILayoutMedium medium, LayoutShape shape, LayoutPoint local)
    {
        if (shape.Contains(local)) return 0;

        var nearest = double.MaxValue;
        foreach (var figure in medium.Flattened(shape, Flattening))
        {
            var corners = figure.Points;
            if (corners.Length == 0) continue;

            for (var at = 1; at < corners.Length; at++) nearest = Math.Min(nearest, ToSegment(corners[at - 1], corners[at], local));
            if (figure.Closed) nearest = Math.Min(nearest, ToSegment(corners[^1], corners[0], local));
        }

        return nearest;
    }

    /// <summary>How near the straight lines an outline is measured along keep to its curves.</summary>
    private const double Flattening = 0.25;

    /// <summary>How far <paramref name="point"/> is from the segment between two points, squared.</summary>
    private static double ToSegment(LayoutPoint from, LayoutPoint to, LayoutPoint point)
    {
        var along = to - from;
        var length = along.LengthSquared;
        var t = length == 0 ? 0 : Math.Clamp((point - from) * along / length, 0, 1);
        return (point - (from + (t * along))).LengthSquared;
    }

    private static double DistanceTo(LayoutRect rect, LayoutPoint point)
    {
        var dx = Math.Max(Math.Max(rect.X - point.X, point.X - rect.Right), 0);
        var dy = Math.Max(Math.Max(rect.Y - point.Y, point.Y - rect.Bottom), 0);
        return dx * dx + dy * dy;
    }

    // ── What a source range covers ──────────────────────────────────────────

    /// <summary>
    /// What washing a stretch of source covers: what each whole thing inside it drew (its ink plus the room it
    /// stands in, e.g. a note plus the staff line under it — ink alone would leave the staff showing over a low
    /// note), one rectangle per thing; <see cref="Wash"/> joins them across the gaps. Only the ink of what was
    /// chosen: a leaf washes only when what it belongs to is inside the stretch, so words hanging off a bar
    /// don't wash just because the bar's notes are chosen. Only what reaches <paramref name="near"/>, where that is said —
    /// what is painted of a long selection is what is near the screen. Asks whether a piece <em>stands</em> for a place
    /// rather than whether it covers characters, since a hole covers none by definition — otherwise a selection
    /// across a half-written fraction would wash everything except the part still missing.
    /// </summary>
    public static IReadOnlyList<LayoutRect> RangeRects(this LayoutPiece root, int start, int length, LayoutRect? near = null)
    {
        if (length <= 0 || !root.Exists) return [];
        var covered = Covered(root, start, length, near);

        var whole = covered.Where(piece => !piece.Ancestors().Any(covered.Contains))
                           .Select(piece => InkFor(piece, covered))
                           .Where(ink => !ink.IsEmpty);

        // A run of text is one piece, so a stretch that takes only part of one is measured inside it.
        var part = SittingIn(root, start, start + length, near)
            .Where(piece => piece is { Words.Maps: true } && piece.Part is { Length: > 0 } written
                            && written.Start < start + length && written.End() > start
                            && (written.Start < start || written.End() > start + length))
            .Select(piece => Page(piece, piece.Words!.CoversWritten(start - piece.Part!.Start, start + length - piece.Part!.Start)))
            .Where(rect => !rect.IsEmpty);

        return [.. whole.Concat(part)];
    }

    /// <summary>
    /// The shapes the pieces standing for <paramref name="length"/> characters from <paramref name="start"/> stand in, where they do not stand
    /// in boxes — moved along by <paramref name="by"/>, as <see cref="OnPage"/> moves each.
    /// </summary>
    public static IReadOnlyList<LayoutShape> RangeRegions(this LayoutPiece root, int start, int length, LayoutRect? near = null, LayoutVector by = default)
    {
        if (length <= 0 || !root.Exists) return [];

        var covered = Covered(root, start, length, near);

        // A leaf belongs to what it is drawn inside, so every leaf whose owner is covered is inside something covered.
        return [.. LeavesUnder(covered)
                       .Where(leaf => leaf.Region is not null && covered.Contains(leaf.Selectable()))
                       .Select(leaf => OnPage(leaf, by)!)];
    }

    /// <summary>
    /// What a stretch of source takes: every piece standing wholly inside it, and every piece drawn as something other than
    /// what was written whose edge it runs across. Such a piece — an escape, an entity, a numbered marker — cannot be measured
    /// inside, since nothing it draws stands for one character of its source rather than another; so a stretch that begins
    /// part way into one and runs on past it, or the other way round, takes the whole of what it draws. A stretch lying
    /// wholly inside one says nothing about which of what it draws is meant, and takes none of it. Where
    /// <paramref name="near"/> says, only what reaches into that part of the page.
    /// </summary>
    private static HashSet<LayoutPiece> Covered(LayoutPiece root, int start, int length, LayoutRect? near = null)
    {
        var end = start + length;

        return SittingIn(root, start, end, near)
            .Where(piece => piece.Stands() && piece.Sits() is var sits
                            && (sits.Start >= start && sits.End <= end
                                || piece is { Words.Maps: false } && sits.Start < end && sits.End > start
                                   && (sits.Start < start && sits.End < end || sits.Start > start && sits.End > end)))
            .ToHashSet();
    }

    /// <summary>
    /// What <paramref name="piece"/> drew for the things in <paramref name="chosen"/>, and the room it stands in —
    /// its own box when it drew nothing at all. See <see cref="RangeRects"/>.
    /// </summary>
    private static LayoutRect InkFor(LayoutPiece piece, HashSet<LayoutPiece> chosen)
    {
        var ink = LayoutRect.Empty;
        var drew = false;

        foreach (var leaf in piece.Leaves())
        {
            var where = leaf.Bounds;
            if (where.IsEmpty || where.Width <= 0 || where.Height <= 0) continue;

            drew = true;

            // A shape is washed as itself — see RangeRegions — so its box stays out of the rectangle.
            if (leaf.Region is not null) continue;
            if (chosen.Contains(leaf.Selectable())) ink = LayoutRect.Union(ink, where);
        }

        if (!drew) return piece.Bounds;
        if (ink.IsEmpty) return ink;

        ink = LayoutRect.Union(ink, piece.Bounds);
        return ink;
    }

    /// <summary>
    /// What a piece drew, as one rectangle: its leaves together, whatever room it reserves. A note's stem and a
    /// fraction's bar are in it; the height of the staff the note stands on is not.
    /// </summary>
    public static LayoutRect Ink(this LayoutPiece piece)
    {
        var ink = LayoutRect.Empty;
        foreach (var leaf in piece.Leaves())
        {
            var where = leaf.Bounds;
            if (!where.IsEmpty && where.Width > 0 && where.Height > 0) ink = LayoutRect.Union(ink, where);
        }

        return ink.IsEmpty ? piece.Bounds : ink;
    }

    /// <summary>
    /// Rectangles in one row that touch once each has grown by <paramref name="reach"/>, joined into one and
    /// returned grown — so letters set against each other become a single run and two notes with air between them
    /// stay two washes, rather than joining by shared vertical band (which washed a whole staff top to bottom). One
    /// above another they stay two, however far they reach across: the end of a line and the start of the next,
    /// joined into what holds both, washed both lines whole.
    /// </summary>
    public static List<LayoutRect> Clusters(IEnumerable<LayoutRect> rects, double reach)
    {
        var grown = new List<LayoutRect>();
        foreach (var rect in rects)
        {
            if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0) continue;

            var wider = rect;
            wider = LayoutRect.Inflate(wider, reach, reach);
            grown.Add(wider);
        }

        var merged = true;
        while (merged)
        {
            merged = false;
            for (var i = 0; i < grown.Count && !merged; i++)
                for (var j = i + 1; j < grown.Count && !merged; j++)
                {
                    if (!grown[i].IntersectsWith(grown[j]) || !OneRow(grown[i], grown[j], reach)) continue;

                    var joined = grown[i];
                    joined = LayoutRect.Union(joined, grown[j]);
                    grown[i] = joined;
                    grown.RemoveAt(j);
                    merged = true;
                }
        }

        return grown;
    }

    /// <summary>
    /// Whether two rectangles grown by <paramref name="reach"/> share a row: as they were before growing, they overlap from top to
    /// bottom by at least half the shorter one's height — what <see cref="Joins"/> asks of two things facing each other along a row.
    /// </summary>
    private static bool OneRow(LayoutRect one, LayoutRect other, double reach)
    {
        var overlap = Math.Min(one.Bottom, other.Bottom) - Math.Max(one.Top, other.Top) - (2 * reach);
        return overlap > 0 && overlap >= (Math.Min(one.Height, other.Height) - (2 * reach)) / 2;
    }

    /// <summary>
    /// The wash over a selection, as one shape: what each stretch drew, gathered where it touches and joined
    /// across the gaps between (along each row, and down between rows), so a selection reads as one continuous
    /// shape rather than a scatter of boxes while still following what it holds rather than boxing the lot. A
    /// gap is spanned only when nothing a reader could pick lies in it unchosen — otherwise, e.g., words sung
    /// under a line of music would be claimed by washing across to a neighbouring row nobody selected. Joins
    /// are made between things that face each other with nothing else of the wash between and are square, so a
    /// taller side stands up out of the band the way a capital does from a line of text. Where <paramref name="near"/> is said,
    /// only what reaches it is washed — a selection down a long document is painted a screen of it at a time.
    /// The shape is made moved along by <paramref name="by"/>, for a page drawn from somewhere other than its top: where it stands far down a
    /// long document is worked out here, in full, rather than left to whatever draws it.
    /// </summary>
    public static LayoutShape? Wash(this LayoutPiece root, IReadOnlyList<EditRange> selection, double pad, LayoutRect? near = null, LayoutVector by = default)
    {
        if (root.Tree is not { } tree) return null;

        var patches = Clusters(selection.SelectMany(range => root.RangeRects(range.Start, range.Length, near)), pad);

        // Along each row: every patch joins each one on its right that it faces, and what that links up is a row.
        var row = Enumerable.Range(0, patches.Count).ToArray();
        var pieces = new List<LayoutRect>(patches);
        var owner = new List<int>(Enumerable.Range(0, patches.Count));

        foreach (var (a, b, join) in Joins(patches, down: false))
        {
            if (!Clear(root, selection, Narrowed(join, pad, down: false))) continue;

            pieces.Add(join);
            owner.Add(a);
            row[Row(row, a)] = Row(row, b);
        }

        // Down the page, between everything the rows now hold — their joins as well, so the space between two rows
        // is filled wherever both have wash rather than only under each thing in them. Two different rows are
        // joined wholly or not at all: a word left unchosen between them stops every span, or a strip would be
        // washed down through the gap between two of the words.
        var spans = Joins(pieces, down: true)
            .Select(span => (Rows: (Upper: Row(row, owner[span.A]), Lower: Row(row, owner[span.B])), span.Join,
                             Clear: Clear(root, selection, Narrowed(span.Join, pad, down: true))))
            .ToList();
        var blocked = spans.Where(span => !span.Clear).Select(span => span.Rows).ToHashSet();

        var joined = spans
            .Where(span => span.Clear && (span.Rows.Upper == span.Rows.Lower || !blocked.Contains(span.Rows)))
            .Select(span => span.Join);

        var medium = tree.Medium;
        var pen = medium.Outline(evenOdd: false);
        foreach (var rect in pieces.Concat(joined).Select(rect => LayoutRect.Offset(rect, by)))
        {
        pen.Begin(rect.TopLeft, filled: true, closed: true);
            pen.PolyLineTo([rect.TopRight, rect.BottomRight, rect.BottomLeft], stroked: false);
        }

        var shape = pen.Close();

        // What stands in a shape of its own is washed as that shape, grown by the pad the way a rectangle is.
        var regions = selection.SelectMany(range => root.RangeRegions(range.Start, range.Length, near, by)).ToList();
        if (regions.Count == 0) return shape;

        var washed = shape;
        foreach (var region in regions)
        {
            var grown = medium.Resolved(medium.Combine(region, medium.Widen(region, 2 * pad), ShapeCombine.Union));
            washed = medium.Resolved(medium.Combine(washed, grown, ShapeCombine.Union));
        }

        return washed;
    }

    /// <summary>
    /// Every join between two of <paramref name="rects"/> that face each other with nothing else of the wash
    /// between: side by side and sharing at least half the height of the shorter — so a chord name that only
    /// grazes the top of a stem is not on the note's row — or one above the other and sharing any width.
    /// </summary>
    private static IEnumerable<(int A, int B, LayoutRect Join)> Joins(List<LayoutRect> rects, bool down)
    {
        for (var a = 0; a < rects.Count; a++)
            for (var b = 0; b < rects.Count; b++)
            {
                var (one, other) = (rects[a], rects[b]);
                var gap = down ? other.Top - one.Bottom : other.Left - one.Right;
                if (gap <= 0) continue;

                var from = down ? Math.Max(one.Left, other.Left) : Math.Max(one.Top, other.Top);
                var to = down ? Math.Min(one.Right, other.Right) : Math.Min(one.Bottom, other.Bottom);
                if (to <= from) continue;
                if (!down && to - from < Math.Min(one.Height, other.Height) / 2) continue;

                var join = down ? new LayoutRect(from, one.Bottom, to - from, gap) : new LayoutRect(one.Right, from, gap, to - from);
                if (rects.Any(rect => Overlaps(rect, join))) continue;

                yield return (a, b, join);
            }
    }

    /// <summary>Whether two rectangles share some area — touching along an edge is not overlapping.</summary>
    private static bool Overlaps(LayoutRect one, LayoutRect other) =>
        one.Left < other.Right && one.Right > other.Left && one.Top < other.Bottom && one.Bottom > other.Top;

    /// <summary>
    /// A join without the pad along its two long sides: what lies between the things it joins rather than beside
    /// them. Verses of words are set as tightly as their letters allow, so the pad reaches into the verse below,
    /// and a join that kept it read a word of that verse as lying between two words of this one.
    /// </summary>
    private static LayoutRect Narrowed(LayoutRect join, double pad, bool down) =>
        down
            ? new LayoutRect(join.X + pad, join.Y, Math.Max(0, join.Width - (2 * pad)), join.Height)
            : new LayoutRect(join.X, join.Y + pad, join.Width, Math.Max(0, join.Height - (2 * pad)));

    /// <summary>Which row a patch has been joined into: the one its joins lead back to.</summary>
    private static int Row(int[] row, int at)
    {
        while (row[at] != at) at = row[at] = row[row[at]];
        return at;
    }

    /// <summary>Whether nothing a reader could pick lies in <paramref name="gap"/> without being chosen.</summary>
    private static bool Clear(LayoutPiece root, IReadOnlyList<EditRange> selection, LayoutRect gap)
    {
        if (gap.Width <= 0 || gap.Height <= 0) return true;

        foreach (var (piece, where) in PlacedNear(root, reach => Overlaps(reach, gap)))
        {
            if (!piece.IsLeaf || where.Width <= 0 || where.Height <= 0) continue;
            if (where.Right <= gap.Left || where.Left >= gap.Right || where.Bottom <= gap.Top || where.Top >= gap.Bottom) continue;

            var named = piece.Selectable();
            if (!named.Exists) continue;

            // Chosen, or holding something that is: a bar partly taken, whose slur arcs across the gap between two of
            // its notes, is around the selection rather than lying between its parts.
            var at = named.Sits();
            if (!selection.Any(range => at.Start < range.End && at.End > range.Start)) return false;
        }

        return true;
    }

    /// <summary>
    /// The whole things a raw range covers, as a source range: dragging across <c>x^2</c> selects the script
    /// rather than stopping mid-command at <c>x^{2</c>. Falls out of promotion — the answer is made of whole
    /// pieces, so it can never be a half-open brace, and the same call snaps a drag over half a beam group to
    /// the group without knowing what a brace or a beam is.
    /// </summary>
    public static (int Start, int Length) Snap(this LayoutPiece root, int start, int length) => root.Snap(start, length, static _ => false);

    /// <summary>
    /// <see cref="Snap(LayoutPiece, int, int)"/>, keeping each end that is in words <paramref name="byLetter"/> says are chosen by the
    /// letter at the letter it is at: a drag from the middle of one word to the middle of another starts and ends where it was
    /// pointed, however much lies between. Only an end anywhere else is grown out to the whole things there.
    /// </summary>
    public static (int Start, int Length) Snap(this LayoutPiece root, int start, int length, Func<LayoutPiece, bool> byLetter)
    {
        var whole = root.Sits();
        var from = Math.Clamp(Math.Min(start, start + length), whole.Start, whole.End);
        var to = Math.Clamp(Math.Max(start, start + length), whole.Start, whole.End);
        if (from == to) return (from, 0);

        // A stretch inside one run of text is characters, and characters are what a run is made of: promoting it to
        // whole pieces would make every drag through a label pick out the whole label.
        if (root.WordsAt(from) is { Part: { } written } && from >= written.Start && to <= written.End())
            return (from, to - from);

        var (fromKept, toKept) = (AmongLetters(root, from, byLetter), AmongLetters(root, to, byLetter));
        if (fromKept && toKept) return (from, to - from);

        // Whatever lies wholly inside the range was dragged over — every piece, not only the ink, so a drag
        // from before a root's sign to past its contents takes the root itself and not merely what is under
        // the bar. Anything only half inside is left to promotion, which is what stops a range that clipped a
        // brace of `^{n}` from coming back as `{n`.
        var touched = SittingIn(root, from, to)
            .Where(piece => piece.Sits() is { Length: > 0 } at && at.Start >= from && at.End <= to)
            .ToList();

        if (touched.Count == 0)
        {
            // Letters at one end are something visible already.
            if (fromKept || toKept) return (from, to - from);

            // The range covers only characters nothing was drawn for — a lone brace, say, or half of a
            // command's name. Snap to whatever is nearest, so a selection is always of something visible.
            var nearest = NearestWritten(root, from, to);
            if (!nearest.Exists) return (from, to - from);
            touched.Add(nearest);
        }

        var promoted = Promote(touched);
        if (promoted.Count == 0) return (from, to - from);

        var first = fromKept ? from : promoted.Min(piece => piece.Sits().Start);
        var last = toKept ? to : promoted.Max(piece => piece.Sits().End);
        return (first, last - first);
    }

    /// <summary>Whether <paramref name="offset"/> is a place among the letters of words <paramref name="byLetter"/> says are chosen by the letter.</summary>
    private static bool AmongLetters(LayoutPiece root, int offset, Func<LayoutPiece, bool> byLetter) =>
        SittingIn(root, offset, offset).Any(piece => piece is { Words.Maps: true } && piece.Part is { Length: > 0 } part
                                                   && offset >= part.Start && offset <= part.End() && byLetter(piece));

    /// <summary>
    /// The leaf sitting nearest a stretch of source: the least of how far its start is from <paramref name="from"/> and its end
    /// from <paramref name="to"/>, the first drawn among equals. Asked nearest first, as <see cref="Nearest(LayoutPiece, LayoutPoint, bool)"/>
    /// is: what holds the leaves is opened in order of how near anything it sits in could be, so a block far off in the source is
    /// never opened once something nearer has been found.
    /// </summary>
    private static LayoutPiece NearestWritten(LayoutPiece root, int from, int to)
    {
        if (root.Tree is null) return default;

        var best = default(LayoutPiece);
        var bestDistance = int.MaxValue;

        var open = new PriorityQueue<Opening, int>();
        var first = Opening.Of(root);
        open.Enqueue(first, Apart(first.Span(root.At)));

        while (open.TryDequeue(out var opening, out var nearest))
        {
            if (nearest > bestDistance) break;

            if (!opening.IsLeaf)
            {
                foreach (var (inside, _, span) in opening.Opened()) open.Enqueue(inside, Apart(span));
                continue;
            }

            var piece = opening.Piece;

            var sits = piece.Sits();
            var distance = Math.Min(Math.Abs(sits.Start - from), Math.Abs(sits.End - to));
            if (distance > bestDistance || (distance == bestDistance && best.Exists && Drawn(piece, best) > 0)) continue;

            (best, bestDistance) = (piece, distance);
        }

        return best;

        // The least a leaf sitting anywhere in a stretch can be from the two ends.
        int Apart((int First, int Last) span) => Math.Min(Outside(from, span), Outside(to, span));

        static int Outside(int offset, (int First, int Last) span) =>
            offset < span.First ? span.First - offset : offset > span.Last ? offset - span.Last : 0;
    }

    /// <summary>
    /// What a nearest-first search holds open: a piece — or a run of siblings, as its index numbers one — of a tree, seen through the mount
    /// it is seen through, and what its index says it reaches and sits in, as the tree the search started in sees them. A mount opens into
    /// what the top of the tree it puts down holds (<see cref="LayoutMount"/>), so one queue searches every tree put down in another.
    /// </summary>
    private readonly record struct Opening(LayoutTree Tree, int Item, LayoutMounted? Within)
    {
        public static Opening Of(LayoutPiece piece) => new(piece.Tree!, piece.At, piece.Within);

        /// <summary>The piece itself, where it is one rather than a run.</summary>
        public LayoutPiece Piece => new(this.Tree, this.Item, this.Within);

        /// <summary>Whether it is a piece with nothing inside it — what a search measures rather than opens.</summary>
        public bool IsLeaf => this.Item >= 0 && this.Tree.Piece(this.Item).Extent == 1 && this.Tree.MountOf(this.Item) is null;

        /// <summary>Where the piece sits on the page.</summary>
        public LayoutRect Where => this.Placed(this.Tree.Indexed.Where(this.Item));

        /// <summary>What the piece at <paramref name="at"/> of this tree reaches on the page.</summary>
        public LayoutRect Reach(int at) => this.Placed(this.Tree.Indexed.Reach(at));

        /// <summary>The stretch of source the piece at <paramref name="at"/> of this tree sits in.</summary>
        public (int First, int Last) Span(int at) => this.Shifted(this.Tree.Indexed.Span(at));

        /// <summary>What it opens into, each with what it reaches and sits in.</summary>
        public IEnumerable<(Opening Inside, LayoutRect Reach, (int First, int Last) Span)> Opened()
        {
            var (tree, item, within) = (this.Tree, this.Item, this.Within);

            if (item >= 0 && tree.MountOf(item) is { } mount)
            {
                var into = new Opening(mount.Tree, 0, new LayoutMounted(tree, item, within));
                foreach (var (inside, reach, span) in mount.Tree.Indexed.Opened(0))
                    yield return (into with { Item = inside }, into.Placed(reach), into.Shifted(span));

                yield break;
            }

            foreach (var (inside, reach, span) in tree.Indexed.Opened(item))
                yield return (this with { Item = inside }, this.Placed(reach), this.Shifted(span));
        }

        private LayoutRect Placed(LayoutRect where) => this.Within is { } within && !where.IsEmpty ? within.Frame.Out(where) : where;

        private (int First, int Last) Shifted((int First, int Last) span) =>
            this.Within is { } within ? (span.First + within.Shift, span.Last + within.Shift) : span;
    }

    // ── Asking only what can answer ─────────────────────────────────────────

    /// <summary>
    /// <paramref name="root"/> and everything inside it, each with where it sits, in the order <see cref="LayoutPiece.Placed"/> walks
    /// them — passing over every piece whose subtree reaches nowhere <paramref name="reaches"/> takes in, and all it holds. See
    /// <see cref="LayoutIndex"/>: a question about a point is asked of the blocks round it, not of every glyph on the page.
    /// </summary>
    internal static IEnumerable<(LayoutPiece Piece, LayoutRect Where)> PlacedNear(LayoutPiece root, Func<LayoutRect, bool> reaches) =>
        root.Tree is not { } tree ? [] : Descended(tree, root.At, root.Within, (reach, _) => reaches(reach), top: false);

    /// <summary>
    /// <paramref name="root"/> and everything inside it, parents first, passing over every piece whose subtree sits in no source
    /// touching <c>[start, end]</c> — either end included, so a place with no characters at either end is still asked — and,
    /// where <paramref name="near"/> is said, every piece whose subtree reaches nowhere into it.
    /// </summary>
    internal static IEnumerable<LayoutPiece> SittingIn(LayoutPiece root, int start, int end, LayoutRect? near = null) =>
        root.Tree is not { } tree
            ? []
            : Descended(tree, root.At, root.Within, (reach, span) => span.First <= end && span.Last >= start && (near is not { } area || reach.IntersectsWith(area)),
                        top: false).Select(found => found.Piece);

    /// <summary>
    /// <paramref name="root"/> and everything inside it, parents first, passing over every piece whose subtree sits in source
    /// <paramref name="touches"/> turns down — asked of the stretch from its first character to its last.
    /// </summary>
    internal static IEnumerable<LayoutPiece> Sitting(LayoutPiece root, Func<(int First, int Last), bool> touches) =>
        root.Tree is not { } tree ? [] : Descended(tree, root.At, root.Within, (_, span) => touches(span), top: false).Select(found => found.Piece);

    /// <summary>
    /// Every piece of the subtree at <paramref name="from"/> in <paramref name="tree"/>, seen through <paramref name="within"/>, that
    /// <paramref name="enters"/> takes — asked of what each subtree reaches on the page and the stretch of the source it sits in, as the
    /// tree the question started at sees them — each with where it sits, parents first; and into every tree put down among them, which
    /// is asked its own index in its own frame and source. The mount and the top of what it holds are no pieces of their own: where
    /// <paramref name="top"/> says so, the piece at <paramref name="from"/> is such a top, and only what it holds is asked.
    /// </summary>
    private static IEnumerable<(LayoutPiece Piece, LayoutRect Where)> Descended(LayoutTree tree, int from, LayoutMounted? within,
                                                                               Func<LayoutRect, (int First, int Last), bool> enters, bool top)
    {
        var (frame, shift) = within is null ? (null, 0) : ((LayoutFrame?)within.Frame, within.Shift);
        var index = tree.Indexed;

        foreach (var at in index.Descend(from, Through(enters, frame, shift)))
        {
            if (top && at == from) continue;

            if (tree.MountOf(at) is { } mount)
            {
                foreach (var found in Descended(mount.Tree, 0, new LayoutMounted(tree, at, within), enters, top: true)) yield return found;
                continue;
            }

            var where = index.Where(at);
            yield return (new LayoutPiece(tree, at, within), frame is { } placed ? placed.Out(where) : where);
        }
    }

    /// <summary>
    /// <paramref name="enters"/>, which asks of the page and the source as the tree a question started at sees them, asked of what an index
    /// of a tree seen through <paramref name="frame"/> and <paramref name="shift"/> says — in that tree's own frame and source.
    /// </summary>
    private static Func<LayoutRect, (int First, int Last), bool> Through(Func<LayoutRect, (int First, int Last), bool> enters, LayoutFrame? frame, int shift) =>
        frame is null && shift == 0 ? enters : (reach, span) => enters(frame is { } placed ? placed.Out(reach) : reach, (span.First + shift, span.Last + shift));

    /// <summary>
    /// The pieces <paramref name="holder"/> holds, in order, whose subtree <paramref name="enters"/> takes — asked of what it
    /// reaches on the page and the stretch of source it sits in. What <see cref="LayoutPiece.Children"/> gives, without asking every one
    /// of the thousands of blocks a long document holds side by side — and, for a tree put down among them, what its top holds.
    /// </summary>
    internal static IEnumerable<LayoutPiece> ChildrenWhere(LayoutPiece holder, Func<LayoutRect, (int First, int Last), bool> enters) =>
        holder.Tree is not { } tree ? [] : Held(tree, holder.At, holder.Within, enters);

    /// <summary>What the piece at <paramref name="holder"/> in <paramref name="tree"/>, seen through <paramref name="within"/>, holds that <paramref name="enters"/> takes.</summary>
    private static IEnumerable<LayoutPiece> Held(LayoutTree tree, int holder, LayoutMounted? within, Func<LayoutRect, (int First, int Last), bool> enters)
    {
        var (frame, shift) = within is null ? (null, 0) : ((LayoutFrame?)within.Frame, within.Shift);

        foreach (var at in tree.Indexed.Children(holder, Through(enters, frame, shift)))
        {
            if (tree.MountOf(at) is { } mount)
            {
                foreach (var inner in Held(mount.Tree, 0, new LayoutMounted(tree, at, within), enters)) yield return inner;
                continue;
            }

            yield return new LayoutPiece(tree, at, within);
        }
    }

    /// <summary>
    /// The leaves inside any of <paramref name="holders"/>, each once, in the order drawn: what <see cref="LayoutPiece.Leaves"/> of the
    /// whole tree would give that lies inside any of them, without walking the rest of it. A holder inside another is walked as part of it.
    /// </summary>
    internal static IEnumerable<LayoutPiece> LeavesUnder(IEnumerable<LayoutPiece> holders)
    {
        var sorted = holders.Where(holder => holder.Exists).ToList();
        sorted.Sort(Drawn);

        // In the order drawn, a holder inside another comes after it and before anything after it: only the last one walked can hold it.
        var walked = default(LayoutPiece);

        foreach (var holder in sorted)
        {
            if (walked.Exists && Inside(holder, walked)) continue;

            walked = holder;
            foreach (var leaf in holder.Leaves()) yield return leaf;
        }

        // Whether a piece is held by another, or is it — through every mount on the way out.
        static bool Inside(LayoutPiece piece, LayoutPiece holder)
        {
            for (var up = piece; up.Exists; up = up.Parent)
                if (up == holder) return true;

            return false;
        }
    }
    /// <summary>Which of two pieces is drawn first — through every tree put down on the way to either.</summary>
    internal static int Drawn(LayoutPiece first, LayoutPiece second)
    {
        var (one, other) = (Way(first), Way(second));

        for (var step = 0; step < Math.Min(one.Count, other.Count); step++)
            if (one[step] != other[step]) return one[step].CompareTo(other[step]);

        return one.Count.CompareTo(other.Count);

        // Where the piece stands in each tree on the way down to it, outermost first.
        static List<int> Way(LayoutPiece piece)
        {
            var way = new List<int> { piece.At };
            for (var mounted = piece.Within; mounted is not null; mounted = mounted.In) way.Add(mounted.At);

            way.Reverse();
            return way;
        }
    }
}
