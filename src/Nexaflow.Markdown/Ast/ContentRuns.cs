using System.Runtime.CompilerServices;

namespace Nexaflow.Markdown.Ast;

/// <summary>
/// A long list of parts held as runs (<see cref="ContentList{T}"/>): a balanced tree whose leaves are arrays of at most <see cref="RunLength"/>
/// parts and whose every other node holds at most <see cref="Fanout"/> nodes of the height below it. Nothing changes one once made, so a list
/// made from another by a change shares every run the change did not reach: one part changed among a hundred thousand makes again the run
/// holding it and the few nodes over that run, and every other run is the very one it was.
///
/// <para>
/// What a part is held as is an <see cref="object"/>: an array of the parts for a leaf — the same array a short list is held as — or one of
/// these. The ways of making, reading and changing them are kept here rather than on the list, so the list stays a single reference wide.
/// </para>
/// </summary>
internal sealed class ContentRuns
{
    /// <summary>The most parts a leaf holds; a list no longer than this is held as one array, as it is.</summary>
    public const int RunLength = 32;

    /// <summary>The most nodes any other node holds.</summary>
    public const int Fanout = 32;

    private ContentRuns(object[] held, int[] ends, int height)
    {
        this.Held = held;
        this.Ends = ends;
        this.Height = height;
    }

    /// <summary>What it holds, in order: arrays of parts at height one, nodes of the height below otherwise.</summary>
    public object[] Held { get; }

    /// <summary>How many parts everything up to and including each of <see cref="Held"/> holds.</summary>
    public int[] Ends { get; }

    /// <summary>How far above the leaves it stands: one where it holds leaves.</summary>
    public int Height { get; }

    /// <summary>How many parts it holds.</summary>
    public int Count => this.Ends[^1];

    /// <summary>
    /// What a kind of part keeps of everything up to and including each of <see cref="Held"/> (<see cref="IContentRunKeeping{T, TKept}"/>), as
    /// <see cref="Ends"/> counts them — made the first time it is asked for and kept: a run is never changed, so what was worked out of it stays true
    /// for every list holding it, and what stands before any part is one of these joined at each node on the way down to it.
    /// </summary>
    public object? Kept { get; set; }

    // ── Reading ─────────────────────────────────────────────────────────────

    /// <summary>How many parts <paramref name="held"/> holds.</summary>
    public static int CountOf(object? held) => held switch
    {
        null => 0,
        ContentRuns runs => runs.Count,
        _ => Unsafe.As<Array>(held).Length,
    };

    /// <summary>How far above the leaves <paramref name="held"/> stands: nought for a leaf.</summary>
    public static int HeightOf(object held) => held is ContentRuns runs ? runs.Height : 0;

    /// <summary>Which of what it holds holds the part at <paramref name="index"/>.</summary>
    public int Holding(int index)
    {
        var ends = this.Ends;
        var (low, high) = (0, ends.Length - 1);
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (ends[middle] <= index) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    /// <summary>Where the parts of what it holds at <paramref name="at"/> begin among its own.</summary>
    public int StartOf(int at) => at == 0 ? 0 : this.Ends[at - 1];

    /// <summary>The part at <paramref name="index"/> of a list held as runs.</summary>
    public static T At<T>(ContentRuns runs, int index) where T : class
    {
        if ((uint)index >= (uint)runs.Count) throw new ArgumentOutOfRangeException(nameof(index));

        object held = runs;
        while (held is ContentRuns node)
        {
            var at = node.Holding(index);
            index -= node.StartOf(at);
            held = node.Held[at];
        }

        return Unsafe.As<T[]>(held)[index];
    }

    /// <summary>The leaf holding the part at <paramref name="index"/>, and where among all the parts it begins.</summary>
    public static T[] LeafAt<T>(ContentRuns runs, int index, out int start) where T : class
    {
        object held = runs;
        start = 0;
        while (held is ContentRuns node)
        {
            var at = node.Holding(index - start);
            start += node.StartOf(at);
            held = node.Held[at];
        }

        return Unsafe.As<T[]>(held);
    }

    /// <summary>
    /// What stands <paramref name="height"/> above the leaves of <paramref name="held"/> and holds the part at <paramref name="index"/>, and where
    /// among all the parts it begins — or <paramref name="held"/> itself where it stands no higher than that.
    /// </summary>
    public static object Over(object held, int index, int height, out int start)
    {
        start = 0;
        while (held is ContentRuns node && node.Height > height)
        {
            var at = node.Holding(index - start);
            start += node.StartOf(at);
            held = node.Held[at];
        }

        return held;
    }

    /// <summary>Every part of <paramref name="held"/>, copied into <paramref name="into"/> in order.</summary>
    public static void CopyTo<T>(object? held, Span<T> into) where T : class
    {
        switch (held)
        {
            case null:
                return;
            case ContentRuns runs:
                for (var at = 0; at < runs.Held.Length; at++) CopyTo(runs.Held[at], into[runs.StartOf(at)..]);
                return;
            default:
                Unsafe.As<T[]>(held).AsSpan().CopyTo(into);
                return;
        }
    }

    // ── Making ──────────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="items"/> held as a list holds them: nothing for none, one array for no more than a run's length, and runs of even
    /// length gathered into nodes of even size for more.
    /// </summary>
    public static object? Of<T>(ReadOnlySpan<T> items) where T : class
    {
        if (items.IsEmpty) return null;
        if (items.Length <= RunLength) return items.ToArray();

        var leaves = (items.Length + RunLength - 1) / RunLength;
        var level = new object[leaves];
        var (each, over, from) = (items.Length / leaves, items.Length % leaves, 0);

        for (var leaf = 0; leaf < leaves; leaf++)
        {
            var length = each + (leaf < over ? 1 : 0);
            level[leaf] = items.Slice(from, length).ToArray();
            from += length;
        }

        return Gathered(level, 1);
    }

    /// <summary><paramref name="held"/>, nodes of the height below <paramref name="height"/>, gathered into nodes of even size until one holds them all.</summary>
    private static object Gathered(object[] held, int height)
    {
        while (held.Length > 1)
        {
            var nodes = (held.Length + Fanout - 1) / Fanout;
            var level = new object[nodes];
            var (each, over, from) = (held.Length / nodes, held.Length % nodes, 0);

            for (var node = 0; node < nodes; node++)
            {
                var length = each + (node < over ? 1 : 0);
                level[node] = Node(held.AsSpan(from, length), height);
                from += length;
            }

            held = level;
            height++;
        }

        return held[0];
    }

    /// <summary>A node holding <paramref name="held"/>, standing <paramref name="height"/> above the leaves.</summary>
    private static ContentRuns Node(ReadOnlySpan<object> held, int height)
    {
        var ends = new int[held.Length];
        var count = 0;
        for (var at = 0; at < held.Length; at++) ends[at] = count += CountOf(held[at]);

        return new ContentRuns(held.ToArray(), ends, height);
    }

    /// <summary>What holds <paramref name="held"/> as a node of <paramref name="height"/>: nothing for none, the one itself for one, a node for more.</summary>
    private static object? Holder(ReadOnlySpan<object> held, int height) =>
        held.Length switch
        {
            0 => null,
            1 => held[0],
            _ => Node(held, height),
        };

    // ── Changing ────────────────────────────────────────────────────────────

    /// <summary><paramref name="held"/> with the part at <paramref name="index"/> made <paramref name="value"/>: the leaf holding it and the nodes over it made again.</summary>
    public static object With<T>(object held, int index, T value) where T : class
    {
        if (held is not ContentRuns runs)
        {
            var leaf = Unsafe.As<T[]>(held).AsSpan().ToArray();
            leaf[index] = value;
            return leaf;
        }

        var at = runs.Holding(index);
        var copied = runs.Held.AsSpan().ToArray();
        copied[at] = With(copied[at], index - runs.StartOf(at), value);

        // How many each holds is as it was, so the ends are shared.
        return new ContentRuns(copied, runs.Ends, runs.Height);
    }

    /// <summary>
    /// <paramref name="held"/> with <paramref name="removed"/> parts at <paramref name="at"/> replaced by <paramref name="inserted"/>: cut where
    /// the change begins and ends, and joined again around what it puts there — every run it does not reach shared.
    /// </summary>
    public static object? Spliced<T>(object? held, int at, int removed, ReadOnlySpan<T> inserted) where T : class
    {
        var (before, rest) = Split<T>(held, at);
        var (_, after) = Split<T>(rest, removed);

        return Normal<T>(Joined<T>(Joined<T>(before, Of(inserted)), after));
    }

    /// <summary><paramref name="first"/> followed by <paramref name="then"/>.</summary>
    public static object? Concatenated<T>(object? first, object? then) where T : class => Normal<T>(Joined<T>(first, then));

    /// <summary>The parts of <paramref name="held"/> from <paramref name="from"/>, <paramref name="count"/> of them.</summary>
    public static object? Sliced<T>(object? held, int from, int count) where T : class
    {
        var (_, rest) = Split<T>(held, from);
        return Normal<T>(Split<T>(rest, count).Before);
    }

    /// <summary>The parts of <paramref name="held"/> before <paramref name="at"/>, and those from it on.</summary>
    private static (object? Before, object? After) Split<T>(object? held, int at) where T : class
    {
        var count = CountOf(held);
        if (at <= 0) return (null, held);
        if (at >= count) return (held, null);

        if (held is not ContentRuns runs)
        {
            var leaf = Unsafe.As<T[]>(held!);
            return (leaf.AsSpan(0, at).ToArray(), leaf.AsSpan(at).ToArray());
        }

        var holding = runs.Holding(at);
        var within = at - runs.StartOf(holding);

        if (within == 0) return (Holder(runs.Held.AsSpan(0, holding), runs.Height), Holder(runs.Held.AsSpan(holding), runs.Height));

        var (cutBefore, cutAfter) = Split<T>(runs.Held[holding], within);
        return (Joined<T>(Holder(runs.Held.AsSpan(0, holding), runs.Height), cutBefore),
                Joined<T>(cutAfter, Holder(runs.Held.AsSpan(holding + 1), runs.Height)));
    }

    /// <summary>
    /// <paramref name="first"/> followed by <paramref name="then"/>, of whatever heights: the lower hung down the side of the higher that meets
    /// it, where they meet joined again, and what grows past a node's room split in two — so the tree stays as shallow as its parts allow.
    /// </summary>
    private static object? Joined<T>(object? first, object? then) where T : class
    {
        if (first is null) return then;
        if (then is null) return first;

        var met = Met<T>(first, then);
        return met.Length == 1 ? met[0] : Node(met, HeightOf(met[0]) + 1);
    }

    /// <summary>
    /// <paramref name="first"/> and <paramref name="then"/> joined, as one or two of the height of the higher of them — the leaves where they
    /// meet made one where they fit in one, and shared out evenly where either is less than half full.
    /// </summary>
    private static object[] Met<T>(object first, object then) where T : class
    {
        var (high, low) = (HeightOf(first), HeightOf(then));

        if (high == 0 && low == 0)
        {
            var (before, after) = (Unsafe.As<T[]>(first), Unsafe.As<T[]>(then));
            var length = before.Length + after.Length;
            if (length > RunLength && before.Length >= RunLength / 2 && after.Length >= RunLength / 2) return [first, then];

            var both = new T[length];
            before.CopyTo(both, 0);
            after.CopyTo(both, before.Length);
            if (length <= RunLength) return [both];

            var half = length / 2;
            return [both.AsSpan(0, half).ToArray(), both.AsSpan(half).ToArray()];
        }

        if (high == low)
        {
            var (left, right) = (Unsafe.As<ContentRuns>(first), Unsafe.As<ContentRuns>(then));
            var middle = Met<T>(left.Held[^1], right.Held[0]);
            return Housed([.. left.Held.AsSpan(0, left.Held.Length - 1), .. middle, .. right.Held.AsSpan(1)], high);
        }

        if (high > low)
        {
            var left = Unsafe.As<ContentRuns>(first);
            var middle = Met<T>(left.Held[^1], then);
            return Housed([.. left.Held.AsSpan(0, left.Held.Length - 1), .. middle], high);
        }

        var down = Unsafe.As<ContentRuns>(then);
        var met = Met<T>(first, down.Held[0]);
        return Housed([.. met, .. down.Held.AsSpan(1)], low);
    }

    /// <summary><paramref name="held"/> under one node of <paramref name="height"/>, or two of even size where one has no room for them all.</summary>
    private static object[] Housed(ReadOnlySpan<object> held, int height)
    {
        if (held.Length <= Fanout) return [Node(held, height)];

        var half = held.Length / 2;
        return [Node(held[..half], height), Node(held[half..], height)];
    }

    /// <summary>
    /// <paramref name="held"/> as a list holds it: a node holding one thing is that thing, and no more parts than a run holds are one array.
    /// </summary>
    private static object? Normal<T>(object? held) where T : class
    {
        while (held is ContentRuns { Held.Length: 1 } single) held = single.Held[0];

        if (held is ContentRuns runs && runs.Count <= RunLength)
        {
            var all = new T[runs.Count];
            CopyTo<T>(runs, all);
            return all;
        }

        return held;
    }

    // ── What is kept of a run ───────────────────────────────────────────────

    /// <summary>What <typeparamref name="TKeeping"/> keeps of everything <paramref name="held"/> holds — of a node, worked out once and kept on it.</summary>
    public static TKept KeptOf<T, TKeeping, TKept>(object? held)
        where T : class where TKeeping : IContentRunKeeping<T, TKept> where TKept : struct => held switch
    {
        null => TKeeping.Of([]),
        ContentRuns runs => KeptThrough<T, TKeeping, TKept>(runs)[^1],
        _ => TKeeping.Of(Unsafe.As<T[]>(held)),
    };

    /// <summary>What <typeparamref name="TKeeping"/> keeps of everything <paramref name="runs"/> holds up to and including each of what it holds — worked out once and kept on it.</summary>
    private static TKept[] KeptThrough<T, TKeeping, TKept>(ContentRuns runs)
        where T : class where TKeeping : IContentRunKeeping<T, TKept> where TKept : struct
    {
        if (runs.Kept is TKept[] known) return known;

        var through = new TKept[runs.Held.Length];
        through[0] = KeptOf<T, TKeeping, TKept>(runs.Held[0]);
        for (var at = 1; at < through.Length; at++) through[at] = TKeeping.Joined(through[at - 1], KeptOf<T, TKeeping, TKept>(runs.Held[at]));

        runs.Kept = through;
        return through;
    }

    /// <summary>What <typeparamref name="TKeeping"/> keeps of the parts of <paramref name="held"/> before <paramref name="index"/>.</summary>
    public static TKept KeptBefore<T, TKeeping, TKept>(object? held, int index)
        where T : class where TKeeping : IContentRunKeeping<T, TKept> where TKept : struct
    {
        var kept = TKeeping.Of([]);
        while (held is ContentRuns runs)
        {
            var at = runs.Holding(index);
            if (at > 0) kept = TKeeping.Joined(kept, KeptThrough<T, TKeeping, TKept>(runs)[at - 1]);

            index -= runs.StartOf(at);
            held = runs.Held[at];
        }

        return held is null ? kept : TKeeping.Joined(kept, TKeeping.Of(Unsafe.As<T[]>(held).AsSpan(0, index)));
    }

    /// <summary>
    /// Where among the parts of <paramref name="held"/> the first stands for which what <typeparamref name="TKeeping"/> keeps of it and every part
    /// before it is <paramref name="reached"/> — found going down through the runs, so only the runs on the way are asked — or how many there are
    /// where none is. What is kept must reach once and stay reached, as where a run ends in the source does.
    /// </summary>
    public static int FirstReaching<T, TKeeping, TKept>(object? held, Func<TKept, bool> reached)
        where T : class where TKeeping : IContentRunKeeping<T, TKept> where TKept : struct
    {
        var (kept, start) = (TKeeping.Of([]), 0);
        while (held is ContentRuns runs)
        {
            var through = KeptThrough<T, TKeeping, TKept>(runs);
            var at = 0;
            while (at < through.Length - 1 && !reached(TKeeping.Joined(kept, through[at]))) at++;
            if (at > 0) kept = TKeeping.Joined(kept, through[at - 1]);

            start += runs.StartOf(at);
            held = runs.Held[at];
        }

        if (held is null) return 0;

        var leaf = Unsafe.As<T[]>(held);
        for (var index = 0; index < leaf.Length; index++)
        {
            kept = TKeeping.Joined(kept, TKeeping.Of(leaf.AsSpan(index, 1)));
            if (reached(kept)) return start + index;
        }

        return start + leaf.Length;
    }

    /// <summary>
    /// Every part of <paramref name="held"/>, standing <paramref name="start"/> on, from <paramref name="from"/> on of which what
    /// <typeparamref name="TKeeping"/> keeps <paramref name="holds"/> — told to <paramref name="found"/> with where it stands; a run of which it does
    /// not is passed over whole.
    /// </summary>
    public static void Where<T, TKeeping, TKept>(object? held, int start, int from, Func<TKept, bool> holds, Action<int, T> found)
        where T : class where TKeeping : IContentRunKeeping<T, TKept> where TKept : struct
    {
        switch (held)
        {
            case null:
                return;
            case ContentRuns runs:
                for (var at = 0; at < runs.Held.Length; at++)
                {
                    var begins = start + runs.StartOf(at);
                    if (begins + CountOf(runs.Held[at]) <= from) continue;
                    if (runs.Held[at] is ContentRuns inner && !holds(KeptOf<T, TKeeping, TKept>(inner))) continue;

                    Where<T, TKeeping, TKept>(runs.Held[at], begins, from, holds, found);
                }

                return;
            default:
                var leaf = Unsafe.As<T[]>(held);
                for (var index = Math.Max(0, from - start); index < leaf.Length; index++)
                    if (holds(TKeeping.Of(leaf.AsSpan(index, 1)))) found(start + index, leaf[index]);

                return;
        }
    }

    // ── Telling two lists apart ─────────────────────────────────────────────

    /// <summary>
    /// Where among <paramref name="now"/> the parts from <paramref name="from"/>, <paramref name="count"/> of them, are not the very parts of
    /// <paramref name="was"/> standing <paramref name="by"/> further on — told to <paramref name="differs"/> in order until it answers false.
    /// A run of <paramref name="now"/> that is the very run <paramref name="was"/> holds there is passed over whole, so two lists one was made
    /// from the other by a change are told apart in the time it takes to reach what the change made again. False where it was stopped.
    /// </summary>
    public static bool Differing<T>(object? now, object? was, int from, int count, int by, Func<int, bool> differs) where T : class =>
        count <= 0 || now is null || Walked<T>(now, 0, was, from, from + count, by, differs);

    private static bool Walked<T>(object node, int start, object? was, int from, int to, int by, Func<int, bool> differs) where T : class
    {
        var end = start + CountOf(node);
        if (end <= from || start >= to) return true;

        // The very node the other list holds at the same place, standing as high: everything under it is the same.
        if (from <= start && end <= to && was is not null
            && ReferenceEquals(Over(was, start + by, HeightOf(node), out var stands), node) && stands == start + by)
            return true;

        if (node is ContentRuns runs)
        {
            for (var at = 0; at < runs.Held.Length; at++)
                if (!Walked<T>(runs.Held[at], start + runs.StartOf(at), was, from, to, by, differs)) return false;

            return true;
        }

        var leaf = Unsafe.As<T[]>(node);
        for (var index = Math.Max(start, from); index < Math.Min(end, to); index++)
        {
            var other = was is null ? null : was is ContentRuns wasRuns ? At<T>(wasRuns, index + by) : Unsafe.As<T[]>(was)[index + by];
            if (!ReferenceEquals(leaf[index - start], other) && !differs(index)) return false;
        }

        return true;
    }
}
