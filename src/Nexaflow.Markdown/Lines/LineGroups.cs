using System.Runtime.InteropServices;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Lines;

/// <summary>
/// The lines of a stretch read line by line, grouped: into the blocks its language says belong together — a declaration, a body, nested as
/// the language nests them (<see cref="LineKinds.Block"/>) — and every run of lines no block holds into runs of at most <see cref="RunLength"/>
/// (<see cref="LineKinds.Run"/>). A stretch's own parts are groups alone; a block holds its lines, and runs of them where it holds many. Every
/// group names no place of its own, so a group a change did not reach is the very group wherever the change moves it, and whatever keeps
/// something of a group — its laying — keeps it by the group.
///
/// <para>
/// <strong>Followed, not grouped again.</strong> Told what a change made again among the lines (<see cref="Followed"/>), the lines it made are put
/// where the first line it took out stood, in that line's group, the lines it took out are taken out of theirs, and a run grown past twice its
/// length is cut in runs again: every other group is the group it was, so a keystroke makes again the group it was typed in and the groups
/// holding it. Where the blocks themselves changed is the language's to say, and it groups those lines again when it can (<see cref="Grouped"/>).
/// </para>
/// </summary>
public static class LineGroups
{
    /// <summary>How many lines a run holds at most when it is made; a run is cut in runs again once it holds more than twice as many.</summary>
    public const int RunLength = 32;

    /// <summary>Whether <paramref name="node"/> is a group of lines.</summary>
    public static bool Groups(ContentNode node) => node.Kind is LineKinds.Block or LineKinds.Run;

    /// <summary>
    /// <paramref name="tree"/> — a stretch's top holding its lines as read — with its lines grouped, <paramref name="blocks"/> saying which lines
    /// belong together, by the first and last of each, in order of the first and then the widest first; what stands after its lines stays after
    /// its groups. A tree grouped already is handed back.
    /// </summary>
    public static ContentNode Grouped(ContentNode tree, IReadOnlyList<(int First, int Last)> blocks)
    {
        var children = tree.Children;
        var count = Lines(children);
        if (count < children.Count && Groups(children[count])) return tree;

        var lines = new ContentNode[count];
        for (var at = 0; at < count; at++) lines[at] = children[at];

        var groups = Grouped(lines, blocks);
        for (var at = count; at < children.Count; at++) groups.Add(children[at]);

        return tree.With(ContentList.Of<ContentNode>(CollectionsMarshal.AsSpan(groups)));
    }

    /// <summary>
    /// <paramref name="lines"/> grouped: each block <paramref name="blocks"/> says — by the first and last line of each, in order of the first and then
    /// the widest first — holding its lines and the blocks inside it, and the lines no block holds in runs, or, <paramref name="inBlock"/> — lines a
    /// block holds — as they stand where few. A block reaching past the lines, or past the block holding it, holding one line, or — inside another —
    /// the very lines of the one holding it, is no block.
    /// </summary>
    public static List<ContentNode> Grouped(ReadOnlySpan<ContentNode> lines, IReadOnlyList<(int First, int Last)> blocks, bool inBlock = false)
    {
        var groups = new List<ContentNode>();
        var next = 0;
        Group(lines, 0, lines.Length, blocks, ref next, runs: !inBlock, nested: false, groups);

        return groups;
    }

    /// <summary>
    /// What <paramref name="change"/> — what a parse made again among <paramref name="was"/>'s lines to read <paramref name="tree"/>'s — makes of
    /// <paramref name="made"/>, the groups <paramref name="was"/>'s lines were in: each line it made, as <paramref name="dress"/> makes it of the
    /// line read and where among <paramref name="tree"/>'s characters it starts, put where the first line it took out stood; each line it took out
    /// taken out; every other group the very group it was. Told as the run of the top's own parts it made again. Null where it cannot be followed —
    /// <paramref name="made"/> is not grouped, or the change is not lines made again.
    /// </summary>
    public static StagedTree? Followed(ContentNode tree, SyntaxChange change, ContentNode was, ContentNode made, Func<ContentNode, int, ContentNode> dress)
    {
        var count = Lines(made.Children);
        if (count == 0 || !Groups(made.Children[0])) return null;

        var groups = made.Children.Slice(0, count);

        var (wasLines, nowLines) = (was.Children, tree.Children);
        var (low, high) = (int.MaxValue, -1);

        // Where each change reaches among the groups, found before any is followed — so each says the groups as they stood.
        var reaches = new (int At, int Removed, int First, int Last)[change.Children.Count];
        for (var index = 0; index < change.Children.Count; index++)
        {
            var line = change.Children[index];
            if (line.Within is not null) return null;

            var at = Start(wasLines, line.At);
            var removed = Start(wasLines, line.At + line.Removed) - at;

            // Lines taken out that stand for nothing — the one empty line an empty stretch is — cannot be found by where they stand.
            if (line.Removed > 0 && removed == 0) return null;

            var first = Holding(groups, at);
            var last = removed > 0 ? Holding(groups, at + removed - 1) : first;
            reaches[index] = (at, removed, first, last);
            (low, high) = (Math.Min(low, first), Math.Max(high, last));
        }

        // From the last, so where each change before it reaches still stands where it stood.
        for (var index = change.Children.Count - 1; index >= 0; index--)
        {
            var line = change.Children[index];
            var (at, removed, _, _) = reaches[index];

            var start = Start(nowLines, line.At);
            var put = new ContentNode[line.Inserted];
            var width = 0;

            for (var each = 0; each < put.Length; each++)
            {
                put[each] = dress(nowLines[line.At + each], start + width);
                width += put[each].Width;
            }

            if (Put(groups, at, put, Level.Top) is not { } with) return null;
            if (Taken(with, at + width, at + width + removed) is not { } without) return null;

            groups = without;
        }

        if (groups.Count == 0) return null;

        var grown = groups.Count - count;

        // What follows the lines — what says the stretch carries on — is the one the tree read holds.
        var read = Lines(tree.Children);
        var parts = read == tree.Children.Count ? groups : groups.Concat(tree.Children.Slice(read, tree.Children.Count - read));

        return new StagedTree(tree.With(parts), new SyntaxChange(made, [ChildChange.Spliced(low, high - low + 1, high - low + 1 + grown)]));
    }

    /// <summary>Every line <paramref name="node"/> holds — a group's, in order, or the line itself — added to <paramref name="into"/>.</summary>
    public static void LinesOf(ContentNode node, List<ContentNode> into)
    {
        if (!Groups(node))
        {
            into.Add(node);
            return;
        }

        foreach (var child in node.Children) LinesOf(child, into);
    }

    /// <summary>How many of <paramref name="children"/> are lines or groups of them, from the first: what stands after them says the stretch carries on.</summary>
    public static int Lines(ContentList<ContentNode> children)
    {
        var at = children.Count;
        while (at > 0 && children[at - 1].IsDerived) at--;

        return at;
    }

    /// <summary>Where the child at <paramref name="index"/> of <paramref name="children"/> starts, counted from the first — where they end, past them.</summary>
    public static int Start(ContentList<ContentNode> children, int index) =>
        index == 0 ? 0 : index >= children.Count ? children.Kept<ContentFlow, ContentFlow>().Width : children.KeptBefore<ContentFlow, ContentFlow>(index).Width;

    /// <summary>Which of <paramref name="children"/> holds the character at <paramref name="offset"/> — the last, at or past their end.</summary>
    public static int Holding(ContentList<ContentNode> children, int offset) =>
        Math.Min(children.FirstReaching<ContentFlow, ContentFlow>(flow => flow.Width > offset), children.Count - 1);

    /// <summary>Where lines are put: among a stretch's own parts, which are groups alone; in a run; or in a block.</summary>
    private enum Level
    {
        Top,
        Run,
        Block,
    }

    /// <summary>
    /// <paramref name="children"/> with <paramref name="lines"/> put in at <paramref name="at"/>: before the line standing there, in the innermost
    /// group holding it — after the last line, past them all — a run grown past twice its length cut in runs again. Null where no line stands there.
    /// </summary>
    private static ContentList<ContentNode>? Put(ContentList<ContentNode> children, int at, ContentNode[] lines, Level level)
    {
        if (lines.Length == 0) return children;
        if (children.Count == 0) return level == Level.Run ? ContentList.Of<ContentNode>(lines) : ContentList.Of<ContentNode>(CollectionsMarshal.AsSpan(Runs(lines)));

        var index = children.FirstReaching<ContentFlow, ContentFlow>(flow => flow.Width > at);
        var past = index == children.Count;
        if (past) index--;

        var child = children[index];
        var start = Start(children, index);

        if (!Groups(child))
        {
            if (!past && start != at) return null;

            var put = level == Level.Run || lines.Length <= RunLength && level == Level.Block ? lines : Runs(lines).ToArray();
            return children.Spliced(past ? index + 1 : index, 0, put);
        }

        var inner = child.Kind == LineKinds.Run ? Level.Run : Level.Block;
        if (Put(child.Children, at - start, lines, inner) is not { } inside) return null;

        if (inner == Level.Run && inside.Count > 2 * RunLength)
        {
            return children.Spliced(index, 1, CollectionsMarshal.AsSpan(Runs(inside.ToArray())));
        }

        return children.With(index, child.With(inside));
    }

    /// <summary>
    /// <paramref name="children"/> with every line standing from <paramref name="from"/> up to <paramref name="to"/> taken out, and every group
    /// left holding none — null where a line stands only partly there.
    /// </summary>
    private static ContentList<ContentNode>? Taken(ContentList<ContentNode> children, int from, int to)
    {
        if (from >= to) return children;

        var first = children.FirstReaching<ContentFlow, ContentFlow>(flow => flow.Width > from);
        var start = Start(children, first);
        var kept = new List<ContentNode>();
        var index = first;

        for (; index < children.Count && start < to; index++)
        {
            var child = children[index];
            var end = start + child.Width;

            if (start >= from && end <= to)
            {
                start = end;
                continue;
            }

            if (!Groups(child) || Taken(child.Children, Math.Max(from, start) - start, Math.Min(to, end) - start) is not { } inside) return null;
            if (inside.Count > 0) kept.Add(child.With(inside));

            start = end;
        }

        return children.Spliced(first, index - first, CollectionsMarshal.AsSpan(kept));
    }

    /// <summary>
    /// The lines from <paramref name="from"/> up to <paramref name="to"/> of <paramref name="lines"/> grouped into <paramref name="into"/>: a block
    /// opening at a line, inside them, holding its lines grouped in turn; every run of lines between in runs — or, unless <paramref name="runs"/>, as
    /// they stand where few. Where <paramref name="nested"/> — they are a block's own lines — a block of the very same lines is no block.
    /// </summary>
    private static void Group(ReadOnlySpan<ContentNode> lines, int from, int to, IReadOnlyList<(int First, int Last)> blocks, ref int next, bool runs,
                              bool nested, List<ContentNode> into)
    {
        var (loose, at) = (from, from);

        while (at < to)
        {
            // A block opening before this line, reaching past what holds it, holding one line or the very lines holding it, is no block here.
            while (next < blocks.Count && (blocks[next].First < at
                                           || blocks[next].First == at && (blocks[next].Last >= to || blocks[next].Last <= at
                                                                           || nested && blocks[next].First == from && blocks[next].Last == to - 1)))
                next++;

            if (next >= blocks.Count || blocks[next].First != at)
            {
                at++;
                continue;
            }

            Loose(lines[loose..at], runs, into);

            var block = blocks[next++];
            var inside = new List<ContentNode>();
            Group(lines, at, block.Last + 1, blocks, ref next, runs: false, nested: true, inside);
            into.Add(ContentNode.OriginBranch(LineKinds.Block, ContentList.Of<ContentNode>(CollectionsMarshal.AsSpan(inside))));

            at = loose = block.Last + 1;
        }

        Loose(lines[loose..to], runs, into);
    }

    /// <summary><paramref name="lines"/>, which no block holds, added to <paramref name="into"/>: in runs where <paramref name="runs"/> says or where many, otherwise as they stand.</summary>
    private static void Loose(ReadOnlySpan<ContentNode> lines, bool runs, List<ContentNode> into)
    {
        if (lines.Length == 0) return;

        if (!runs && lines.Length <= RunLength)
        {
            foreach (var line in lines) into.Add(line);
            return;
        }

        into.AddRange(Runs(lines));
    }

    /// <summary><paramref name="lines"/> in runs of as near the same length as can be, none longer than <see cref="RunLength"/>.</summary>
    private static List<ContentNode> Runs(ReadOnlySpan<ContentNode> lines)
    {
        var count = (lines.Length + RunLength - 1) / RunLength;
        var runs = new List<ContentNode>(count);

        for (var (run, from) = (0, 0); run < count; run++)
        {
            var length = lines.Length / count + (run < lines.Length % count ? 1 : 0);
            runs.Add(ContentNode.OriginBranch(LineKinds.Run, ContentList.Of(lines.Slice(from, length))));
            from += length;
        }

        return runs;
    }
}
