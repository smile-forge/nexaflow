using System.Text;
using System.Runtime.CompilerServices;

namespace Nexaflow.Markdown.Ast;

/// <summary>
/// One part of a piece of content, with where it sits and what holds it.
///
/// <para>
/// <see cref="ContentNode"/> deliberately knows neither: it owns its text and nothing else, so a subtree
/// can be moved without a position going stale and shared without a parent pointer being wrong. Both
/// facts are wanted often enough to be worked out once per reading rather than per question, and this is
/// where they are kept — a positioned view over an unpositioned tree, thrown away and rebuilt when the
/// source changes, which is the only time either could be wrong.
/// </para>
/// </summary>
public sealed class ContentPart : ISourcePart
{
    /// <summary>
    /// Its parts, each made the first time anything asks for it (<see cref="ChildAt"/>), or all of them when anything asks for them all
    /// (<see cref="ChildParts"/>): a reading is made for every unit worked over or laid, and most of what it holds — the words of every line a
    /// keystroke did not touch, every block a kept layout is not walked down through — nothing ever asks about. A part holding no more than a run's
    /// length of parts keeps them in an array; one holding more, in <see cref="PartSlots"/>, which makes room only on the way down to one asked for.
    /// </summary>
    private object? _children;

    /// <summary>Every one of its parts, once all have been made (<see cref="_allMade"/>).</summary>
    private ContentList<ContentPart> _made;

    /// <summary>
    /// Where each of its parts begins, worked out in one walk the first time one part alone is asked for — for a part holding no more than a run's
    /// length of them. Where one of a longer list begins is asked of what its runs keep (<see cref="ContentFlow"/>).
    /// </summary>
    private int[]? _starts;

    /// <summary>Whether every one of its parts has been made, so asking for them all again is answered without looking at any.</summary>
    private volatile bool _allMade;

    /// <summary>How far along the source the offsets of the origin holding it count from, which its own offset is placed by.</summary>
    private readonly int _shift;

    /// <summary>The span this part reports instead of its own, or nothing where it was written.</summary>
    private readonly int? _derived;

    private ContentPart(ContentNode node, int start, ContentPart? parent, int? derived, int shift, int order = 0)
    {
        this.Order = order;

        // A piece the parser said the place of stands for those characters wherever it hangs, which is what lets the very
        // node a reader types in hang under something derived rather than a copy of its text.
        var stood = node.Offset is { } offset ? offset + shift : (int?)null;

        // Anything derived, and everything under it that says no place of its own, stands for no source: it begins where
        // the piece it was hung under begins and is no characters long, which is the only answer that keeps a part's
        // span and what it prints as the same thing. Selecting the whole of what it explains still works
        // — the piece drawn from it carries the *written* part, which does have a span.
        var inherited = stood is not null
            ? null
            : derived ?? (node.Role is Roles.Derived or Roles.Supplied && parent is not null
                ? parent.Start
                : (int?)null);

        this.Node = node;
        this.Parent = parent;
        this._derived = inherited;
        this.Start = stood ?? inherited ?? start;
        this._shift = shift;
    }

    /// <summary>Its parts, each placed after the one before — made once, on first asking, whichever thread asks.</summary>
    private ContentList<ContentPart> ChildParts()
    {
        if (this._allMade) return this._made;

        var node = this.Node;
        var count = node.Children.Count;
        var all = new ContentPart[count];

        // All of them at once, made in the one walk that finds where each begins.
        var (at, shift) = (this.Start, this.ChildShift);
        var index = 0;
        foreach (var child in node.Children)
        {
            all[index] = this.Slot(index) ?? this.Placed(index, new ContentPart(child, at, this, this._derived, shift, index));
            if (this._derived is null) at = (child.Offset is { } begins ? begins + shift : at) + child.Width;
            index++;
        }

        this._made = all;
        this._allMade = true;
        return this._made;
    }

    /// <summary>
    /// Its part at <paramref name="index"/>, made alone: the way down to one part — a kept layout finding what it was drawn from in the reading
    /// as it now stands — makes that part and no other of its parent's.
    /// </summary>
    public ContentPart ChildAt(int index) =>
        this.Slot(index) ?? this.Placed(index, new ContentPart(this.Node.Children[index], this.StartAt(index), this, this._derived, this.ChildShift, index));

    /// <summary>How many parts it holds.</summary>
    public int ChildCount => this.Node.Children.Count;

    /// <summary>
    /// Where its part at <paramref name="index"/> begins and how many characters it stands for — worked out as the part itself works them out, from where
    /// each begins, without making it.
    /// </summary>
    public (int Start, int Length) ChildSpan(int index)
    {
        var child = this.Node.Children[index];
        var stood = child.Offset is { } begins ? begins + this.ChildShift : (int?)null;
        var inherited = stood is not null ? null : this._derived ?? (child.Role is Roles.Derived or Roles.Supplied ? this.Start : (int?)null);

        return (stood ?? inherited ?? this.StartAt(index), inherited is null ? child.Width : 0);
    }

    /// <summary>
    /// Where the first and the last of its parts reaching into <paramref name="from"/>…<paramref name="to"/> stand among them — found by where each
    /// begins, in halves, making none of them — an empty range, the last before the first, where none does.
    /// </summary>
    public (int First, int Last) Reaching(int from, int to)
    {
        var children = this.Node.Children;
        var count = children.Count;

        var (low, high) = (0, count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (this.StartAt(middle) + children[middle].Width < from) low = middle + 1;
            else high = middle;
        }

        var first = low;
        high = count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (this.StartAt(middle) <= to) low = middle + 1;
            else high = middle;
        }

        return (first, low - 1);
    }

    /// <summary>Its part at <paramref name="index"/>, where it has been made.</summary>
    private ContentPart? Slot(int index) =>
        this.Held() switch
        {
            ContentPart?[] slots => Volatile.Read(ref slots[index]),
            var slots => Unsafe.As<PartSlots>(slots).At(index),
        };

    /// <summary><paramref name="part"/> kept as its part at <paramref name="index"/> — or the one another thread kept there first.</summary>
    private ContentPart Placed(int index, ContentPart part) =>
        this.Held() switch
        {
            ContentPart?[] slots => Interlocked.CompareExchange(ref slots[index], part, null) ?? part,
            var slots => Unsafe.As<PartSlots>(slots).Placed(index, part),
        };

    /// <summary>Where its parts are kept as they are made: an array for no more than a run's length of them, <see cref="PartSlots"/> for more.</summary>
    private object Held()
    {
        if (this._children is { } made) return made;

        var count = this.Node.Children.Count;
        object held = count <= ContentRuns.RunLength ? new ContentPart?[count] : new PartSlots(count);
        return Interlocked.CompareExchange(ref this._children, held, null) ?? held;
    }

    /// <summary>Where its part at <paramref name="index"/> begins: from one walk over no more than a run's length of them, or from what the runs of a longer list keep.</summary>
    private int StartAt(int index)
    {
        var children = this.Node.Children;
        if (children.Count > ContentRuns.RunLength)
            return this._derived is null ? children.KeptBefore<ContentFlow, ContentFlow>(index).EndsFrom(this.Start, this.ChildShift) : this.Start;

        if (this._starts is { } made) return made[index];

        var starts = new int[children.Count];
        var (at, shift) = (this.Start, this.ChildShift);

        for (var walked = 0; walked < starts.Length; walked++)
        {
            var child = children[walked];
            starts[walked] = at;
            if (this._derived is null) at = (child.Offset is { } begins ? begins + shift : at) + child.Width;
        }

        return (Interlocked.CompareExchange(ref this._starts, starts, null) ?? starts)[index];
    }

    /// <summary>
    /// The parts of a long list made so far, found by where they stand: a level of sixty-four for every six bits of the place, each level made on
    /// the way down to the first part asked for below it — so asking for one part of a hundred thousand makes room for a few, not for them all.
    /// </summary>
    private sealed class PartSlots
    {
        private const int Bits = 6;
        private const int Wide = 1 << Bits;

        private readonly object?[] _top = new object?[Wide];
        private readonly int _levels;

        public PartSlots(int count)
        {
            _levels = 1;
            for (var holds = Wide; holds < count; holds <<= Bits) _levels++;
        }

        /// <summary>The part made at <paramref name="index"/>, or null.</summary>
        public ContentPart? At(int index)
        {
            var level = _top;
            for (var down = _levels - 1; down > 0; down--)
                if (Volatile.Read(ref level[(index >> (Bits * down)) & (Wide - 1)]) is object?[] below) level = below;
                else return null;

            return (ContentPart?)Volatile.Read(ref level[index & (Wide - 1)]);
        }

        /// <summary><paramref name="part"/> kept at <paramref name="index"/> — or the one another thread kept there first.</summary>
        public ContentPart Placed(int index, ContentPart part)
        {
            var level = _top;
            for (var down = _levels - 1; down > 0; down--)
            {
                ref var slot = ref level[(index >> (Bits * down)) & (Wide - 1)];
                level = (object?[])(Volatile.Read(ref slot) ?? Interlocked.CompareExchange(ref slot, new object?[Wide], null) ?? slot!);
            }

            return (ContentPart)(Interlocked.CompareExchange(ref level[index & (Wide - 1)], part, null) ?? part);
        }
    }

    /// <summary>What the offsets of its parts count from: where it stands, for an origin; where the origin holding it does, for anything else.</summary>
    private int ChildShift => this.Node.IsOrigin && this._derived is null ? this.Start : this._shift;

    /// <summary>
    /// The whole tree, positioned — <paramref name="at"/> being where its first character stands in the source that
    /// holds it.
    ///
    /// <para>
    /// Nought for content that is a document of its own. Content written inside another's — a tune on a flowchart node
    /// — is parsed from its own slice, and is told where that slice begins so every part of it names the characters it
    /// was actually written as, in the document a reader is selecting and editing.
    /// </para>
    /// </summary>
    public static ContentPart Of(ContentNode root, int at = 0) => new(root, at, null, null, at - (root.Offset ?? 0));

    /// <summary>The piece this part is a positioned view of.</summary>
    public ContentNode Node { get; }

    /// <summary>What is wrong with it, where anything is.</summary>
    public string? Trouble => this.Node.Trouble;

    /// <summary>Where this part begins in the source the tree prints as.</summary>
    public int Start { get; }

    /// <summary>
    /// How much source this part stands for. Nothing at all for anything derived — see the constructor —
    /// so that this and <see cref="Print"/> never disagree.
    /// </summary>
    public int Length => this._derived is null ? this.Node.Width : 0;

    /// <summary>What holds it, or null for the whole content.</summary>
    public ContentPart? Parent { get; }

    /// <summary>
    /// Which of its parent's parts it is, counting from nought — so the same part can be found in another reading of the same
    /// content by the way down to it, without looking it up.
    /// </summary>
    public int Order { get; }

    public ContentList<ContentPart> Children => this.ChildParts();

    public string Role => this.Node.Role;

    public string Kind => this.Node.Kind;

    /// <summary>
    /// Whether this part stands for something worked out rather than something somebody wrote.
    ///
    /// <para>
    /// Such a part is in the tree because it says what the content <em>means</em>, and it stands for no
    /// source at all. Anything checking a part against the text it came from has to ask this first,
    /// because there is no text it came from.
    /// </para>
    /// </summary>
    public bool Derived => this._derived is not null || this.Node.IsDerived;

    /// <summary>Whether this part is content a binding supplied, or inside some — which can be picked out and never written in.</summary>
    public bool Supplied
    {
        get
        {
            for (var part = this; part is not null; part = part.Parent)
                if (part.Role == Roles.Supplied) return true;

            return false;
        }
    }

    /// <summary>One past the last character this part stands for.</summary>
    public int End => this.Start + this.Length;

    /// <summary>The span it names.</summary>
    public (int Start, int Length) Span => (this.Start, this.Length);

    /// <summary>
    /// Whether this stands for what is written <em>in</em> it rather than for itself: a braced group, a
    /// cell of a table, a bar of music.
    ///
    /// <para>
    /// Asked of the parts rather than of the kind, so no language has to be enumerated here: punctuation
    /// that belongs to whatever holds a piece is exactly what <see cref="Roles.Open"/>,
    /// <see cref="Roles.Close"/> and <see cref="Roles.Separator"/> mark. Pointing at what is inside one
    /// of these is pointing at it.
    /// </para>
    /// </summary>
    public bool IsWrapper
    {
        get
        {
            // Asked of the nodes: a part's role is its node's, so nothing is made to answer.
            foreach (var child in this.Node.Children)
                if (child.Role is Roles.Open or Roles.Close or Roles.Separator) return true;

            return false;
        }
    }

    /// <summary>
    /// What is written inside it, without its punctuation — the same span for anything that is not a
    /// wrapper.
    /// <para>
    /// The seam between the two readings of a piece of content. Brackets are the writer's way of saying
    /// "all of this is one thing", and a builder drops them the moment it has understood them: its box
    /// for the numerator of <c>\frac{a+b}{c}</c> covers <c>a+b</c>, where the part that <em>is</em> the
    /// numerator here is <c>{a+b}</c>. Both name the same argument, and this is what lets one be found
    /// from the other.
    /// </para>
    /// </summary>
    public (int Start, int Length) Contents
    {
        get
        {
            var count = this.ChildCount;
            if (count == 0 || !this.IsWrapper) return this.Span;

            var from = this.Start;
            var to = this.End;

            // What a stage or a parser hangs on a part prints as nothing and stands nowhere, so it is no delimiter.
            var first = 0;
            var last = count - 1;
            while (first < last && this.ChildAt(first).Derived) first++;
            while (last > first && this.ChildAt(last).Derived) last--;

            // Only the parts at either end are made: what lies between them is not asked about.
            if (this.ChildAt(first) is { Role: Roles.Open } opening) from = opening.End;
            if (this.ChildAt(last) is { Role: Roles.Close or Roles.Separator } closing) to = closing.Start;

            return from <= to ? (from, to - from) : this.Span;
        }
    }

    /// <summary>
    /// <see cref="Contents"/> with the space around it trimmed off — where the ink starts and stops.
    /// <para>
    /// Both are needed, because a builder is inconsistent about which it names, and reasonably so: a
    /// braced argument's box covers everything between the braces, spaces and all, while a table cell's
    /// covers what was written in it and not the room left either side of the separator.
    /// </para>
    /// </summary>
    public (int Start, int Length) Written
    {
        get
        {
            var inside = this.ChildParts()
                .Where(child => child.Role is not (Roles.Open or Roles.Close or Roles.Separator))
                .ToList();

            var first = 0;
            while (first < inside.Count && inside[first].Kind == Kinds.Space) first++;

            var last = inside.Count - 1;
            while (last >= first && inside[last].Kind == Kinds.Space) last--;

            return first > last ? this.Contents : (inside[first].Start, inside[last].End - inside[first].Start);
        }
    }

    /// <summary>The first part with this role, or null.</summary>
    public ContentPart? Part(string role)
    {
        foreach (var child in this.ChildParts())
            if (child.Role == role) return child;

        return null;
    }

    /// <summary>This part and everything under it, outermost first.</summary>
    public IEnumerable<ContentPart> SelfAndDescendants()
    {
        // Walked with a stack of its own, in the same order, rather than an iterator for every level — which hands each part
        // up through one iterator for every part above it.
        var waiting = new Stack<ContentPart>();
        waiting.Push(this);

        while (waiting.Count > 0)
        {
            var part = waiting.Pop();
            yield return part;

            var parts = part.ChildParts();
            for (var at = parts.Count - 1; at >= 0; at--) waiting.Push(parts[at]);
        }
    }

    /// <summary>
    /// Itself and every part under it that has something wrong to say (<see cref="Trouble"/>), in the order <see cref="SelfAndDescendants"/>
    /// gives them — found by asking the pieces (<see cref="ContentNode.HoldsTrouble"/>), so parts are made only on the way down to one that says
    /// something. What is wrong is rare, and a long reading holds a great many parts.
    /// </summary>
    public IEnumerable<ContentPart> PartsInTrouble()
    {
        if (!this.Node.HoldsTrouble) yield break;

        var waiting = new Stack<ContentPart>();
        waiting.Push(this);

        while (waiting.Count > 0)
        {
            var part = waiting.Pop();
            if (part.Node.Trouble is not null) yield return part;

            // Only the parts holding trouble are made: the rest of a long reading is never asked about.
            var nodes = part.Node.Children;
            for (var at = nodes.Count - 1; at >= 0; at--)
            if (nodes[at].HoldsTrouble) waiting.Push(part.ChildAt(at));
        }
    }

    /// <summary>What holds it, then what holds that, up to the whole content.</summary>
    public IEnumerable<ContentPart> Ancestors()
    {
        for (var part = this.Parent; part is not null; part = part.Parent) yield return part;
    }

    /// <summary>
    /// The parts that mean something to this one — everything but the punctuation that makes it what it
    /// is, and the space between them. A command's name, a group's braces and a bar line are machinery:
    /// they are in the tree so it can be written back out, not because anything is written <em>in</em>
    /// them.
    /// <para>
    /// A derived part is left out for the opposite reason — nothing was written in it because nothing was
    /// written at all. Whoever wants it asks for it by role; every caller here is asking what this piece
    /// was given.
    /// </para>
    /// </summary>
    public IEnumerable<ContentPart> Parts =>
        this.ChildParts().Where(child => child.Kind is not (Kinds.Space or Kinds.Comment)
                                      && child.Role is not (Roles.Name or Roles.Open or Roles.Close
                                                            or Roles.Separator or Roles.Trivia
                                                            or Roles.Derived));

    /// <summary>Its own text — the node's, never a stretch of the source.</summary>
    public string Text => this.Node.Text;

    /// <summary>
    /// This part written back out, built up from the tree rather than cut out of the source.
    /// <para>
    /// Nothing at all for anything derived. The node itself would print its text — it is a leaf holding a
    /// pitch or a syllable, and a leaf prints what it holds — but what makes it derived is where it hangs,
    /// which is a fact the part knows and the node does not. Printing it would put a worked-out answer
    /// into the source.
    /// </para>
    /// </summary>
    public string Print() => this.Derived ? string.Empty : this.Node.Print();

    /// <summary>
    /// What is written from <paramref name="from"/> to <paramref name="to"/>, both inside this part, as the tree holds it — printed from the
    /// smallest part holding all of it, so reading a few characters costs the part they stand in, not the whole tree. What an edit handler reads
    /// of the source, since it reads only the tree.
    /// </summary>
    public string PrintedBetween(int from, int to)
    {
        var text = new StringBuilder(Math.Max(to - from, 0));
        this.SmallestHolding(from, to).PrintBetween(text, from, to);
        return text.ToString();
    }

    /// <summary>
    /// What it prints from <paramref name="from"/> to <paramref name="to"/>, appended to <paramref name="text"/> in the order it stands in the source:
    /// each of its parts wholly inside, and of a part reaching past either end only what is inside — so what is printed is the stretch's worth,
    /// however long what holds it is.
    /// </summary>
    private void PrintBetween(StringBuilder text, int from, int to)
    {
        if (this.Derived || to <= from) return;

        if (this.Node.IsLeaf)
        {
            var (start, end) = (Math.Max(from, this.Start), Math.Min(to, this.End));
            if (start < end) this.Node.AppendTextTo(text, start - this.Start, end - this.Start);
            return;
        }

        var (first, last) = this.Reaching(from, to);
        var reached = new List<(int Start, int End, int Index)>();

        for (var index = Math.Max(first, 0); index <= Math.Min(last, this.ChildCount - 1); index++)
        {
            var (start, length) = this.ChildSpan(index);
            if (length > 0 && start < to && start + length > from) reached.Add((start, start + length, index));
        }

        reached.Sort(static (left, right) => left.Start.CompareTo(right.Start));

        foreach (var (start, end, index) in reached)
        {
            var part = this.ChildAt(index);
            if (from <= start && end <= to) part.Node.PrintTo(text);
            else part.PrintBetween(text, from, to);
        }
    }

    /// <summary>The character written at <paramref name="at"/>, as the tree holds it — nought where this part does not reach so far.</summary>
    public char PrintedCharAt(int at) => at >= this.Start && at < this.End ? this.PrintedBetween(at, at + 1)[0] : '\0';

    /// <summary>
    /// The line holding <paramref name="at"/>, as the tree holds it: where it starts and where it ends, before its line end — read a part at a
    /// time out from <paramref name="at"/>, and no further than this part.
    /// </summary>
    public (int Start, int End) PrintedLineAround(int at)
    {
        var (start, end) = (Math.Clamp(at, this.Start, this.End), Math.Clamp(at, this.Start, this.End));

        while (start > this.Start)
        {
            var part = this.SmallestHolding(start - 1, start);
            var found = part.Print().LastIndexOfAny(['\n', '\r'], start - 1 - part.Start);
            if (found >= 0)
            {
                start = part.Start + found + 1;
                break;
            }

            start = part.Start;
        }

        while (end < this.End)
        {
            var part = this.SmallestHolding(end, end + 1);
            var found = part.Print().IndexOfAny(['\n', '\r'], end - part.Start);
            if (found >= 0)
            {
                end = part.Start + found;
                break;
            }

            end = part.End;
        }

        return (start, end);
    }

    /// <summary>The smallest part of this one's tree — this one, where nothing smaller does — holding every character from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private ContentPart SmallestHolding(int from, int to)
    {
        var holder = this;

        while (holder.ChildCount > 0)
        {
            var (first, last) = holder.Reaching(from, to);
            ContentPart? inner = null;

            for (var index = Math.Max(first, 0); index <= Math.Min(last, holder.ChildCount - 1) && inner is null; index++)
            {
                var (start, length) = holder.ChildSpan(index);
                if (start <= from && to <= start + length && length > 0) inner = holder.ChildAt(index);
            }

            if (inner is null || inner.Derived) break;
            holder = inner;
        }

        return holder;
    }

    /// <summary>How this part's lines end as written: the first line end it holds, or a bare line feed where it holds none.</summary>
    public string PrintedLineEnding()
    {
        var printed = this.Print();
        var at = printed.IndexOf('\n');
        return at > 0 && printed[at - 1] == '\r' ? "\r\n" : "\n";
    }

    public override string ToString() => $"{this.Kind}[{this.Role}] @{this.Start}+{this.Length}";
}
