using System.Globalization;

namespace Nexaflow.Markdown.Docx.Diagrams;

/// <summary>
/// The kinds of point a diagram's data model holds (ISO/IEC 29500-1 21.4.7 ST_PtType), and which of them each kind a layout definition
/// filters points by (21.4.7 ST_ElementType) takes.
/// </summary>
internal static class SmartArtPointTypes
{
    public const string Document = "doc";
    public const string Node = "node";
    public const string Assistant = "asst";
    public const string ParentTransition = "parTrans";
    public const string SiblingTransition = "sibTrans";
    public const string Presentation = "pres";

    /// <summary>Whether a point of the kind <paramref name="type"/> is one the filter <paramref name="filter"/> takes.</summary>
    public static bool Taken(string type, string filter) => filter switch
    {
        "all" => true,
        "doc" => type == Document,
        "node" or "norm" => type == Node,
        "nonNorm" => type != Node,
        "asst" => type == Assistant,
        "nonAsst" => type != Assistant,
        "parTrans" => type == ParentTransition,
        "sibTrans" => type == SiblingTransition,
        "pres" => type == Presentation,
        _ => false,
    };

    /// <summary>Whether a point of the kind <paramref name="type"/> stands in the data's tree as an item — the document, a node, an assistant.</summary>
    public static bool IsItem(string type) => type is Document or Node or Assistant;
}

/// <summary>Numbers a diagram's parts write: decimals, and the words <c>INF</c>, <c>-INF</c> and <c>NaN</c> for the unbounded and the unsaid.</summary>
internal static class SmartArtNumbers
{
    /// <summary>What <paramref name="written"/> says, or <paramref name="usual"/> where it says nothing readable.</summary>
    public static double Read(string? written, double usual)
    {
        if (string.IsNullOrWhiteSpace(written)) return usual;

        return written.Trim() switch
        {
            "INF" => double.PositiveInfinity,
            "-INF" => double.NegativeInfinity,
            "NaN" => double.NaN,
            var number => double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var read) ? read : usual,
        };
    }

    /// <summary>What <paramref name="written"/> says as a whole number, or <paramref name="usual"/>.</summary>
    public static int Whole(string? written, int usual) =>
        int.TryParse(written?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var read) ? read : usual;

    /// <summary>Whether <paramref name="written"/> says yes — <c>1</c> or <c>true</c> — else <paramref name="usual"/>.</summary>
    public static bool Switch(string? written, bool usual) => written?.Trim() switch
    {
        "1" or "true" => true,
        "0" or "false" => false,
        _ => usual,
    };
}

/// <summary>A run of a point's text as its properties set it: what it says, and the size, weight and slant it asks for where it asks.</summary>
internal sealed record SmartArtRun(string Text, double? Size, bool? Bold, bool? Italic);

/// <summary>A paragraph of a point's text: its runs, in order.</summary>
internal sealed record SmartArtParagraph(IReadOnlyList<SmartArtRun> Runs)
{
    /// <summary>Whether nothing in it is said.</summary>
    public bool IsEmpty => Runs.All(run => run.Text.Length == 0);

    public bool Equals(SmartArtParagraph? other) => other is not null && Runs.SequenceEqual(other.Runs);

    public override int GetHashCode() => Runs.Count;
}

/// <summary>
/// How somebody moved, sized or turned a shape away from where its layout puts it (21.4.3 <c>dgm:prSet</c>'s <c>cust…</c> attributes):
/// scaled by a share of its size, moved by a share of its size or its neighbour's, its radius on a cycle scaled, turned, sized outright,
/// mirrored, and whether its text was sized by hand.
/// </summary>
internal sealed record SmartArtCustomisation(double ScaleX, double ScaleY, double LinearX, double LinearY, double NeighbourX, double NeighbourY,
                                             double RadialScale, double RadialIncrement, double? Angle, double? SizeX, double? SizeY, bool FlipH, bool FlipV,
                                             bool OwnText)
{
    public static SmartArtCustomisation Usual { get; } = new(1, 1, 0, 0, 0, 0, 1, 0, null, null, null, false, false, false);
}

/// <summary>
/// What a point's presentation settings say (21.4.3 <c>dgm:prSet</c>): for a presentation point, the layout node it stands for and the point
/// it presents, its style label and where it stands among the shapes taking that label; the layout variables chosen for it; how it was
/// customised; and whether it is still a placeholder.
/// </summary>
internal sealed record SmartArtPointSettings(string? PresentationName, string? PresentationOf, string? StyleLabel, int? StyleIndex, int? StyleCount,
                                             IReadOnlyDictionary<string, string> Variables, SmartArtCustomisation Customised, bool Placeholder)
{
    public static SmartArtPointSettings Usual { get; } = new(null, null, null, null, null, new Dictionary<string, string>(), SmartArtCustomisation.Usual, false);

    public static SmartArtPointSettings Of(DocxElement? settings)
    {
        if (settings is null) return Usual;

        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        if (settings.Child(DocxSpaces.Dgm, "presLayoutVars") is { } chosen)
            foreach (var variable in chosen.Elements())
                if (variable.Space == DocxSpaces.Dgm) variables[variable.Local] = variable.Attribute("val") ?? string.Empty;

        double Share(string name, double usual) => SmartArtNumbers.Read(settings.Attribute(name), double.NaN) is var read && double.IsFinite(read) ? read / 100000 : usual;

        var angle = SmartArtNumbers.Read(settings.Attribute("custAng"), double.NaN);
        var sizeX = SmartArtNumbers.Read(settings.Attribute("custSzX"), double.NaN);
        var sizeY = SmartArtNumbers.Read(settings.Attribute("custSzY"), double.NaN);

        var customised = new SmartArtCustomisation(
            Share("custScaleX", 1), Share("custScaleY", 1), Share("custLinFactX", 0), Share("custLinFactY", 0),
            Share("custLinFactNeighborX", 0), Share("custLinFactNeighborY", 0), Share("custRadScaleRad", 1), Share("custRadScaleInc", 0),
            double.IsFinite(angle) ? angle / 60000 : null,
            double.IsFinite(sizeX) ? sizeX / DocxValues.EmuPerPoint : null,
            double.IsFinite(sizeY) ? sizeY / DocxValues.EmuPerPoint : null,
            SmartArtNumbers.Switch(settings.Attribute("custFlipHor"), false), SmartArtNumbers.Switch(settings.Attribute("custFlipVert"), false),
            SmartArtNumbers.Switch(settings.Attribute("custT"), false));

        return new SmartArtPointSettings(
            settings.Attribute("presName"), settings.Attribute("presAssocID"), settings.Attribute("presStyleLbl"),
            settings.Attribute("presStyleIdx") is { } index ? SmartArtNumbers.Whole(index, 0) : null,
            settings.Attribute("presStyleCnt") is { } count ? SmartArtNumbers.Whole(count, 0) : null,
            variables, customised, SmartArtNumbers.Switch(settings.Attribute("phldr"), false));
    }

    public bool Equals(SmartArtPointSettings? other) =>
        other is not null && PresentationName == other.PresentationName && PresentationOf == other.PresentationOf && StyleLabel == other.StyleLabel
        && StyleIndex == other.StyleIndex && StyleCount == other.StyleCount && Customised == other.Customised && Placeholder == other.Placeholder
        && Variables.Count == other.Variables.Count && Variables.All(pair => other.Variables.TryGetValue(pair.Key, out var value) && value == pair.Value);

    public override int GetHashCode() => HashCode.Combine(PresentationName, PresentationOf, StyleLabel);
}

/// <summary>
/// A point of a diagram's data model (21.4.3 <c>dgm:pt</c>): the document, a node, an assistant, a transition between nodes, or a point
/// standing for a shape its layout made — with its settings, the shape properties somebody gave it, and its text (<c>dgm:t</c>), held as the
/// element it is and read into paragraphs.
/// </summary>
internal sealed class SmartArtPoint(string modelId, string type, string? connection, SmartArtPointSettings settings, DocxElement? shapeProperties,
                                    DocxElement? text, IReadOnlyList<SmartArtParagraph> paragraphs)
{
    public string ModelId { get; } = modelId;

    /// <summary>Its kind (<see cref="SmartArtPointTypes"/>).</summary>
    public string Type { get; } = type;

    /// <summary>For a transition, the connection it stands on (<c>cxnId</c>).</summary>
    public string? Connection { get; } = connection;

    public SmartArtPointSettings Settings { get; } = settings;

    /// <summary>The shape properties somebody gave it (<c>dgm:spPr</c>), or null.</summary>
    public DocxElement? ShapeProperties { get; } = shapeProperties;

    /// <summary>Its text as written (<c>dgm:t</c>) — DrawingML's own text body — or null.</summary>
    public DocxElement? Text { get; } = text;

    /// <summary>Its text, read: its paragraphs and their runs.</summary>
    public IReadOnlyList<SmartArtParagraph> Paragraphs { get; } = paragraphs;

    /// <summary>Whether its text says anything.</summary>
    public bool HasText => Paragraphs.Any(paragraph => !paragraph.IsEmpty);

    /// <summary>The point <paramref name="point"/> (<c>dgm:pt</c>) writes.</summary>
    public static SmartArtPoint Of(DocxElement point)
    {
        var text = point.Child(DocxSpaces.Dgm, "t");
        return new SmartArtPoint(
            point.Attribute("modelId") ?? string.Empty, point.Attribute("type") ?? SmartArtPointTypes.Node, point.Attribute("cxnId"),
            SmartArtPointSettings.Of(point.Child(DocxSpaces.Dgm, "prSet")), point.Child(DocxSpaces.Dgm, "spPr"), text, Read(text));
    }

    /// <summary>A text body's paragraphs (<c>a:p</c>), each run (<c>a:r</c>, <c>a:fld</c>) read with what its properties ask for.</summary>
    private static IReadOnlyList<SmartArtParagraph> Read(DocxElement? text)
    {
        if (text is null) return [];

        var paragraphs = new List<SmartArtParagraph>();
        foreach (var paragraph in text.Elements(DocxSpaces.A, "p"))
        {
            var runs = new List<SmartArtRun>();
            foreach (var run in paragraph.Elements())
            {
                if (run.Space != DocxSpaces.A) continue;

                switch (run.Local)
                {
                    case "r" or "fld":
                        var properties = run.Child(DocxSpaces.A, "rPr");
                        var size = SmartArtNumbers.Read(properties?.Attribute("sz"), double.NaN);
                        runs.Add(new SmartArtRun(
                            run.Child(DocxSpaces.A, "t")?.Content() ?? string.Empty,
                            double.IsFinite(size) ? size / 100 : null,
                            properties?.Attribute("b") is { } bold ? SmartArtNumbers.Switch(bold, false) : null,
                            properties?.Attribute("i") is { } italic ? SmartArtNumbers.Switch(italic, false) : null));
                        break;

                    case "br":
                        runs.Add(new SmartArtRun("\n", null, null, null));
                        break;
                }
            }

            paragraphs.Add(new SmartArtParagraph(runs));
        }

        return paragraphs;
    }
}

/// <summary>
/// A connection of a diagram's data model (21.4.3 <c>dgm:cxn</c>): of what kind — a parent to its child (<c>parOf</c>), a point to what
/// presents it (<c>presOf</c>), a presentation to its parent (<c>presParOf</c>) — between which two points, in which order at each end, and the
/// transitions standing on it.
/// </summary>
internal sealed record SmartArtConnection(string ModelId, string Type, string Source, string Destination, int SourceOrder, int DestinationOrder,
                                          string? ParentTransition, string? SiblingTransition);

/// <summary>
/// A diagram's data model (21.4.3 <c>dgm:dataModel</c>): its points and connections, read as the tree of items they make — each item's
/// children in order, with the transitions standing between them — and the points presenting each item, by the layout node they stand for.
/// </summary>
internal sealed class SmartArtData
{
    private readonly Dictionary<string, SmartArtPoint> _points = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<SmartArtConnection>> _children = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SmartArtConnection> _parents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SmartArtConnection> _transitions = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Of, string Name), SmartArtPoint> _presentations = [];
    private readonly Dictionary<string, IReadOnlyList<SmartArtPoint>> _sequences = new(StringComparer.Ordinal);

    private SmartArtData(IReadOnlyList<SmartArtPoint> points, DocxElement? background, DocxElement? whole)
    {
        Points = points;
        Background = background;
        Whole = whole;
    }

    /// <summary>Every point, in the order written.</summary>
    public IReadOnlyList<SmartArtPoint> Points { get; }

    /// <summary>The document point — the root of the tree — or null where the data has none.</summary>
    public SmartArtPoint? Root { get; private set; }

    /// <summary>How the diagram's background is filled (<c>dgm:bg</c>), or null.</summary>
    public DocxElement? Background { get; }

    /// <summary>How the whole diagram is filled and outlined (<c>dgm:whole</c>), or null.</summary>
    public DocxElement? Whole { get; }

    /// <summary>The data model <paramref name="model"/> (<c>dgm:dataModel</c>) writes.</summary>
    public static SmartArtData Of(DocxElement model)
    {
        var points = new List<SmartArtPoint>();
        foreach (var written in model.Child(DocxSpaces.Dgm, "ptLst")?.Elements(DocxSpaces.Dgm, "pt") ?? [])
            points.Add(SmartArtPoint.Of(written));

        var data = new SmartArtData(points, model.Child(DocxSpaces.Dgm, "bg"), model.Child(DocxSpaces.Dgm, "whole"));
        foreach (var point in points)
        {
            if (point.ModelId.Length == 0) continue;

            data._points.TryAdd(point.ModelId, point);
            if (point.Type == SmartArtPointTypes.Document) data.Root ??= point;
            if (point.Type == SmartArtPointTypes.Presentation && point.Settings is { PresentationOf: { } of, PresentationName: { } name })
                data._presentations.TryAdd((of, name), point);
        }

        foreach (var written in model.Child(DocxSpaces.Dgm, "cxnLst")?.Elements(DocxSpaces.Dgm, "cxn") ?? [])
        {
            var type = written.Attribute("type") ?? "parOf";
            if (type != "parOf" || written.Attribute("srcId") is not { } source || written.Attribute("destId") is not { } destination) continue;
            if (!data._points.ContainsKey(source) || !data._points.ContainsKey(destination) || source == destination) continue;

            var connection = new SmartArtConnection(
                written.Attribute("modelId") ?? string.Empty, type, source, destination,
                SmartArtNumbers.Whole(written.Attribute("srcOrd"), 0), SmartArtNumbers.Whole(written.Attribute("destOrd"), 0),
                written.Attribute("parTransId"), written.Attribute("sibTransId"));

            // A point has one parent: a second connection naming it as a child, or one closing a loop, is passed over.
            if (data._parents.ContainsKey(destination) || data.Leads(destination, source)) continue;

            data._parents[destination] = connection;
            if (!data._children.TryGetValue(source, out var children)) data._children[source] = children = [];
            children.Add(connection);

            if (connection.ParentTransition is { } parent && data._points.ContainsKey(parent)) data._transitions.TryAdd(parent, connection);
            if (connection.SiblingTransition is { } sibling && data._points.ContainsKey(sibling)) data._transitions.TryAdd(sibling, connection);
        }

        foreach (var children in data._children.Values) children.Sort((a, b) => a.SourceOrder.CompareTo(b.SourceOrder));
        return data;
    }

    /// <summary>Whether <paramref name="from"/> is <paramref name="to"/> or one of its ancestors as connected so far.</summary>
    private bool Leads(string from, string to)
    {
        for (var at = to; ; )
        {
            if (at == from) return true;
            if (!_parents.TryGetValue(at, out var up)) return false;
            at = up.Source;
        }
    }

    /// <summary>The point <paramref name="id"/> names, or null.</summary>
    public SmartArtPoint? Point(string? id) => id is not null && _points.TryGetValue(id, out var point) ? point : null;

    /// <summary>The connections leading from <paramref name="point"/> to its children, in their order.</summary>
    public IReadOnlyList<SmartArtConnection> ChildrenOf(SmartArtPoint point) =>
        _children.TryGetValue(point.ModelId, out var children) ? children : [];

    /// <summary>The connection <paramref name="point"/> stands on: the one leading to it from its parent, or for a transition the one it is on.</summary>
    public SmartArtConnection? ConnectionOf(SmartArtPoint point) =>
        _parents.TryGetValue(point.ModelId, out var parent) ? parent
        : _transitions.TryGetValue(point.ModelId, out var transition) ? transition
        : null;

    /// <summary>The item <paramref name="point"/> stands under: a node's parent, or for a transition the item its connection leads from.</summary>
    public SmartArtPoint? Parent(SmartArtPoint point) => ConnectionOf(point) is { } connection ? Point(connection.Source) : null;

    /// <summary>
    /// What stands under <paramref name="item"/>, in order: for each connection to a child, its parent transition, the child, and its sibling
    /// transition — the sequence the layout's axes walk.
    /// </summary>
    public IReadOnlyList<SmartArtPoint> Sequence(SmartArtPoint item)
    {
        if (_sequences.TryGetValue(item.ModelId, out var known)) return known;

        var sequence = new List<SmartArtPoint>();
        foreach (var connection in ChildrenOf(item))
        {
            if (Point(connection.ParentTransition) is { } parent) sequence.Add(parent);
            if (Point(connection.Destination) is { } child) sequence.Add(child);
            if (Point(connection.SiblingTransition) is { } sibling) sequence.Add(sibling);
        }

        _sequences[item.ModelId] = sequence;
        return sequence;
    }

    /// <summary>How deep <paramref name="point"/> stands: the document 0, its children 1, and so on down.</summary>
    public int Depth(SmartArtPoint point)
    {
        var depth = 0;
        for (var up = Parent(point); up is not null && depth < 256; up = Parent(up)) depth++;
        return depth;
    }

    /// <summary>Whether <paramref name="point"/> is the sibling transition after its parent's last child — the one a cycle closes with.</summary>
    public bool IsLastTransition(SmartArtPoint point)
    {
        if (point.Type != SmartArtPointTypes.SiblingTransition || ConnectionOf(point) is not { } connection) return false;

        var siblings = _children.TryGetValue(connection.Source, out var children) ? children : null;
        return siblings is { Count: > 0 } && ReferenceEquals(siblings[^1], connection);
    }

    /// <summary>The point presenting <paramref name="point"/> as the layout node <paramref name="name"/>, or null.</summary>
    public SmartArtPoint? PresentationOf(SmartArtPoint point, string name) =>
        _presentations.TryGetValue((point.ModelId, name), out var presented) ? presented : null;
}
