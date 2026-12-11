using System.Globalization;

namespace Nexaflow.Markdown.Docx.Diagrams;

/// <summary>A point whose text a shape shows, and how deep its text stands in the shape: the point the shape is made at 0, its children 1, and so on.</summary>
internal sealed record SmartArtText(SmartArtPoint Point, int Level);

/// <summary>
/// One shape a diagram's layout definition makes from its data (21.4.2): the layout node it was made by, at the point it was made at, with the
/// presentation point standing for it where the data has one; the algorithm its children are laid by, the shape it draws, its constraints,
/// rules and layout variables; whose text it shows; the style label its look is taken by and where it stands among the shapes taking that
/// label; and the shapes made inside it.
/// </summary>
internal sealed class SmartArtPresentationNode
{
    public SmartArtPresentationNode(string name, SmartArtPoint point, SmartArtPoint? presentation, IReadOnlyDictionary<string, string> variables,
                                    bool childrenTopFirst, int order)
    {
        Name = name;
        Point = point;
        Presentation = presentation;
        Variables = variables;
        ChildrenTopFirst = childrenTopFirst;
        Order = order;
    }

    /// <summary>The name of the layout node it was made by.</summary>
    public string Name { get; }

    /// <summary>The point it was made at — the item, or transition, it presents.</summary>
    public SmartArtPoint Point { get; }

    /// <summary>The presentation point standing for it in the data (<c>presAssocID</c>, <c>presName</c>), or null where there is none.</summary>
    public SmartArtPoint? Presentation { get; }

    /// <summary>Its layout variables: the layout node's own, with what was chosen for it in the data over them.</summary>
    public IReadOnlyDictionary<string, string> Variables { get; }

    /// <summary>Whether its children are drawn last first (<c>chOrder="t"</c>).</summary>
    public bool ChildrenTopFirst { get; }

    /// <summary>Where it was made among all the diagram's shapes — the order they are drawn in, before any moves its shape asks for.</summary>
    public int Order { get; }

    public SmartArtAlgorithm Algorithm { get; internal set; } = SmartArtAlgorithm.Composite;

    /// <summary>The shape it draws, or null for one drawing none.</summary>
    public SmartArtShapeKind? Shape { get; internal set; }

    public IReadOnlyList<SmartArtConstraint> Constraints => _constraints;

    public IReadOnlyList<SmartArtRule> Rules => _rules;

    /// <summary>The points whose text it shows, in order, each with its level.</summary>
    public IReadOnlyList<SmartArtText> Text { get; internal set; } = [];

    /// <summary>The style label its look is taken by, or null.</summary>
    public string? StyleLabel { get; internal set; }

    /// <summary>Where it stands among the shapes taking its style label, from 0.</summary>
    public int StyleIndex { get; internal set; }

    /// <summary>How many shapes take its style label.</summary>
    public int StyleCount { get; internal set; } = 1;

    public IReadOnlyList<SmartArtPresentationNode> Children => _children;

    internal readonly List<SmartArtConstraint> _constraints = [];
    internal readonly List<SmartArtRule> _rules = [];
    internal readonly List<SmartArtPresentationNode> _children = [];

    /// <summary>It and every shape made inside it, outermost first.</summary>
    public IEnumerable<SmartArtPresentationNode> SelfAndDescendants()
    {
        var stack = new Stack<SmartArtPresentationNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            for (var at = node._children.Count - 1; at >= 0; at--) stack.Push(node._children[at]);
        }
    }

    /// <summary>The layout variable <paramref name="name"/>: as chosen or as the layout node says, else what the definition says it is where unsaid.</summary>
    public string Variable(string name) =>
        Variables.TryGetValue(name, out var value) && value.Length > 0 ? value : SmartArtPresenting.UsualVariable(name);
}

/// <summary>
/// Runs a layout definition over a data model as Office does (21.4.2): from the outermost layout node at the document point, each walk taking
/// its steps at every point its axes reach, each choice the steps of its first test that holds, each layout node making a shape at the point it
/// stands at — the presentation tree a diagram's layout lays out.
/// </summary>
internal static class SmartArtPresenting
{
    /// <summary>The most shapes one diagram is made into, against a definition whose walks never end.</summary>
    private const int MostShapes = 4096;

    /// <summary>The deepest steps are nested, against a definition referring to itself.</summary>
    private const int DeepestSteps = 96;

    /// <summary>The presentation tree <paramref name="definition"/> makes of <paramref name="data"/>, or null where either has nothing to make it from.</summary>
    public static SmartArtPresentationNode? Present(SmartArtData data, SmartArtLayoutDefinition definition)
    {
        if (data.Root is not { } root || definition.Root is not { } outermost) return null;

        var making = new Making(data, definition);
        var tree = making.Node(outermost, root, null, 0);
        Labelled(tree, data);
        return tree;
    }

    /// <summary>What a layout variable is where nothing says it (21.4.7): its value as the definition gives it.</summary>
    public static string UsualVariable(string name) => name switch
    {
        "dir" => "norm",
        "hierBranch" => "std",
        "animLvl" => "none",
        "animOne" => "one",
        "bulletEnabled" => "false",
        "chMax" => "-1",
        "chPref" => "-1",
        "orgChart" => "false",
        "resizeHandles" => "rel",
        _ => string.Empty,
    };

    private sealed class Making(SmartArtData data, SmartArtLayoutDefinition definition)
    {
        private int _made;

        public SmartArtPresentationNode Node(SmartArtLayoutNodeAtom atom, SmartArtPoint point, SmartArtPresentationNode? holder, int depth)
        {
            var presentation = data.PresentationOf(point, atom.Name);

            // A variable chosen for the shape in the data stands over the layout node's own.
            var variables = new Dictionary<string, string>(atom.Variables, StringComparer.Ordinal);
            if (presentation is not null)
                foreach (var (name, value) in presentation.Settings.Variables) variables[name] = value;

            var node = new SmartArtPresentationNode(atom.Name, point, presentation, variables, atom.ChildrenTopFirst, _made++)
            {
                StyleLabel = atom.StyleLabel ?? presentation?.Settings.StyleLabel ?? holder?.StyleLabel,
            };

            Steps(atom.Steps, point, node, depth + 1);
            return node;
        }

        private void Steps(IReadOnlyList<SmartArtAtom> steps, SmartArtPoint point, SmartArtPresentationNode node, int depth)
        {
            if (depth > DeepestSteps) return;

            foreach (var step in steps)
                switch (step)
                {
                    case SmartArtLayoutNodeAtom layoutNode when _made < MostShapes:
                        node._children.Add(Node(layoutNode, point, node, depth));
                        break;

                    case SmartArtAlgorithmAtom algorithm:
                        node.Algorithm = algorithm.Algorithm;
                        break;

                    case SmartArtShapeAtom shape:
                        node.Shape = shape.Shape;
                        break;

                    case SmartArtPresentationOfAtom presentationOf:
                        node.Text = [.. Reached(point, presentationOf.Iteration, hideLastTransition: false)
                                        .Select(shown => new SmartArtText(shown, Math.Max(0, data.Depth(shown) - data.Depth(point))))];
                        break;

                    case SmartArtConstraintsAtom constraints:
                        node._constraints.AddRange(constraints.Constraints);
                        break;

                    case SmartArtRulesAtom rules:
                        node._rules.AddRange(rules.Rules);
                        break;

                    case SmartArtForEachAtom walk:
                        // A walk referring to another by name is that walk: its steps, and its axes where it writes none of its own.
                        var taken = walk.Reference is { } reference && definition.Walk(reference) is { } referred ? referred : walk;
                        var iteration = walk.Iteration.Axes.Count > 0 ? walk.Iteration : taken.Iteration;
                        foreach (var reached in Reached(point, iteration, taken.HideLastTransition))
                        {
                            if (_made >= MostShapes) break;
                            Steps(taken.Steps, reached, node, depth + 1);
                        }

                        break;

                    case SmartArtChooseAtom choice:
                        var chosen = choice.Conditions.FirstOrDefault(condition => Holds(condition, point, node))?.Steps ?? choice.Otherwise;
                        Steps(chosen, point, node, depth + 1);
                        break;
                }
        }

        /// <summary>The points <paramref name="iteration"/> reaches from <paramref name="point"/>, in order.</summary>
        public List<SmartArtPoint> Reached(SmartArtPoint point, SmartArtIteration iteration, bool hideLastTransition)
        {
            var current = new List<SmartArtPoint>();
            if (iteration.Axes.Count == 0) return current;

            current.Add(point);
            for (var at = 0; at < iteration.Axes.Count; at++)
            {
                var next = new List<SmartArtPoint>();
                foreach (var from in current)
                {
                    var along = Along(from, iteration.Axes[at]).Where(found => SmartArtPointTypes.Taken(found.Type, iteration.PointType(at))).ToList();
                    Picked(along, iteration.Start(at), iteration.Count(at), iteration.Step(at), next);
                }

                current = next;
            }

            if (hideLastTransition) current.RemoveAll(data.IsLastTransition);
            return current;
        }

        /// <summary>
        /// The points of <paramref name="along"/> a step keeps: from the <paramref name="start"/>th (counted from the end where it is below 0),
        /// every <paramref name="step"/>th — backwards where it is below 0 — and no more than <paramref name="count"/> of them (all for 0).
        /// </summary>
        private static void Picked(List<SmartArtPoint> along, int start, int count, int step, List<SmartArtPoint> into)
        {
            if (along.Count == 0) return;

            var at = start > 0 ? start - 1 : start < 0 ? along.Count + start : 0;
            var stride = step == 0 ? 1 : step;
            var taken = 0;
            for (; at >= 0 && at < along.Count; at += stride)
            {
                into.Add(along[at]);
                if (count > 0 && ++taken >= count) break;
            }
        }

        /// <summary>The points along <paramref name="axis"/> from <paramref name="point"/>, nearest first.</summary>
        private IEnumerable<SmartArtPoint> Along(SmartArtPoint point, string axis)
        {
            switch (axis)
            {
                case "self":
                    yield return point;
                    break;

                case "ch":
                    if (SmartArtPointTypes.IsItem(point.Type))
                        foreach (var child in data.Sequence(point)) yield return child;
                    break;

                case "des":
                    foreach (var below in Descendants(point)) yield return below;
                    break;

                case "desOrSelf":
                    yield return point;
                    foreach (var below in Descendants(point)) yield return below;
                    break;

                case "par":
                    if (data.Parent(point) is { } parent) yield return parent;
                    break;

                case "ancst":
                    foreach (var up in Ancestors(point)) yield return up;
                    break;

                case "ancstOrSelf":
                    yield return point;
                    foreach (var up in Ancestors(point)) yield return up;
                    break;

                case "root":
                    if (data.Root is { } root) yield return root;
                    break;

                case "followSib" or "precedSib":
                    if (data.Parent(point) is not { } holder) break;

                    var siblings = data.Sequence(holder);
                    var index = -1;
                    for (var at = 0; at < siblings.Count; at++)
                        if (ReferenceEquals(siblings[at], point)) { index = at; break; }

                    if (index < 0) break;

                    if (axis == "followSib")
                        for (var at = index + 1; at < siblings.Count; at++) yield return siblings[at];
                    else
                        for (var at = index - 1; at >= 0; at--) yield return siblings[at];
                    break;
            }
        }

        /// <summary>The items <paramref name="point"/> stands under, nearest first.</summary>
        private IEnumerable<SmartArtPoint> Ancestors(SmartArtPoint point)
        {
            var steps = 0;
            for (var up = data.Parent(point); up is not null && steps < 256; up = data.Parent(up), steps++) yield return up;
        }

        /// <summary>What stands under <paramref name="point"/>, each item followed by what stands under it.</summary>
        private IEnumerable<SmartArtPoint> Descendants(SmartArtPoint point)
        {
            if (!SmartArtPointTypes.IsItem(point.Type)) yield break;

            var stack = new Stack<(IReadOnlyList<SmartArtPoint> Sequence, int At)>();
            stack.Push((data.Sequence(point), 0));
            var seen = 0;
            while (stack.Count > 0 && seen < 100000)
            {
                var (sequence, at) = stack.Pop();
                if (at >= sequence.Count) continue;

                var found = sequence[at];
                stack.Push((sequence, at + 1));
                seen++;
                yield return found;

                if (SmartArtPointTypes.IsItem(found.Type) && stack.Count < 256) stack.Push((data.Sequence(found), 0));
            }
        }

        /// <summary>Whether <paramref name="condition"/> holds at <paramref name="point"/>, for the shape <paramref name="node"/> being made.</summary>
        private bool Holds(SmartArtCondition condition, SmartArtPoint point, SmartArtPresentationNode node)
        {
            switch (condition.Function)
            {
                case "var":
                    var value = condition.Argument is { } name ? Variable(node, point, name) : string.Empty;
                    return Compared(value, condition.Operator, condition.Value);

                case "cnt":
                    return Compared(Reached(point, condition.Iteration, hideLastTransition: false).Count, condition.Operator, condition.Value);

                case "pos" or "revPos" or "posEven" or "posOdd":
                    var (position, count) = Position(point);
                    return condition.Function switch
                    {
                        "pos" => Compared(position, condition.Operator, condition.Value),
                        "revPos" => Compared(count - position + 1, condition.Operator, condition.Value),
                        "posEven" => Compared(position % 2 == 0 ? 1 : 0, condition.Operator, condition.Value),
                        _ => Compared(position % 2 == 1 ? 1 : 0, condition.Operator, condition.Value),
                    };

                case "depth":
                    return Compared(data.Depth(point), condition.Operator, condition.Value);

                case "maxDepth":
                    var deepest = 0;
                    var from = data.Depth(point);
                    foreach (var below in Descendants(point))
                        if (SmartArtPointTypes.IsItem(below.Type)) deepest = Math.Max(deepest, data.Depth(below) - from);
                    return Compared(deepest, condition.Operator, condition.Value);

                default:
                    return false;
            }
        }

        /// <summary>
        /// A layout variable at <paramref name="point"/>: as chosen for the shape being made, else for the point's own presentation by any of
        /// the layout's nodes, else as the layout node says, else as the definition says where unsaid.
        /// </summary>
        private string Variable(SmartArtPresentationNode node, SmartArtPoint point, string name)
        {
            if (node.Variables.TryGetValue(name, out var own) && own.Length > 0) return own;

            foreach (var presentation in data.Points)
                if (presentation.Type == SmartArtPointTypes.Presentation && presentation.Settings.PresentationOf == point.ModelId
                    && presentation.Settings.Variables.TryGetValue(name, out var chosen) && chosen.Length > 0)
                    return chosen;

            return UsualVariable(name);
        }

        /// <summary>Where <paramref name="point"/> stands among its parent's children of its own kind, from 1, and how many there are.</summary>
        private (int Position, int Count) Position(SmartArtPoint point)
        {
            if (data.Parent(point) is not { } holder) return (1, 1);

            var (position, count) = (1, 0);
            foreach (var sibling in data.Sequence(holder))
            {
                if (sibling.Type != point.Type) continue;

                count++;
                if (ReferenceEquals(sibling, point)) position = count;
            }

            return (position, Math.Max(count, 1));
        }
    }

    /// <summary>
    /// The style label a shape naming none takes from the point it presents, as Office gives one: a node the label of its level, a sibling
    /// transition the label of a two-dimensional arrow, a parent transition the label of a line at its child's level.
    /// </summary>
    private static string UsualLabel(SmartArtPoint point, SmartArtData data) => point.Type switch
    {
        SmartArtPointTypes.SiblingTransition => "sibTrans2D1",
        SmartArtPointTypes.ParentTransition => "parChTrans1D" + Math.Clamp(data.Depth(point), 1, 4).ToString(CultureInfo.InvariantCulture),
        _ => "node" + Math.Clamp(data.Depth(point), 0, 4).ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>Whether <paramref name="value"/> compares with <paramref name="against"/> as <paramref name="operation"/> says.</summary>
    private static bool Compared(double value, string operation, string against)
    {
        var other = against switch
        {
            "true" => 1,
            "false" => 0,
            _ => SmartArtNumbers.Read(against, double.NaN),
        };

        return operation switch
        {
            "equ" => value == other,
            "neq" => value != other,
            "gt" => value > other,
            "lt" => value < other,
            "gte" => value >= other,
            "lte" => value <= other,
            _ => false,
        };
    }

    private static bool Compared(string value, string operation, string against)
    {
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && !double.IsNaN(SmartArtNumbers.Read(against, double.NaN)))
            return Compared(number, operation, against);

        var order = string.Compare(Truth(value), Truth(against), StringComparison.Ordinal);
        return operation switch
        {
            "equ" => order == 0,
            "neq" => order != 0,
            "gt" => order > 0,
            "lt" => order < 0,
            "gte" => order >= 0,
            "lte" => order <= 0,
            _ => false,
        };

        static string Truth(string written) => written switch { "1" => "true", "0" => "false", _ => written };
    }

    /// <summary>
    /// Each shape's place among those taking its style label: as its presentation point says where it says, else counted over the shapes that
    /// draw something, in the order made.
    /// </summary>
    private static void Labelled(SmartArtPresentationNode tree, SmartArtData data)
    {
        foreach (var node in tree.SelfAndDescendants())
            if (node.StyleLabel is null && node.Shape is { Geometry: not null }) node.StyleLabel = UsualLabel(node.Point, data);

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var drawn = tree.SelfAndDescendants().Where(node => node.StyleLabel is not null && node.Shape is { Geometry: not null }).ToList();
        foreach (var node in drawn)
        {
            counts.TryGetValue(node.StyleLabel!, out var seen);
            node.StyleIndex = seen;
            counts[node.StyleLabel!] = seen + 1;
        }

        foreach (var node in drawn)
        {
            node.StyleCount = counts[node.StyleLabel!];
            if (node.Presentation?.Settings is { StyleIndex: { } index, StyleCount: { } count and > 0 })
                (node.StyleIndex, node.StyleCount) = (index, count);
        }
    }
}
