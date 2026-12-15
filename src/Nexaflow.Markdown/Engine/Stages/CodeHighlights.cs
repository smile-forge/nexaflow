using System.Collections.Generic;
using System.Linq;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Syntax;
using Nexaflow.Markdown.Engine.Code;
using System.Runtime.InteropServices;
using Nexaflow.Markdown.Lines;

namespace Nexaflow.Markdown.Engine.Stages;

/// <summary>
/// Colours a stretch of code's lines as its reading's syntax says (<see cref="CodeSyntax"/>) — what the grammar calls each part of each line, found
/// in all of the reading, so a string or a comment running in from the stretch before, or on past this one, is coloured as the one thing it is —
/// and groups them as the grammar nests them (<see cref="LineGroups"/>): each block it can fold — a declaration, a body — holding its lines and the
/// blocks inside it, and the lines between in runs.
///
/// <para>
/// Slow, so the engine finds it away from the thread that lays content out (<see cref="ISlowStage"/>) and keeps it by the version of
/// the reading and where the stretch stands in it. Until it lands, the stretch is coloured as it was last found, moved along by every
/// change since, and grouped as it was.
/// </para>
/// <para>
/// <strong>Followed, not worked over again.</strong> Told what the parse read again (<see cref="SyntaxChange"/>), it colours only the lines read
/// again and puts them where the lines they replace stood (<see cref="LineGroups.Followed"/>); every other line, and every group the change did not
/// reach, is the very one it made last — and it keeps where the stretch was touched since what was found last landed. When what is found lands, it
/// colours again only what was touched since and what the parse found otherwise since the colours last landed, each line coloured as it was
/// staying the very line; and it groups again only inside the innermost group each of those stays within — one whose own block the grammar still
/// folds, and no fold reaches across — as far as the blocks reaching it there. A stretch whose colours did not land from the parse the one landing
/// follows from is coloured and grouped again whole, each line that comes out as it was still the line it was.
/// </para>
/// </summary>
/// <param name="syntax">The reading's syntax, at the version the stretch is of.</param>
/// <param name="at">Where the stretch starts among the reading's own characters.</param>
/// <param name="memory">What this keeps of what it made of each tree, to follow the next from.</param>
internal sealed class CodeHighlights(CodeSyntax syntax, int at, StageMemory? memory = null) : ISlowStage
{
    /// <summary>What it keeps of each tree it is handed is kept under this.</summary>
    private static readonly object Kept = new();

    public string Name => "code:highlights";

    public object? Basis { get; } = (syntax, at);

    public object? TakesTurnsWith => syntax.TakesTurnsWith;

    public object? Find(ContentNode tree) => syntax.Find(at, at + tree.Width);

    public ContentNode Apply(ContentNode tree, object found) => this.Apply(tree, found, null).Tree;

    public ContentNode Meanwhile(ContentNode tree) => this.Meanwhile(tree, null).Tree;

    public StagedTree Meanwhile(ContentNode tree, SyntaxChange? change)
    {
        var made = memory?.Recalled<Highlighted>(Kept, tree) ?? this.Followed(tree, change, null) ?? this.Whole(tree, null);
        memory?.Keep(Kept, tree, made);

        return new StagedTree(made.Tree, made.Change);
    }

    public StagedTree Apply(ContentNode tree, object found, SyntaxChange? change)
    {
        var code = (CodeFound)found;
        var was = memory?.Recalled<Highlighted>(Kept, tree);
        if (ReferenceEquals(was?.Landed, code)) return new StagedTree(was!.Tree, was.Change);

        var followed = was ?? this.Followed(tree, change, code);
        var made = followed is null ? this.Whole(tree, code) : this.Landed(followed, code);
        memory?.Keep(Kept, tree, made);

        return new StagedTree(made.Tree, made.Change);
    }

    /// <summary>
    /// What this makes of <paramref name="tree"/>, followed from what it made of the tree <paramref name="change"/> was made from: the lines read
    /// again coloured as <paramref name="found"/> says — or, where nothing has landed, as the reading was last found coloured — and put where the
    /// lines they replace stood, and where they stand kept as touched. Null where it kept nothing of that tree, or the change cannot be followed.
    /// </summary>
    private Highlighted? Followed(ContentNode tree, SyntaxChange? change, CodeFound? found)
    {
        if (memory is null || change is null || memory.Recalled<Highlighted>(Kept, change.Before) is not { } was) return null;

        var staged = LineGroups.Followed(tree, change, change.Before, was.Tree, (line, start) => this.Dressed(line, start, found));
        if (staged is not { Change: { } made } followed) return null;

        return new Highlighted(followed.Tree, made, was.Touched is null ? null : Touched(was.Touched, change, tree), was.ColouredAt, null);
    }

    /// <summary>
    /// <paramref name="tree"/>'s lines coloured as <paramref name="found"/> says — or, where nothing has landed, as the reading was last found coloured —
    /// and grouped as the grammar's blocks are, every line and group made afresh.
    /// </summary>
    private Highlighted Whole(ContentNode tree, CodeFound? found)
    {
        var count = LineGroups.Lines(tree.Children);
        if (count > 0 && LineGroups.Groups(tree.Children[0])) return new Highlighted(tree, null, null, null, null);

        var lines = new ContentNode[count];
        for (var index = 0; index < count; index++) lines[index] = tree.Children[index];

        var coloured = CodeParser.Coloured(lines, at, found?.Spans ?? syntax.Known(at, at + tree.Width));
        var groups = LineGroups.Grouped(coloured, this.Blocks(coloured, 0, tree.Width, found?.Of ?? syntax), inBlock: false);
        for (var index = count; index < tree.Children.Count; index++) groups.Add(tree.Children[index]);

        return new Highlighted(tree.With(ContentList.Of<ContentNode>(CollectionsMarshal.AsSpan(groups))), null, found is null ? null : [], found?.Of.Version, found);
    }

    /// <summary>
    /// <paramref name="was"/> with what <paramref name="found"/> says landed: what was touched since the colours last landed, and what the parse found
    /// otherwise since, coloured again and grouped again inside the innermost group holding it — all of it, where those colours did not land from the
    /// parse this one follows.
    /// </summary>
    private Highlighted Landed(Highlighted was, CodeFound found)
    {
        var tree = was.Tree;
        var regions = this.Regions(was, found, tree.Width);

        foreach (var region in regions) tree = this.Regrouped(tree, region, regions, found);

        return new Highlighted(tree, null, [], found.Of.Version, found);
    }

    /// <summary>
    /// Where the stretch is coloured and grouped again as <paramref name="found"/> lands — counted from its start, in order, none touching the next,
    /// none empty: what was touched since the colours last landed, and what every parse since found otherwise; all of it, where what the parses
    /// since found is not known.
    /// </summary>
    private List<(int Start, int End)> Regions(Highlighted was, CodeFound found, int width)
    {
        if (width == 0) return [];
        if (was.Touched is null || was.ColouredAt is not { } coloured || found.Of.ChangedSince(coloured) is not { } changed) return [(0, width)];

        var regions = new List<(int Start, int End)>();
        foreach (var (start, end) in was.Touched) Into(regions, start, end, width);
        foreach (var (start, end) in changed)
            if (end >= at && start <= at + width) Into(regions, start - at, end - at, width);

        regions.Sort();

        var merged = new List<(int Start, int End)>();
        foreach (var region in regions)
            if (merged.Count > 0 && merged[^1].End >= region.Start) merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, region.End));
            else merged.Add(region);

        return merged;

        // An empty stretch — lines taken out — still reaches the line it stands at.
        static void Into(List<(int Start, int End)> into, int start, int end, int width)
        {
            var from = Math.Clamp(start, 0, width - 1);
            into.Add((from, Math.Clamp(Math.Max(end, from + 1), from + 1, width)));
        }
    }

    /// <summary>
    /// <paramref name="tree"/> with <paramref name="region"/> coloured and grouped again: found from the top down to the innermost group holding all of
    /// it that it can be grouped again inside of (<see cref="Holds"/>), and there, the groups and lines reaching it — and as far as every block reaching
    /// them there reaches — coloured where any of <paramref name="regions"/> reaches a line, and grouped again; every group holding them made again
    /// with them, and nothing else.
    /// </summary>
    private ContentNode Regrouped(ContentNode tree, (int Start, int End) region, List<(int Start, int End)> regions, CodeFound found)
    {
        var width = tree.Width;
        var path = new List<(ContentNode Holder, int Index)>();
        var (holder, start) = (tree, 0);
        int first, last, count;

        while (true)
        {
            var children = holder.Children;
            count = ReferenceEquals(holder, tree) ? LineGroups.Lines(children) : children.Count;
            if (count == 0) return tree;

            first = Math.Min(LineGroups.Holding(children, region.Start - start), count - 1);
            last = Math.Min(LineGroups.Holding(children, region.End - 1 - start), count - 1);

            if (first == last && LineGroups.Groups(children[first]))
            {
                var from = start + LineGroups.Start(children, first);
                if (this.Holds(children[first], from, width, found.Of))
                {
                    path.Add((holder, first));
                    (holder, start) = (children[first], from);
                    continue;
                }
            }

            break;
        }

        var top = ReferenceEquals(holder, tree);
        (first, last) = this.Widened(holder, start, count, first, last, top, width, found.Of);

        var lines = new List<ContentNode>();
        for (var index = first; index <= last; index++) LineGroups.LinesOf(holder.Children[index], lines);

        var begins = start + LineGroups.Start(holder.Children, first);
        var span = CollectionsMarshal.AsSpan(lines);
        var made = CodeParser.Coloured(span, at + begins, found.Spans, Recolouring(span, begins, regions));

        // A run holds lines alone; anywhere else, the lines are grouped as the blocks among them are — but for the block holding them, where they are all of it.
        List<ContentNode> regrouped;
        if (holder.Kind == LineKinds.Run) regrouped = [.. made];
        else
        {
            var blocks = this.Blocks(made, begins, width, found.Of);
            if (!top && first == 0 && last == count - 1) blocks.RemoveAll(block => block.First == 0 && block.Last == made.Length - 1);

            regrouped = LineGroups.Grouped(made, blocks, inBlock: !top);
        }

        var now = holder.With(holder.Children.Spliced(first, last - first + 1, CollectionsMarshal.AsSpan(regrouped)));
        for (var step = path.Count - 1; step >= 0; step--)
        {
            var (up, index) = path[step];
            now = up.With(up.Children.With(index, now));
        }

        return now;
    }

    /// <summary>
    /// Whether what changed inside <paramref name="group"/>, standing from <paramref name="start"/>, can be grouped again inside it: no block the grammar
    /// folds reaching across its edge; for a block, its own block — from its first line to its last — still one the grammar folds; for a run, no block
    /// of more than one line inside it.
    /// </summary>
    private bool Holds(ContentNode group, int start, int width, CodeSyntax of)
    {
        var end = start + group.Width;
        var (firstEnd, lastStart) = (start + First(group).Width, end - Last(group).Width);
        var block = group.Kind == LineKinds.Block;
        var own = !block;

        foreach (var (from, to) in this.Clipped(of, start, end, width))
        {
            if (from <= start && to >= end) continue;
            if (from < start || to > end) return false;

            if (block) own |= from < firstEnd && to > lastStart;
            else if (Spans(group, start, from, to)) return false;
        }

        return own;
    }

    /// <summary>Whether the stretch from <paramref name="from"/> to <paramref name="to"/> reaches over more than one of <paramref name="run"/>'s lines, the run standing from <paramref name="start"/>.</summary>
    private static bool Spans(ContentNode run, int start, int from, int to)
    {
        var lines = run.Children;
        return LineGroups.Holding(lines, from - start) != LineGroups.Holding(lines, Math.Max(to - 1, from) - start);
    }

    /// <summary>
    /// <paramref name="first"/> to <paramref name="last"/> of <paramref name="holder"/>'s first <paramref name="count"/> parts, standing from
    /// <paramref name="start"/>, widened as far as every block the grammar folds reaching them reaches among them — but, inside a group, a block
    /// holding it or its own.
    /// </summary>
    private (int First, int Last) Widened(ContentNode holder, int start, int count, int first, int last, bool top, int width, CodeSyntax of)
    {
        var children = holder.Children;
        var end = start + LineGroups.Start(children, count);
        var (firstEnd, lastStart) = (start + First(holder).Width, end - Last(holder).Width);

        for (var grown = true; grown;)
        {
            grown = false;
            var (from, to) = (start + LineGroups.Start(children, first), start + LineGroups.Start(children, last + 1));

            foreach (var (low, high) in this.Clipped(of, from, to, width))
            {
                if (!top && ((low <= start && high >= end) || (holder.Kind == LineKinds.Block && low < firstEnd && high > lastStart))) continue;

                var wider = Math.Min(LineGroups.Holding(children, Math.Max(low, start) - start), count - 1);
                var further = Math.Min(LineGroups.Holding(children, Math.Min(high, end) - 1 - start), count - 1);
                if (wider < first || further > last) (first, last, grown) = (Math.Min(first, wider), Math.Max(last, further), true);
            }
        }

        return (first, last);
    }

    /// <summary>What <paramref name="of"/> can fold reaching the stretch from <paramref name="start"/> to <paramref name="end"/>, counted from this stretch's start and cut at its edges, <paramref name="width"/> long.</summary>
    private IEnumerable<(int Start, int End)> Clipped(CodeSyntax of, int start, int end, int width)
    {
        foreach (var (from, to) in of.Folds(at + start, at + end))
        {
            var (low, high) = (Math.Max(from - at, 0), Math.Min(to - at, width));
            if (high > low) yield return (low, high);
        }
    }

    /// <summary>The first line <paramref name="node"/> holds, or the line itself.</summary>
    private static ContentNode First(ContentNode node)
    {
        while (LineGroups.Groups(node) && node.Children.Count > 0) node = node.Children[0];
        return node;
    }

    /// <summary>The last line <paramref name="node"/> holds, or the line itself.</summary>
    private static ContentNode Last(ContentNode node)
    {
        while (LineGroups.Groups(node) && node.Children.Count > 0) node = node.Children[^1];
        return node;
    }

    /// <summary>Which of <paramref name="lines"/>, standing one after another from <paramref name="start"/>, are coloured again: those any of <paramref name="regions"/> reaches.</summary>
    private static Func<int, bool> Recolouring(ReadOnlySpan<ContentNode> lines, int start, List<(int Start, int End)> regions)
    {
        var picked = new bool[lines.Length];
        var from = start;

        for (var index = 0; index < lines.Length; index++)
        {
            var to = from + Math.Max(lines[index].Width, 1);
            foreach (var (low, high) in regions)
                if (from < high && low < to) picked[index] = true;

            from += lines[index].Width;
        }

        return index => picked[index];
    }

    /// <summary><paramref name="line"/>, read again and standing at <paramref name="start"/> in the stretch, coloured as <paramref name="found"/> says — or as the reading was last found coloured.</summary>
    private ContentNode Dressed(ContentNode line, int start, CodeFound? found)
    {
        var (from, to) = (at + start, at + start + line.Width);
        var spans = found is null ? syntax.Known(from, to) : found.Spans;

        var own = new List<HighlightSpan>();
        foreach (var span in spans)
            if (span.Start < to && span.Start + span.Length > from) own.Add(span with { Start = span.Start - from });

        return CodeParser.Line(line.Print(), CollectionsMarshal.AsSpan(own), line);
    }

    /// <summary>
    /// The blocks the grammar folds among <paramref name="lines"/>, standing one after another from <paramref name="start"/> in the stretch, as
    /// <paramref name="of"/> says, each cut at the stretch's edges and lying among those lines: each by its first and last line, in order of the
    /// first and then the widest first.
    /// </summary>
    private List<(int First, int Last)> Blocks(ReadOnlySpan<ContentNode> lines, int start, int width, CodeSyntax of)
    {
        var starts = new int[lines.Length + 1];
        starts[0] = start;
        for (var index = 0; index < lines.Length; index++) starts[index + 1] = starts[index] + lines[index].Width;

        var end = starts[lines.Length];
        var blocks = new List<(int First, int Last)>();

        foreach (var (from, to) in this.Clipped(of, start, end, width))
        {
            if (from < start || to > end) continue;

            var (first, last) = (Line(starts, lines.Length, from), Line(starts, lines.Length, to - 1));
            if (last > first) blocks.Add((first, last));
        }

        blocks.Sort(static (a, b) => a.First != b.First ? a.First.CompareTo(b.First) : b.Last.CompareTo(a.Last));
        return blocks;
    }

    /// <summary>Which of the <paramref name="count"/> lines starting at <paramref name="starts"/> holds <paramref name="offset"/>.</summary>
    private static int Line(int[] starts, int count, int offset)
    {
        var (low, high) = (0, count - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (starts[middle] <= offset) low = middle;
            else high = middle - 1;
        }

        return low;
    }

    /// <summary>
    /// <paramref name="touched"/> — where the tree <paramref name="change"/> was made from was touched — moved along by the change to where it stands in
    /// <paramref name="tree"/>, with every line the change read again: in order, each touching the next joined.
    /// </summary>
    private static List<(int Start, int End)> Touched(IReadOnlyList<(int Start, int End)> touched, SyntaxChange change, ContentNode tree)
    {
        var (was, now) = (change.Before.Children, tree.Children);
        var splices = new List<(int WasStart, int WasEnd, int Start, int End)>(change.Children.Count);

        foreach (var line in change.Children)
            splices.Add((LineGroups.Start(was, line.At), LineGroups.Start(was, line.At + line.Removed), LineGroups.Start(now, line.At), LineGroups.Start(now, line.At + line.Inserted)));

        var moved = new List<(int Start, int End)>(touched.Count + splices.Count);
        foreach (var (start, end) in touched) moved.Add((Through(start, splices, end: false), Through(end, splices, end: true)));
        foreach (var splice in splices) moved.Add((splice.Start, splice.End));

        moved.Sort();

        var joined = new List<(int Start, int End)>(moved.Count);
        foreach (var range in moved)
            if (joined.Count > 0 && joined[^1].End >= range.Start) joined[^1] = (joined[^1].Start, Math.Max(joined[^1].End, range.End));
            else joined.Add(range);

        return joined;
    }

    /// <summary>Where <paramref name="offset"/>, before the change <paramref name="splices"/> says, stands after it: an edge inside what it read again moved to that edge of what it read.</summary>
    private static int Through(int offset, List<(int WasStart, int WasEnd, int Start, int End)> splices, bool end)
    {
        var by = 0;

        foreach (var splice in splices)
        {
            if (offset < splice.WasStart) return offset + by;
            if (offset <= splice.WasEnd) return end ? splice.End : splice.Start;

            by = splice.End - splice.WasEnd;
        }

        return offset + by;
    }

    /// <summary>
    /// What this made of a tree: the tree, its lines coloured and grouped; what it changed of what it made of the tree before, where it followed one;
    /// where it was touched since what was found last landed — all of it, where null; the version whose finding coloured everything else; and the
    /// finding it landed, if it landed one.
    /// </summary>
    private sealed record Highlighted(ContentNode Tree, SyntaxChange? Change, IReadOnlyList<(int Start, int End)>? Touched, int? ColouredAt, CodeFound? Landed);
}
