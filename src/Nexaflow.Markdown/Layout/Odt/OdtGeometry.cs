using System.Globalization;

using Nexaflow.Markdown.Odt.Stages;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>
/// The outlines an OpenDocument's shapes are drawn as: a polygon's points, an SVG path, and a custom shape's enhanced geometry — its path's
/// commands, its equations and its modifiers — each read in its view box and drawn at the shape's size.
/// </summary>
internal static class OdtGeometry
{
    /// <summary><c>0 0 21600 21600</c> as the box it names, or null where it names none.</summary>
    public static LayoutRect? ViewBox(string? written)
    {
        if (written is null) return null;

        var numbers = Numbers(written);
        return numbers.Count == 4 && numbers[2] > 0 && numbers[3] > 0 ? new LayoutRect(numbers[0], numbers[1], numbers[2], numbers[3]) : null;
    }

    /// <summary>A polygon or polyline's <c>x,y x,y</c> points, from its view box to its size.</summary>
    public static LayoutShape? Points(ILayoutMedium medium, string? written, LayoutRect view, double width, double height, bool closed)
    {
        var numbers = Numbers(written ?? string.Empty);
        if (numbers.Count < 4) return null;

        var to = Mapping(view, width, height);
        var outline = medium.Outline();

        outline.Begin(to(numbers[0], numbers[1]), filled: closed, closed: closed);
        for (var at = 2; at + 1 < numbers.Count; at += 2) outline.LineTo(to(numbers[at], numbers[at + 1]));

        return outline.Close();
    }

    /// <summary>An SVG path's commands, from its view box to its size.</summary>
    public static LayoutShape? Svg(ILayoutMedium medium, string? written, LayoutRect view, double width, double height)
    {
        if (string.IsNullOrWhiteSpace(written)) return null;

        var to = Mapping(view, width, height);
        var (sx, sy) = (width / view.Width, height / view.Height);
        var outline = medium.Outline();
        var reader = new Reader(written);

        var (x, y) = (0.0, 0.0);
        var (startX, startY) = (0.0, 0.0);
        var (controlX, controlY) = (0.0, 0.0);
        var begun = false;
        var command = 'M';
        var last = ' ';

        while (reader.More)
        {
            if (reader.Command() is { } said) command = said;
            var relative = char.IsLower(command);
            var (ox, oy) = relative ? (x, y) : (0.0, 0.0);

            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    (x, y) = (ox + reader.Number(), oy + reader.Number());
                    (startX, startY) = (x, y);
                    outline.Begin(to(x, y));
                    begun = true;
                    command = relative ? 'l' : 'L';
                    break;

                case 'L':
                    (x, y) = (ox + reader.Number(), oy + reader.Number());
                    Line();
                    break;

                case 'H':
                    x = (relative ? x : 0) + reader.Number();
                    Line();
                    break;

                case 'V':
                    y = (relative ? y : 0) + reader.Number();
                    Line();
                    break;

                case 'C':
                {
                    var (x1, y1, x2, y2) = (ox + reader.Number(), oy + reader.Number(), ox + reader.Number(), oy + reader.Number());
                    (x, y) = (ox + reader.Number(), oy + reader.Number());
                    Curve(x1, y1, x2, y2);
                    break;
                }

                case 'S':
                {
                    var (x1, y1) = last is 'C' or 'S' ? ((2 * x) - controlX, (2 * y) - controlY) : (x, y);
                    var (x2, y2) = (ox + reader.Number(), oy + reader.Number());
                    (x, y) = (ox + reader.Number(), oy + reader.Number());
                    Curve(x1, y1, x2, y2);
                    break;
                }

                case 'Q':
                {
                    var (qx, qy) = (ox + reader.Number(), oy + reader.Number());
                    var (fromX, fromY) = (x, y);
                    (x, y) = (ox + reader.Number(), oy + reader.Number());
                    Quadratic(fromX, fromY, qx, qy);
                    break;
                }

                case 'T':
                {
                    var (qx, qy) = last is 'Q' or 'T' ? ((2 * x) - controlX, (2 * y) - controlY) : (x, y);
                    var (fromX, fromY) = (x, y);
                    (x, y) = (ox + reader.Number(), oy + reader.Number());
                    Quadratic(fromX, fromY, qx, qy);
                    break;
                }

                case 'A':
                {
                    var (rx, ry, turn) = (reader.Number(), reader.Number(), reader.Number());
                    var (large, sweep) = (reader.Number() != 0, reader.Number() != 0);
                    (x, y) = (ox + reader.Number(), oy + reader.Number());
                    Ensure();
                    outline.ArcTo(to(x, y), Math.Abs(rx * sx), Math.Abs(ry * sy), turn, large, sweep);
                    break;
                }

                case 'Z':
                    (x, y) = (startX, startY);
                    begun = false;
                    break;

                default:
                    reader.Skip();
                    break;
            }

            last = char.ToUpperInvariant(command);
        }

        return outline.Close();

        void Ensure()
        {
            if (begun) return;
            outline.Begin(to(x, y));
            begun = true;
        }

        void Line()
        {
            Ensure();
            outline.LineTo(to(x, y));
        }

        void Curve(double x1, double y1, double x2, double y2)
        {
            Ensure();
            outline.BezierTo(to(x1, y1), to(x2, y2), to(x, y));
            (controlX, controlY) = (x2, y2);
        }

        void Quadratic(double fromX, double fromY, double qx, double qy)
        {
            Ensure();
            outline.BezierTo(to(fromX + (2.0 / 3 * (qx - fromX)), fromY + (2.0 / 3 * (qy - fromY))),
                             to(x + (2.0 / 3 * (qx - x)), y + (2.0 / 3 * (qy - y))), to(x, y));
            (controlX, controlY) = (qx, qy);
        }
    }

    // ── Enhanced geometry ───────────────────────────────────────────────────

    /// <summary>
    /// A custom shape's enhanced geometry: its path's commands — moving, lines, curves, arcs and the quarter ellipses, each figure filled and
    /// stroked as its own <c>F</c> and <c>S</c> say — their values read from numbers, the shape's equations, its modifiers and the view box's
    /// names, from its view box to the shape's size.
    /// </summary>
    public static LayoutShape? Enhanced(ILayoutMedium medium, OdtElementNode geometry, double width, double height)
    {
        var view = ViewBox(geometry[OdtNames.Svg.ViewBox]) ?? new LayoutRect(0, 0, 21600, 21600);
        var path = geometry[Draw.EnhancedPath];

        if (string.IsNullOrWhiteSpace(path)) return Preset(medium, geometry[Draw.Type], width, height);

        var mirrorX = geometry[Draw.MirrorHorizontal] == "true";
        var mirrorY = geometry[Draw.MirrorVertical] == "true";
        var plain = Mapping(view, width, height);

        Func<double, double, LayoutPoint> to = (x, y) =>
        {
            var at = plain(x, y);
            return new LayoutPoint(mirrorX ? width - at.X : at.X, mirrorY ? height - at.Y : at.Y);
        };

        var values = new Values(view, width, height, Modifiers(geometry[Draw.Modifiers]),
                                geometry.Elements.Where(equation => equation.Is(Draw.Equation))
                                        .ToDictionary(equation => equation[Draw.Name] ?? string.Empty, equation => equation[Draw.Formula] ?? "0"));

        var outline = medium.Outline();
        var reader = new Reader(path);
        var (x, y) = (0.0, 0.0);
        var begun = false;
        var (filled, stroked) = (true, true);
        var command = 'M';

        while (reader.More)
        {
            if (reader.Command() is { } said) command = said;

            switch (command)
            {
                case 'M':
                    (x, y) = (values.Read(reader), values.Read(reader));
                    outline.Begin(to(x, y), filled, closed: false, stroked);
                    begun = true;
                    command = 'L';
                    break;

                case 'L':
                    (x, y) = (values.Read(reader), values.Read(reader));
                    Ensure();
                    outline.LineTo(to(x, y));
                    break;

                case 'C':
                {
                    var (x1, y1, x2, y2) = (values.Read(reader), values.Read(reader), values.Read(reader), values.Read(reader));
                    (x, y) = (values.Read(reader), values.Read(reader));
                    Ensure();
                    outline.BezierTo(to(x1, y1), to(x2, y2), to(x, y));
                    break;
                }

                case 'Q':
                {
                    var (qx, qy) = (values.Read(reader), values.Read(reader));
                    var (fromX, fromY) = (x, y);
                    (x, y) = (values.Read(reader), values.Read(reader));
                    Ensure();
                    outline.BezierTo(to(fromX + (2.0 / 3 * (qx - fromX)), fromY + (2.0 / 3 * (qy - fromY))),
                                     to(x + (2.0 / 3 * (qx - x)), y + (2.0 / 3 * (qy - y))), to(x, y));
                    break;
                }

                case 'T' or 'U':
                {
                    // An arc of the ellipse round a centre, from one angle through another, in degrees — moving to its start (U) or drawing to it (T).
                    var (cx, cy, rx, ry) = (values.Read(reader), values.Read(reader), values.Read(reader) / 2, values.Read(reader) / 2);
                    var (from, through) = (values.Read(reader), values.Read(reader));
                    var start = Around(cx, cy, rx, ry, from);
                    var end = Around(cx, cy, rx, ry, from + through);

                    if (command == 'U' || !begun) { outline.Begin(to(start.X, start.Y), filled, closed: false, stroked); begun = true; }
                    else outline.LineTo(to(start.X, start.Y));

                    Arc(outline, to, cx, cy, rx, ry, from, through);
                    (x, y) = end;
                    break;
                }

                case 'A' or 'W' or 'B' or 'V':
                {
                    // An arc of the ellipse a box holds, from where a line from its centre to one point meets it to where one to another does.
                    var (left, top, right, bottom) = (values.Read(reader), values.Read(reader), values.Read(reader), values.Read(reader));
                    var (fromX, fromY, toX, toY) = (values.Read(reader), values.Read(reader), values.Read(reader), values.Read(reader));
                    var (cx, cy, rx, ry) = ((left + right) / 2, (top + bottom) / 2, Math.Abs(right - left) / 2, Math.Abs(bottom - top) / 2);

                    var from = Angle(cx, cy, rx, ry, fromX, fromY);
                    var till = Angle(cx, cy, rx, ry, toX, toY);
                    var clockwise = command is 'W' or 'V';
                    var through = clockwise ? Positive(till - from) : -Positive(from - till);
                    var start = Around(cx, cy, rx, ry, from);

                    if (command is 'B' or 'V' || !begun) { outline.Begin(to(start.X, start.Y), filled, closed: false, stroked); begun = true; }
                    else outline.LineTo(to(start.X, start.Y));

                    Arc(outline, to, cx, cy, rx, ry, from, through);
                    (x, y) = Around(cx, cy, rx, ry, from + through);
                    break;
                }

                case 'X' or 'Y':
                {
                    // A quarter ellipse to a point, starting along x (X) or y (Y), each further one turning the other way.
                    var (toX, toY) = (values.Read(reader), values.Read(reader));
                    Ensure();

                    var alongX = command == 'X';
                    var corner = alongX ? new LayoutPoint(toX, y) : new LayoutPoint(x, toY);
                    const double Kappa = 0.5522847498;

                    outline.BezierTo(to(x + ((corner.X - x) * Kappa), y + ((corner.Y - y) * Kappa)),
                                     to(toX + ((corner.X - toX) * Kappa), toY + ((corner.Y - toY) * Kappa)), to(toX, toY));
                    (x, y) = (toX, toY);
                    command = alongX ? 'Y' : 'X';
                    break;
                }

                case 'Z':
                    begun = false;
                    break;

                case 'N':
                    begun = false;
                    (filled, stroked) = (true, true);
                    break;

                case 'F':
                    filled = false;
                    break;

                case 'S':
                    stroked = false;
                    break;

                default:
                    reader.Skip();
                    break;
            }
        }

        return outline.Close();

        void Ensure()
        {
            if (begun) return;
            outline.Begin(to(x, y), filled, closed: false, stroked);
            begun = true;
        }
    }

    /// <summary>
    /// The shape a custom shape names by its type without writing a path of its own — what an office suite draws for each, its points given across
    /// a unit square and drawn at the shape's size; a rectangle for a type it does not name.
    /// </summary>
    private static LayoutShape Preset(ILayoutMedium medium, string? type, double width, double height)
    {
        var box = new LayoutRect(0, 0, width, height);
        var corner = Math.Min(width, height) / 6;

        double[]? points = type switch
        {
            "diamond" or "flowchart-decision" => [0.5, 0, 1, 0.5, 0.5, 1, 0, 0.5],
            "isosceles-triangle" or "flowchart-merge" => [0.5, 0, 1, 1, 0, 1],
            "right-triangle" => [0, 0, 1, 1, 0, 1],
            "parallelogram" or "flowchart-data" => [0.25, 0, 1, 0, 0.75, 1, 0, 1],
            "trapezoid" or "flowchart-manual-operation" => [0, 0, 1, 0, 0.75, 1, 0.25, 1],
            "pentagon" => [0.5, 0, 1, 0.38, 0.81, 1, 0.19, 1, 0, 0.38],
            "hexagon" or "flowchart-preparation" => [0.25, 0, 0.75, 0, 1, 0.5, 0.75, 1, 0.25, 1, 0, 0.5],
            "octagon" => [0.29, 0, 0.71, 0, 1, 0.29, 1, 0.71, 0.71, 1, 0.29, 1, 0, 0.71, 0, 0.29],
            "star5" => [0.5, 0, 0.62, 0.38, 1, 0.38, 0.69, 0.62, 0.81, 1, 0.5, 0.76, 0.19, 1, 0.31, 0.62, 0, 0.38, 0.38, 0.38],
            "right-arrow" => [0, 0.25, 0.6, 0.25, 0.6, 0, 1, 0.5, 0.6, 1, 0.6, 0.75, 0, 0.75],
            "left-arrow" => [1, 0.25, 0.4, 0.25, 0.4, 0, 0, 0.5, 0.4, 1, 0.4, 0.75, 1, 0.75],
            "up-arrow" => [0.25, 1, 0.25, 0.4, 0, 0.4, 0.5, 0, 1, 0.4, 0.75, 0.4, 0.75, 1],
            "down-arrow" => [0.25, 0, 0.25, 0.6, 0, 0.6, 0.5, 1, 1, 0.6, 0.75, 0.6, 0.75, 0],
            "cross" => [0.33, 0, 0.67, 0, 0.67, 0.33, 1, 0.33, 1, 0.67, 0.67, 0.67, 0.67, 1, 0.33, 1, 0.33, 0.67, 0, 0.67, 0, 0.33, 0.33, 0.33],
            _ => null,
        };

        if (points is not null)
        {
            var outline = medium.Outline();
            outline.Begin(new LayoutPoint(points[0] * width, points[1] * height));
            for (var at = 2; at + 1 < points.Length; at += 2) outline.LineTo(new LayoutPoint(points[at] * width, points[at + 1] * height));

            return outline.Close();
        }

        return type switch
        {
            "ellipse" or "circle" or "ring" or "flowchart-connector" => medium.Ellipse(box),
            "round-rectangle" or "round-square" or "flowchart-alternate-process" => medium.Rectangle(box, corner, corner),
            "flowchart-terminator" => medium.Rectangle(box, height / 2, height / 2),
            _ => medium.Rectangle(box),
        };
    }

    private static double Positive(double degrees) => ((degrees % 360) + 360) % 360;

    /// <summary>The angle, in degrees, of where a line from an ellipse's centre to a point meets it.</summary>
    private static double Angle(double cx, double cy, double rx, double ry, double x, double y) =>
        Math.Atan2((y - cy) / Math.Max(ry, 1e-9), (x - cx) / Math.Max(rx, 1e-9)) * 180 / Math.PI;

    private static (double X, double Y) Around(double cx, double cy, double rx, double ry, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        return (cx + (rx * Math.Cos(radians)), cy + (ry * Math.Sin(radians)));
    }

    /// <summary>An arc of an ellipse drawn as curves, a quarter turn at most each.</summary>
    private static void Arc(ShapeBuilder outline, Func<double, double, LayoutPoint> to, double cx, double cy, double rx, double ry, double from, double through)
    {
        var steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(through) / 90));
        var step = through / steps * Math.PI / 180;
        var angle = from * Math.PI / 180;
        var kappa = 4.0 / 3 * Math.Tan(step / 4);

        for (var at = 0; at < steps; at++)
        {
            var (cos1, sin1) = (Math.Cos(angle), Math.Sin(angle));
            var (cos2, sin2) = (Math.Cos(angle + step), Math.Sin(angle + step));

            outline.BezierTo(
                to(cx + (rx * (cos1 - (kappa * sin1))), cy + (ry * (sin1 + (kappa * cos1)))),
                to(cx + (rx * (cos2 + (kappa * sin2))), cy + (ry * (sin2 - (kappa * cos2)))),
                to(cx + (rx * cos2), cy + (ry * sin2)));

            angle += step;
        }
    }

    /// <summary>How a point of a view box is drawn at a shape's size.</summary>
    private static Func<double, double, LayoutPoint> Mapping(LayoutRect view, double width, double height)
    {
        var (sx, sy) = (width / Math.Max(view.Width, 1e-9), height / Math.Max(view.Height, 1e-9));
        return (x, y) => new LayoutPoint((x - view.X) * sx, (y - view.Y) * sy);
    }

    private static List<double> Numbers(string written)
    {
        var numbers = new List<double>();
        var reader = new Reader(written);

        while (reader.More)
        {
            if (reader.Command() is not null) continue;
            numbers.Add(reader.Number());
        }

        return numbers;
    }

    private static List<double> Modifiers(string? written) => written is null ? [] : Numbers(written);

    // ── Reading ─────────────────────────────────────────────────────────────

    /// <summary>A path's characters read a command, a number or a name at a time, past the spaces and commas between them.</summary>
    private sealed class Reader(string written)
    {
        private int _at;

        public bool More
        {
            get
            {
                Gap();
                return _at < written.Length;
            }
        }

        /// <summary>The command letter here, read — or null where a value stands here.</summary>
        public char? Command()
        {
            Gap();
            if (_at >= written.Length) return null;

            var c = written[_at];
            if (!char.IsLetter(c) || c is 'e' or 'E') return null;

            // A name a value is read by — 'width', 'left' — is no command.
            if (_at + 1 < written.Length && char.IsLetter(written[_at + 1])) return null;

            _at++;
            return c;
        }

        public double Number()
        {
            Gap();
            var start = _at;

            if (_at < written.Length && written[_at] is '+' or '-') _at++;
            while (_at < written.Length && (char.IsAsciiDigit(written[_at]) || written[_at] == '.')) _at++;

            if (_at < written.Length && written[_at] is 'e' or 'E' && _at + 1 < written.Length && (char.IsAsciiDigit(written[_at + 1]) || written[_at + 1] is '-' or '+'))
            {
                _at += 2;
                while (_at < written.Length && char.IsAsciiDigit(written[_at])) _at++;
            }

            if (_at == start)
            {
                _at++;
                return 0;
            }

            return double.TryParse(written.AsSpan(start, _at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;
        }

        /// <summary>A value as written: a number, <c>?f3</c>, <c>$0</c> or a name.</summary>
        public string Token()
        {
            Gap();
            var start = _at;

            if (_at < written.Length && written[_at] is '?' or '$') _at++;
            while (_at < written.Length && (char.IsLetterOrDigit(written[_at]) || written[_at] is '.' or '-' or '+') && !(written[_at] is '-' or '+' && _at > start)) _at++;

            if (_at == start) _at++;
            return written[start.._at];
        }

        public void Skip()
        {
            if (_at < written.Length) _at++;
        }

        private void Gap()
        {
            while (_at < written.Length && (char.IsWhiteSpace(written[_at]) || written[_at] == ',')) _at++;
        }
    }

    /// <summary>
    /// What an enhanced geometry's values come to: a number, an equation by its name (<c>?f3</c>), a modifier by its index (<c>$0</c>), or a
    /// name the view box answers — each equation worked out once, from its formula.
    /// </summary>
    private sealed class Values(LayoutRect view, double width, double height, List<double> modifiers, Dictionary<string, string> equations)
    {
        private readonly Dictionary<string, double> _known = new(StringComparer.Ordinal);
        private readonly HashSet<string> _working = new(StringComparer.Ordinal);

        public double Read(Reader reader) => Value(reader.Token());

        public double Value(string token)
        {
            if (token.Length == 0) return 0;

            if (token[0] == '?') return Equation(token[1..]);
            if (token[0] == '$') return int.TryParse(token.AsSpan(1), out var index) && index < modifiers.Count ? modifiers[index] : 0;

            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return number;

            return Named(token) ?? 0;
        }

        private double? Named(string name) => name switch
        {
            "left" => view.X,
            "top" => view.Y,
            "right" => view.X + view.Width,
            "bottom" => view.Y + view.Height,
            "width" => view.Width,
            "height" => view.Height,
            "xstretch" or "ystretch" => 0,
            "hasstroke" or "hasfill" => 1,
            "logwidth" => width * 2540 / 96,
            "logheight" => height * 2540 / 96,
            "pi" => Math.PI,
            _ => null,
        };

        private double Equation(string name)
        {
            if (_known.TryGetValue(name, out var known)) return known;
            if (!equations.TryGetValue(name, out var formula) || !_working.Add(name)) return 0;

            var value = new Formula(formula, this).Evaluate();
            _working.Remove(name);

            return _known[name] = double.IsFinite(value) ? value : 0;
        }

        /// <summary>A name a formula reads, or null where it names nothing.</summary>
        public double? Reading(string name) => Named(name);
    }

    /// <summary>
    /// One equation's formula worked out: numbers, the operators and brackets, the functions ODF names — <c>abs sqrt sin cos tan atan atan2
    /// min max if</c> — and what it names.
    /// </summary>
    private sealed class Formula(string written, Values values)
    {
        private int _at;

        public double Evaluate()
        {
            var value = Sum();
            return value;
        }

        private double Sum()
        {
            var value = Product();

            while (true)
            {
                Gap();
                if (Take('+')) value += Product();
                else if (Take('-')) value -= Product();
                else return value;
            }
        }

        private double Product()
        {
            var value = Unary();

            while (true)
            {
                Gap();
                if (Take('*')) value *= Unary();
                else if (Take('/')) value = Unary() is var by && by != 0 ? value / by : 0;
                else return value;
            }
        }

        private double Unary()
        {
            Gap();
            if (Take('-')) return -Unary();
            if (Take('+')) return Unary();

            return Primary();
        }

        private double Primary()
        {
            Gap();

            if (Take('('))
            {
                var inner = Sum();
                Take(')');
                return inner;
            }

            if (_at < written.Length && written[_at] is '?' or '$')
            {
                var start = _at++;
                while (_at < written.Length && char.IsLetterOrDigit(written[_at])) _at++;
                return values.Value(written[start.._at]);
            }

            if (_at < written.Length && (char.IsAsciiDigit(written[_at]) || written[_at] == '.'))
            {
                var start = _at;
                while (_at < written.Length && (char.IsAsciiDigit(written[_at]) || written[_at] == '.')) _at++;
                return double.TryParse(written.AsSpan(start, _at - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;
            }

            var named = _at;
            while (_at < written.Length && char.IsLetterOrDigit(written[_at])) _at++;
            var name = written[named.._at];

            Gap();
            if (!Take('(')) return values.Reading(name) ?? 0;

            var arguments = new List<double> { Sum() };
            while (Take(',')) arguments.Add(Sum());
            Take(')');

            double Arg(int index) => index < arguments.Count ? arguments[index] : 0;

            return name switch
            {
                "abs" => Math.Abs(Arg(0)),
                "sqrt" => Math.Sqrt(Math.Max(Arg(0), 0)),
                "sin" => Math.Sin(Arg(0)),
                "cos" => Math.Cos(Arg(0)),
                "tan" => Math.Tan(Arg(0)),
                "atan" => Math.Atan(Arg(0)),
                "atan2" => Math.Atan2(Arg(0), Arg(1)),
                "min" => Math.Min(Arg(0), Arg(1)),
                "max" => Math.Max(Arg(0), Arg(1)),
                "if" => Arg(0) > 0 ? Arg(1) : Arg(2),
                _ => 0,
            };
        }

        private bool Take(char c)
        {
            Gap();
            if (_at >= written.Length || written[_at] != c) return false;

            _at++;
            return true;
        }

        private void Gap()
        {
            while (_at < written.Length && char.IsWhiteSpace(written[_at])) _at++;
        }
    }

    /// <summary>
    /// A shape's <c>draw:transform</c> as the matrix it is drawn through, its lengths in points times <paramref name="k"/> — each operation taken
    /// in the order it is written, as an office suite writes them: turned about the shape's own corner, then moved to where it stands. ODF turns
    /// counter-clockwise in radians; the page's turn is clockwise, in degrees. Null for none, or for one that says nothing it can read.
    /// </summary>
    public static LayoutMatrix? Transform(string? written, double k)
    {
        if (string.IsNullOrWhiteSpace(written)) return null;

        var matrix = LayoutMatrix.Identity;
        var any = false;
        var at = 0;

        while (at < written.Length)
        {
            var open = written.IndexOf('(', at);
            var close = open < 0 ? -1 : written.IndexOf(')', open);
            if (close < 0) break;

            var name = written[at..open].Trim();
            var values = written[(open + 1)..close].Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
            at = close + 1;

            double Length(int index) => index < values.Length ? (OdtMeasure.Points(values[index]) ?? Plain(values[index])) * k : 0;
            double Number(int index) => index < values.Length ? Plain(values[index]) : 0;

            LayoutMatrix? step = name switch
            {
                "rotate" => LayoutMatrix.Rotation(-Number(0) * 180 / Math.PI),
                "translate" => LayoutMatrix.Translation(Length(0), Length(1)),
                "scale" => LayoutMatrix.Scaling(Number(0), values.Length > 1 ? Number(1) : Number(0)),
                "skewX" => new LayoutMatrix(1, 0, Math.Tan(-Number(0)), 1, 0, 0),
                "skewY" => new LayoutMatrix(1, Math.Tan(-Number(0)), 0, 1, 0, 0),
                "matrix" when values.Length >= 6 => new LayoutMatrix(Number(0), Number(1), Number(2), Number(3), Length(4), Length(5)),
                _ => null,
            };

            if (step is not { } each) continue;

            matrix *= each;
            any = true;
        }

        return any && !matrix.IsIdentity ? matrix : null;

        static double Plain(string value) =>
            double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : 0;
    }
}
