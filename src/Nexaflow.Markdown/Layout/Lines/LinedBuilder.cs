using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Lines;

namespace Nexaflow.Markdown.Layout.Lines;

/// <summary>
/// Content read line by line — code, text shown as typed — onto the renderer-free layout tree, set line under line in a monospaced face,
/// each piece of a line in the ink the language gives it. What a line is made of is the language's: a builder of its own says what the
/// whole stretch and each line are laid as, and what each piece is drawn in; how lines are laid, kept and wrapped is this, the same for
/// every one of them.
///
/// <para>
/// Lines are kept. Code that reflowed would be code that lied about where a statement ended, and a reader counting columns is the whole
/// reason it is set in a monospaced face. Where the host asks for text instead (<see cref="LayoutHost.WrapsLines"/>) — a page's source,
/// read as a page, or a text fence in its box — a line too long for the room carries on in rows beneath, broken after the last space that fits
/// (<see cref="LineRows"/>), and a piece a row break cuts is laid as pieces standing for their share of it.
/// </para>
/// <para>
/// A line and a group of lines (<see cref="LineGroups"/>) are each laid as a tree of their own and kept by what they are: a line that is the
/// very line it was — and where it wraps, in the same room — is set down as it was laid, and a group that is the very group it was, every line
/// of it reached as it was, is put down again whole wherever it now stands, so a keystroke lays the groups it was typed in. Where the host asks
/// for only what the reader reaches (<see cref="LayoutHost.Reach"/>), only the lines there are laid, room left for every other; and where
/// each line laid stands is said (<see cref="Laid.Lines"/>), for what is drawn beside the page in step with them.
/// </para>
/// </summary>
public abstract class LinedBuilder(ContentReading reading, EditState state, LayoutStyle style, bool isReadOnly, ILayoutMedium medium,
                                           LayoutHost host)
    : ContentBuilder(reading, state, style, isReadOnly, medium, host)
{
    /// <summary>How far along each character is set, measured once a laying out, to break lines into rows.</summary>
    private readonly Dictionary<char, double> _advances = [];

    /// <summary>What measures the characters lines are set in, made the first time a line is broken into rows.</summary>
    private TextMeasure? _measure;

    /// <summary>The empty run an empty line is laid as, shaped the first time one is.</summary>
    private IShapedText? _empty;

    /// <summary>What the whole stretch is laid as.</summary>
    protected abstract string StretchKind { get; }

    /// <summary>What a line of it is, in the tree it was read into and laid as.</summary>
    protected abstract string LineKind { get; }

    /// <summary>What a piece of a line the language calls <paramref name="kind"/> is drawn in.</summary>
    protected abstract LayoutInk Ink(string kind);

    /// <summary>
    /// The runs <paramref name="line"/> is set as, left to right, its line end left out: what each stands for, its characters, and what it is
    /// called — every piece of the line a run of its own, unless the language sets several as one.
    /// </summary>
    protected virtual IEnumerable<(ISourcePart Part, string Text, string Kind)> Runs(ContentPart line)
    {
        foreach (var piece in line.Children)
            if (piece.Kind != LineKinds.LineEnd) yield return (piece, piece.Text, piece.Kind);
    }

    protected sealed override Laid? Build()
    {
        if (Reading.Root.Length == 0) return null;

        var height = LinedSetting.LineHeight(Characters, Medium, Style.DevicePixel);

        // A stretch the next carries on from ends where the next begins, which stands for that place: a caret is not put after it too.
        var carriedOn = LinedSetting.CarriedOn(Reading.Root.Node);

        // Text that ends with a line end has a line after it — where a caret goes after a closing line feed — and that line is where its end
        // stands, not the stretch's trailing edge, which is as tall as every line in it.
        var closing = carriedOn ? null : this.ClosingLineEnd();

        // Where the host asks for only what the reader reaches, only the lines there are laid, and room is left for every other.
        var asked = ReaderReach;
        var root = Reading.Root;

        // Counted from where the stretch starts, which is where its own pieces count from.
        var into = new LinesLaying(new LayoutBuilder(Medium, root.ChildCount + 2), 0, 0);
        into.Build.Open(StretchKind, root, stops: carriedOn || closing is not null ? LayoutStops.Before : LayoutStops.Both);

        this.Lay(root, into, asked, height);

        var (y, last) = (into.Y, into.Last ?? height);

        // The line after the last line end is a line of its own — where a caret goes after a closing line feed — unless the next
        // stretch carries on from this one, whose first line it is: laid as an empty line is, an empty run standing at the end of what is
        // written, so a caret sent to the end stands on that row, and numbered beside the page as every line laid is.
        if (closing is { Line: var closedLine, Ending: var ending }
            && (asked is null || (y < asked.Bottom && y + last > asked.Top) || asked.Places.Contains(ending.End)))
        {
            into.Build.Mount(this.ClosingLine(closedLine, ending, last), new LayoutPoint(0, y));
            into.Lines.Add(new LaidLine(ending.End, y, last));

            // Held where it is laid, as a line is: just after the last line, or on its own where that was not laid.
            if (asked is not null && (into.Stretches.Count == 0 || into.Stretches[^1].End != ending.End)) into.Stretches.Add((ending.End, ending.End));
        }

        var all = Math.Max(carriedOn ? y : y + last, height);

        into.Build.Close();

        return new Laid(into.Build.Seal(), Math.Max(into.Reach, 1), all, [])
        {
            Reached = asked is null ? null : new LayoutReached(asked.Top, asked.Bottom, into.Stretches),
            Lines = into.Lines,
        };
    }

    /// <summary>What a group's laying is kept under, by the group.</summary>
    private static readonly object GroupKey = new();

    /// <summary>What a line's laying is kept under, by the line.</summary>
    private static readonly object LineKey = new();

    /// <summary>What the line after the last line end is kept under, by the line it follows.</summary>
    private static readonly object ClosingKey = new();

    /// <summary>
    /// Every line and group of lines of <paramref name="parent"/> laid into <paramref name="into"/>, one under another: a group reading and laid as
    /// it was put down again where it now stands (<see cref="GroupKept"/>), any other laid (<see cref="GroupLaid"/>); a line the reader reaches set
    /// down as it was kept or laid afresh, and room left for every other.
    /// </summary>
    private void Lay(ContentPart parent, LinesLaying into, LayoutReach? asked, double height)
    {
        var nodes = parent.Node.Children;

        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index];

            if (LineGroups.Groups(node))
            {
                // Each group's own part is made as it is reached, and nothing of what it holds unless it is laid again.
                var part = parent.ChildAt(index);
                var top = into.Top + into.Y;
                into.Placed(this.GroupKept(part, top, asked, height) ?? this.GroupLaid(part, top, asked, height), part);
                continue;
            }

            if (node.Kind == LineKind) this.LineLaid(parent.ChildAt(index), into, asked, height);
        }
    }

    /// <summary>
    /// <paramref name="line"/>, laid into <paramref name="into"/> where the reader reaches it — set down as it was kept, or laid afresh — and
    /// taking the room its rows do either way: one, where lines are kept, and where they wrap, as many as it breaks onto. A line a fold hides
    /// is not laid and takes no room; the line a fold starts on is laid with a mark after it.
    /// </summary>
    private void LineLaid(ContentPart line, LinesLaying into, LayoutReach? asked, double height)
    {
        var fold = FoldOf(line);
        if (fold.Hidden)
        {
            into.Whole = false;
            return;
        }

        var keeping = this.LineKept(line.Node, height);
        var wrapped = WrapsLines && keeping is null ? this.Breaks(line) : ((List<int> Starts, double Indent)?)null;
        var tall = !WrapsLines ? height : keeping?.Height ?? (1 + wrapped!.Value.Starts.Count) * height;

        var y = into.Y;
        var reached = asked is null || Reaches(asked, line, into.Top + y, into.Top + y + tall);
        var start = line.Start - into.Start;

        into.Entries.Add(new LinesEntry(start, line.End - line.Start, y, tall, reached, null));
        into.Count++;

        if (reached)
        {
            var (mount, across) = keeping is not null ? (new LayoutMount(keeping.Tree, keeping.Part, line), keeping.Reach) : this.Line(line, height, wrapped);
            into.Build.Mount(mount, new LayoutPoint(0, y));
            (into.Reach, into.Mounted, into.Laid) = (Math.Max(into.Reach, across), into.Mounted + 1, into.Laid + 1);

            if (fold.Folded is not null)
            {
                this.FoldedAfter(into.Build, new LayoutPoint(across, y));
                into.Whole = false;
            }

            into.Lines.Add(new LaidLine(start, y, tall));
            Stretched(into.Stretches, start, line.End - into.Start);
        }

        if (line.Node.Children is { Count: > 0 } parts && parts[^1].Kind == LineKinds.LineEnd) into.Y += tall;
        else into.Last = tall;
    }

    /// <summary>
    /// <paramref name="group"/>, standing <paramref name="top"/> down, as laid before — where the very group was laid, in the same settings, every line
    /// it laid reached where it now stands and every line it left alone still not, and no fold reaching it — or null where it is laid again.
    /// </summary>
    private KeptGroup? GroupKept(ContentPart group, double top, LayoutReach? asked, double height)
    {
        if (Memory?.Recalled<KeptGroup>(GroupKey, group.Node) is not { Whole: true } kept) return null;
        if (kept.LineHeight != height || kept.Room != Room || kept.IsReadOnly != IsReadOnly || kept.TabWidth != Style.TabWidth || kept.ShowsWhitespace != Style.ShowsWhitespace) return null;
        if (this.FoldsReach(group.Start, group.End)) return null;

        return ReachedAsLaid(kept, group.Start, top, asked) ? kept : null;
    }

    /// <summary>
    /// Whether every line of <paramref name="kept"/>, a group standing from <paramref name="start"/> and <paramref name="top"/> down, is reached where it
    /// was laid and nothing else is: a group out of the reader's reach holding no place asked for laid none of its lines, one wholly in it laid them all,
    /// and only one the reach's edge crosses is asked line by line — and group by group, of the groups inside it.
    /// </summary>
    private static bool ReachedAsLaid(KeptGroup kept, int start, double top, LayoutReach? asked)
    {
        if (asked is null) return kept.Laid == kept.Count;

        var bottom = top + kept.Height + (kept.Last ?? 0);
        var holds = Holds(asked, start, start + kept.Width);

        if (!holds && (bottom <= asked.Top || top >= asked.Bottom)) return kept.Laid == 0;
        if (top >= asked.Top && bottom <= asked.Bottom) return kept.Laid == kept.Count;

        foreach (var entry in kept.Entries)
        {
            var (from, at) = (start + entry.Start, top + entry.Top);

            if (entry.Group is { } inner)
            {
                if (!ReachedAsLaid(inner, from, at, asked)) return false;
            }
            else if (Reaches(asked, from, from + entry.Width, at, at + entry.Height) != entry.Laid) return false;
        }

        return true;
    }

    /// <summary>
    /// <paramref name="group"/>, standing <paramref name="top"/> down, laid as a tree of its own: each group inside it put down as it was or laid in
    /// turn, each line the reader reaches set down as it was kept or laid afresh — kept by the group, to be put down again wherever it stands.
    /// </summary>
    private KeptGroup GroupLaid(ContentPart group, double top, LayoutReach? asked, double height)
    {
        var into = new LinesLaying(new LayoutBuilder(Medium, group.ChildCount + 1), group.Start, top);

        into.Build.Open(group.Kind, stops: LayoutStops.None);
        this.Lay(group, into, asked, height);
        into.Build.Close();

        var kept = new KeptGroup
        {
            Part = group,
            Tree = into.Mounted > 0 ? into.Build.Seal() : null,
            Width = group.End - group.Start,
            Entries = [.. into.Entries],
            Lines = [.. into.Lines],
            Stretches = [.. into.Stretches],
            Count = into.Count,
            Laid = into.Laid,
            Height = into.Y,
            Last = into.Last,
            Reach = into.Reach,
            LineHeight = height,
            Room = Room,
            IsReadOnly = IsReadOnly,
            TabWidth = Style.TabWidth,
            ShowsWhitespace = Style.ShowsWhitespace,
            Whole = into.Whole && !this.FoldsReach(group.Start, group.End),
        };

        Memory?.Keep(GroupKey, group.Node, kept);
        return kept;
    }

    /// <summary>
    /// What is laid of a run of lines and groups of them — a stretch's, or a group's — as it is laid: what it is laid into, where it starts and how far
    /// down it stands, everything after counted from there; how far down it has come and across it reaches, the height of a line ending with no line
    /// end, how many lines it holds and how many it laid, how many trees it put down; each line and group, each line laid and the stretches laid; and
    /// whether it can be put down again as it is: every group in it whole, no line hidden, no fold mark drawn.
    /// </summary>
    private sealed class LinesLaying(LayoutBuilder build, int start, double top)
    {
        public LayoutBuilder Build { get; } = build;
        public int Start { get; } = start;
        public double Top { get; } = top;
        public double Y { get; set; }
        public double Reach { get; set; }
        public double? Last { get; set; }
        public int Count { get; set; }
        public int Laid { get; set; }
        public int Mounted { get; set; }
        public bool Whole { get; set; } = true;
        public List<LinesEntry> Entries { get; } = [];
        public List<LaidLine> Lines { get; } = [];
        public List<(int Start, int End)> Stretches { get; } = [];

        /// <summary><paramref name="group"/>, as laid or put down again, standing where <paramref name="part"/> — the group as it reads now — does, and where this has come down to.</summary>
        public void Placed(KeptGroup group, ContentPart part)
        {
            var (start, y) = (part.Start - this.Start, this.Y);

            if (group.Tree is { } tree)
            {
                this.Build.Mount(ReferenceEquals(group.Part, part) ? new LayoutMount(tree) : new LayoutMount(tree, group.Part, part), new LayoutPoint(0, y));
                this.Mounted++;
            }

            this.Entries.Add(new LinesEntry(start, group.Width, y, group.Height + (group.Last ?? 0), group.Laid > 0, group));

            foreach (var line in group.Lines) this.Lines.Add(line with { Start = line.Start + start, Top = line.Top + y });
            foreach (var (from, to) in group.Stretches) Stretched(this.Stretches, from + start, to + start);

            (this.Count, this.Laid, this.Reach, this.Whole) = (this.Count + group.Count, this.Laid + group.Laid, Math.Max(this.Reach, group.Reach), this.Whole && group.Whole);
            this.Y += group.Height;
            if (group.Last is { } last) this.Last = last;
        }
    }

    /// <summary>
    /// A line or a group of lines, counted from the start and top of what holds it: where it starts, how many characters it stands for, where it stands
    /// and how tall, whether it was laid — any of it, for a group — and the group, as laid.
    /// </summary>
    private readonly record struct LinesEntry(int Start, int Width, double Top, double Height, bool Laid, KeptGroup? Group);

    /// <summary>
    /// A group of lines as it was laid: the group's part it was laid from, its tree, how many characters it stands for, and — counted from where it
    /// started and its top — each line and group in it, each line laid and the stretches laid; how many lines it holds and how many it laid, how far down
    /// it moves what follows, the height of a line ending with no line end, and how far across it reaches; the settings it was laid in, and whether it
    /// can be put down again as it is.
    /// </summary>
    private sealed class KeptGroup
    {
        public required ContentPart Part { get; init; }
        public required LayoutTree? Tree { get; init; }
        public required int Width { get; init; }
        public required LinesEntry[] Entries { get; init; }
        public required LaidLine[] Lines { get; init; }
        public required (int Start, int End)[] Stretches { get; init; }
        public required int Count { get; init; }
        public required int Laid { get; init; }
        public required double Height { get; init; }
        public required double? Last { get; init; }
        public required double Reach { get; init; }
        public required double LineHeight { get; init; }
        public required double Room { get; init; }
        public required bool IsReadOnly { get; init; }
        public required int TabWidth { get; init; }
        public required bool ShowsWhitespace { get; init; }
        public required bool Whole { get; init; }
    }

    /// <summary>Whether a place <paramref name="asked"/> holds stands from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static bool Holds(LayoutReach asked, int from, int to)
    {
        foreach (var place in asked.Places)
            if (place >= from && place <= to) return true;

        return false;
    }

    /// <summary>Says the stretch from <paramref name="from"/> to <paramref name="to"/> is laid: joined to the one before where it carries on from it.</summary>
    private static void Stretched(List<(int Start, int End)> stretches, int from, int to)
    {
        if (stretches.Count > 0 && stretches[^1].End == from) stretches[^1] = (stretches[^1].Start, to);
        else stretches.Add((from, to));
    }

    /// <summary>Whether <paramref name="line"/>, standing from <paramref name="top"/> to <paramref name="bottom"/>, is what <paramref name="asked"/> reaches: on it, or holding one of its places.</summary>
    private static bool Reaches(LayoutReach asked, ContentPart line, double top, double bottom) => Reaches(asked, line.Start, line.End, top, bottom);

    /// <summary>Whether the line from <paramref name="from"/> to <paramref name="to"/>, standing from <paramref name="top"/> down to <paramref name="bottom"/>, is reached: by the room the reader sees, or a place asked for inside it.</summary>
    private static bool Reaches(LayoutReach asked, int from, int to, double top, double bottom)
    {
        if (top < asked.Bottom && bottom > asked.Top) return true;

        foreach (var place in asked.Places)
            if (place >= from && place <= to) return true;

        return false;
    }

    /// <summary>
    /// The last line and the line end it closes with, where what is written ends with a line end — the line after it is then a line of its own:
    /// found from the end, down through the last group of lines to the last line in it.
    /// </summary>
    private (ContentPart Line, ContentPart Ending)? ClosingLineEnd()
    {
        for (var at = Reading.Root; ;)
        {
            var nodes = at.Node.Children;
            var index = nodes.Count - 1;
            while (index >= 0 && !LineGroups.Groups(nodes[index]) && nodes[index].Kind != LineKind) index--;

            if (index < 0) return null;

            if (LineGroups.Groups(nodes[index]))
            {
                at = at.ChildAt(index);
                continue;
            }

            if (nodes[index].Children is not { Count: > 0 } held || held[^1].Kind != LineKinds.LineEnd) return null;

            var line = at.ChildAt(index);
            return (line, line.ChildAt(held.Count - 1));
        }
    }

    /// <summary>
    /// The line after the last line end, as a tree of its own as every line is, to be put down where it stands: an empty run standing just after
    /// <paramref name="ending"/>, taking no room across and a row down, as an empty line's is — so the caret at the end of what is written, a
    /// press beside it and a step onto it land on that row. Kept by <paramref name="line"/>, the line it follows, and set down again as it was
    /// laid while that is the very line and rows are as tall.
    /// </summary>
    private LayoutMount ClosingLine(ContentPart line, ContentPart ending, double height)
    {
        if (Memory?.Recalled<KeptLaying>(ClosingKey, line.Node) is { } kept && kept.Height == height) return new LayoutMount(kept.Tree, kept.Part, line);

        _empty ??= Medium.Shape(string.Empty, Characters.Face, Characters.Size, Ink(LineKinds.LineEnd));

        var apart = new LayoutBuilder(Medium);
        apart.Open(LineKinds.LineEnd, new PartSlice(ending, ending.End - ending.Start, 0), default, LayoutStops.Before);
        apart.Words(new LayoutWords(_empty, default, true, false));
        apart.Covers(new LayoutRect(0, 0, 0, height));
        apart.Close();

        var made = apart.Seal();
        Memory?.Keep(ClosingKey, line.Node, new KeptLaying(line, made, height, 0, [], Room, IsReadOnly));

        return new LayoutMount(made);
    }

    /// <summary>
    /// The tree <paramref name="line"/> was laid as last time, kept by the line, where it can be set down again: laid as this lays it, rows as tall,
    /// and where lines wrap, in this room — null where it is to be laid afresh.
    /// </summary>
    private KeptLaying? LineKept(ContentNode line, double height) =>
        Memory?.Recalled<KeptLaying>(LineKey, line) is { } last && last.IsReadOnly == IsReadOnly && (WrapsLines ? last.Room == Room : last.Height == height)
        && last.TabWidth == Style.TabWidth && last.ShowsWhitespace == Style.ShowsWhitespace ? last : null;

    /// <summary>
    /// One line, as a tree of its own standing at the top of its own frame, its picture kept once painted, put down whole — and how far
    /// across it reaches: each of its pieces set in the ink it is given, a tab a piece of its own reaching to the next tab stop, the line end
    /// taking no room, and where it wraps, carrying on under its indent in the row beneath where each row after the first starts, a piece
    /// cut there laid as pieces standing for their share of it. Where the style shows whitespace, each space, tab and line end has a faint
    /// mark drawn over it that stands for none of it. Kept as it was laid, to be set down again where it reads the same.
    /// </summary>
    /// <param name="wrapped">Where in the line each row after its first starts, and how far in, or null where lines are kept whole.</param>
    private (LayoutMount Mount, double Reach) Line(ContentPart line, double height, (List<int> Starts, double Indent)? wrapped)
    {
        var characters = Characters;
        var apart = new LayoutBuilder(Medium);
        var (breaks, indent) = (wrapped?.Starts, wrapped?.Indent ?? 0);
        var (x, reach, row, next, along) = (0.0, 0.0, 0, 0, 0);
        var faint = Style.ShowsWhitespace ? Style.Syntax(LinedSetting.WhitespaceKind) ?? Style.TextMuted : null;

        apart.Open(LineKind, line, stops: LayoutStops.None, paints: new LayoutPaint(Kept: new LayoutKept()));

        foreach (var (part, text, kind) in this.Runs(line))
        {
            var ink = Ink(kind);

            for (var from = 0; from < text.Length;)
            {
                // A row starting here carries the line on in the row beneath, under its indent.
                for (; breaks is not null && next < breaks.Count && breaks[next] <= along + from; next++) (x, row) = (indent, row + 1);

                var at = new LayoutPoint(x, row * height);

                // A tab reaches to the next tab stop: a piece of its own, which a caret stands either side of and never inside.
                if (text[from] == '\t')
                {
                    var tab = LinedSetting.TabAcross(x, this.Advance(" ", 0), Style.TabWidth);
                    this.Tab(apart, at, tab, height, text.Length == 1 ? part : new PartSlice(part, from, 1), kind, faint);

                    x += tab;
                    reach = Math.Max(reach, x);
                    from++;
                    continue;
                }

                var end = breaks is not null && next < breaks.Count ? Math.Min(breaks[next] - along, text.Length) : text.Length;
                var tabbed = text.IndexOf('\t', from, end - from);
                var to = tabbed < 0 ? end : tabbed;
                var whole = from == 0 && to == text.Length;
                var glyphs = Medium.Shape(whole ? text : text[from..to], characters.Face, characters.Size, ink);

                // How far along the next piece starts: what this one is set in AND the space after it. A run of spaces is a piece of its
                // own, and a width that leaves trailing space out measures such a piece at nothing and closes up the words either side.
                var across = glyphs.WidthWithSpace;

                // The piece is called what the language called it, so what a reader pressed and what the theme coloured are the same
                // question asked of the same piece.
                LayoutText.Words(apart, glyphs, at, across + 1, LayoutAlign.Left,
                                 whole ? part : new PartSlice(part, from, to - from), kind, maps: true, ink: ink);

                if (faint is not null) this.Spaces(apart, glyphs, at, text, from, to, faint);

                x += across;
                reach = Math.Max(reach, x);
                from = to;
            }

            along += text.Length;
        }

        // An empty line is still a row of text a caret stands on: an empty run at the start of its line end, taking no room across and
        // a row down, so a caret placed there, a press beside it, a step up or down onto it and a mark on the line all land on that row.
        if (along == 0 && line.Children.Count > 0 && line.Children[^1] is { Kind: LineKinds.LineEnd } ending)
        {
            _empty ??= Medium.Shape(string.Empty, characters.Face, characters.Size, Ink(LineKinds.LineEnd));

            apart.Open(LineKinds.LineEnd, new PartSlice(ending, 0, 0), default, LayoutStops.Before);
            apart.Words(new LayoutWords(_empty, default, true, false));
            apart.Covers(new LayoutRect(0, 0, 0, height));
            apart.Close();
        }

        // A line end shown is marked where the line's last row ends.
        if (faint is not null && line.Children.Count > 0 && line.Children[^1].Kind == LineKinds.LineEnd)
            this.Marked(apart, new LayoutPoint(x, row * height), "¶", faint);

        apart.Close();

        // Where it wraps, the spaces a row ends on hang past the room and take none of it.
        if (breaks is not null) reach = Math.Min(reach, Room);

        var made = apart.Seal();
        Memory?.Keep(LineKey, line.Node, new KeptLaying(line, made, (1 + (breaks?.Count ?? 0)) * height, reach, [], Room, IsReadOnly,
                                                         TabWidth: Style.TabWidth, ShowsWhitespace: Style.ShowsWhitespace));

        return (new LayoutMount(made), reach);
    }

    /// <summary>
    /// A tab, <paramref name="across"/> wide: a piece standing for its one character, whose two ends are where a caret stands — and, where
    /// whitespace is shown, an arrow drawn at its start.
    /// </summary>
    private void Tab(LayoutBuilder apart, LayoutPoint at, double across, double height, ISourcePart part, string kind, LayoutInk? faint)
    {
        apart.Open(kind, part, at, LayoutStops.Both);
        apart.Covers(new LayoutRect(0, 0, across, height));
        apart.Close();

        if (faint is not null) this.Marked(apart, at, "→", faint);
    }

    /// <summary>A dot over each space in <paramref name="text"/> from <paramref name="from"/> to <paramref name="to"/>, where <paramref name="glyphs"/> set them.</summary>
    private void Spaces(LayoutBuilder apart, IShapedText glyphs, LayoutPoint at, string text, int from, int to, LayoutInk faint)
    {
        for (var space = text.IndexOf(' ', from, to - from); space >= 0; space = space + 1 < to ? text.IndexOf(' ', space + 1, to - space - 1) : -1)
        {
            var run = space;
            while (run < to && text[run] == ' ') run++;

            var box = glyphs.Covers(at, space - from, run - space);
            this.Marked(apart, new LayoutPoint(box.X, at.Y), new string('·', run - space), faint);

            space = run - 1;
        }
    }

    /// <summary>
    /// <paramref name="marks"/> drawn at <paramref name="at"/> in <paramref name="ink"/>: a piece standing for nothing written, where no caret
    /// stands and no press lands on anything.
    /// </summary>
    private void Marked(LayoutBuilder apart, LayoutPoint at, string marks, LayoutInk ink)
    {
        // It takes no room either: what it covers is no part of the line's, so a caret placed by the line's edge is where it would be without it.
        apart.Open(LinedSetting.WhitespaceKind, null, at, LayoutStops.None, gathers: false);
        apart.Draw(new TextMark(Medium.Shape(marks, Characters.Face, Characters.Size, ink), default, ink));
        apart.Close();
    }

    /// <summary>
    /// The mark after a line a fold starts on, saying more is folded away behind it: standing for nothing written, where no caret stands, and
    /// taking no room of the line's.
    /// </summary>
    private void FoldedAfter(LayoutBuilder into, LayoutPoint at)
    {
        var ink = Style.TextMuted;

        into.Open(LinedSetting.FoldKind, null, at, LayoutStops.None, gathers: false);
        into.Draw(new TextMark(Medium.Shape(" ⋯ ", Characters.Face, Characters.Size, ink), default, ink));
        into.Close();
    }

    /// <summary>
    /// Where in <paramref name="line"/> each row after its first starts, and how far in those rows start: its characters measured in the
    /// face lines are set in, and broken in the room (<see cref="LineRows"/>).
    /// </summary>
    private (List<int> Starts, double Indent) Breaks(ContentPart line)
    {
        var breaks = new List<int>();
        var rows = new LineRows(Room);

        foreach (var (_, text, _) in this.Runs(line))
        {
            for (var at = 0; at < text.Length; at++)
                {
                    var wide = text[at] == '\t' ? LinedSetting.TabAcross(rows.Along, this.Advance(" ", 0), Style.TabWidth) : this.Advance(text, at);
                    if (rows.Next(text[at], wide) is >= 0 and var starts) breaks.Add(starts);
                }
        }

        return (breaks, rows.Indent);
    }

    /// <summary>
    /// How far along the character at <paramref name="at"/> in <paramref name="text"/> is set: a pair standing for one character measured
    /// as one, its second half taking no room.
    /// </summary>
    private double Advance(string text, int at)
    {
        var character = text[at];
        _measure ??= Medium.Measuring(Characters.Face, Characters.Size);

        if (char.IsLowSurrogate(character) && at > 0 && char.IsHighSurrogate(text[at - 1])) return 0;
        if (char.IsHighSurrogate(character) && at + 1 < text.Length && char.IsLowSurrogate(text[at + 1])) return _measure.Of(text.AsSpan(at, 2)).Advance;

        if (_advances.TryGetValue(character, out var known)) return known;

        return _advances[character] = _measure.Of(text.AsSpan(at, 1)).Advance;
    }
}
