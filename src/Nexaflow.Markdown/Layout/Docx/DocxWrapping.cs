using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// What something floating on a page keeps text off, as Word keeps it (20.4.2.15–20.4.2.18): the box it stands in, how text goes round it —
/// beside its box (<c>square</c>), along its outline (<c>tight</c>), into the open parts of its outline too (<c>through</c>), or above and
/// below it only (<c>topAndBottom</c>) — on which of its sides (<c>bothSides</c>, <c>left</c>, <c>right</c>, <c>largest</c>), the distance it
/// keeps text at on each side, and its outline where it has one: points across its box, each a share of the box's width and height. All in
/// the page's device-independent pixels.
/// </summary>
internal sealed record DocxKeepOff(LayoutRect Box, string Wrap, string Side, (double Top, double Bottom, double Left, double Right) Distance,
                                   IReadOnlyList<(double X, double Y)>? Outline)
{
    /// <summary>
    /// What a drawing placed in <paramref name="box"/> keeps text off, as its placement says — or null where it keeps none: set on its line,
    /// hidden, or written to let text run over it (<c>wrapNone</c>). The room its effects take round it — a shadow, a glow — is kept off too.
    /// </summary>
    public static DocxKeepOff? Of(DrawingPlacement placement, LayoutRect box)
    {
        if (placement.Inline || placement.Hidden || placement.Wrap is not ("square" or "tight" or "through" or "topAndBottom")) return null;

        var (left, top, right, bottom) = placement.EffectExtent;
        var grown = new LayoutRect(box.X - DocxUnits.Dip(left), box.Y - DocxUnits.Dip(top), box.Width + DocxUnits.Dip(left + right), box.Height + DocxUnits.Dip(top + bottom));
        var distance = (DocxUnits.Dip(placement.Distance.Top), DocxUnits.Dip(placement.Distance.Bottom), DocxUnits.Dip(placement.Distance.Left), DocxUnits.Dip(placement.Distance.Right));
        var outline = placement.Wrap is "tight" or "through" && placement.WrapPolygon is { Count: >= 3 } polygon ? polygon : null;
        return new DocxKeepOff(outline is null ? grown : box, placement.Wrap, placement.WrapSide, distance, outline);
    }

    /// <summary>
    /// How far down the page it keeps text off from: its box's top, less the distance kept above it — which text set along an outline does
    /// not keep, as Word sets it.
    /// </summary>
    public double Top => Outline is null ? Box.Y - Distance.Top : Box.Y;

    /// <summary>How far down the page it keeps text off to.</summary>
    public double Bottom => Outline is null ? Box.Bottom + Distance.Bottom : Box.Bottom;

    /// <summary>How far a band may reach into it, in device-independent pixels, and still miss it — what working a place out again from another can be off by.</summary>
    private const double Hair = 0.01;

    /// <summary>
    /// What it keeps text off across a band of the page from <paramref name="top"/> to <paramref name="bottom"/>, onto <paramref name="into"/>:
    /// its box, or the part of its outline in the band — one stretch, from the outline's left to its right, where text goes round it; each
    /// stretch the outline covers, where text goes through it — with the distance kept either side. Nothing where the band misses it.
    /// </summary>
    public void Across(double top, double bottom, List<(double From, double To)> into)
    {
        into.Clear();
        // A band meeting it by no more than a hair misses it: a line moved down to its foot, worked out from where its paragraph stands, is past it.
        if (bottom <= this.Top + Hair || top >= this.Bottom - Hair) return;

        if (Outline is null)
        {
            into.Add((Box.X - Distance.Left, Box.Right + Distance.Right));
            return;
        }

        DocxOutlines.Covered(Outline, Box, top, bottom, into, whole: Wrap != "through");
        for (var at = 0; at < into.Count; at++) into[at] = (into[at].From - Distance.Left, into[at].To + Distance.Right);
    }
}

/// <summary>
/// Where the drawings floating on a page leave text room (<see cref="DocxKeepOff"/>): across a band of the page — a line about to be set —
/// the stretches left between what they keep it off, as Word leaves them.
/// </summary>
internal static class DocxWrapping
{
    /// <summary>The narrowest room a line is set in beside something floating: narrower, it takes no words, and the line goes on past it.</summary>
    public static double Narrowest => DocxUnits.Dip(300 / 20.0);

    /// <summary>
    /// The room a band of the page from <paramref name="top"/> to <paramref name="bottom"/> leaves between <paramref name="left"/> and
    /// <paramref name="right"/> — a column's edges — round everything <paramref name="keepOffs"/> keeps text off there, onto <paramref name="into"/>,
    /// left to right, every stretch narrower than <see cref="Narrowest"/> left out. Each keeps text off what it stands across, and off one side of
    /// it more where its words go on one side only: the side it names, or the wider. Handed back is where down the page the room next changes —
    /// the foot of the highest of them the band meets — or infinity where it meets none.
    /// </summary>
    public static double Free(IReadOnlyList<DocxKeepOff> keepOffs, double top, double bottom, double left, double right, List<(double Start, double End)> into)
    {
        into.Clear();
        into.Add((left, right));
        var below = double.PositiveInfinity;
        var across = new List<(double From, double To)>();

        foreach (var keepOff in keepOffs)
        {
            keepOff.Across(top, bottom, across);
            if (across.Count == 0) continue;

            var (from, to) = (across.Min(stretch => stretch.From), across.Max(stretch => stretch.To));
            if (to <= left || from >= right) continue;

            below = Math.Min(below, keepOff.Bottom);
            if (keepOff.Wrap == "topAndBottom")
            {
                into.Clear();
                continue;
            }

            var side = keepOff.Side == "largest" ? (from - left >= right - to ? "left" : "right") : keepOff.Side;
            switch (side)
            {
                case "left":
                    Taken(into, from, double.PositiveInfinity);
                    break;

                case "right":
                    Taken(into, double.NegativeInfinity, to);
                    break;

                default:
                    foreach (var (start, end) in across) Taken(into, start, end);
                    break;
            }
        }

        into.RemoveAll(stretch => stretch.End - stretch.Start < Narrowest);
        return below;
    }

    /// <summary>
    /// How far down a block <paramref name="height"/> tall, across from <paramref name="left"/> to <paramref name="right"/>, standing from
    /// <paramref name="top"/>, comes to past everything in <paramref name="keepOffs"/> whose box it would cross — as Word moves a table's row down past
    /// what floats beside it rather than set it round it, the space a float keeps round it no reason to: a table stands in it — to below the space kept
    /// under it; or <paramref name="top"/> where it crosses none.
    /// </summary>
    public static double Past(IReadOnlyList<DocxKeepOff> keepOffs, double top, double height, double left, double right)
    {
        for (var moved = true; moved;)
        {
            moved = false;
            foreach (var keepOff in keepOffs)
            {
                var box = keepOff.Box;
                if (box.Right <= left + Hair || box.X >= right - Hair || box.Bottom <= top + Hair || box.Y >= top + height - Hair || keepOff.Bottom <= top) continue;

                top = keepOff.Bottom;
                moved = true;
            }
        }

        return top;
    }

    /// <summary>How near two edges come and still not cross: what floating rounding leaves where one stands on the other.</summary>
    private const double Hair = 0.01;

    /// <summary>Takes <paramref name="from"/> to <paramref name="to"/> out of the stretches <paramref name="room"/> holds.</summary>
    private static void Taken(List<(double Start, double End)> room, double from, double to)
    {
        for (var at = room.Count - 1; at >= 0; at--)
        {
            var (start, end) = room[at];
            if (to <= start || from >= end) continue;

            room.RemoveAt(at);
            if (to < end) room.Insert(at, (to, end));
            if (from > start) room.Insert(at, (start, from));
        }
    }
}

/// <summary>What a drawing's outline covers across a band of the page — the outline Word keeps text off when it sets text along it.</summary>
internal static class DocxOutlines
{
    /// <summary>
    /// The stretches across the page <paramref name="outline"/> — points each a share of <paramref name="box"/> — covers anywhere between
    /// <paramref name="top"/> and <paramref name="bottom"/>, onto <paramref name="into"/>, left to right: as one stretch from its leftmost to its
    /// rightmost where <paramref name="whole"/>, else each stretch it covers, the open parts between them left. A band is read at its edges and at
    /// every corner of the outline inside it, where alone what the outline covers turns, and what it covers between two of those is the room
    /// between what it covers at each.
    /// </summary>
    public static void Covered(IReadOnlyList<(double X, double Y)> outline, LayoutRect box, double top, double bottom, List<(double From, double To)> into, bool whole)
    {
        into.Clear();
        var points = new (double X, double Y)[outline.Count];
        for (var at = 0; at < outline.Count; at++) points[at] = (box.X + (outline[at].X * box.Width), box.Y + (outline[at].Y * box.Height));

        var heights = new List<double> { Math.Max(top, points.Min(point => point.Y)), Math.Min(bottom, points.Max(point => point.Y)) };
        if (heights[0] > heights[1]) return;

        foreach (var point in points)
            if (point.Y > heights[0] && point.Y < heights[1]) heights.Add(point.Y);
        heights.Sort();

        var crossings = new List<double>();
        List<(double From, double To)>? above = null;
        foreach (var y in heights)
        {
            var at = Across(points, y, crossings);
            if (above is not null && above.Count == at.Count)
                for (var each = 0; each < at.Count; each++) into.Add((Math.Min(above[each].From, at[each].From), Math.Max(above[each].To, at[each].To)));
            else
            {
                into.AddRange(at);
                if (above is not null) into.AddRange(above);
            }

            above = at;
        }

        into.Sort((one, other) => one.From.CompareTo(other.From));
        Merged(into, whole);
    }

    /// <summary>What <paramref name="points"/>, an outline, covers along the line across the page <paramref name="y"/> down: between each pair of its edges' crossings.</summary>
    private static List<(double From, double To)> Across((double X, double Y)[] points, double y, List<double> crossings)
    {
        crossings.Clear();
        for (var at = 0; at < points.Length; at++)
        {
            var (one, other) = (points[at], points[(at + 1) % points.Length]);
            if (one.Y == other.Y)
            {
                // An edge lying along the line covers what it spans.
                if (one.Y == y)
                {
                    crossings.Add(Math.Min(one.X, other.X));
                    crossings.Add(Math.Max(one.X, other.X));
                }

                continue;
            }

            if (y < Math.Min(one.Y, other.Y) || y > Math.Max(one.Y, other.Y)) continue;

            crossings.Add(one.X + ((y - one.Y) / (other.Y - one.Y) * (other.X - one.X)));
        }

        crossings.Sort();
        var covered = new List<(double From, double To)>(crossings.Count / 2);
        for (var at = 0; at + 1 < crossings.Count; at += 2) covered.Add((crossings[at], crossings[at + 1]));
        if (crossings.Count % 2 == 1) covered.Add((crossings[^1], crossings[^1]));
        return covered;
    }

    /// <summary>Stretches sorted by where they start, overlapping ones joined — all of them into one where <paramref name="whole"/>.</summary>
    private static void Merged(List<(double From, double To)> stretches, bool whole)
    {
        if (stretches.Count == 0) return;

        if (whole)
        {
            var (from, to) = (stretches.Min(stretch => stretch.From), stretches.Max(stretch => stretch.To));
            stretches.Clear();
            stretches.Add((from, to));
            return;
        }

        var joined = 0;
        for (var at = 1; at < stretches.Count; at++)
        {
            if (stretches[at].From <= stretches[joined].To) stretches[joined] = (stretches[joined].From, Math.Max(stretches[joined].To, stretches[at].To));
            else stretches[++joined] = stretches[at];
        }

        stretches.RemoveRange(joined + 1, stretches.Count - joined - 1);
    }
}

/// <summary>
/// The room a paragraph's lines are set in where something beside it keeps text off (<see cref="DocxLineSetter.Set"/>) — asked for each line,
/// down the paragraph from its top.
/// </summary>
internal interface IDocxLineRoom
{
    /// <summary>
    /// The room a line <paramref name="top"/> down the paragraph's lines and <paramref name="height"/> tall has across the paragraph's <paramref name="width"/>,
    /// onto <paramref name="into"/>, as stretches from the paragraph's left — and where down its lines that room next changes, infinity where
    /// nothing keeps text off it. The paragraph's <paramref name="first"/> line has the space before the paragraph with it.
    /// </summary>
    double Free(double top, double height, double width, bool first, List<(double Start, double End)> into);
}

/// <summary>
/// The room a page leaves a paragraph put down on it at <paramref name="x"/>, <paramref name="y"/>: round everything floating on the page that keeps
/// text off (<paramref name="keepOffs"/>).
/// </summary>
internal sealed class DocxPageRoom(IReadOnlyList<DocxKeepOff> keepOffs, double x, double y, double before = 0) : IDocxLineRoom
{
    /// <inheritdoc/>
    public double Free(double top, double height, double width, bool first, List<(double Start, double End)> into)
    {
        // The first line's room starts above the space before it; the lines after it are counted from below that space.
        var from = first ? y + top : y + before + top;
        var to = from + height + (first ? before : 0);

        var below = DocxWrapping.Free(keepOffs, from, to, x, x + width, into);
        for (var at = 0; at < into.Count; at++) into[at] = (into[at].Start - x, into[at].End - x);
        return below - (from - top);
    }

    /// <summary>
    /// Whether anything on the page keeps text off a paragraph <paramref name="width"/> wide from its top down: something standing across it, lower
    /// than its top.
    /// </summary>
    public bool Meets(double width)
    {
        foreach (var keepOff in keepOffs)
            if (keepOff.Bottom > y && keepOff.Box.X - keepOff.Distance.Left < x + width && keepOff.Box.Right + keepOff.Distance.Right > x) return true;

        return false;
    }
}
