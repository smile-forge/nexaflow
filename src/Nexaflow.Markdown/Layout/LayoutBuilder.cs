using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Layout;

/// <summary>
/// How a <see cref="LayoutTree"/> is made: open a piece, draw into it, put pieces inside it, close it. The anchor is fixed on
/// open and the reach worked out on close, so a subtree means the same wherever it is put down.
///
/// <para>
/// <strong>Laid in workings it lends back.</strong> What a builder lays into until it is sealed — its pieces, parts, marks and the rest — is
/// lent by the thread it is made on, and handed back once the tree is sealed from it, for the next builder made there: so laying a tree
/// allocates the tree, not what it was laid in. A builder sealed lays nothing more until it is cleared.
/// </para>
/// </summary>
public sealed class LayoutBuilder
{
    private Workings? _workings;
    private readonly ILayoutMedium _medium;

    /// <param name="medium">What the tree is laid out for — what its shapes are resolved by.</param>
    /// <param name="pieces">How many pieces this will hold, where that is known.</param>
    public LayoutBuilder(ILayoutMedium medium, int pieces = 0)
    {
        _medium = medium;
        _workings = Workings.Lent(pieces);
    }

    /// <summary>What it lays into — refused once the tree is sealed from it.</summary>
    private Workings Laying => _workings ?? throw new InvalidOperationException("a sealed builder lays nothing more until it is cleared");

    /// <summary>What the layout is made in — what anything placing a piece of its own asks for a turn or an outline.</summary>
    public ILayoutMedium Medium => _medium;

    private sealed class Frame
    {
        public int At;
        public LayoutVector Offset;
        public LayoutRect Box;
        public LayoutStops Stops;
        public (double Top, double Height)? Room;
        public bool Gathers;
        public LayoutPaint? Paints;
        public readonly List<LayoutMark> Marks = [];

        public void Covers(LayoutRect what)
        {
            if (what.IsEmpty) return;
            Box = Box.IsEmpty ? what : LayoutRect.Union(Box, what);
        }

        public void Gathered(LayoutRect what)
        {
            if (Gathers) Covers(what);
        }
    }

    /// <summary>
    /// What a builder lays into until it seals its tree, lent by the thread it is made on and handed back once the tree is sealed: kept, a few at
    /// a time, as long as none has grown past what a page of a document holds, so a thread laying keystroke after keystroke lays into the same few.
    /// </summary>
    private sealed class Workings
    {
        /// <summary>The most pieces workings handed back may have grown to hold and still be kept: past it, they are let go.</summary>
        private const int MostKept = 4096;

        /// <summary>How many workings a thread keeps: as many as builders are laid one inside another.</summary>
        private const int Kept = 4;

        /// <summary>The room workings start with when a builder is not told how many pieces it will hold: a line or a margin, which most of those are.</summary>
        private const int Fewest = 4;

        [ThreadStatic] private static List<Workings>? t_spare;

        public readonly List<LayoutStored> Pieces;
        public readonly List<ISourcePart?> Parts;
        public readonly List<string> Kinds;
        public readonly List<LayoutPaint?> Paints;
        public readonly List<LayoutShape?> Regions;
        public readonly List<LayoutWords?> Words;
        public readonly List<LayoutMark> Marks;
        public readonly Dictionary<int, LayoutActions> Acts = [];
        public readonly Dictionary<int, string> Tips = [];

        /// <summary>The pieces that are each a page of their own, with their paper.</summary>
        public readonly Dictionary<int, LayoutRect> Pages = [];
        public readonly Dictionary<int, LayoutMount> Mounts = [];

        public readonly HashSet<int> Fences = [];
        public readonly List<(int[] Members, bool Vertical)> Runs = [];
        public readonly List<(int At, LayoutSide Side, double Clear)> Sides = [];
        public readonly Stack<Frame> Open = new();
        public readonly Stack<Frame> Spare = new();

        private Workings(int room)
        {
            Pieces = new(room);
            Parts = new(room);
            Kinds = new(room);
            Paints = new(room);
            Regions = new(room);
            Words = new(room);
            Marks = new(room);
        }

        /// <summary>Workings for about <paramref name="pieces"/> pieces: the smallest the thread keeps that holds them, else its largest, else new.</summary>
        public static Workings Lent(int pieces)
        {
            if (t_spare is not { Count: > 0 } spare) return new Workings(Math.Max(pieces, Fewest));

            // The smallest that holds them leaves the larger to the larger trees laid around it; where none holds them, the largest grows least.
            var chosen = 0;
            for (var at = 1; at < spare.Count; at++)
            {
                var (room, best) = (spare[at].Pieces.Capacity, spare[chosen].Pieces.Capacity);
                var better = best >= pieces ? room >= pieces && room < best : room > best;
                if (better) chosen = at;
            }

            var lent = spare[chosen];
            spare.RemoveAt(chosen);
            return lent;
        }

        /// <summary>Hands these back, emptied, for the thread's next builder — or lets them go, where it keeps enough or they grew too large.</summary>
        public void HandedBack()
        {
            if (Pieces.Capacity > MostKept || Marks.Capacity > MostKept * 4) return;

            var spare = t_spare ??= new List<Workings>(Kept);
            if (spare.Count >= Kept) return;

            Emptied();
            spare.Add(this);
        }

        /// <summary>Empties them, letting go of everything they held — nothing open in them, and every spare frame let go of what it held as it closed.</summary>
        public void Emptied()
        {
            Pieces.Clear();
            Parts.Clear();
            Kinds.Clear();
            Paints.Clear();
            Regions.Clear();
            Words.Clear();
            Marks.Clear();
            Acts.Clear();
            Tips.Clear();
            Pages.Clear();
            Mounts.Clear();
            Fences.Clear();
            Runs.Clear();
            Sides.Clear();
        }
    }

    public int Open(string kind, ISourcePart? part = null, LayoutPoint at = default, LayoutStops stops = LayoutStops.Both,
                    bool gathers = true, LayoutPaint? paints = null)
    {
        var laying = Laying;
        var frame = laying.Spare.Count > 0 ? laying.Spare.Pop() : new Frame();

        frame.At = laying.Pieces.Count;
        frame.Offset = new LayoutVector(at.X, at.Y);
        frame.Box = LayoutRect.Empty;
        frame.Room = null;
        frame.Stops = stops;
        frame.Gathers = gathers;
        frame.Paints = paints is { Matters: true } ? paints : null;
        frame.Marks.Clear();

        laying.Pieces.Add(default);
        laying.Parts.Add(part);
        laying.Kinds.Add(kind);
        laying.Paints.Add(frame.Paints);
        laying.Regions.Add(null);
        laying.Words.Add(null);

        laying.Open.Push(frame);
        return frame.At;
    }

    /// <summary>Whether anything laid so far puts a tree down (<see cref="Mount"/>), copied in or mounted here.</summary>
    internal bool PutsDown => Laying.Mounts.Count > 0;

    /// <summary>
    /// Says the piece open innermost is painted as <paramref name="paints"/> — for a builder that knows how only once it has laid what is
    /// inside. Only what is not where anything stands: a paint that moves, turns or scales what it holds is said when the piece is opened.
    /// </summary>
    internal void PaintedAs(LayoutPaint paints)
    {
        if (paints.Applies) throw new ArgumentException("a paint that places what it holds is said when the piece is opened", nameof(paints));

        var laying = Laying;
        var frame = laying.Open.Peek();
        frame.Paints = paints is { Matters: true } ? paints : null;
        laying.Paints[frame.At] = frame.Paints;
    }

    public LayoutVector Anchor
    {
        get
        {
            var anchor = default(LayoutVector);
            foreach (var frame in Laying.Open) anchor += frame.Offset;
            return anchor;
        }
    }

    public LayoutRect Reached => _workings is { Open.Count: > 0 } laying ? laying.Open.Peek().Box : LayoutRect.Empty;

    public void Draw(LayoutMark mark)
    {
        var frame = Laying.Open.Peek();
        frame.Marks.Add(mark);
        frame.Gathered(mark.Covers);
    }

    public void Covers(LayoutRect what) => Laying.Open.Peek().Covers(what);

    /// <summary>Says the piece being built stands in exactly this shape, resolved once so a press is cheap to answer.</summary>
    public void Occupies(LayoutShape region)
    {
        var laying = Laying;
        laying.Regions[laying.Open.Peek().At] = _medium.Resolved(region);
    }

    public void Words(LayoutWords words)
    {
        var laying = Laying;
        laying.Words[laying.Open.Peek().At] = words;
    }

    /// <summary>Says what the open piece answers to.</summary>
    public void Acts(LayoutActions actions)
    {
        var laying = Laying;
        laying.Acts[laying.Open.Peek().At] = actions;
    }

    /// <summary>
    /// Fences off what the piece being laid holds: drawn and pressed as it is, and answering what it says a press means (<see cref="Acts"/>),
    /// but no place in it for a caret, so nothing in it is picked out or written in — what a page holds that the reader is not writing in.
    /// </summary>
    public void Fence()
    {
        var laying = Laying;
        laying.Fences.Add(laying.Open.Peek().At);
    }

    /// <summary>
    /// Puts what the open piece says while it is pointed at in the tree's tips — what an abbreviation stands for, a value with no room on
    /// its tile — kept beside the pieces by index, as what they answer to is.
    /// </summary>
    public void Tip(string says)
    {
        var laying = Laying;
        laying.Tips[laying.Open.Peek().At] = says;
    }

    /// <summary>
    /// Says the open piece is a page of its own, standing on <paramref name="paper"/> in its own frame — a PDF's page — so that on paper it
    /// is a sheet of its own, drawn whole, where content flowing onto paper is cut wherever a sheet fills.
    /// </summary>
    public void PageOn(LayoutRect paper)
    {
        var laying = Laying;
        laying.Pages[laying.Open.Peek().At] = paper;
    }

    /// <summary>Says the open piece leads somewhere: one press on it follows it.</summary>
    public void Links(string href, string? tip = null) =>
        Acts(new LayoutActions { Click = new LayoutAsk(LayoutVerbs.Navigate, href, tip) });

    public void Reserves(double top, double height) => Laying.Open.Peek().Room = (top, height);

    public void Against(LayoutSide side, double clear = 0)
    {
        var laying = Laying;
        laying.Sides.Add((laying.Open.Peek().At, side, clear));
    }

    /// <summary>Puts a finished tree down inside whatever is open — a block copy, every index moved by the same amount.</summary>
    public int Graft(LayoutTree tree, LayoutPoint at = default, LayoutSide? against = null, double clear = 0,
                     IReadOnlyList<ISourcePart?>? parts = null)
    {
        if (tree.Count == 0) return -1;

        var laying = Laying;
        var first = laying.Pieces.Count;
        var parent = laying.Open.Count == 0 ? -1 : laying.Open.Peek().At;

        for (var piece = 0; piece < tree.Count; piece++)
        {
            var stored = tree.Piece(piece);
            var marks = laying.Marks.Count;
            foreach (var mark in tree.MarksOf(piece)) laying.Marks.Add(mark);

            var root = stored.Parent < 0;

            laying.Pieces.Add(stored with
            {
                Offset = root ? stored.Offset + new LayoutVector(at.X, at.Y) : stored.Offset,
                Parent = root ? parent : stored.Parent + first,
                Marks = marks,
            });

            var placed = laying.Pieces.Count - 1;
            laying.Parts.Add(parts is null ? tree.PartOf(piece) : parts[piece]);
            laying.Kinds.Add(tree.KindOf(piece));
            laying.Paints.Add(tree.PaintOf(piece));
            laying.Regions.Add(tree.RegionOf(piece));
            laying.Words.Add(tree.WordsOf(piece));
            if (tree.ActsOf(piece) is { } acts) laying.Acts[placed] = acts;
            if (tree.MountOf(piece) is { } mount) laying.Mounts[placed] = mount;
            if (tree.Fences(piece)) laying.Fences.Add(placed);
            if (tree.TipOf(piece) is { } tip) laying.Tips[placed] = tip;
            if (tree.PaperOf(piece) is { } paper) laying.Pages[placed] = paper;
        }

        for (var run = 0; run < tree.RunCount; run++)
        {
            var members = tree.Run(run);
            if (members.IsEmpty) continue;

            var moved = new int[members.Length];
            for (var member = 0; member < members.Length; member++) moved[member] = members[member] + first;
            laying.Runs.Add((moved, tree.RunOf(members[0], vertical: true) == run));
        }

        if (laying.Open.Count > 0)
            for (var piece = first; piece < laying.Pieces.Count; piece++)
            {
                var top = laying.Pieces[piece];
                if (top.Parent != parent || top.Box.IsEmpty) continue;

                laying.Open.Peek().Gathered(LayoutRect.Offset(top.Box, top.Offset));
            }

        if (against is { } side) laying.Sides.Add((first, side, clear));
        return first;
    }

    /// <summary>
    /// Puts <paramref name="mount"/>'s tree down inside the open piece at <paramref name="at"/>, as it was laid: one piece here, standing for
    /// all of it, gathered into what the open piece reaches — nothing of it copied, and walked through as though its pieces were laid here
    /// (<see cref="LayoutMount"/>).
    /// </summary>
    public int Mount(LayoutMount mount, LayoutPoint at = default)
    {
        var tree = mount.Tree;
        if (tree.Count == 0) return -1;

        var laying = Laying;
        var top = tree.Piece(0);
        var reach = top.Box.IsEmpty ? top.Box : LayoutRect.Offset(top.Box, top.Offset);
        var placed = laying.Pieces.Count;
        var offset = new LayoutVector(at.X, at.Y);

        laying.Pieces.Add(new LayoutStored
        {
            Offset = offset,
            Box = reach,
            Parent = laying.Open.Count == 0 ? -1 : laying.Open.Peek().At,
            Extent = 1,
            Marks = laying.Marks.Count,
            MarkCount = 0,
            Stops = LayoutStops.None,
        });

        laying.Parts.Add(null);
        laying.Kinds.Add(LayoutMount.Kind);
        laying.Paints.Add(null);
        laying.Regions.Add(null);
        laying.Words.Add(null);
        laying.Mounts[placed] = mount;

        if (laying.Open.Count > 0 && !reach.IsEmpty) laying.Open.Peek().Gathered(LayoutRect.Offset(reach, offset));

        return placed;
    }

    public int Close()
    {
        var laying = Laying;
        var frame = laying.Open.Pop();
        var at = frame.At;
        var marks = laying.Marks.Count;

        laying.Marks.AddRange(frame.Marks);

        // A piece cut to a clip reaches no further than the clip: what lies past it is not painted, so it stands nowhere on the page.
        if (frame.Paints?.Clip is { } clip && !frame.Box.IsEmpty) frame.Box = LayoutRect.Intersect(frame.Box, clip.Bounds);

        if (frame.Gathers && frame.Paints?.Applied is { } applied && !frame.Box.IsEmpty)
            frame.Box = LayoutRect.Transform(frame.Box, applied);

        var reach = frame.Box;
        if (frame.Room is { } room && !frame.Box.IsEmpty)
            frame.Box = new LayoutRect(frame.Box.X, room.Top, frame.Box.Width, room.Height);

        laying.Pieces[at] = new LayoutStored
        {
            Offset = frame.Offset,
            Box = frame.Box,
            Parent = laying.Open.Count == 0 ? -1 : laying.Open.Peek().At,
            Extent = laying.Pieces.Count - at,
            Marks = marks,
            MarkCount = frame.Marks.Count,
            Stops = frame.Stops,
        };

        if (laying.Open.Count > 0 && !reach.IsEmpty)
            laying.Open.Peek().Gathered(LayoutRect.Offset(reach, frame.Offset));

        frame.Marks.Clear();
        frame.Paints = null;
        laying.Spare.Push(frame);
        return at;
    }

    public void Runs(IReadOnlyList<int> members, bool vertical)
    {
        if (members.Count > 1) Laying.Runs.Add(([.. members], vertical));
    }

    /// <summary>The tree laid, its pieces aligned in <paramref name="block"/> as they asked — and the workings it was laid in handed back.</summary>
    public LayoutTree Seal(double block = 0)
    {
        var laying = Laying;

        if (laying.Open.Count > 0)
            throw new InvalidOperationException($"{laying.Open.Count} piece(s) were opened and never closed");

        if (laying.Sides.Count > 0) Align(laying, block);

        var count = laying.Pieces.Count;

        var across = new int[count];
        var acrossAt = new int[count];
        var down = new int[count];
        var downAt = new int[count];

        Array.Fill(across, -1);
        Array.Fill(down, -1);

        var runs = new int[laying.Runs.Count][];

        for (var run = 0; run < laying.Runs.Count; run++)
        {
            var (members, vertical) = laying.Runs[run];
            runs[run] = members;

            for (var member = 0; member < members.Length; member++)
            {
                var at = members[member];
                if (at < 0 || at >= count) continue;

                if (vertical) { down[at] = run; downAt[at] = member; }
                else { across[at] = run; acrossAt[at] = member; }
            }
        }

        var tree = new LayoutTree(_medium, [.. laying.Pieces], [.. laying.Marks], [.. laying.Parts], [.. laying.Kinds], [.. laying.Paints],
                                  [.. laying.Regions], [.. laying.Words],
                                  laying.Acts.Count == 0 ? null : new Dictionary<int, LayoutActions>(laying.Acts),
                                  laying.Tips.Count == 0 ? null : new Dictionary<int, string>(laying.Tips),
                                  laying.Pages.Count == 0 ? null : new Dictionary<int, LayoutRect>(laying.Pages),
                                  laying.Mounts.Count == 0 ? null : new Dictionary<int, LayoutMount>(laying.Mounts),
                                  laying.Fences.Count == 0 ? null : new HashSet<int>(laying.Fences), across, acrossAt, down, downAt, runs);

        _workings = null;
        laying.HandedBack();
        return tree;
    }

    private static void Align(Workings laying, double block)
    {
        for (var pass = 0; pass < 2; pass++)
        {
            var right = pass == 1;

            foreach (var (at, side, clear) in laying.Sides)
            {
                if ((side == LayoutSide.Right) != right) continue;

                var piece = laying.Pieces[at];
                if (piece.Box.IsEmpty) continue;

                var box = LayoutRect.Offset(piece.Box, piece.Offset);
                var beside = Beside(laying, at);
                var (x, y) = (box.X, box.Y);

                switch (side)
                {
                    case LayoutSide.Left:
                        x = 0;
                        break;

                    case LayoutSide.Centre when block > 0:
                        x = Math.Max(0, (block - box.Width) / 2);
                        break;

                    case LayoutSide.Right when block <= 0:
                        if (!beside.IsEmpty) x = beside.Right + clear;
                        break;

                    case LayoutSide.Right:
                        x = Math.Max(0, block - box.Width);
                        if (!beside.IsEmpty && x < beside.Right + clear) y = beside.Bottom;
                        break;
                }

                laying.Pieces[at] = piece with { Offset = piece.Offset + new LayoutVector(x - box.X, y - box.Y) };
                Regather(laying, piece.Parent);
            }
        }
    }

    private static LayoutRect Beside(Workings laying, int at)
    {
        var pieces = laying.Pieces;
        var holder = pieces[at].Parent;
        var union = LayoutRect.Empty;

        for (var other = 0; other < pieces.Count; other++)
            if (other != at && pieces[other].Parent == holder && !pieces[other].Box.IsEmpty)
                union = LayoutRect.Union(union, LayoutRect.Offset(pieces[other].Box, pieces[other].Offset));

        return union;
    }

    private static void Regather(Workings laying, int holder)
    {
        if (holder < 0) return;

        var pieces = laying.Pieces;
        var union = LayoutRect.Empty;
        for (var child = 0; child < pieces.Count; child++)
            if (pieces[child].Parent == holder && !pieces[child].Box.IsEmpty)
                union = LayoutRect.Union(union, LayoutRect.Offset(pieces[child].Box, pieces[child].Offset));

        if (!union.IsEmpty) pieces[holder] = pieces[holder] with { Box = union };
    }

    /// <summary>Empties it, to lay another tree — workings lent again where the last tree laid was sealed.</summary>
    public void Clear()
    {
        if (_workings is not { } laying)
        {
            _workings = Workings.Lent(0);
            return;
        }

        if (laying.Open.Count > 0) throw new InvalidOperationException($"{laying.Open.Count} piece(s) were opened and never closed");

        laying.Emptied();
    }
}
