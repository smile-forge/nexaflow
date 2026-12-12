using Nexaflow.Markdown.Docx.Diagrams;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Diagrams;

/// <summary>
/// The way a connector runs (21.4.2 the <c>conn</c> algorithm): through its points, in the diagram's frame — two for a straight line, more for
/// one bent round a corner, three for a curve through its middle — and the arrowheads at its ends.
/// </summary>
internal sealed record SmartArtConnectorPath(IReadOnlyList<(double X, double Y)> Points, bool Curved, bool ArrowAtStart, bool ArrowAtEnd);

/// <summary>
/// A shape of a diagram as its layout places it, in points in the diagram's frame: the presentation node it lays, where it stands and how big
/// it is, how it is turned and mirrored, the values its constraints gave it and the bounds they set, the adjustments its algorithm gave its
/// geometry, the way it runs where it is a connector, and the shapes inside it.
/// </summary>
internal sealed class SmartArtLaid
{
    public SmartArtLaid(SmartArtPresentationNode node, SmartArtLaid? parent)
    {
        Node = node;
        Parent = parent;
        Children = new List<SmartArtLaid>(node.Children.Count);
        foreach (var child in node.Children) Children.Add(new SmartArtLaid(child, this));
    }

    public SmartArtPresentationNode Node { get; }

    public SmartArtLaid? Parent { get; }

    public List<SmartArtLaid> Children { get; }

    public double X { get; set; }

    public double Y { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    /// <summary>How far it is turned clockwise, in degrees.</summary>
    public double Rotation { get; set; }

    public bool FlipH { get; set; }

    public bool FlipV { get; set; }

    /// <summary>The values constraints set for it — <c>w</c>, <c>h</c>, <c>l</c>, <c>primFontSz</c>, <c>lMarg</c>… — lengths in points.</summary>
    public Dictionary<string, double> Values { get; } = new(StringComparer.Ordinal);

    /// <summary>The least each value may be, where a constraint bounds it from below.</summary>
    public Dictionary<string, double> Least { get; } = new(StringComparer.Ordinal);

    /// <summary>The most each value may be, where a constraint bounds it from above.</summary>
    public Dictionary<string, double> Most { get; } = new(StringComparer.Ordinal);

    /// <summary>The children an equality constraint holds to one size, by the kind of size: each group's members.</summary>
    public List<(string Type, List<SmartArtLaid> Members)> Equal { get; } = [];

    /// <summary>
    /// Its width and height tied equal by a constraint setting one from the other of itself with <c>op="equ"</c> — a circle as tall as it is wide — so
    /// that bounding one bounds the other: each held to the smaller of the two once both are bounded.
    /// </summary>
    public bool Square { get; set; }

    /// <summary>The adjustments its algorithm gives its geometry over the shape's own, or null.</summary>
    public IReadOnlyList<DrawingGuide>? Adjusts { get; set; }

    /// <summary>The way it runs, where it is a connector drawn as a line.</summary>
    public SmartArtConnectorPath? Connector { get; set; }

    /// <summary>Whether its algorithm left it out — a connector with nothing to connect.</summary>
    public bool Hidden { get; set; }

    /// <summary>Whether it has been placed by a hierarchy laid from above it, so only what is inside it is left to lay.</summary>
    public bool PlacedByHierarchy { get; set; }

    /// <summary>
    /// Whether its layout node's constraints have been applied to it and what it holds — so a line measured before it is laid (a line holding it
    /// asking how far it runs) applies them once, and laying it does not apply them again.
    /// </summary>
    public bool ConstraintsApplied { get; set; }

    public double Right => X + Width;

    public double Bottom => Y + Height;

    public double CentreX => X + (Width / 2);

    public double CentreY => Y + (Height / 2);

    /// <summary>The value <paramref name="type"/> constraints set for it, or null.</summary>
    public double? Value(string type) => Values.TryGetValue(type, out var value) ? value : null;

    /// <summary>Its primary text size in points: as constrained, else as Office sets text a layout says nothing of.</summary>
    public double FontSize => Value("primFontSz") ?? SmartArtFit.UsualFontSize;

    /// <summary>It and every shape inside it, outermost first.</summary>
    public IEnumerable<SmartArtLaid> SelfAndDescendants()
    {
        var stack = new Stack<SmartArtLaid>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var laid = stack.Pop();
            yield return laid;
            for (var at = laid.Children.Count - 1; at >= 0; at--) stack.Push(laid.Children[at]);
        }
    }

    /// <summary>It and everything inside it moved by <paramref name="dx"/>, <paramref name="dy"/>.</summary>
    public void Move(double dx, double dy)
    {
        foreach (var laid in SelfAndDescendants())
        {
            laid.X += dx;
            laid.Y += dy;
            if (laid.Connector is { } path) laid.Connector = path with { Points = [.. path.Points.Select(point => (point.X + dx, point.Y + dy))] };
        }
    }

    /// <summary>It and everything inside it scaled by <paramref name="scale"/> about the point <paramref name="originX"/>, <paramref name="originY"/>.</summary>
    public void Scale(double scale, double originX, double originY)
    {
        foreach (var laid in SelfAndDescendants())
        {
            laid.X = originX + ((laid.X - originX) * scale);
            laid.Y = originY + ((laid.Y - originY) * scale);
            laid.Width *= scale;
            laid.Height *= scale;
            if (laid.Connector is { } path)
                laid.Connector = path with { Points = [.. path.Points.Select(point => (originX + ((point.X - originX) * scale), originY + ((point.Y - originY) * scale)))] };
        }
    }

    /// <summary>Whether it draws anything: a shape of its own not hidden, or a connector's line.</summary>
    public bool Draws => !Hidden && (Connector is not null || Node.Shape is { Geometry: not null, HideGeometry: false });

    /// <summary>
    /// Whether it shows any text: a point it presents that has some — where it is the text node (<c>tx</c>) presenting that point, or no text node
    /// does. A point presented by a shape and by a text node over it, as a pyramid's level and its text are, is set once, in the text node's box,
    /// as Word sets it.
    /// </summary>
    public bool Shows => !Hidden && Node.Text.Any(text => text.Point.HasText && (Node.Algorithm.Type == "tx" || !Outermost.PointsSetAsText.Contains(text.Point)));

    /// <summary>The shape the diagram is laid from, holding every other.</summary>
    public SmartArtLaid Outermost => Parent?.Outermost ?? this;

    /// <summary>The points a text node (<c>tx</c>) somewhere in the diagram presents, worked out once, on the outermost shape.</summary>
    private HashSet<SmartArtPoint> PointsSetAsText =>
        _pointsSetAsText ??= [.. SelfAndDescendants().Where(laid => laid.Node.Algorithm.Type == "tx").SelectMany(laid => laid.Node.Text).Select(text => text.Point)];

    private HashSet<SmartArtPoint>? _pointsSetAsText;

    /// <summary>The preset it is drawn in: the one its layout names — a connector drawn as a block arrow (<c>conn</c>) Office's right arrow.</summary>
    public string? Preset => Node.Shape?.Geometry is "conn" ? "rightArrow" : Node.Shape?.Geometry;

    /// <summary>The box its geometry sets text in, in points: its preset's text rectangle, adjusted as it is — the whole shape where it has none.</summary>
    public (double X, double Y, double Width, double Height) GeometryTextBox()
    {
        if (Node.Shape is { } kind && Preset is { } preset && DrawingGeometry.Preset(preset) is { TextBox: { } box } definition)
        {
            var guides = DrawingGeometry.Guided(definition, Adjusts ?? kind.Adjusts, Width, Height);
            var (left, top, right, bottom) = (guides.Value(box.Left), guides.Value(box.Top), guides.Value(box.Right), guides.Value(box.Bottom));
            return (X + left, Y + top, right - left, bottom - top);
        }

        return (X, Y, Width, Height);
    }
}

/// <summary>
/// What fitting a diagram's text has settled so far, carried from one laying of it to the next: the text size each shape is set in where its
/// rules have moved it from its constraint, the heights and widths shapes have grown to so their text fits, and which shapes share one size.
/// </summary>
internal sealed class SmartArtFit
{
    /// <summary>The size Office sets a shape's text in where no constraint says one.</summary>
    public const double UsualFontSize = 65;

    /// <summary>The share of its primary size a shape's text below its first level is set in, where no constraint says one.</summary>
    public const double SecondaryShare = 0.78;

    private readonly Dictionary<SmartArtPresentationNode, SmartArtPresentationNode> _groups = [];

    /// <summary>The text size each shape's group is set in, by the group's first member.</summary>
    public Dictionary<SmartArtPresentationNode, double> Fonts { get; } = [];

    /// <summary>The size each shape's constraint set its text in, before any rule moved it.</summary>
    public Dictionary<SmartArtPresentationNode, double> Constrained { get; } = [];

    /// <summary>The height each shape has grown to so its text fits.</summary>
    public Dictionary<SmartArtPresentationNode, double> Heights { get; } = [];

    /// <summary>The width each shape has grown to so its text fits.</summary>
    public Dictionary<SmartArtPresentationNode, double> Widths { get; } = [];

    /// <summary>How many times each shape has grown since its text size last changed.</summary>
    public Dictionary<SmartArtPresentationNode, int> Grown { get; } = [];

    /// <summary>
    /// The lines laid in this laying that run past their room (the <c>lin</c> algorithm), each with the share of its length the room holds — what the
    /// rules of the shapes along it have to narrow them by before the line is scaled down instead.
    /// </summary>
    public Dictionary<SmartArtPresentationNode, double> Overflowing { get; } = [];

    /// <summary>The width or height each shape a rule narrows has been narrowed to, so the line holding it fits: set in place of what its constraint says.</summary>
    public Dictionary<(SmartArtPresentationNode Node, string Type), double> Narrowed { get; } = [];

    /// <summary>What each narrowed shape's constraint gave it before it was narrowed — what a rule's factor is a share of.</summary>
    public Dictionary<(SmartArtPresentationNode Node, string Type), double> Unnarrowed { get; } = [];

    /// <summary>The first member of the group <paramref name="node"/>'s text size is shared in.</summary>
    public SmartArtPresentationNode Group(SmartArtPresentationNode node)
    {
        var at = node;
        for (var steps = 0; _groups.TryGetValue(at, out var up) && !ReferenceEquals(up, at) && steps < 4096; steps++) at = up;
        return at;
    }

    /// <summary>Puts <paramref name="nodes"/> in one group, so their text is set in one size.</summary>
    public void Share(IReadOnlyList<SmartArtPresentationNode> nodes)
    {
        if (nodes.Count < 2) return;

        var first = Group(nodes[0]);
        foreach (var node in nodes.Skip(1))
        {
            var other = Group(node);
            if (ReferenceEquals(other, first)) continue;

            _groups[other] = first;
            if (Fonts.Remove(other, out var size)) Fonts[first] = Fonts.TryGetValue(first, out var kept) ? Math.Min(kept, size) : size;
        }
    }

    /// <summary>The text size the group of <paramref name="node"/> has been settled at, or null where no rule has moved it.</summary>
    public double? FontOf(SmartArtPresentationNode node) => Fonts.TryGetValue(Group(node), out var size) ? size : null;
}
