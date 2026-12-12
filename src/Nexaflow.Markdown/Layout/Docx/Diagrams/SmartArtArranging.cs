using Nexaflow.Markdown.Docx.Diagrams;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Diagrams;

/// <summary>
/// The algorithms a layout node lays its children by (21.4.2 <c>dgm:alg</c>), each placing the children inside the node's box from the sizes
/// their constraints ask for: <c>composite</c> by their edges, <c>lin</c> in a line, <c>snake</c> in rows or columns, <c>cycle</c> round a
/// circle, <c>pyra</c> as a pyramid's levels; then each <c>conn</c> child between the shapes it connects. Text (<c>tx</c>) and space
/// (<c>sp</c>) lay nothing inside them; the hierarchies are <see cref="SmartArtHierarchy"/>'s.
/// </summary>
internal static class SmartArtArranging
{
    /// <summary>Places the children of <paramref name="holder"/>, whose box is set, as its algorithm says.</summary>
    public static void Arrange(SmartArtLaid holder, SmartArtFit fit)
    {
        if (holder.Children.Count == 0) return;

        var algorithm = holder.Node.Algorithm;
        switch (algorithm.Type)
        {
            case "lin":
                Linear(holder, algorithm, fit);
                break;

            case "snake":
                Snake(holder, algorithm, fit);
                break;

            case "cycle":
                Cycle(holder, algorithm, fit);
                break;

            case "pyra":
                Pyramid(holder, algorithm);
                break;

            case "tx" or "sp" or "conn":
                foreach (var child in holder.Children) Place(child, holder.X, holder.Y, holder.Width, holder.Height);
                break;

            default:
                Composite(holder, algorithm, fit);
                break;
        }

        foreach (var child in holder.Children) Customised(child);
    }

    /// <summary>Gives every connector among <paramref name="holder"/>'s children its way, once the shapes it connects are placed.</summary>
    public static void Connect(SmartArtLaid holder, SmartArtLaid root, SmartArtData data, SmartArtFit fit)
    {
        foreach (var child in holder.Children)
        {
            if (child.Node.Algorithm.Type != "conn") continue;

            Connector(child, root, data, fit);

            // What a connector holds — the text along it — stands where it does, turned as it is.
            foreach (var inside in child.SelfAndDescendants().Skip(1))
            {
                Place(inside, child.X, child.Y, child.Width, child.Height);
                inside.Rotation = child.Rotation;
                inside.Hidden |= child.Hidden;
            }
        }
    }

    private static void Place(SmartArtLaid child, double x, double y, double width, double height)
    {
        child.X = x;
        child.Y = y;
        child.Width = Math.Max(0, width);
        child.Height = Math.Max(0, height);
        child.Rotation = child.Node.Shape?.Rotation ?? 0;
    }

    /// <summary>Moves, sizes and turns <paramref name="child"/> as somebody customised it away from where its layout put it.</summary>
    private static void Customised(SmartArtLaid child)
    {
        if (child.Node.Presentation?.Settings.Customised is not { } custom || custom == SmartArtCustomisation.Usual) return;

        var (centreX, centreY) = (child.CentreX, child.CentreY);
        var (width, height) = (child.Width * custom.ScaleX, child.Height * custom.ScaleY);
        centreX += (child.Width * custom.LinearX) + (child.Width * custom.NeighbourX);
        centreY += (child.Height * custom.LinearY) + (child.Height * custom.NeighbourY);

        var (dx, dy) = (centreX - (width / 2) - child.X, centreY - (height / 2) - child.Y);
        child.Width = width;
        child.Height = height;
        child.X += dx;
        child.Y += dy;
        if (custom.Angle is { } angle) child.Rotation += angle;
        child.FlipH ^= custom.FlipH;
        child.FlipV ^= custom.FlipV;
    }

    // ── composite ───────────────────────────────────────────────────────────

    /// <summary>
    /// Each child placed by its own edges inside the holder (21.4.2 composite): from its left, right or centre and its width — its left edge 0,
    /// its size the holder's, where nothing says otherwise — and moved and grown by any offsets; the holder first kept to the aspect its
    /// <c>ar</c> parameter asks for.
    /// </summary>
    private static void Composite(SmartArtLaid holder, SmartArtAlgorithm algorithm, SmartArtFit fit)
    {
        var aspect = algorithm.Number("ar", 0);
        if (aspect > 0 && holder.Width > 0 && holder.Height > 0)
        {
            var (width, height) = holder.Width / holder.Height > aspect ? (holder.Height * aspect, holder.Height) : (holder.Width, holder.Width / aspect);
            holder.X += (holder.Width - width) / 2;
            holder.Y += (holder.Height - height) / 2;
            holder.Width = width;
            holder.Height = height;
        }

        foreach (var child in holder.Children)
        {
            var (width, height) = SmartArtConstraining.Wanted(child, holder, fit);
            var left = child.Value("l") ?? (child.Value("ctrX") is { } centreX ? centreX - (width / 2) : child.Value("r") is { } right ? right - width : 0);
            var top = child.Value("t") ?? (child.Value("ctrY") is { } centreY ? centreY - (height / 2) : child.Value("b") is { } bottom ? bottom - height : 0);

            left += (child.Value("lOff") ?? 0) + (child.Value("ctrXOff") ?? 0);
            top += (child.Value("tOff") ?? 0) + (child.Value("ctrYOff") ?? 0);
            width += child.Value("wOff") ?? 0;
            height += child.Value("hOff") ?? 0;

            Place(child, holder.X + left, holder.Y + top, width, height);
        }
    }

    // ── lin ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// The children in a line (21.4.2 linear): one after another the way <c>linDir</c> runs, each its own size — one whose length along the line is
    /// written below nought stepping back along it by as much and drawing nothing, so what follows it stands over what came before — the whole scaled
    /// down where it does not fit the holder either way, once the rules of the shapes along it can narrow them no further (<see cref="SmartArtFit.Overflowing"/>);
    /// the line aligned in the holder as <c>horzAlign</c> or <c>vertAlign</c> says, each child across it as <c>nodeVertAlign</c> or <c>nodeHorzAlign</c> says.
    /// </summary>
    private static void Linear(SmartArtLaid holder, SmartArtAlgorithm algorithm, SmartArtFit fit)
    {
        var direction = algorithm.Parameter("linDir", "fromL");
        var across = direction is "fromL" or "fromR";
        var children = holder.Children;

        var sizes = children.Select(child => SmartArtConstraining.Wanted(child, holder, fit)).ToList();
        double Along(int at) => children[at].Value(across ? "w" : "h") is < 0 and var back ? back : across ? sizes[at].Width : sizes[at].Height;
    double Across(int at) => children[at].Node.Algorithm.Type == "lin" && children[at].Value(across ? "h" : "w") is null
            ? Measured(children[at], down: across, fit)
            : across ? sizes[at].Height : sizes[at].Width;

        // Room between neighbours only where no transition stands between them to make it.
        var spaced = children.All(child => SmartArtPointTypes.IsItem(child.Node.Point.Type));
        var gap = spaced ? holder.Value("sp") ?? 0 : 0;

        var length = Enumerable.Range(0, children.Count).Sum(Along) + (gap * Math.Max(0, children.Count - 1));
        var breadth = Enumerable.Range(0, children.Count).Select(Across).DefaultIfEmpty(0).Max();
        var (room, roomAcross) = across ? (holder.Width, holder.Height) : (holder.Height, holder.Width);

        var scale = 1.0;
        if (length > room && length > 0)
        {
            scale = room / length;
            fit.Overflowing[holder.Node] = scale;
        }

        if (breadth * scale > roomAcross && breadth > 0) scale = roomAcross / breadth;

        var lineAlign = across ? algorithm.Parameter("horzAlign", "ctr") : algorithm.Parameter("vertAlign", "mid");
        var nodeAlign = across ? algorithm.Parameter("nodeVertAlign", "mid") : algorithm.Parameter("nodeHorzAlign", "ctr");
        var free = room - (length * scale);
        var start = lineAlign switch
        {
            "l" or "t" or "none" => 0,
            "r" or "b" => free,
            _ => free / 2,
        };

        // The line as broad as its broadest child, placed across the holder as vertAlign or horzAlign says; each child across the line as
        // nodeVertAlign or nodeHorzAlign says.
        var band = breadth * scale;
        var bandAt = (across ? algorithm.Parameter("vertAlign", "mid") : algorithm.Parameter("horzAlign", "ctr")) switch
        {
            "t" or "l" or "none" => 0,
            "b" or "r" => roomAcross - band,
            _ => (roomAcross - band) / 2,
        };

        var reversed = direction is "fromR" or "fromB";
        var at = start;
        for (var index = 0; index < children.Count; index++)
        {
            var (along, side) = (Along(index) * scale, Across(index) * scale);
            var offset = bandAt + nodeAlign switch
            {
                "t" or "l" => 0,
                "b" or "r" => band - side,
                _ => (band - side) / 2,
            };

            var drawn = Math.Max(0, along);
            var position = reversed ? room - at - drawn : at;
            if (across) Place(children[index], holder.X + position, holder.Y + offset, drawn, side);
            else Place(children[index], holder.X + offset, holder.Y + position, side, drawn);

            at += along + (gap * scale);
        }
    }

    /// <summary>
    /// How far <paramref name="line"/>, a line not yet laid, runs down — or across, where <paramref name="down"/> says not — by what it holds, sized
    /// by the constraints it gives them: their lengths together, gaps and steps back included, where it runs that way; the longest of them where it
    /// runs the other. What a line holding it lays it as long as, where nothing constrains it to be longer.
    /// </summary>
    private static double Measured(SmartArtLaid line, bool down, SmartArtFit fit)
    {
        SmartArtConstraining.Apply(line, fit);
        if (line.Children.Count == 0) return 0;

        var type = down ? "h" : "w";
        // Each as long as the line will lay it — grown to fit its text, held within its bounds — a length written below nought kept as the step back
        // it is.
        var extents = line.Children.Select(child => child.Value(type) is < 0 and var back ? back
                                                    : down ? SmartArtConstraining.Wanted(child, line, fit).Height
                                                    : SmartArtConstraining.Wanted(child, line, fit).Width).ToList();

        var runsDown = line.Node.Algorithm.Parameter("linDir", "fromL") is "fromT" or "fromB";
        if (runsDown != down) return extents.Max();

        var spaced = line.Children.All(child => SmartArtPointTypes.IsItem(child.Node.Point.Type));
        return extents.Sum() + ((spaced ? line.Value("sp") ?? 0 : 0) * (extents.Count - 1));
    }

    // ── snake ───────────────────────────────────────────────────────────────

    /// <summary>
    /// The children in rows — or columns, for <c>flowDir="col"</c> — as a snake lays them (21.4.2 snake): nodes in order, the transition after
    /// each the room before the next, a row broken where the next node would leave the canvas — at the count giving the nodes the most room
    /// (<c>bkpt="endCnv"</c>), as near square as can be (<c>bal</c>), or after a fixed count (<c>fixed</c>, <c>bkPtFixedVal</c>); rows growing
    /// from the corner <c>grDir</c> names, each the same way or turning back (<c>contDir</c>), a short last row centred where <c>off="ctr"</c>.
    /// </summary>
    private static void Snake(SmartArtLaid holder, SmartArtAlgorithm algorithm, SmartArtFit fit)
    {
        var rowsFirst = algorithm.Parameter("flowDir", "row") != "col";
        var corner = algorithm.Parameter("grDir", "tL");
        var turnsBack = algorithm.Parameter("contDir", "sameDir") == "revDir";
        var centred = algorithm.Parameter("off", "ctr") == "ctr";
        var breakpoint = algorithm.Parameter("bkpt", "endCnv");

        var nodes = new List<(SmartArtLaid Laid, double Width, double Height)>();
        var spacers = new List<SmartArtLaid>();
        double? spacing = null;
        foreach (var child in holder.Children)
        {
            var (width, height) = SmartArtConstraining.Wanted(child, holder, fit);
            if (SmartArtPointTypes.IsItem(child.Node.Point.Type)) nodes.Add((child, width, height));
            else
            {
                spacers.Add(child);
                spacing ??= rowsFirst ? width : height;
            }
        }

        if (nodes.Count == 0)
        {
            foreach (var spacer in spacers) Place(spacer, holder.X, holder.Y, 0, 0);
            return;
        }

        // The room between nodes along a row, and between rows: the transitions', and the holder's own spacing where it sets one.
        var gap = spacing ?? holder.Value("sp") ?? 0;
        var rowGap = holder.Value("sp") ?? gap;

        double Along((SmartArtLaid Laid, double Width, double Height) node) => rowsFirst ? node.Width : node.Height;
        double Across((SmartArtLaid Laid, double Width, double Height) node) => rowsFirst ? node.Height : node.Width;
        var (room, roomAcross) = rowsFirst ? (holder.Width, holder.Height) : (holder.Height, holder.Width);

        // The scale a layout of so many to a row comes to: the most the nodes may be scaled for every row and all of them to fit.
        double ScaleFor(int perRow)
        {
            var (longest, tall) = (0.0, 0.0);
            for (var first = 0; first < nodes.Count; first += perRow)
            {
                var row = nodes.Skip(first).Take(perRow).ToList();
                longest = Math.Max(longest, row.Sum(Along) + (gap * (row.Count - 1)));
                tall += row.Max(Across);
            }

            tall += rowGap * (((nodes.Count + perRow - 1) / perRow) - 1);
            var scale = Math.Min(longest > 0 ? room / longest : 1, tall > 0 ? roomAcross / tall : 1);
            return Math.Min(1, scale);
        }

        int perRow;
        switch (breakpoint)
        {
            case "fixed":
                perRow = Math.Clamp((int)algorithm.Number("bkPtFixedVal", 2), 1, nodes.Count);
                break;

            case "bal":
                perRow = Math.Clamp((int)Math.Ceiling(Math.Sqrt(nodes.Count)), 1, nodes.Count);
                break;

            default:
                perRow = 1;
                var best = ScaleFor(1);
                for (var count = 2; count <= nodes.Count; count++)
                {
                    var scale = ScaleFor(count);
                    if (scale > best + 1e-9) (best, perRow) = (scale, count);
                }

                break;
        }

        var fitted = ScaleFor(perRow);
        var rows = (nodes.Count + perRow - 1) / perRow;
        var rowLengths = new double[rows];
        var rowBreadths = new double[rows];
        for (var row = 0; row < rows; row++)
        {
            var members = nodes.Skip(row * perRow).Take(perRow).ToList();
            rowLengths[row] = (members.Sum(Along) + (gap * (members.Count - 1))) * fitted;
            rowBreadths[row] = members.Max(Across) * fitted;
        }

        var widest = rowLengths.Max();
        var total = rowBreadths.Sum() + (rowGap * fitted * (rows - 1));
        var fromEnd = rowsFirst ? corner is "tR" or "bR" : corner is "bL" or "bR";
        var fromBottom = rowsFirst ? corner is "bL" or "bR" : corner is "tR" or "bR";

        var startAcross = (roomAcross - total) / 2;
        var acrossAt = startAcross;
        for (var row = 0; row < rows; row++)
        {
            var reversed = fromEnd ^ (turnsBack && row % 2 == 1);
            var indent = (room - widest) / 2 + (centred ? (widest - rowLengths[row]) / 2 : reversed ? widest - rowLengths[row] : 0);
            var along = 0.0;
            var rowAcross = fromBottom ? roomAcross - acrossAt - rowBreadths[row] : acrossAt;

            for (var index = row * perRow; index < Math.Min(nodes.Count, (row + 1) * perRow); index++)
            {
                var node = nodes[index];
                var (length, breadth) = (Along(node) * fitted, Across(node) * fitted);
                var position = reversed ? indent + rowLengths[row] - along - length : indent + along;
                var offset = rowAcross + ((rowBreadths[row] - breadth) / 2);

                if (rowsFirst) Place(node.Laid, holder.X + position, holder.Y + offset, length, breadth);
                else Place(node.Laid, holder.X + offset, holder.Y + position, breadth, length);

                along += length + (gap * fitted);
            }

            acrossAt += rowBreadths[row] + (rowGap * fitted);
        }

        // A transition stands in the room after the node before it, its own size scaled with the nodes.
        foreach (var spacer in spacers)
        {
            var (width, height) = SmartArtConstraining.Wanted(spacer, holder, fit);
            var before = Before(holder.Children, spacer);
            var (x, y) = before is null ? (holder.X, holder.Y)
                : rowsFirst ? (before.Right, before.CentreY - (height * fitted / 2)) : (before.CentreX - (width * fitted / 2), before.Bottom);
            Place(spacer, x, y, width * fitted, height * fitted);
        }
    }

    private static SmartArtLaid? Before(List<SmartArtLaid> children, SmartArtLaid of)
    {
        SmartArtLaid? before = null;
        foreach (var child in children)
        {
            if (ReferenceEquals(child, of)) return before;
            if (SmartArtPointTypes.IsItem(child.Node.Point.Type)) before = child;
        }

        return before;
    }

    // ── cycle ───────────────────────────────────────────────────────────────

    /// <summary>
    /// The nodes round a circle (21.4.2 cycle): from <c>stAng</c> degrees clockwise from the top, spread over <c>spanAng</c> — the whole way
    /// round, or from the first to the last; the first in the middle where <c>ctrShpMap="fNode"</c>; each turned along the circle where
    /// <c>rotPath="alongPath"</c>. The circle is as wide as the holder's <c>diam</c> says, else wide enough that neighbours stand
    /// <c>sibSp</c> apart; the whole scaled down to fit the holder, and centred in it.
    /// </summary>
    private static void Cycle(SmartArtLaid holder, SmartArtAlgorithm algorithm, SmartArtFit fit)
    {
        var start = algorithm.Number("stAng", 0);
        var span = algorithm.Number("spanAng", 360);
        var centreFirst = algorithm.Parameter("ctrShpMap", "none") == "fNode";
        var along = algorithm.Parameter("rotPath", "none") == "alongPath";

        var nodes = new List<(SmartArtLaid Laid, double Width, double Height)>();
        foreach (var child in holder.Children)
        {
            var (width, height) = SmartArtConstraining.Wanted(child, holder, fit);
            if (SmartArtPointTypes.IsItem(child.Node.Point.Type) && child.Node.Algorithm.Type != "conn") nodes.Add((child, width, height));
            else Place(child, holder.CentreX - (width / 2), holder.CentreY - (height / 2), width, height);
        }

        if (nodes.Count == 0) return;

        var centre = centreFirst ? nodes[0] : default;
        var round = centreFirst ? nodes.Skip(1).ToList() : nodes;
        var count = round.Count;
        var step = count == 0 ? 0 : Math.Abs(span) >= 360 ? span / count : count > 1 ? span / (count - 1) : 0;

        var largest = round.Select(node => Math.Max(node.Width, node.Height)).DefaultIfEmpty(0).Max();
        var spacing = holder.Value("sibSp") ?? 0;
        double radius;
        if (holder.Value("diam") is { } diameter) radius = diameter / 2;
        else if (count <= 1) radius = centreFirst && count == 1 ? Math.Max(largest, centre.Width) : 0;
        else
        {
            var chord = 2 * Math.Sin(Math.Abs(step) * Math.PI / 360);
            radius = chord > 1e-6 ? (largest + spacing) / chord : largest;
        }

        if (centreFirst && count > 0) radius = Math.Max(radius, (Math.Max(centre.Width, centre.Height) + largest) / 2 + spacing);

        // Each node's centre on the circle, about the origin; then the whole fitted to the holder.
        var placed = new List<(SmartArtLaid Laid, double X, double Y, double Width, double Height, double Angle)>();
        if (centreFirst) placed.Add((centre.Laid, 0, 0, centre.Width, centre.Height, 0));
        for (var index = 0; index < count; index++)
        {
            var angle = start + (step * index);
            var radians = angle * Math.PI / 180;
            var radial = radius * (round[index].Laid.Node.Presentation?.Settings.Customised.RadialScale ?? 1);
            placed.Add((round[index].Laid, radial * Math.Sin(radians), -radial * Math.Cos(radians), round[index].Width, round[index].Height, angle));
        }

        var (left, top, right, bottom) = (double.MaxValue, double.MaxValue, double.MinValue, double.MinValue);
        foreach (var (_, x, y, width, height, _) in placed)
        {
            left = Math.Min(left, x - (width / 2));
            top = Math.Min(top, y - (height / 2));
            right = Math.Max(right, x + (width / 2));
            bottom = Math.Max(bottom, y + (height / 2));
        }

        var scale = Math.Min(1, Math.Min(right > left ? holder.Width / (right - left) : 1, bottom > top ? holder.Height / (bottom - top) : 1));
        var (middleX, middleY) = ((left + right) / 2, (top + bottom) / 2);
        foreach (var (laid, x, y, width, height, angle) in placed)
        {
            var (atX, atY) = (holder.CentreX + ((x - middleX) * scale), holder.CentreY + ((y - middleY) * scale));
            Place(laid, atX - (width * scale / 2), atY - (height * scale / 2), width * scale, height * scale);
            if (along) laid.Rotation += angle;
        }

        // The circle the nodes stand on, for what is drawn along it.
        holder.Values["cycleRadius"] = radius * scale;
        holder.Values["cycleCentreX"] = holder.CentreX - (middleX * scale);
        holder.Values["cycleCentreY"] = holder.CentreY - (middleY * scale);
    }

    // ── pyra ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The rows of a pyramid (21.4.2 pyramid), one under another from the top or the bottom (<c>linDir</c>), the narrowest first, together a
    /// triangle: each row a child of the holder — the level shape itself, or a composite holding the level its <c>pyraLvlNode</c> names with
    /// what it says — given the box its level stands in, the level's sides sloping on its neighbours' as a trapezoid's adjustment says. Any accent
    /// shapes (<c>pyraAcctBkgdNode</c>, <c>pyraAcctTxNode</c>) take the share of the width the holder's <c>pyraAcctRatio</c> gives them, beside
    /// each level, after or before it (<c>pyraAcctPos</c>) — placed once the rows are laid (<see cref="Finish"/>), wherever in them they stand.
    /// </summary>
    private static void Pyramid(SmartArtLaid holder, SmartArtAlgorithm algorithm)
    {
        var (fromTop, levelName, _, _, after) = PyramidSays(algorithm);
        var rows = Rows(holder, algorithm);
        var count = rows.Count;
        if (count == 0) return;

        var ratio = Accented(holder, algorithm) ? Math.Clamp(holder.Value("pyraAcctRatio") ?? 0.33, 0, 0.9) : 0;

        var pyramidWidth = holder.Width * (1 - ratio);
        var pyramidLeft = holder.X + (ratio > 0 && !after ? holder.Width - pyramidWidth : 0);
        var levelHeight = holder.Height / count;

        for (var index = 0; index < count; index++)
        {
            var step = fromTop ? index : count - 1 - index;
            var y = holder.Y + (step * levelHeight);

            // The level spans the pyramid's width where its foot stands, its sides sloping in by a level's share of half the base.
            var foot = pyramidWidth * (step + 1) / count;
            var x = pyramidLeft + ((pyramidWidth - foot) / 2);
            Place(rows[index], x, y, foot, levelHeight);

            var inset = pyramidWidth / (2 * count);
            var shortest = Math.Min(foot, levelHeight);
            rows[index].Adjusts = shortest > 0
                ? [new DrawingGuide("adj", FormattableString.Invariant($"val {Math.Round(inset / shortest * 100000)}"))]
                : null;
        }
    }

    /// <summary>What a pyramid's parameters say: which way its rows run, and the layout nodes its levels and accents are made by, and where they stand.</summary>
    private static (bool FromTop, string Level, string Background, string Text, bool After) PyramidSays(SmartArtAlgorithm algorithm) => (
        algorithm.Parameter("linDir", "fromT") != "fromB",
        algorithm.Parameter("pyraLvlNode", string.Empty),
        algorithm.Parameter("pyraAcctBkgdNode", string.Empty),
        algorithm.Parameter("pyraAcctTxNode", string.Empty),
        algorithm.Parameter("pyraAcctPos", "aft") != "bef");

    /// <summary>A pyramid's rows: each child of <paramref name="holder"/> but an accent standing beside the rows rather than in one.</summary>
    private static List<SmartArtLaid> Rows(SmartArtLaid holder, SmartArtAlgorithm algorithm)
    {
        var (_, _, background, text, _) = PyramidSays(algorithm);
        return [.. holder.Children.Where(child => !IsAccent(child, background, text))];
    }

    private static bool IsAccent(SmartArtLaid laid, string background, string text) =>
        (background.Length > 0 && laid.Node.Name == background) || (text.Length > 0 && laid.Node.Name == text);

    /// <summary>The level a pyramid's row stands for: the shape <paramref name="name"/> names in it — the row itself where it is that shape, or none is named.</summary>
    private static SmartArtLaid LevelOf(SmartArtLaid row, string name) =>
        name.Length == 0 || row.Node.Name == name ? row : row.SelfAndDescendants().FirstOrDefault(inside => inside.Node.Name == name) ?? row;

    /// <summary>Whether a pyramid has accents beside its levels: an accent shape among its children or in any of its rows.</summary>
    private static bool Accented(SmartArtLaid holder, SmartArtAlgorithm algorithm)
    {
        var (_, _, background, text, _) = PyramidSays(algorithm);
        return holder.SelfAndDescendants().Skip(1).Any(laid => IsAccent(laid, background, text));
    }

    /// <summary>
    /// What <paramref name="holder"/>'s algorithm places among shapes deeper than its children, once those are laid by their own constraints — which a
    /// pyramid's rows leave as placeholders: each row's level given the row's box and its sides' slope, the text node presenting it set in the box
    /// the level's geometry sets text in, and the accents beside their level.
    /// </summary>
    public static void Finish(SmartArtLaid holder)
    {
        if (holder.Node.Algorithm is not { Type: "pyra" } algorithm) return;

        var (_, levelName, background, text, after) = PyramidSays(algorithm);
        var rows = Rows(holder, algorithm);
        if (rows.Count == 0) return;

        foreach (var row in rows)
        {
            var level = LevelOf(row, levelName);
            if (!ReferenceEquals(level, row))
            {
                var adjusts = row.Adjusts;
                Place(level, row.X, row.Y, row.Width, row.Height);
                level.Adjusts = adjusts;
            }

            var (x, y, width, height) = level.GeometryTextBox();
            foreach (var inside in row.SelfAndDescendants().Skip(1))
                if (!ReferenceEquals(inside, level) && !IsAccent(inside, background, text) && inside.Node.Algorithm.Type == "tx")
                    Place(inside, x, y, width, height);
        }

        if (!Accented(holder, algorithm)) return;

        var ratio = Math.Clamp(holder.Value("pyraAcctRatio") ?? 0.33, 0, 0.9);
        var clear = holder.Width * ratio;

        // Accents beside their level: the background from the level's middle out to the holder's edge, the text in the part clear of it.
        foreach (var accent in holder.SelfAndDescendants().Skip(1).Where(laid => IsAccent(laid, background, text)).ToList())
        {
            var row = rows.FirstOrDefault(candidate => candidate.SelfAndDescendants().Contains(accent))
                      ?? rows.FirstOrDefault(candidate => ReferenceEquals(candidate.Node.Point, accent.Node.Point)) ?? rows[0];
            var level = LevelOf(row, levelName);
            var (x, span) = accent.Node.Name == text
                ? (after ? holder.Right - clear : holder.X, clear)
                : (after ? level.CentreX : holder.X, after ? holder.Right - level.CentreX : level.CentreX - holder.X);
            Place(accent, x, level.Y, Math.Max(0, span), level.Height);
        }
    }

    // ── conn ────────────────────────────────────────────────────────────────

    /// <summary>
    /// A connector between the shapes its transition joins (21.4.2 connector): a sibling transition from the node before it to the node after
    /// — the first, after the last, where a cycle closes — a parent transition from the parent to its child; the shapes found by the layout
    /// nodes its <c>srcNode</c> and <c>dstNode</c> name, else the outermost shape drawn for each point. From the edge of one toward the other
    /// (<c>begPts</c>, <c>endPts</c>), a block arrow standing in the gap (<c>dim="2D"</c>), or a line, straight, bent or curved
    /// (<c>connRout</c>), with the arrowheads <c>begSty</c> and <c>endSty</c> ask for.
    /// </summary>
    private static void Connector(SmartArtLaid connector, SmartArtLaid root, SmartArtData data, SmartArtFit fit)
    {
        var algorithm = connector.Node.Algorithm;
        var point = connector.Node.Point;
        if (data.ConnectionOf(point) is not { } connection)
        {
            connector.Hidden = true;
            return;
        }

        SmartArtPoint? from, to;
        if (point.Type == SmartArtPointTypes.ParentTransition)
            (from, to) = (data.Point(connection.Source), data.Point(connection.Destination));
        else
        {
            from = data.Point(connection.Destination);
            to = null;
            if (data.Point(connection.Source) is { } parent)
            {
                var siblings = data.ChildrenOf(parent);
                for (var at = 0; at < siblings.Count; at++)
                    if (ReferenceEquals(siblings[at], connection) && siblings.Count > 1)
                        to = data.Point(siblings[(at + 1) % siblings.Count].Destination);
            }
        }

        var source = from is null ? null : Shape(root, from, algorithm.Parameter("srcNode", string.Empty), connector);
        var target = to is null ? null : Shape(root, to, algorithm.Parameter("dstNode", string.Empty), connector);
        if (source is null || target is null || ReferenceEquals(source, target))
        {
            connector.Hidden = true;
            return;
        }

        var begin = Anchor(source, target, algorithm.Parameter("begPts", "auto"));
        var end = Anchor(target, source, algorithm.Parameter("endPts", "auto"));
        var (dx, dy) = (end.X - begin.X, end.Y - begin.Y);
        var distance = Math.Sqrt((dx * dx) + (dy * dy));

        // Its constraints worked out again now the distance it spans is known, for the padding they make of it.
        connector.Values["connDist"] = distance;
        SmartArtConstraining.Apply(connector, fit);

        if (algorithm.Parameter("dim", "2D") == "1D")
        {
            var route = algorithm.Parameter("connRout", "stra");
            IReadOnlyList<(double, double)> points = route switch
            {
                "bend" when Math.Abs(dx) > 0.01 && Math.Abs(dy) > 0.01 => Math.Abs(dy) >= Math.Abs(dx) * 0.5
                    ? [begin, (begin.X, begin.Y + (dy / 2)), (end.X, begin.Y + (dy / 2)), end]
                    : [begin, (begin.X + (dx / 2), begin.Y), (begin.X + (dx / 2), end.Y), end],
                "curve" or "longCurve" => [begin, Bulge(begin, end, connector.Parent), end],
                _ => [begin, end],
            };

            var startStyle = algorithm.Parameter("begSty", "auto");
            var endStyle = algorithm.Parameter("endSty", "auto");
            connector.Connector = new SmartArtConnectorPath(points, route is "curve" or "longCurve", startStyle == "arr", endStyle is "arr" or "auto");

            var xs = points.Select(p => p.Item1).ToList();
            var ys = points.Select(p => p.Item2).ToList();
            Place(connector, xs.Min(), ys.Min(), xs.Max() - xs.Min(), ys.Max() - ys.Min());
            return;
        }

        // A block arrow in the gap: as long as the gap less its padding, no longer than it asks to be, as thick as it asks.
        var padding = (connector.Value("begPad") ?? 0) + (connector.Value("endPad") ?? 0);
        var room = Math.Max(0, distance - padding);
        var length = connector.Value("w") is { } wanted && wanted > 0 ? Math.Min(wanted, room) : room;
        var thickness = connector.Value("h") is { } thick && thick > 0 ? Math.Min(thick, Math.Max(length, thick)) : length * 0.6;
        if (length <= 0.01)
        {
            connector.Hidden = true;
            return;
        }

        var (middleX, middleY) = ((begin.X + end.X) / 2, (begin.Y + end.Y) / 2);
        Place(connector, middleX - (length / 2), middleY - (thickness / 2), length, thickness);
        connector.Rotation = (connector.Node.Shape?.Rotation ?? 0) + (Math.Atan2(dy, dx) * 180 / Math.PI);
    }

    /// <summary>The shape drawn for <paramref name="point"/>: the one made by the layout node <paramref name="name"/>, else the outermost drawing one.</summary>
    private static SmartArtLaid? Shape(SmartArtLaid root, SmartArtPoint point, string name, SmartArtLaid connector)
    {
        SmartArtLaid? outermost = null, drawing = null;
        foreach (var laid in root.SelfAndDescendants())
        {
            if (!ReferenceEquals(laid.Node.Point, point) || ReferenceEquals(laid, connector) || laid.Node.Algorithm.Type == "conn") continue;
            if (name.Length > 0 && laid.Node.Name == name) return laid;

            outermost ??= laid;
            if (drawing is null && laid.Node.Shape is { Geometry: not null }) drawing = laid;
        }

        return name.Length > 0 ? null : drawing ?? outermost;
    }

    /// <summary>Where a connector leaves <paramref name="shape"/> heading for <paramref name="toward"/>: the point <paramref name="named"/> names, else where the line between their centres crosses its edge.</summary>
    private static (double X, double Y) Anchor(SmartArtLaid shape, SmartArtLaid toward, string named) => named.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() switch
    {
        "ctr" => (shape.CentreX, shape.CentreY),
        "bCtr" => (shape.CentreX, shape.Bottom),
        "tCtr" => (shape.CentreX, shape.Y),
        "midL" => (shape.X, shape.CentreY),
        "midR" => (shape.Right, shape.CentreY),
        "tL" => (shape.X, shape.Y),
        "tR" => (shape.Right, shape.Y),
        "bL" => (shape.X, shape.Bottom),
        "bR" => (shape.Right, shape.Bottom),
        _ => Edge(shape, toward.CentreX, toward.CentreY),
    };

    /// <summary>Where the line from <paramref name="shape"/>'s centre toward a point crosses its edge — its box's, or its ellipse's for a round one.</summary>
    private static (double X, double Y) Edge(SmartArtLaid shape, double towardX, double towardY)
    {
        var (dx, dy) = (towardX - shape.CentreX, towardY - shape.CentreY);
        if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9) return (shape.CentreX, shape.CentreY);

        var (halfWidth, halfHeight) = (shape.Width / 2, shape.Height / 2);
        double reach;
        if (shape.Node.Shape?.Geometry is "ellipse" or "donut" or "pie" or "blockArc" or "chord")
            reach = 1 / Math.Sqrt(((dx / Math.Max(halfWidth, 1e-9)) * (dx / Math.Max(halfWidth, 1e-9))) + ((dy / Math.Max(halfHeight, 1e-9)) * (dy / Math.Max(halfHeight, 1e-9))));
        else
            reach = Math.Min(Math.Abs(dx) > 1e-9 ? halfWidth / Math.Abs(dx) : double.MaxValue, Math.Abs(dy) > 1e-9 ? halfHeight / Math.Abs(dy) : double.MaxValue);

        return (shape.CentreX + (dx * reach), shape.CentreY + (dy * reach));
    }

    /// <summary>The middle point a curved connector bends through: off the straight line, away from the middle of what holds it.</summary>
    private static (double X, double Y) Bulge((double X, double Y) begin, (double X, double Y) end, SmartArtLaid? holder)
    {
        var (middleX, middleY) = ((begin.X + end.X) / 2, (begin.Y + end.Y) / 2);
        var (dx, dy) = (end.X - begin.X, end.Y - begin.Y);
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length < 1e-9) return (middleX, middleY);

        var (normalX, normalY) = (-dy / length, dx / length);
        if (holder is not null && ((middleX - holder.CentreX) * normalX) + ((middleY - holder.CentreY) * normalY) < 0) (normalX, normalY) = (-normalX, -normalY);

        return (middleX + (normalX * length * 0.2), middleY + (normalY * length * 0.2));
    }
}
