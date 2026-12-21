namespace Nexaflow.Markdown.Layout;

/// <summary>
/// Where a tree's places stand, found by going down only into the trees it puts down that stand over the offset asked — what putting the caret
/// down, stepping it and drawing it ask, answered without putting together every place of the document (<see cref="LayoutTree.Places"/>), which
/// only what walks them all asks for. Each answer is that list's own, at the offset asked: the places it holds there in its order, and the
/// nearest offset either side that holds any. Made for its tree on the first question, and kept with it.
///
/// <para>
/// A tree is put together as its list is (<see cref="LayoutTree.Places"/>): of the trees it puts down one after another where it is nothing else
/// (<see cref="Shape.Mounted"/>), with its own top's places first and last; of its own pieces' places and the trees it puts down, by where in the
/// source each stands, trees standing over the same stretch one run (<see cref="Shape.Among"/>); or, holding neither, as one list (<see cref="Shape.Flat"/>).
/// What the list leaves out as the same place twice — where one part of it meets the next, and among a run's places — is left out here the same way.
/// </para>
/// </summary>
internal sealed class PlaceSpans
{
    /// <summary>How a tree's places are put together.</summary>
    private enum Shape
    {
        /// <summary>One list of its own, walked as it is.</summary>
        Flat,

        /// <summary>The places of the trees it puts down, one tree after another, with what its own top says first and last.</summary>
        Mounted,

        /// <summary>Its own pieces' places and the trees it puts down, by where each stands in the source.</summary>
        Among,
    }

    /// <summary>What a part of the list is: a run of the tree's own places, one tree put down, or a run of trees standing over the same stretch.</summary>
    private enum Holds
    {
        Own,
        Tree,
        Trees,
    }

    /// <summary>
    /// A part of the list, and the stretch of the source its places stand over: own places from <see cref="Low"/> to <see cref="High"/>; the
    /// tree put down as the piece <see cref="At"/>; or the trees of <see cref="Run"/>, each with the stretch it stands over, by the piece putting it down.
    /// </summary>
    private readonly record struct Part(Holds Holds, int From, int To, int Low = 0, int High = 0, int At = -1, (int From, int To, int At)[]? Run = null);

    private readonly LayoutTree _tree;
    private readonly Shape _shape;
    private readonly Part[] _parts = [];

    /// <summary>Of a tree of mounts alone, the pieces putting down a tree holding a place, in order — null where every piece does, as every line of a text does.</summary>
    private readonly int[]? _mounted;

    /// <summary>How many parts it has.</summary>
    private readonly int _count;
    private readonly IReadOnlyList<CaretPlace> _own = [];

    /// <summary>What a tree of mounts alone says first, and last — where its own top stands where a caret may rest.</summary>
    private readonly CaretPlace? _lead;
    private readonly CaretPlace? _trail;

    public PlaceSpans(LayoutTree tree)
    {
        _tree = tree;
        _shape = Shape.Flat;

        if (tree.Mounts.Any() is false) return;

        if (MountsAlone(tree))
        {
            _shape = Shape.Mounted;
            (_mounted, _count) = MountedPieces(tree);

            var root = tree.Root;
            if (root.Stands() && root.Stops.HasFlag(LayoutStops.Before)) _lead = new CaretPlace(root, Trailing: false);
            if (root.Stands() && root.Stops.HasFlag(LayoutStops.After)) _trail = new CaretPlace(root, Trailing: true);
        }
        else if (AmongParts(tree) is { } parts)
        {
            _shape = Shape.Among;
            _parts = parts;
            _count = parts.Length;
            _own = tree.OwnPlaces;
        }
    }

    /// <summary>The first offset any of its places stands at, or null where it has none.</summary>
    public int? First => _first ??= this.Ends().First;

    /// <summary>The last offset any of its places stands at, or null where it has none.</summary>
    public int? Last => _last ??= this.Ends().Last;

    private int? _first;
    private int? _last;

    /// <summary>The places at <paramref name="offset"/>, in the order the tree's list holds them — none where it holds none there.</summary>
    public IReadOnlyList<CaretPlace> PlacesStandingAt(int offset)
    {
        if (_shape == Shape.Flat) return FlatAt(_tree.Places, offset);

        var found = new List<CaretPlace>();
        CaretPlace? before = null;

        for (var at = this.Reaching(offset); at < _count && this.PartAt(at).From <= offset; at++)
        {
            var part = this.PartAt(at);
            var items = this.ItemsAt(part, offset);

            if (items.Count == 0)
            {
                before = null;
                continue;
            }

            // Where one part meets the next, the next one's first place is left out where it is the place the part before ended with.
            var skipped = before is { } ended && part.From == offset && Same(ended, items[0]) ? 1 : 0;
            for (var item = skipped; item < items.Count; item++) found.Add(items[item]);

            if (items.Count > skipped) before = part.To == offset ? items[^1] : null;
        }

        if (_shape != Shape.Mounted) return found;

        // What the top says first goes after the places standing where it does, unless it is the place before it; what it says last goes at the very end.
        if (_lead is { } lead && lead.Offset == offset && (found.Count == 0 || !Same(found[^1], lead))) found.Add(lead);
        if (_trail is { } trail && trail.Offset == offset && (found.Count == 0 || this.Last != offset || !Same(found[^1], trail))) found.Add(trail);

        return found;
    }

    /// <summary>The nearest offset past <paramref name="offset"/> — after it, or before it — that holds a place, or null where none does.</summary>
    public int? StopPast(int offset, bool forward)
    {
        if (_shape == Shape.Flat) return FlatPast(_tree.Places, offset, forward);

        int? best = null;
        void Take(int? stop)
        {
            if (stop is not { } at || (forward ? at <= offset : at >= offset)) return;
            if (best is not { } held || (forward ? at < held : at > held)) best = at;
        }

        Take(_lead?.Offset);
        Take(_trail?.Offset);

        if (forward)
        {
            var at = this.Reaching(offset + 1);
            if (at < _count) Take(this.PartAt(at).From > offset ? this.PartAt(at).From : this.PartPast(this.PartAt(at), offset, forward: true));
        }
        else
        {
            var at = this.Reaching(offset) - 1;
            for (var part = Math.Min(at + 1, _count - 1); part >= 0; part--)
            {
                if (this.PartAt(part).From >= offset) continue;

                Take(this.PartAt(part).To < offset ? this.PartAt(part).To : this.PartPast(this.PartAt(part), offset, forward: false));
                break;
            }
        }

        return best;
    }

    /// <summary>The place one step on from <paramref name="place"/> along the tree's list, or null where it is the last that way.</summary>
    public CaretPlace? Beside(CaretPlace place, bool forward)
    {
        var offset = place.Offset;
        var here = this.PlacesStandingAt(offset);

        var index = -1;
        for (var at = 0; at < here.Count && index < 0; at++)
            if (here[at] == place) index = at;

        if (index >= 0 && (forward ? index + 1 < here.Count : index > 0)) return here[forward ? index + 1 : index - 1];

        // A place the list does not hold steps as its offset would: to the nearest place past it, either way.
        return this.StopPast(offset, forward) is { } next && this.PlacesStandingAt(next) is { Count: > 0 } there ? there[forward ? 0 : ^1] : null;
    }

    /// <summary>
    /// The first of its places, by where they stand, whose piece's box — seen through <paramref name="within"/> — is not empty and has its top at
    /// <paramref name="top"/> or below it; or null where none does. A tree's places stand inside the piece putting it down, so only a tree whose piece
    /// reaches that far down is gone into: what the screen's top asks of a long document costs the trees down to it, never every place above.
    /// </summary>
    public CaretPlace? FirstBelow(double top, LayoutMounted? within)
    {
        if (_shape == Shape.Flat)
        {
            foreach (var place in _tree.Places)
                if (Below(Seen(place, within), top) is { } flat) return flat;

            return null;
        }

        if (_lead is { } lead && Below(Seen(lead, within), top) is { } led) return led;

        for (var index = 0; index < _count; index++)
        {
            var part = this.PartAt(index);
            switch (part.Holds)
            {
                case Holds.Own:
                    for (var at = part.Low; at <= part.High; at++)
                        if (Below(Seen(_own[at], within), top) is { } own) return own;
                    break;

                case Holds.Tree:
                    if (this.TreeBelow(part.At, top, within) is { } held) return held;
                    break;

                default:
                    // Trees standing over the same stretch: their places as the list holds them — at each offset one where several are the same place.
                    if (this.RunReaches(part, within, top, below: true) && this.RunFirst(part, place => Below(Seen(place, within), top), forward: true) is { } run) return run;
                    break;
            }
        }

        return _trail is { } trail ? Below(Seen(trail, within), top) : null;
    }

    /// <summary>
    /// The last of its places, by where they stand, whose piece's box — seen through <paramref name="within"/> — is not empty and has its top at
    /// <paramref name="bottom"/> or above it; or null where none does — going into only a tree whose piece starts that far up.
    /// </summary>
    public CaretPlace? LastAbove(double bottom, LayoutMounted? within)
    {
        if (_shape == Shape.Flat)
        {
            var places = _tree.Places;
            for (var at = places.Count - 1; at >= 0; at--)
                if (Above(Seen(places[at], within), bottom) is { } flat) return flat;

            return null;
        }

        if (_trail is { } trail && Above(Seen(trail, within), bottom) is { } trailing) return trailing;

        for (var index = _count - 1; index >= 0; index--)
        {
            var part = this.PartAt(index);
            switch (part.Holds)
            {
                case Holds.Own:
                    for (var at = part.High; at >= part.Low; at--)
                        if (Above(Seen(_own[at], within), bottom) is { } own) return own;
                    break;

                case Holds.Tree:
                    if (this.TreeAbove(part.At, bottom, within) is { } held) return held;
                    break;

                default:
                    if (this.RunReaches(part, within, bottom, below: false) && this.RunFirst(part, place => Above(Seen(place, within), bottom), forward: false) is { } run) return run;
                    break;
            }
        }

        return _lead is { } lead ? Above(Seen(lead, within), bottom) : null;
    }

    /// <summary>The first place below <paramref name="top"/> of the tree put down as the piece <paramref name="at"/> — none where the piece ends above it.</summary>
    private CaretPlace? TreeBelow(int at, double top, LayoutMounted? within) =>
        new LayoutPiece(_tree, at, within).Bounds.Bottom < top ? null : _tree.MountOf(at)!.Tree.Spans.FirstBelow(top, new LayoutMounted(_tree, at, within));

    /// <summary>The last place above <paramref name="bottom"/> of the tree put down as the piece <paramref name="at"/> — none where the piece starts below it.</summary>
    private CaretPlace? TreeAbove(int at, double bottom, LayoutMounted? within) =>
        new LayoutPiece(_tree, at, within).Bounds is not { IsEmpty: false } bounds || bounds.Top > bottom
            ? null
            : _tree.MountOf(at)!.Tree.Spans.LastAbove(bottom, new LayoutMounted(_tree, at, within));

    /// <summary>
    /// Whether any tree of the run <paramref name="part"/> could hold a place below <paramref name="line"/> — its piece reaching down that far — or, not
    /// <paramref name="below"/>, above it: its piece starting that far up.
    /// </summary>
    private bool RunReaches(Part part, LayoutMounted? within, double line, bool below)
    {
        foreach (var (_, _, at) in part.Run!)
        {
            var bounds = new LayoutPiece(_tree, at, within).Bounds;
            if (below ? bounds.Bottom >= line : !bounds.IsEmpty && bounds.Top <= line) return true;
        }

        return false;
    }

    /// <summary>
    /// The first of the run <paramref name="part"/>'s places, as the list holds them — going offset by offset from its start, or from its end back where
    /// not <paramref name="forward"/> — that <paramref name="takes"/> takes, as it takes it.
    /// </summary>
    private CaretPlace? RunFirst(Part part, Func<CaretPlace, CaretPlace?> takes, bool forward)
    {
        for (int? offset = forward ? part.From : part.To; offset is { } at; offset = this.PartPast(part, at, forward))
        {
            var items = this.ItemsAt(part, at);
            for (var item = 0; item < items.Count; item++)
                if (takes(items[forward ? item : items.Count - 1 - item]) is { } taken) return taken;
        }

        return null;
    }

    /// <summary><paramref name="place"/>, of this tree, seen through <paramref name="within"/>.</summary>
    private static CaretPlace Seen(CaretPlace place, LayoutMounted? within) =>
        within is null ? place : new CaretPlace(LayoutTree.Lifted(place.Against, within), place.Trailing);

    private static CaretPlace? Below(CaretPlace place, double top) => place.Against.Bounds is { IsEmpty: false } where && where.Top >= top ? place : null;

    private static CaretPlace? Above(CaretPlace place, double bottom) => place.Against.Bounds is { IsEmpty: false } where && where.Top <= bottom ? place : null;

    /// <summary>The first part whose stretch reaches <paramref name="offset"/> or past it — the parts stand one after another, so their ends rise.</summary>
    private int Reaching(int offset)
    {
        var (low, high) = (0, _count);
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (this.PartAt(middle).To < offset) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    /// <summary>The places of <paramref name="part"/> at <paramref name="offset"/>, in the order the list holds them.</summary>
    private IReadOnlyList<CaretPlace> ItemsAt(Part part, int offset)
    {
        switch (part.Holds)
        {
            case Holds.Own:
            {
                var found = new List<CaretPlace>();
                for (var at = OwnFirstAt(part, offset); at <= part.High && _own[at].Offset == offset; at++) found.Add(_own[at]);
                return found;
            }

            case Holds.Tree:
                return this.Seen(part.At, offset);

            default:
            {
                // A run of trees standing over the same stretch: their places at the offset by the order a list gathered from every piece gives
                // them — after a piece before before one, the deeper first, and those it cannot tell apart in the order the trees are put down.
                var gathered = new List<(CaretPlace Place, int Walked)>();
                foreach (var (from, to, at) in part.Run!)
                    if (from <= offset && offset <= to)
                        foreach (var place in this.Seen(at, offset))
                            gathered.Add((place, gathered.Count));

                gathered.Sort(static (a, b) =>
                    a.Place.Trailing != b.Place.Trailing ? (a.Place.Trailing ? -1 : 1)
                    : b.Place.Against.Depth != a.Place.Against.Depth ? b.Place.Against.Depth.CompareTo(a.Place.Against.Depth)
                    : a.Walked.CompareTo(b.Walked));

                var found = new List<CaretPlace>(gathered.Count);
                foreach (var (place, _) in gathered)
                    if (found.Count == 0 || !Same(found[^1], place)) found.Add(place);

                return found;
            }
        }
    }

    /// <summary>The nearest offset past <paramref name="offset"/> holding a place of <paramref name="part"/>, which stands over it.</summary>
    private int? PartPast(Part part, int offset, bool forward)
    {
        switch (part.Holds)
        {
            case Holds.Own:
            {
                var at = forward ? OwnFirstAt(part, offset + 1) : OwnFirstAt(part, offset) - 1;
                return at >= part.Low && at <= part.High ? _own[at].Offset : null;
            }

            case Holds.Tree:
                return this.TreePast(part.At, offset, forward);

            default:
            {
                int? best = null;
                foreach (var (from, to, at) in part.Run!)
                {
                    var stop = forward
                        ? to <= offset ? null : from > offset ? from : this.TreePast(at, offset, forward: true)
                        : from >= offset ? null : to < offset ? to : this.TreePast(at, offset, forward: false);

                    if (stop is { } found && (best is not { } held || (forward ? found < held : found > held))) best = found;
                }

                return best;
            }
        }
    }

    /// <summary>Where among the own places of <paramref name="part"/> the first at <paramref name="offset"/> or past it stands.</summary>
    private int OwnFirstAt(Part part, int offset)
    {
        var (low, high) = (part.Low, part.High + 1);
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (_own[middle].Offset < offset) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    /// <summary>The places at <paramref name="offset"/> of the tree put down as the piece <paramref name="at"/>, seen where it is put down.</summary>
    private IReadOnlyList<CaretPlace> Seen(int at, int offset)
    {
        var mount = _tree.MountOf(at)!;
        var within = mount.Tree.Spans.PlacesStandingAt(offset - mount.Shift);
        if (within.Count == 0) return within;

        var mounted = new LayoutMounted(_tree, at, null);
        var seen = new CaretPlace[within.Count];
        for (var item = 0; item < seen.Length; item++) seen[item] = new CaretPlace(LayoutTree.Lifted(within[item].Against, mounted), within[item].Trailing);

        return seen;
    }

    /// <summary>The nearest offset past <paramref name="offset"/> holding a place of the tree put down as the piece <paramref name="at"/>.</summary>
    private int? TreePast(int at, int offset, bool forward)
    {
        var mount = _tree.MountOf(at)!;
        return mount.Tree.Spans.StopPast(offset - mount.Shift, forward) is { } stop ? stop + mount.Shift : null;
    }

    /// <summary>The first and last offsets its places stand at.</summary>
    private (int? First, int? Last) Ends()
    {
        // A tree whose places are gathered from every piece ends where its own places and the trees it mounts do, each tree's ends lifted by its
        // shift — asked of what each keeps, never gathered to be asked.
        if (_shape == Shape.Flat)
        {
            var (low, high) = ((int?)null, (int?)null);
            foreach (var place in _tree.OwnPlaces) (low, high) = Widened(low, high, place.Offset, place.Offset);
            foreach (var (_, mount) in _tree.Mounts)
                if (mount.Tree.Spans is { First: { } from, Last: { } to }) (low, high) = Widened(low, high, from + mount.Shift, to + mount.Shift);

            return (low, high);
        }

        int? first = _count > 0 ? this.PartAt(0).From : null;
        int? last = _count > 0 ? this.PartAt(_count - 1).To : null;

        foreach (var root in (ReadOnlySpan<CaretPlace?>)[_lead, _trail])
            if (root is { } place)
            {
                var stands = place.Offset;
                if (first is not { } low || stands < low) first = stands;
                if (last is not { } high || stands > high) last = stands;
            }

        return (first, last);
    }

    /// <summary>The stretch from <paramref name="low"/> to <paramref name="high"/> widened to reach from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static (int? Low, int? High) Widened(int? low, int? high, int from, int to) =>
        (low is { } was && was <= from ? was : from, high is { } reached && reached >= to ? reached : to);

    /// <summary>Whether two places are one: at the same offset, drawn as the same caret.</summary>
    private static bool Same(CaretPlace before, CaretPlace place) => before.Offset == place.Offset && LayoutQuery.Drawn(before, place);

    /// <summary>The places of <paramref name="places"/>, ordered by offset, at <paramref name="offset"/>.</summary>
    private static IReadOnlyList<CaretPlace> FlatAt(IReadOnlyList<CaretPlace> places, int offset)
    {
        var first = FirstAt(places, offset);
        var last = first;
        while (last < places.Count && places[last].Offset == offset) last++;

        if (last == first) return [];

        var found = new CaretPlace[last - first];
        for (var at = first; at < last; at++) found[at - first] = places[at];
        return found;
    }

    /// <summary>The nearest offset past <paramref name="offset"/> that a place of <paramref name="places"/>, ordered by offset, stands at.</summary>
    private static int? FlatPast(IReadOnlyList<CaretPlace> places, int offset, bool forward)
    {
        var at = forward ? FirstAt(places, offset + 1) : FirstAt(places, offset) - 1;
        return at >= 0 && at < places.Count ? places[at].Offset : null;
    }

    /// <summary>Where among <paramref name="places"/>, ordered by offset, the first at <paramref name="offset"/> or past it stands.</summary>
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

    /// <summary>Whether every piece of <paramref name="tree"/> but its top puts a tree down — a tree that is nothing but the trees it holds.</summary>
    private static bool MountsAlone(LayoutTree tree)
    {
        if (tree.Count < 2) return false;

        for (var at = 1; at < tree.Count; at++)
            if (tree.MountOf(at) is null) return false;

        return true;
    }

    /// <summary>
    /// The pieces of a tree of mounts alone that put down a tree holding a place, in order — null for the pieces where every one does — and how
    /// many. Nothing is made of each: what a part stands over is said from the tree it puts down, which keeps its own ends (<see cref="PartAt"/>).
    /// </summary>
    private static (int[]? Pieces, int Count) MountedPieces(LayoutTree tree)
    {
        var holding = 0;
        // A tree put down inside a fence holds no place, as the tree holding it says (LayoutTree.Places).
        for (var at = 1; at < tree.Count; at++)
            if (!tree.Fenced(at) && tree.MountOf(at)!.Tree.Spans.First is not null) holding++;

        if (holding == tree.Count - 1) return (null, holding);

        var pieces = new int[holding];
        for (int at = 1, next = 0; at < tree.Count; at++)
            if (!tree.Fenced(at) && tree.MountOf(at)!.Tree.Spans.First is not null) pieces[next++] = at;

        return (pieces, holding);
    }

    /// <summary>
    /// The part at <paramref name="index"/> — of a tree of mounts alone, the tree its piece puts down, over the stretch from that tree's first place
    /// to its last, as it stands where it is put down.
    /// </summary>
    private Part PartAt(int index)
    {
        if (_shape != Shape.Mounted) return _parts[index];

        var at = _mounted is { } pieces ? pieces[index] : index + 1;
        var mount = _tree.MountOf(at)!;
        var spans = mount.Tree.Spans;

        return new Part(Holds.Tree, spans.First!.Value + mount.Shift, spans.Last!.Value + mount.Shift, At: at);
    }

    /// <summary>
    /// The parts of a tree putting trees down among pieces of its own, as its list puts them: its own places up to where each run of trees
    /// standing over the same stretch begins, then that run — or null where something of its own stands inside what a run stands over, and
    /// the tree's list is gathered from every piece instead. Gathered in lists this thread lends (<see cref="t_standing"/>, <see cref="t_parts"/>),
    /// so a tree laid again at every keystroke — the run of pages a reader sees — makes only the parts it ends with.
    /// </summary>
    private static Part[]? AmongParts(LayoutTree tree)
    {
        // Taken while in use: the trees put down are asked their own spans first, which may gather theirs the same way.
        var standing = t_standing ?? [];
        t_standing = null;

        try
        {
            foreach (var (at, mount) in tree.Mounts)
                if (!tree.Fenced(at) && mount.Tree.Spans is { First: { } first, Last: { } last }) standing.Add((first + mount.Shift, last + mount.Shift, at));

            standing.Sort(static (a, b) => a.From != b.From ? a.From.CompareTo(b.From) : a.At.CompareTo(b.At));

            var parts = t_parts ?? [];
            t_parts = null;

            try
            {
                return Among(standing, tree.OwnPlaces, parts) ? [.. parts] : null;
            }
            finally
            {
                parts.Clear();
                if (parts.Capacity <= MostPartsKept) t_parts = parts;
            }
        }
        finally
        {
            standing.Clear();
            if (standing.Capacity <= MostPartsKept) t_standing = standing;
        }
    }

    /// <summary>
    /// Puts in <paramref name="parts"/> the parts of a tree whose own places are <paramref name="own"/> and whose trees stand over
    /// <paramref name="standing"/>, by where each starts — or says false where something of its own stands inside what a run stands over.
    /// </summary>
    private static bool Among(List<(int From, int To, int At)> standing, IReadOnlyList<CaretPlace> own, List<Part> parts)
    {
        var next = 0;

        for (var first = 0; first < standing.Count;)
        {
            var (from, to, at) = standing[first];
            var end = first + 1;
            while (end < standing.Count && standing[end].From < to) to = Math.Max(to, standing[end++].To);

            next = Owned(own, next, from, parts);
            if (next < own.Count && own[next].Offset < to) return false;

            if (end == first + 1)
            {
                parts.Add(new Part(Holds.Tree, from, to, At: at));
            }
            else
            {
                var run = standing.GetRange(first, end - first).ToArray();
                Array.Sort(run, static (a, b) => a.At.CompareTo(b.At));
                parts.Add(new Part(Holds.Trees, from, to, Run: run));
            }

            first = end;
        }

        Owned(own, next, int.MaxValue, parts);
        return true;

        // The tree's own places from the next not yet taken up to <to>, one part — and where the next not taken then stands.
        static int Owned(IReadOnlyList<CaretPlace> own, int next, int to, List<Part> parts)
        {
            var low = next;
            while (next < own.Count && own[next].Offset <= to) next++;
            if (next > low) parts.Add(new Part(Holds.Own, own[low].Offset, own[next - 1].Offset, low, next - 1));

            return next;
        }
    }

    /// <summary>The lists <see cref="AmongParts"/> gathers in, lent while it does; none is kept past <see cref="MostPartsKept"/>, so one long tree holds none after.</summary>
    [ThreadStatic]
    private static List<(int From, int To, int At)>? t_standing;

    [ThreadStatic]
    private static List<Part>? t_parts;

    private const int MostPartsKept = 4096;
}
