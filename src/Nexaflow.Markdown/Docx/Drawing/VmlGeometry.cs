using System.Globalization;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Docx.Drawing;

/// <summary>
/// A VML geometry (ECMA-376 Part 4, 19.1.2.19 <c>path</c>, 19.1.2.6 <c>formulas</c>): a path written in VML's own commands over the
/// shape's coordinate space — <paramref name="OriginX"/>, <paramref name="OriginY"/> and <paramref name="Width"/> by
/// <paramref name="Height"/> of it standing for the shape's box — its numbers given by formulas worked out from the shape's adjust values.
/// What a <c>v:shape</c> writes, over the <c>v:shapetype</c> it names, drawn at any size.
/// </summary>
/// <param name="Fills">Whether the path may be filled at all (<c>v:path fillok</c>).</param>
/// <param name="Strokes">Whether it may be stroked at all (<c>v:path strokeok</c>).</param>
internal sealed record VmlGeometry(double OriginX, double OriginY, double Width, double Height, string Path, IReadOnlyList<string> Formulas,
                                   IReadOnlyList<double> Adjusts, bool Fills, bool Strokes)
{
    public bool Equals(VmlGeometry? other) =>
        other is not null && OriginX == other.OriginX && OriginY == other.OriginY && Width == other.Width && Height == other.Height
        && Path == other.Path && Formulas.SequenceEqual(other.Formulas) && Adjusts.SequenceEqual(other.Adjusts) && Fills == other.Fills
        && Strokes == other.Strokes;

    public override int GetHashCode() => HashCode.Combine(Path, Width, Height, Adjusts.Count);

    /// <summary>
    /// The outlines the path draws <paramref name="width"/> by <paramref name="height"/> from the origin in <paramref name="medium"/>: one
    /// for each of its subpaths (ended by <c>e</c>), with how it is filled — <c>norm</c>, or <c>none</c> where it says <c>nf</c> — and
    /// whether it is stroked.
    /// </summary>
    /// <param name="lineWidth">The width the shape's line is drawn at, in the medium's units — what <c>pixelLineWidth</c> stands for.</param>
    public IReadOnlyList<(LayoutShape Shape, string Fill, bool Stroke)> Outlines(double width, double height, double lineWidth, ILayoutMedium medium)
    {
        var values = VmlFormulas.Worked(this, width, height, lineWidth);
        var drawer = new VmlPathDrawer(this, values, width, height, lineWidth, medium);
        return drawer.Drawn(Path);
    }

    /// <summary>A number the path or a formula names: a number written, an adjust value (<c>#n</c>), a formula's (<c>@n</c>) or a named one.</summary>
    internal double Value(string token, IReadOnlyList<double> formulas, double width, double height, double lineWidth)
    {
        if (token.Length == 0) return 0;

        switch (token[0])
        {
            case '#':
                return int.TryParse(token.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var adjust) && adjust >= 0 && adjust < Adjusts.Count
                    ? Adjusts[adjust] : 0;

            case '@':
                return int.TryParse(token.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var formula) && formula >= 0 && formula < formulas.Count
                    ? formulas[formula] : 0;
        }

        if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return number;

        // Named values (19.1.2.5): the coordinate space, and the shape's own size in device pixels and in English Metric Units.
        var points = (Width: width * 0.75, Height: height * 0.75);
        return token switch
        {
            "width" => Width,
            "height" => Height,
            "xcenter" => OriginX + (Width / 2),
            "ycenter" => OriginY + (Height / 2),
            "xrange" or "yrange" or "xlimo" or "ylimo" => 0,
            "pixelWidth" => width,
            "pixelHeight" => height,
            "pixelLineWidth" => lineWidth,
            "emuWidth" => points.Width * DocxValues.EmuPerPoint,
            "emuHeight" => points.Height * DocxValues.EmuPerPoint,
            "emuWidth2" => points.Width * DocxValues.EmuPerPoint / 2,
            "emuHeight2" => points.Height * DocxValues.EmuPerPoint / 2,
            "lineDrawn" or "hasStroke" or "hasFill" => 1,
            _ => 0,
        };
    }
}

/// <summary>VML's formulas (19.1.2.6 <c>v:f</c>): each worked out in the order written, from what comes before it.</summary>
internal static class VmlFormulas
{
    /// <summary>VML's unit of angle: a degree is 65536 of them.</summary>
    public const double Degree = 65536;

    /// <summary>Every formula of <paramref name="formulas"/> worked out for a shape drawn <paramref name="width"/> by <paramref name="height"/>.</summary>
    public static IReadOnlyList<double> Worked(VmlGeometry geometry, double width, double height, double lineWidth)
    {
        var values = new List<double>(geometry.Formulas.Count);
        foreach (var formula in geometry.Formulas)
        {
            var words = formula.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            double Arg(int at) => at < words.Length ? geometry.Value(words[at], values, width, height, lineWidth) : 0;

            static double Radians(double angle) => angle / Degree * Math.PI / 180;

            var (v, p1, p2) = (Arg(1), Arg(2), Arg(3));
            values.Add(words.Length == 0 ? 0 : words[0] switch
            {
                "val" => v,
                "sum" => v + p1 - p2,
                "prod" => p2 == 0 ? 0 : v * p1 / p2,
                "mid" => (v + p1) / 2,
                "abs" => Math.Abs(v),
                "min" => Math.Min(v, p1),
                "max" => Math.Max(v, p1),
                "if" => v > 0 ? p1 : p2,
                "mod" => Math.Sqrt((v * v) + (p1 * p1) + (p2 * p2)),
                "atan2" => Math.Atan2(p1, v) * 180 / Math.PI * Degree,
                "sin" => v * Math.Sin(Radians(p1)),
                "cos" => v * Math.Cos(Radians(p1)),
                "tan" => v * Math.Tan(Radians(p1)),
                "cosatan2" => v * Math.Cos(Math.Atan2(p2, p1)),
                "sinatan2" => v * Math.Sin(Math.Atan2(p2, p1)),
                "sqrt" => Math.Sqrt(Math.Max(0, v)),
                "sumangle" => v + (p1 * Degree) - (p2 * Degree),
                "ellipse" => p1 == 0 ? 0 : p2 * Math.Sqrt(Math.Max(0, 1 - ((v / p1) * (v / p1)))),
                _ => 0,
            });
        }

        return values;
    }
}

/// <summary>
/// Draws a VML path (19.1.2.19): moves, lines, curves, arcs by box and by angle, elliptical quadrants and quadratic splines, absolute and
/// relative — figures closed by <c>x</c>, subpaths ended by <c>e</c>, each unfilled where it says <c>nf</c> and unstroked where <c>ns</c>.
/// </summary>
internal sealed class VmlPathDrawer(VmlGeometry geometry, IReadOnlyList<double> values, double width, double height, double lineWidth, ILayoutMedium medium)
{
    /// <summary>How far along a quarter of an ellipse a cubic Bézier's control points stand.</summary>
    private const double Kappa = 0.5522847498;

    private readonly List<(LayoutShape Shape, string Fill, bool Stroke)> _outlines = [];
    private readonly List<Figure> _figures = [];
    private Figure? _figure;
    private LayoutPoint _at;
    private bool _filled = true;
    private bool _stroked = true;

    /// <summary>A figure as drawn so far: where it starts, what it draws, whether it is closed.</summary>
    private sealed class Figure(LayoutPoint start)
    {
        public LayoutPoint Start { get; } = start;

        public List<(char Kind, LayoutPoint[] Points, double RadiusX, double RadiusY, bool Large, bool Clockwise)> Segments { get; } = [];

        public bool Closed { get; set; }
    }

    public IReadOnlyList<(LayoutShape Shape, string Fill, bool Stroke)> Drawn(string path)
    {
        foreach (var (command, arguments) in Commands(path)) Command(command, arguments);

        Ended();
        return _outlines;
    }

    private double X(double x) => geometry.Width == 0 ? 0 : (x - geometry.OriginX) * width / geometry.Width;

    private double Y(double y) => geometry.Height == 0 ? 0 : (y - geometry.OriginY) * height / geometry.Height;

    private double Across(double x) => geometry.Width == 0 ? 0 : x * width / geometry.Width;

    private double Down(double y) => geometry.Height == 0 ? 0 : y * height / geometry.Height;

    private void Command(string command, IReadOnlyList<double> a)
    {
        switch (command)
        {
            case "m":
                for (var at = 0; at + 1 < a.Count; at += 2)
                    if (at == 0) MoveTo(new LayoutPoint(X(a[0]), Y(a[1])));
                    else LineTo(new LayoutPoint(X(a[at]), Y(a[at + 1])));
                break;

            case "t":
                for (var at = 0; at + 1 < a.Count; at += 2)
                    if (at == 0) MoveTo(new LayoutPoint(_at.X + Across(a[0]), _at.Y + Down(a[1])));
                    else LineTo(new LayoutPoint(_at.X + Across(a[at]), _at.Y + Down(a[at + 1])));
                break;

            case "l":
                for (var at = 0; at + 1 < a.Count; at += 2) LineTo(new LayoutPoint(X(a[at]), Y(a[at + 1])));
                break;

            case "r":
                for (var at = 0; at + 1 < a.Count; at += 2) LineTo(new LayoutPoint(_at.X + Across(a[at]), _at.Y + Down(a[at + 1])));
                break;

            case "c":
                for (var at = 0; at + 5 < a.Count; at += 6)
                    CurveTo(new LayoutPoint(X(a[at]), Y(a[at + 1])), new LayoutPoint(X(a[at + 2]), Y(a[at + 3])), new LayoutPoint(X(a[at + 4]), Y(a[at + 5])));
                break;

            case "v":
                for (var at = 0; at + 5 < a.Count; at += 6)
                {
                    var from = _at;
                    CurveTo(new LayoutPoint(from.X + Across(a[at]), from.Y + Down(a[at + 1])), new LayoutPoint(from.X + Across(a[at + 2]), from.Y + Down(a[at + 3])),
                            new LayoutPoint(from.X + Across(a[at + 4]), from.Y + Down(a[at + 5])));
                }

                break;

            case "qx" or "qy":
                // Quarters of an ellipse, one after another, each turning the other way: the first leaving along x (qx) or along y (qy).
                var alongX = command == "qx";
                for (var at = 0; at + 1 < a.Count; at += 2)
                {
                    Quadrant(new LayoutPoint(X(a[at]), Y(a[at + 1])), alongX);
                    alongX = !alongX;
                }

                break;

            case "qb":
                Spline(a);
                break;

            case "ae" or "al":
                for (var at = 0; at + 5 < a.Count; at += 6)
                    AngleArc(a[at], a[at + 1], a[at + 2], a[at + 3], a[at + 4] / VmlFormulas.Degree, a[at + 5] / VmlFormulas.Degree, moves: command == "al");
                break;

            case "at" or "ar" or "wa" or "wr":
                for (var at = 0; at + 7 < a.Count; at += 8)
                    BoxArc(a[at], a[at + 1], a[at + 2], a[at + 3], a[at + 4], a[at + 5], a[at + 6], a[at + 7],
                           clockwise: command[0] == 'w', moves: command[1] == 'r');
                break;

            case "x":
                if (_figure is not null)
                {
                    _figure.Closed = true;
                    _at = _figure.Start;
                    _figure = null;
                }

                break;

            case "e":
                Ended();
                break;

            case "nf":
                _filled = false;
                break;

            case "ns":
                _stroked = false;
                break;
        }
    }

    private void MoveTo(LayoutPoint to)
    {
        _figure = null;
        _at = to;
    }

    /// <summary>The figure being drawn, begun where the pen stands if none is.</summary>
    private Figure Drawing()
    {
        if (_figure is null)
        {
            _figure = new Figure(_at);
            _figures.Add(_figure);
        }

        return _figure;
    }

    private void LineTo(LayoutPoint to)
    {
        Drawing().Segments.Add(('l', [to], 0, 0, false, false));
        _at = to;
    }

    private void CurveTo(LayoutPoint first, LayoutPoint second, LayoutPoint to)
    {
        Drawing().Segments.Add(('c', [first, second, to], 0, 0, false, false));
        _at = to;
    }

    /// <summary>A quarter of an ellipse from where the pen stands to <paramref name="to"/>, leaving along x or along y.</summary>
    private void Quadrant(LayoutPoint to, bool alongX)
    {
        var from = _at;
        var (first, second) = alongX
            ? (new LayoutPoint(from.X + ((to.X - from.X) * Kappa), from.Y), new LayoutPoint(to.X, to.Y - ((to.Y - from.Y) * Kappa)))
            : (new LayoutPoint(from.X, from.Y + ((to.Y - from.Y) * Kappa)), new LayoutPoint(to.X - ((to.X - from.X) * Kappa), to.Y));
        CurveTo(first, second, to);
    }

    /// <summary>A quadratic spline: its control points one after another, a point on the curve implied halfway between each two, ending on the last.</summary>
    private void Spline(IReadOnlyList<double> a)
    {
        var points = new List<LayoutPoint>();
        for (var at = 0; at + 1 < a.Count; at += 2) points.Add(new LayoutPoint(X(a[at]), Y(a[at + 1])));
        if (points.Count == 0) return;

        for (var at = 0; at < points.Count - 1; at++)
        {
            var control = points[at];
            var end = at == points.Count - 2 ? points[at + 1] : new LayoutPoint((points[at].X + points[at + 1].X) / 2, (points[at].Y + points[at + 1].Y) / 2);
            var from = _at;
            CurveTo(new LayoutPoint(from.X + (2.0 / 3 * (control.X - from.X)), from.Y + (2.0 / 3 * (control.Y - from.Y))),
                    new LayoutPoint(end.X + (2.0 / 3 * (control.X - end.X)), end.Y + (2.0 / 3 * (control.Y - end.Y))), end);
        }

        if (points.Count == 1) LineTo(points[0]);
    }

    /// <summary>
    /// An arc of the ellipse about (<paramref name="cx"/>, <paramref name="cy"/>) with radii <paramref name="rx"/> and <paramref name="ry"/>,
    /// from the angle <paramref name="start"/> through <paramref name="sweep"/> degrees — angles counter-clockwise from the right — drawn on
    /// from the pen by a line (<c>ae</c>), or begun afresh where it starts (<c>al</c>).
    /// </summary>
    private void AngleArc(double cx, double cy, double rx, double ry, double start, double sweep, bool moves)
    {
        var centre = new LayoutPoint(X(cx), Y(cy));
        var (radiusX, radiusY) = (Math.Abs(Across(rx)), Math.Abs(Down(ry)));

        // Counter-clockwise on the page is the angle falling, y running down it.
        var from = -start * Math.PI / 180;
        var to = from - (sweep * Math.PI / 180);
        Arc(centre, radiusX, radiusY, from, to, moves);
    }

    /// <summary>
    /// An arc of the ellipse that fills the box (<paramref name="x1"/>, <paramref name="y1"/>)–(<paramref name="x2"/>, <paramref name="y2"/>),
    /// from where the line from its centre to the first point meets it to where the line to the second does — counter-clockwise
    /// (<c>at</c>, <c>ar</c>) or clockwise (<c>wa</c>, <c>wr</c>), drawn on from the pen by a line, or begun afresh where it starts
    /// (<c>ar</c>, <c>wr</c>).
    /// </summary>
    private void BoxArc(double x1, double y1, double x2, double y2, double x3, double y3, double x4, double y4, bool clockwise, bool moves)
    {
        var (left, top, right, bottom) = (X(x1), Y(y1), X(x2), Y(y2));
        var centre = new LayoutPoint((left + right) / 2, (top + bottom) / 2);
        var (radiusX, radiusY) = (Math.Abs(right - left) / 2, Math.Abs(bottom - top) / 2);
        if (radiusX == 0 || radiusY == 0)
        {
            if (moves) MoveTo(new LayoutPoint(X(x4), Y(y4)));
            else LineTo(new LayoutPoint(X(x4), Y(y4)));
            return;
        }

        double Angle(double x, double y) => Math.Atan2((Y(y) - centre.Y) / radiusY, (X(x) - centre.X) / radiusX);

        var from = Angle(x3, y3);
        var to = Angle(x4, y4);

        // Clockwise on the page is the angle rising, y running down it; the same point twice is the whole ellipse.
        if (clockwise) { while (to <= from) to += 2 * Math.PI; }
        else { while (to >= from) to -= 2 * Math.PI; }

        Arc(centre, radiusX, radiusY, from, to, moves);
    }

    /// <summary>The arc of an ellipse from the angle <paramref name="from"/> to <paramref name="to"/>, in radians on the page, in steps of no more than a quarter turn.</summary>
    private void Arc(LayoutPoint centre, double radiusX, double radiusY, double from, double to, bool moves)
    {
        LayoutPoint On(double angle) => new(centre.X + (radiusX * Math.Cos(angle)), centre.Y + (radiusY * Math.Sin(angle)));

        var start = On(from);
        if (moves) MoveTo(start);
        else if (_figure is not null || start != _at) LineTo(start);

        if (radiusX == 0 || radiusY == 0 || from == to) return;

        var steps = (int)Math.Ceiling(Math.Abs(to - from) / (Math.PI / 2) - 1e-9);
        var step = (to - from) / Math.Max(1, steps);
        var clockwise = step > 0;
        for (var at = 1; at <= steps; at++)
        {
            var end = On(from + (step * at));
            Drawing().Segments.Add(('a', [end], radiusX, radiusY, false, clockwise));
            _at = end;
        }
    }

    /// <summary>Ends the subpath drawn so far: its figures become one outline, filled and stroked as it says.</summary>
    private void Ended()
    {
        if (_figures.Count > 0)
        {
            var outline = medium.Outline(evenOdd: false);
            var filled = _filled && geometry.Fills;
            var stroked = _stroked && geometry.Strokes;
            foreach (var figure in _figures)
            {
                if (figure.Segments.Count == 0) continue;

                outline.Begin(figure.Start, filled, figure.Closed, stroked);
                foreach (var (kind, points, radiusX, radiusY, large, clockwise) in figure.Segments)
                    switch (kind)
                    {
                        case 'l': outline.LineTo(points[0]); break;
                        case 'c': outline.BezierTo(points[0], points[1], points[2]); break;
                        case 'a': outline.ArcTo(points[0], radiusX, radiusY, 0, large, clockwise); break;
                    }
            }

            _outlines.Add((outline.Close(), filled ? "norm" : "none", stroked));
        }

        _figures.Clear();
        _figure = null;
        _filled = true;
        _stroked = true;
    }

    /// <summary>
    /// A path's commands, each with its numbers worked out: a command is one or two letters; its numbers follow, apart by commas or spaces
    /// or written one straight after another (<c>@4@5</c>) — a number left out between commas, or after the last, standing for nought.
    /// </summary>
    private List<(string Command, IReadOnlyList<double> Arguments)> Commands(string path)
    {
        var commands = new List<(string, IReadOnlyList<double>)>();
        string? command = null;
        var arguments = new List<double>();
        string? pending = null;
        var afterComma = false;

        void Flush()
        {
            if (pending is not null) arguments.Add(Value(pending));
            else if (afterComma) arguments.Add(0);

            if (command is not null) commands.Add((command, arguments.ToArray()));

            arguments.Clear();
            pending = null;
            afterComma = false;
        }

        var at = 0;
        while (at < path.Length)
        {
            var c = path[at];
            if (char.IsAsciiLetter(c))
            {
                Flush();

                var length = at + 1 < path.Length && IsSecondLetter(c, path[at + 1]) ? 2 : 1;
                command = path.Substring(at, length).ToLowerInvariant();
                at += length;
                continue;
            }

            if (c == ',')
            {
                arguments.Add(pending is null ? 0 : Value(pending));
                pending = null;
                afterComma = true;
                at++;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (pending is not null)
                {
                    arguments.Add(Value(pending));
                    pending = null;
                    afterComma = false;
                }

                at++;
                continue;
            }

            // A number, or a value named by # or @: it runs until what cannot carry it on.
            var begin = at;
            at++;
            while (at < path.Length && (char.IsAsciiDigit(path[at]) || (path[at] == '.' && path[begin] is not ('#' or '@')))) at++;

            if (pending is not null) arguments.Add(Value(pending));
            pending = path[begin..at];
            afterComma = false;
        }

        Flush();
        return commands;
    }

    /// <summary>Whether <paramref name="second"/> carries on the command <paramref name="first"/> begins: <c>nf</c>, <c>ns</c>, <c>ae</c>, <c>al</c>, <c>at</c>, <c>ar</c>, <c>wa</c>, <c>wr</c>, <c>qx</c>, <c>qy</c>, <c>qb</c> and the handles <c>ha</c>–<c>hi</c>.</summary>
    private static bool IsSecondLetter(char first, char second) => (char.ToLowerInvariant(first), char.ToLowerInvariant(second)) switch
    {
        ('n', 'f' or 's') => true,
        ('a', 'e' or 'l' or 't' or 'r') => true,
        ('w', 'a' or 'r') => true,
        ('q', 'x' or 'y' or 'b') => true,
        ('h', >= 'a' and <= 'i') => true,
        _ => false,
    };

    private double Value(string token) => geometry.Value(token, values, width, height, lineWidth);
}
