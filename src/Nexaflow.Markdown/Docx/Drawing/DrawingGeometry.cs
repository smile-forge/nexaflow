using System.Globalization;
using System.Reflection;
using System.Xml;

namespace Nexaflow.Markdown.Docx.Drawing;

/// <summary>A guide: a name, and the formula it is worked out by (ISO/IEC 29500-1 20.1.9.11) — <c>*/ w adj1 100000</c>.</summary>
internal sealed record DrawingGuide(string Name, string Formula);

/// <summary>One command of a path: <c>moveTo</c>, <c>lnTo</c>, <c>arcTo</c>, <c>quadBezTo</c>, <c>cubicBezTo</c> or <c>close</c>, and what it names — guides or numbers.</summary>
internal sealed record DrawingPathCommand(string Kind, IReadOnlyList<string> Arguments)
{
    public bool Equals(DrawingPathCommand? other) => other is not null && Kind == other.Kind && Arguments.SequenceEqual(other.Arguments);

    public override int GetHashCode() => HashCode.Combine(Kind, Arguments.Count);
}

/// <summary>
/// One path of a geometry (20.1.9.15): its own coordinate space where it says one, how it is filled — <c>norm</c>, <c>none</c>, or lighter or
/// darker than the shape's fill — whether it is stroked, and its commands.
/// </summary>
internal sealed record DrawingPath(double? Width, double? Height, string Fill, bool Stroke, IReadOnlyList<DrawingPathCommand> Commands)
{
    public bool Equals(DrawingPath? other) =>
        other is not null && Width == other.Width && Height == other.Height && Fill == other.Fill && Stroke == other.Stroke && Commands.SequenceEqual(other.Commands);

    public override int GetHashCode() => HashCode.Combine(Width, Height, Fill, Commands.Count);
}

/// <summary>
/// A geometry, as a preset defines it or a shape writes its own (<c>a:custGeom</c>): its adjustments and their defaults, its guides, where
/// its text goes and its paths — worked out at a size by <see cref="DrawingGeometry"/>.
/// </summary>
internal sealed record DrawingGeometryDefinition(IReadOnlyList<DrawingGuide> Adjusts, IReadOnlyList<DrawingGuide> Guides,
                                                 (string Left, string Top, string Right, string Bottom)? TextBox, IReadOnlyList<DrawingPath> Paths)
{
    /// <summary>The same geometry: the same guides and paths, compared by what they say.</summary>
    public bool Equals(DrawingGeometryDefinition? other) =>
        other is not null && Adjusts.SequenceEqual(other.Adjusts) && Guides.SequenceEqual(other.Guides) && TextBox == other.TextBox && Paths.SequenceEqual(other.Paths);

    public override int GetHashCode() => HashCode.Combine(Adjusts.Count, Guides.Count, Paths.Count);

    /// <summary>A rectangle — what a shape naming no geometry is.</summary>
    public static DrawingGeometryDefinition Rectangle { get; } = new([], [], null,
    [
        new DrawingPath(null, null, "norm", true,
        [
            new("moveTo", ["l", "t"]), new("lnTo", ["r", "t"]), new("lnTo", ["r", "b"]), new("lnTo", ["l", "b"]), new("close", []),
        ]),
    ]);

    /// <summary>The geometry <paramref name="geometry"/> — an <c>a:custGeom</c> — writes.</summary>
    public static DrawingGeometryDefinition Of(DocxElement geometry) => new(
        Listed(geometry.Child(DocxSpaces.A, "avLst")),
        Listed(geometry.Child(DocxSpaces.A, "gdLst")),
        geometry.Child(DocxSpaces.A, "rect") is { } rect
            ? (rect.Attribute("l") ?? "l", rect.Attribute("t") ?? "t", rect.Attribute("r") ?? "r", rect.Attribute("b") ?? "b")
            : null,
        [.. geometry.Child(DocxSpaces.A, "pathLst")?.Elements(DocxSpaces.A, "path").Select(Path) ?? []]);

    /// <summary>The adjustments a shape's <c>a:prstGeom</c> or <c>a:custGeom</c> writes over its geometry's defaults.</summary>
    public static IReadOnlyList<DrawingGuide> Listed(DocxElement? list) =>
        list is null ? [] : [.. list.Elements(DocxSpaces.A, "gd").Select(gd => new DrawingGuide(gd.Attribute("name") ?? string.Empty, gd.Attribute("fmla") ?? "val 0"))];

    private static DrawingPath Path(DocxElement path) => new(
        DocxValues.Number(path.Attribute("w")), DocxValues.Number(path.Attribute("h")),
        path.Attribute("fill") ?? "norm",
        path.Attribute("stroke") is not ("0" or "false"),
        [.. path.Elements().Where(command => command.Space == DocxSpaces.A).Select(Command)]);

    private static DrawingPathCommand Command(DocxElement command) => command.Local switch
    {
        "arcTo" => new("arcTo", [command.Attribute("wR") ?? "0", command.Attribute("hR") ?? "0", command.Attribute("stAng") ?? "0", command.Attribute("swAng") ?? "0"]),
        "close" => new("close", []),
        _ => new(command.Local, [.. command.Elements(DocxSpaces.A, "pt").SelectMany(point => new[] { point.Attribute("x") ?? "0", point.Attribute("y") ?? "0" })]),
    };
}

/// <summary>
/// DrawingML's geometries at a size: the presets of ISO/IEC 29500-1's <c>presetShapeDefinitions.xml</c> (20.1.10.56), read once from the copy
/// this assembly carries, and a shape's own — each worked out from its guides (20.1.9.11) into outlines.
/// </summary>
internal static class DrawingGeometry
{
    private static readonly Lazy<IReadOnlyDictionary<string, DrawingGeometryDefinition>> Presets = new(() => Read("presetShapeDefinitions.xml"));

    private static readonly Lazy<IReadOnlyDictionary<string, DrawingGeometryDefinition>> Warps = new(() => Read("presetTextWarpDefinitions.xml"));

    /// <summary>The preset geometry <paramref name="name"/> names — <c>rect</c>, <c>rightArrow</c>, <c>wedgeRoundRectCallout</c> — or null.</summary>
    public static DrawingGeometryDefinition? Preset(string name) => Presets.Value.TryGetValue(name, out var preset) ? preset : null;

    /// <summary>The preset text warp <paramref name="name"/> names — <c>textArchUp</c> — or null.</summary>
    public static DrawingGeometryDefinition? Warp(string name) => Warps.Value.TryGetValue(name, out var warp) ? warp : null;

    /// <summary>Every preset geometry's name.</summary>
    public static IEnumerable<string> PresetNames => Presets.Value.Keys;

    /// <summary>The definitions of the standard's file carried as <paramref name="resource"/>, each by its element's name.</summary>
    private static IReadOnlyDictionary<string, DrawingGeometryDefinition> Read(string resource)
    {
        var assembly = typeof(DrawingGeometry).Assembly;
        var name = assembly.GetManifestResourceNames().First(found => found.EndsWith(resource, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;

        var document = new XmlDocument();
        document.Load(stream);

        var read = new Dictionary<string, DrawingGeometryDefinition>(StringComparer.Ordinal);
        foreach (XmlNode shape in document.DocumentElement!.ChildNodes)
        {
            if (shape is not XmlElement element) continue;

            List<DrawingGuide> Gathered(string list) =>
                [.. element.ChildNodes.OfType<XmlElement>().Where(child => child.LocalName == list)
                           .SelectMany(child => child.ChildNodes.OfType<XmlElement>())
                           .Where(gd => gd.LocalName == "gd")
                           .Select(gd => new DrawingGuide(gd.GetAttribute("name"), gd.GetAttribute("fmla")))];

            (string, string, string, string)? text = null;
            if (element.ChildNodes.OfType<XmlElement>().FirstOrDefault(child => child.LocalName == "rect") is { } rect)
                text = (Or(rect, "l", "l"), Or(rect, "t", "t"), Or(rect, "r", "r"), Or(rect, "b", "b"));

            var paths = element.ChildNodes.OfType<XmlElement>().Where(child => child.LocalName == "pathLst")
                               .SelectMany(list => list.ChildNodes.OfType<XmlElement>()).Where(path => path.LocalName == "path")
                               .Select(path => new DrawingPath(
                                   DocxValues.Number(Attribute(path, "w")), DocxValues.Number(Attribute(path, "h")),
                                   Attribute(path, "fill") ?? "norm", Attribute(path, "stroke") is not ("0" or "false"),
                                   [.. path.ChildNodes.OfType<XmlElement>().Select(Command)]))
                               .ToList();

            read[element.LocalName] = new DrawingGeometryDefinition(Gathered("avLst"), Gathered("gdLst"), text, paths);
        }

        return read;

        static string Or(XmlElement element, string name, string usual) => Attribute(element, name) ?? usual;

        static string? Attribute(XmlElement element, string name) => element.HasAttribute(name) ? element.GetAttribute(name) : null;

        static DrawingPathCommand Command(XmlElement command) => command.LocalName switch
        {
            "arcTo" => new("arcTo", [command.GetAttribute("wR"), command.GetAttribute("hR"), command.GetAttribute("stAng"), command.GetAttribute("swAng")]),
            "close" => new("close", []),
            _ => new(command.LocalName, [.. command.ChildNodes.OfType<XmlElement>().Where(pt => pt.LocalName == "pt")
                                                   .SelectMany(pt => new[] { pt.GetAttribute("x"), pt.GetAttribute("y") })]),
        };
    }

    /// <summary>
    /// The guides of <paramref name="geometry"/> worked out for a shape <paramref name="width"/> by <paramref name="height"/> — its own
    /// adjustments <paramref name="adjusted"/> standing for the geometry's defaults.
    /// </summary>
    public static DrawingGuides Guided(DrawingGeometryDefinition geometry, IReadOnlyList<DrawingGuide> adjusted, double width, double height)
    {
        var guides = new DrawingGuides(width, height);
        foreach (var adjust in geometry.Adjusts)
            guides.Set(adjust.Name, adjusted.FirstOrDefault(own => own.Name == adjust.Name)?.Formula ?? adjust.Formula);

        // An adjustment a shape writes that its geometry does not name still names a value.
        foreach (var own in adjusted)
            if (geometry.Adjusts.All(adjust => adjust.Name != own.Name)) guides.Set(own.Name, own.Formula);

        foreach (var guide in geometry.Guides) guides.Set(guide.Name, guide.Formula);
        return guides;
    }

    /// <summary>
    /// The outlines of <paramref name="geometry"/>'s paths drawn <paramref name="width"/> by <paramref name="height"/> from the origin in
    /// <paramref name="medium"/>, each with how it is filled and whether it is stroked.
    /// </summary>
    public static IReadOnlyList<(Layout.LayoutShape Shape, string Fill, bool Stroke)> Outlines(DrawingGeometryDefinition geometry, IReadOnlyList<DrawingGuide> adjusted,
                                                                                              double width, double height, Layout.ILayoutMedium medium)
    {
        var guides = Guided(geometry, adjusted, width, height);
        var outlines = new List<(Layout.LayoutShape, string, bool)>(geometry.Paths.Count);

        foreach (var path in geometry.Paths)
        {
            var scaleX = path.Width is > 0 ? width / path.Width.Value : 1;
            var scaleY = path.Height is > 0 ? height / path.Height.Value : 1;
            var outline = medium.Outline(evenOdd: false);
            var open = false;
            var start = default(Layout.LayoutPoint);
            var at = default(Layout.LayoutPoint);
            var filled = path.Fill != "none";

            Layout.LayoutPoint Point(string x, string y) => new(guides.Value(x) * scaleX, guides.Value(y) * scaleY);

            var commands = path.Commands;

            // Whether the figure the command after <from> carries on is closed: a close before the next move.
            bool Closes(int from)
            {
                for (var next = from + 1; next < commands.Count; next++)
                {
                    if (commands[next].Kind == "moveTo") return false;
                    if (commands[next].Kind == "close") return true;
                }

                return false;
            }

            // A figure is begun by a move, or by drawing on from where the last one closed.
            void Begun(int index)
            {
                if (open) return;

                start = at;
                outline.Begin(at, filled, Closes(index - 1), path.Stroke);
                open = true;
            }

            for (var index = 0; index < commands.Count; index++)
            {
                var command = commands[index];
                var a = command.Arguments;
                switch (command.Kind)
                {
                    case "moveTo" when a.Count >= 2:
                        at = start = Point(a[0], a[1]);
                        outline.Begin(at, filled, Closes(index), path.Stroke);
                        open = true;
                        break;

                    case "lnTo" when a.Count >= 2:
                        Begun(index);
                        at = Point(a[0], a[1]);
                        outline.LineTo(at);
                        break;

                    case "quadBezTo" when a.Count >= 4:
                        Begun(index);
                        var control = Point(a[0], a[1]);
                        at = Point(a[2], a[3]);
                        outline.QuadraticTo(control, at);
                        break;

                    case "cubicBezTo" when a.Count >= 6:
                        Begun(index);
                        var first = Point(a[0], a[1]);
                        var second = Point(a[2], a[3]);
                        at = Point(a[4], a[5]);
                        outline.BezierTo(first, second, at);
                        break;

                    case "arcTo" when a.Count >= 4:
                        Begun(index);
                        at = Arc(outline, at, guides.Value(a[0]) * scaleX, guides.Value(a[1]) * scaleY, guides.Value(a[2]) / 60000, guides.Value(a[3]) / 60000);
                        break;

                    case "close":
                        at = start;
                        open = false;
                        break;
                }
            }

            outlines.Add((outline.Close(), path.Fill, path.Stroke));
        }

        return outlines;
    }

    /// <summary>
    /// Draws an arc of the ellipse <paramref name="radiusX"/> by <paramref name="radiusY"/> from <paramref name="from"/>, starting at the
    /// angle <paramref name="start"/> on it and sweeping <paramref name="sweep"/> degrees clockwise — angles as DrawingML gives them, the
    /// angle of a point as seen from the ellipse's centre — and gives where it ends.
    /// </summary>
    private static Layout.LayoutPoint Arc(Layout.ShapeBuilder outline, Layout.LayoutPoint from, double radiusX, double radiusY, double start, double sweep)
    {
        if (radiusX <= 0 || radiusY <= 0 || sweep == 0) return from;

        double Parametric(double degrees)
        {
            var radians = degrees * Math.PI / 180;
            return Math.Atan2(radiusX * Math.Sin(radians), radiusY * Math.Cos(radians));
        }

        var t0 = Parametric(start);
        var centre = new Layout.LayoutPoint(from.X - (radiusX * Math.Cos(t0)), from.Y - (radiusY * Math.Sin(t0)));

        // Drawn in steps of no more than half a turn, so a sweep of a whole turn or more is drawn whole.
        var at = from;
        var done = 0.0;
        while (Math.Abs(done) < Math.Abs(sweep) - 1e-9)
        {
            var step = Math.Sign(sweep) * Math.Min(Math.Abs(sweep) - Math.Abs(done), 179);
            var t1 = Parametric(start + done + step);

            // The parametric angle moves as the visual one does: the same way round, never more than half a turn per step.
            var turn = t1 - Parametric(start + done);
            if (sweep > 0) while (turn <= 0) turn += 2 * Math.PI;
            else while (turn >= 0) turn -= 2 * Math.PI;

            var end = new Layout.LayoutPoint(centre.X + (radiusX * Math.Cos(t1)), centre.Y + (radiusY * Math.Sin(t1)));
            outline.ArcTo(end, radiusX, radiusY, 0, Math.Abs(turn) > Math.PI, sweep > 0);
            at = end;
            done += step;
        }

        return at;
    }
}

/// <summary>
/// The guides of a geometry at a size (20.1.9.11): the built-in ones every geometry has — its edges, centre, sides divided, quarter turns —
/// and each named guide worked out from its formula in the order written.
/// </summary>
internal sealed class DrawingGuides
{
    private readonly Dictionary<string, double> _values = new(StringComparer.Ordinal);

    public DrawingGuides(double width, double height)
    {
        var (ss, ls) = (Math.Min(width, height), Math.Max(width, height));
        foreach (var (name, value) in (ReadOnlySpan<(string, double)>)
                 [
                     ("l", 0), ("t", 0), ("r", width), ("b", height), ("w", width), ("h", height), ("hc", width / 2), ("vc", height / 2),
                     ("ls", ls), ("ss", ss),
                     ("wd2", width / 2), ("wd3", width / 3), ("wd4", width / 4), ("wd5", width / 5), ("wd6", width / 6), ("wd8", width / 8),
                     ("wd10", width / 10), ("wd12", width / 12), ("wd32", width / 32),
                     ("hd2", height / 2), ("hd3", height / 3), ("hd4", height / 4), ("hd5", height / 5), ("hd6", height / 6), ("hd8", height / 8),
                     ("hd10", height / 10), ("hd12", height / 12), ("hd32", height / 32),
                     ("ssd2", ss / 2), ("ssd4", ss / 4), ("ssd6", ss / 6), ("ssd8", ss / 8), ("ssd16", ss / 16), ("ssd32", ss / 32),
                     ("cd2", 10800000), ("cd4", 5400000), ("cd8", 2700000), ("3cd4", 16200000), ("3cd8", 8100000), ("5cd8", 13500000), ("7cd8", 18900000),
                 ])
            _values[name] = value;
    }

    /// <summary>What <paramref name="name"/> stands for: a guide worked out, or a number written as itself.</summary>
    public double Value(string name) =>
        _values.TryGetValue(name, out var value) ? value
        : double.TryParse(name, NumberStyles.Float, CultureInfo.InvariantCulture, out var written) ? written
        : 0;

    /// <summary>Works out the guide <paramref name="name"/> from <paramref name="formula"/>.</summary>
    public void Set(string name, string formula)
    {
        var words = formula.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return;

        double Arg(int at) => at < words.Length ? Value(words[at]) : 0;
        const double Degree = 60000;

        static double Radians(double angle) => angle / Degree * Math.PI / 180;

        _values[name] = words[0] switch
        {
            "*/" => Arg(3) == 0 ? 0 : Arg(1) * Arg(2) / Arg(3),
            "+-" => Arg(1) + Arg(2) - Arg(3),
            "+/" => Arg(3) == 0 ? 0 : (Arg(1) + Arg(2)) / Arg(3),
            "?:" => Arg(1) > 0 ? Arg(2) : Arg(3),
            "abs" => Math.Abs(Arg(1)),
            "at2" => Math.Atan2(Arg(2), Arg(1)) * 180 / Math.PI * Degree,
            "cat2" => Arg(1) * Math.Cos(Math.Atan2(Arg(3), Arg(2))),
            "cos" => Arg(1) * Math.Cos(Radians(Arg(2))),
            "max" => Math.Max(Arg(1), Arg(2)),
            "min" => Math.Min(Arg(1), Arg(2)),
            "mod" => Math.Sqrt((Arg(1) * Arg(1)) + (Arg(2) * Arg(2)) + (Arg(3) * Arg(3))),
            "pin" => Arg(2) < Arg(1) ? Arg(1) : Arg(2) > Arg(3) ? Arg(3) : Arg(2),
            "sat2" => Arg(1) * Math.Sin(Math.Atan2(Arg(3), Arg(2))),
            "sin" => Arg(1) * Math.Sin(Radians(Arg(2))),
            "sqrt" => Math.Sqrt(Math.Max(0, Arg(1))),
            "tan" => Arg(1) * Math.Tan(Radians(Arg(2))),
            "val" => Arg(1),
            _ => 0,
        };
    }
}
