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
/// A line is a block: one that reads exactly as it did last time — the same characters, made of the same pieces, and where it wraps, in
/// the same room — is set down as it was laid (<see cref="LaidBlocks"/>), so a keystroke lays the line it was typed on. Where the host asks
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
        var laid = LaidBlocks.Of(Reading.Root);

        // A stretch the next carries on from ends where the next begins, which stands for that place: a caret is not put after it too.
        var carriedOn = LinedSetting.CarriedOn(Reading.Root.Node);

        // Text that ends with a line end has a line after it — where a caret goes after a closing line feed — and that line is where its end
        // stands, not the stretch's trailing edge, which is as tall as every line in it.
        var closing = carriedOn ? null : this.ClosingLineEnd();

        // Where the host asks for only what the reader reaches, only the lines there are laid, and room is left for every other.
        var asked = ReaderReach;
        var stretches = asked is null ? null : new List<(int Start, int End)>();

        // Where each line laid stands, for what is drawn beside the page in step with them.
        var lines = new List<LaidLine>();

        var into = new LayoutBuilder(Medium, Reading.Root.Children.Count + 1);
        var (y, wide, last) = (0.0, 0.0, height);

        into.Open(StretchKind, Reading.Root, stops: carriedOn || closing is not null ? LayoutStops.Before : LayoutStops.Both);

        for (var at = 0; at < Reading.Root.Children.Count; at++)
        {
            var line = Reading.Root.Children[at];
            if (line.Kind != LineKind) continue;

            // A line a fold hides is not laid and takes no room; the line a fold starts on is laid with a mark after it.
            var fold = FoldOf(line);
            if (fold.Hidden) continue;

            // A line takes the room its rows do, laid or not: one, where lines are kept, and where they wrap, as many as it breaks onto.
            var kept = this.Kept(laid?.For(at));
            var wrapped = WrapsLines && kept is null ? this.Breaks(line) : ((List<int> Starts, double Indent)?)null;
            var tall = !WrapsLines ? height : kept?.Height ?? (1 + wrapped!.Value.Starts.Count) * height;

            if (asked is null || Reaches(asked, line, y, y + tall))
            {
                var (mount, reach) = kept is not null ? (new LayoutMount(kept.Tree, kept.Part, line), kept.Reach) : this.Line(line, laid?.For(at), height, wrapped);
                into.Mount(mount, new LayoutPoint(0, y));
                wide = Math.Max(wide, reach);

                if (fold.Folded is not null) this.FoldedAfter(into, new LayoutPoint(reach, y));
                lines.Add(new LaidLine(line.Start, y, tall));

                if (stretches is not null)
                {
                    if (stretches.Count > 0 && stretches[^1].End == line.Start) stretches[^1] = (stretches[^1].Start, line.End);
                    else stretches.Add((line.Start, line.End));
                }
            }

            if (line.Children.Count > 0 && line.Children[^1].Kind == LineKinds.LineEnd) y += tall;
            else last = tall;
        }

        // The line after the last line end is a line of its own — where a caret goes after a closing line feed — unless the next
        // stretch carries on from this one, whose first line it is: laid as an empty line is, an empty run standing at the end of what is
        // written, so a caret sent to the end stands on that row, and numbered beside the page as every line laid is.
        if (closing is { Line: var closed, Ending: var ending, At: var closedAt }
            && (asked is null || (y < asked.Bottom && y + last > asked.Top) || asked.Places.Contains(ending.End)))
        {
            into.Mount(this.ClosingLine(closed, ending, laid?.For(closedAt), last), new LayoutPoint(0, y));
            lines.Add(new LaidLine(ending.End, y, last));

            // Held where it is laid, as a line is: just after the last line, or on its own where that was not laid.
            if (stretches is not null && (stretches.Count == 0 || stretches[^1].End != ending.End)) stretches.Add((ending.End, ending.End));
        }

        var all = Math.Max(carriedOn ? y : y + last, height);

        into.Close();

        return new Laid(into.Seal(), Math.Max(wide, 1), all, [])
        {
            Reached = asked is null ? null : new LayoutReached(asked.Top, asked.Bottom, stretches!),
            Lines = lines,
        };
    }

    /// <summary>Whether <paramref name="line"/>, standing from <paramref name="top"/> to <paramref name="bottom"/>, is what <paramref name="asked"/> reaches: on it, or holding one of its places.</summary>
    private static bool Reaches(LayoutReach asked, ContentPart line, double top, double bottom)
    {
        if (top < asked.Bottom && bottom > asked.Top) return true;

        foreach (var place in asked.Places)
            if (place >= line.Start && place <= line.End) return true;

        return false;
    }

    /// <summary>
    /// The last line and the line end it closes with, and where that line comes among the reading's parts, where what is written ends with a
    /// line end — the line after it is then a line of its own.
    /// </summary>
    private (ContentPart Line, ContentPart Ending, int At)? ClosingLineEnd()
    {
        for (var at = Reading.Root.Children.Count - 1; at >= 0; at--)
        {
            var line = Reading.Root.Children[at];
            if (line.Kind != LineKind) continue;

            return line.Children.Count > 0 && line.Children[^1] is { Kind: LineKinds.LineEnd } ending ? (line, ending, at) : null;
        }

        return null;
    }

    /// <summary>
    /// The line after the last line end, as a tree of its own as every line is, to be put down where it stands: an empty run standing just after
    /// <paramref name="ending"/>, taking no room across and a row down, as an empty line's is — so the caret at the end of what is written, a
    /// press beside it and a step onto it land on that row. Kept with <paramref name="line"/>, the line it follows, and set down again as it was
    /// laid while that line reads as it did and rows are as tall.
    /// </summary>
    private LayoutMount ClosingLine(ContentPart line, ContentPart ending, LaidBlock? laid, double height)
    {
        if (laid?.Closing is { } kept && kept.Height == height) return new LayoutMount(kept.Tree, kept.Part, line);

        _empty ??= Medium.Shape(string.Empty, Characters.Face, Characters.Size, Ink(LineKinds.LineEnd));

        var apart = new LayoutBuilder(Medium);
        apart.Open(LineKinds.LineEnd, new PartSlice(ending, ending.End - ending.Start, 0), default, LayoutStops.Before);
        apart.Words(new LayoutWords(_empty, default, true, false));
        apart.Covers(new LayoutRect(0, 0, 0, height));
        apart.Close();

        var made = apart.Seal();
        if (laid is not null) laid.Closing = new KeptLaying(line, made, height, 0, [], Room, IsReadOnly);

        return new LayoutMount(made);
    }

    /// <summary>
    /// The tree a line was laid as last time, where it can be set down again: laid as this lays it, and where lines wrap, in this room —
    /// null where it is to be laid afresh.
    /// </summary>
    private KeptLaying? Kept(LaidBlock? laid) =>
        laid?.Last is { } last && last.IsReadOnly == IsReadOnly && (!WrapsLines || last.Room == Room)
        && last.TabWidth == Style.TabWidth && last.ShowsWhitespace == Style.ShowsWhitespace ? last : null;

    /// <summary>
    /// One line, as a tree of its own standing at the top of its own frame, its picture kept once painted, put down whole — and how far
    /// across it reaches: each of its pieces set in the ink it is given, a tab a piece of its own reaching to the next tab stop, the line end
    /// taking no room, and where it wraps, carrying on under its indent in the row beneath where each row after the first starts, a piece
    /// cut there laid as pieces standing for their share of it. Where the style shows whitespace, each space, tab and line end has a faint
    /// mark drawn over it that stands for none of it. Kept as it was laid, to be set down again where it reads the same.
    /// </summary>
    /// <param name="wrapped">Where in the line each row after its first starts, and how far in, or null where lines are kept whole.</param>
    private (LayoutMount Mount, double Reach) Line(ContentPart line, LaidBlock? laid, double height, (List<int> Starts, double Indent)? wrapped)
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
        if (laid is not null)
            laid.Last = new KeptLaying(line, made, (1 + (breaks?.Count ?? 0)) * height, reach, [], Room, IsReadOnly,
                                       TabWidth: Style.TabWidth, ShowsWhitespace: Style.ShowsWhitespace);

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
