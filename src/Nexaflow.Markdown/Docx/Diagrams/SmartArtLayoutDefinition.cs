using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Docx.Diagrams;

/// <summary>
/// How a layout definition walks from a point to others (21.4.2 the <c>axis</c>, <c>ptType</c>, <c>st</c>, <c>cnt</c> and <c>step</c>
/// attributes of <c>dgm:forEach</c>, <c>dgm:if</c> and <c>dgm:presOf</c>): one step for each axis it lists, each step keeping the points of the
/// kind its filter names, from where its start says, so many apart, and no more than its count — none for an iteration naming no axis.
/// </summary>
internal sealed record SmartArtIteration(IReadOnlyList<string> Axes, IReadOnlyList<string> PointTypes, IReadOnlyList<int> Starts, IReadOnlyList<int> Counts,
                                         IReadOnlyList<int> Steps)
{
    public static SmartArtIteration None { get; } = new([], [], [], [], []);

    /// <summary>The iteration <paramref name="element"/>'s attributes write.</summary>
    public static SmartArtIteration Of(DocxElement element)
    {
        static IReadOnlyList<string> Words(string? written) => written?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        static IReadOnlyList<int> Numbers(string? written, int usual) => [.. Words(written).Select(word => SmartArtNumbers.Whole(word, usual))];

        var axes = Words(element.Attribute("axis"));
        return axes.Count == 0 || axes.All(axis => axis == "none")
            ? None
            : new SmartArtIteration(axes, Words(element.Attribute("ptType")), Numbers(element.Attribute("st"), 1), Numbers(element.Attribute("cnt"), 0),
                                    Numbers(element.Attribute("step"), 1));
    }

    /// <summary>The filter of the step <paramref name="at"/> — <c>all</c> where it names none.</summary>
    public string PointType(int at) => at < PointTypes.Count ? PointTypes[at] : "all";

    public int Start(int at) => at < Starts.Count ? Starts[at] : 1;

    public int Count(int at) => at < Counts.Count ? Counts[at] : 0;

    public int Step(int at) => at < Steps.Count ? Steps[at] : 1;

    public bool Equals(SmartArtIteration? other) =>
        other is not null && Axes.SequenceEqual(other.Axes) && PointTypes.SequenceEqual(other.PointTypes) && Starts.SequenceEqual(other.Starts)
        && Counts.SequenceEqual(other.Counts) && Steps.SequenceEqual(other.Steps);

    public override int GetHashCode() => HashCode.Combine(Axes.Count, PointTypes.Count);
}

/// <summary>
/// A constraint (21.4.2 <c>dgm:constr</c>): a value of one kind (<c>w</c>, <c>h</c>, <c>l</c>, <c>primFontSz</c>, <c>sp</c>…) set for the
/// layout node itself, its children or its descendants — by name and point kind — as a factor of a value of a node it refers to, or as a value
/// of its own; held to by equality, or as a bound.
/// </summary>
internal sealed record SmartArtConstraint(string Type, string For, string? ForName, string PointType, string ReferenceType, string ReferenceFor,
                                          string? ReferenceForName, string ReferencePointType, string Operator, double Factor, double? Value)
{
    public static SmartArtConstraint Of(DocxElement constraint) => new(
        constraint.Attribute("type") ?? "none",
        constraint.Attribute("for") ?? "self",
        constraint.Attribute("forName") is { Length: > 0 } name ? name : null,
        constraint.Attribute("ptType") ?? "all",
        constraint.Attribute("refType") ?? "none",
        constraint.Attribute("refFor") ?? "self",
        constraint.Attribute("refForName") is { Length: > 0 } referenceName ? referenceName : null,
        constraint.Attribute("refPtType") ?? "all",
        constraint.Attribute("op") ?? "none",
        SmartArtNumbers.Read(constraint.Attribute("fact"), 1),
        constraint.Attribute("val") is { } written ? SmartArtNumbers.Read(written, 0) : null);
}

/// <summary>
/// A rule (21.4.2 <c>dgm:rule</c>): how far a constrained value of one kind, for the node, its children or its descendants, may be moved from
/// its constraint so the text fits — to the value <see cref="Value"/>, by the factor <see cref="Factor"/>, never past <see cref="Max"/>; NaN where
/// it says nothing, infinity for no limit.
/// </summary>
internal sealed record SmartArtRule(string Type, string For, string? ForName, string PointType, double Value, double Factor, double Max)
{
    public static SmartArtRule Of(DocxElement rule) => new(
        rule.Attribute("type") ?? "none",
        rule.Attribute("for") ?? "self",
        rule.Attribute("forName") is { Length: > 0 } name ? name : null,
        rule.Attribute("ptType") ?? "all",
        SmartArtNumbers.Read(rule.Attribute("val"), double.NaN),
        SmartArtNumbers.Read(rule.Attribute("fact"), double.NaN),
        SmartArtNumbers.Read(rule.Attribute("max"), double.NaN));
}

/// <summary>An algorithm a layout node lays its children out by (21.4.2 <c>dgm:alg</c>): its kind, and its parameters by their kind.</summary>
internal sealed record SmartArtAlgorithm(string Type, IReadOnlyDictionary<string, string> Parameters)
{
    /// <summary>What a layout node naming no algorithm lays its children by.</summary>
    public static SmartArtAlgorithm Composite { get; } = new("composite", new Dictionary<string, string>());

    public static SmartArtAlgorithm Of(DocxElement algorithm)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var parameter in algorithm.Elements(DocxSpaces.Dgm, "param"))
            if (parameter.Attribute("type") is { } type) parameters[type] = parameter.Attribute("val") ?? string.Empty;

        return new SmartArtAlgorithm(algorithm.Attribute("type") ?? "composite", parameters);
    }

    /// <summary>What the parameter <paramref name="type"/> says, or <paramref name="usual"/>.</summary>
    public string Parameter(string type, string usual) => Parameters.TryGetValue(type, out var value) && value.Length > 0 ? value : usual;

    /// <summary>What the parameter <paramref name="type"/> says as a number, or <paramref name="usual"/>.</summary>
    public double Number(string type, double usual) => SmartArtNumbers.Read(Parameters.TryGetValue(type, out var value) ? value : null, usual);

    public bool Equals(SmartArtAlgorithm? other) =>
        other is not null && Type == other.Type && Parameters.Count == other.Parameters.Count
        && Parameters.All(pair => other.Parameters.TryGetValue(pair.Key, out var value) && value == pair.Value);

    public override int GetHashCode() => HashCode.Combine(Type, Parameters.Count);
}

/// <summary>
/// The shape a layout node draws (21.4.2 <c>dgm:shape</c>): its preset geometry — none for a node drawing nothing — its adjustments, how it is
/// turned, how far it moves in the order shapes are drawn, whether its geometry is hidden with its text still shown, whether its text can be
/// typed into, and whether it holds a picture's place.
/// </summary>
internal sealed record SmartArtShapeKind(string? Geometry, IReadOnlyList<DrawingGuide> Adjusts, double Rotation, int ZOrderOffset, bool HideGeometry,
                                         bool LockedText, bool PicturePlaceholder)
{
    public static SmartArtShapeKind Of(DocxElement shape)
    {
        var geometry = shape.Attribute("type") is { Length: > 0 } type && type != "none" ? type : null;

        // An adjustment is written as its index and a share; the preset names its adjustments adj, or adj1, adj2… where it has several.
        var preset = geometry is not null ? DrawingGeometry.Preset(geometry) : null;
        var adjusts = new List<DrawingGuide>();
        foreach (var adjust in shape.Child(DocxSpaces.Dgm, "adjLst")?.Elements(DocxSpaces.Dgm, "adj") ?? [])
        {
            var index = SmartArtNumbers.Whole(adjust.Attribute("idx"), 1);
            var share = SmartArtNumbers.Read(adjust.Attribute("val"), double.NaN);
            if (!double.IsFinite(share)) continue;

            var name = preset is { Adjusts.Count: 1 } single ? single.Adjusts[0].Name : $"adj{index}";
            adjusts.Add(new DrawingGuide(name, FormattableString.Invariant($"val {Math.Round(share * 100000)}")));
        }

        return new SmartArtShapeKind(
            geometry, adjusts,
            SmartArtNumbers.Read(shape.Attribute("rot"), 0),
            SmartArtNumbers.Whole(shape.Attribute("zOrderOff"), 0),
            SmartArtNumbers.Switch(shape.Attribute("hideGeom"), false),
            SmartArtNumbers.Switch(shape.Attribute("lkTxEntry"), false),
            SmartArtNumbers.Switch(shape.Attribute("blipPhldr"), false));
    }

    public bool Equals(SmartArtShapeKind? other) =>
        other is not null && Geometry == other.Geometry && Adjusts.SequenceEqual(other.Adjusts) && Rotation == other.Rotation
        && ZOrderOffset == other.ZOrderOffset && HideGeometry == other.HideGeometry && LockedText == other.LockedText
        && PicturePlaceholder == other.PicturePlaceholder;

    public override int GetHashCode() => HashCode.Combine(Geometry, Rotation, ZOrderOffset);
}

/// <summary>One step of a layout definition (21.4.2): what it does where it stands, to the layout node being made from the point it is at.</summary>
internal abstract record SmartArtAtom;

/// <summary>
/// A layout node (21.4.2 <c>dgm:layoutNode</c>): a shape the layout makes for the point it stands at, named, with the style label its shape
/// takes, the order its children are drawn in, its variables, and the steps saying what it is.
/// </summary>
internal sealed record SmartArtLayoutNodeAtom(string Name, string? StyleLabel, bool ChildrenTopFirst, IReadOnlyDictionary<string, string> Variables,
                                              IReadOnlyList<SmartArtAtom> Steps) : SmartArtAtom;

/// <summary>The algorithm the layout node being made lays its children by.</summary>
internal sealed record SmartArtAlgorithmAtom(SmartArtAlgorithm Algorithm) : SmartArtAtom;

/// <summary>The shape the layout node being made draws.</summary>
internal sealed record SmartArtShapeAtom(SmartArtShapeKind Shape) : SmartArtAtom;

/// <summary>Which points' text the layout node being made shows (<c>dgm:presOf</c>), found from the point it stands at.</summary>
internal sealed record SmartArtPresentationOfAtom(SmartArtIteration Iteration) : SmartArtAtom;

/// <summary>Constraints of the layout node being made (<c>dgm:constrLst</c>).</summary>
internal sealed record SmartArtConstraintsAtom(IReadOnlyList<SmartArtConstraint> Constraints) : SmartArtAtom;

/// <summary>Rules of the layout node being made (<c>dgm:ruleLst</c>).</summary>
internal sealed record SmartArtRulesAtom(IReadOnlyList<SmartArtRule> Rules) : SmartArtAtom;

/// <summary>
/// A walk (<c>dgm:forEach</c>): its steps taken once at each point it reaches from where it stands — or the steps of the walk it refers to by
/// name — passing over the sibling transition after a parent's last child unless told not to.
/// </summary>
internal sealed record SmartArtForEachAtom(string? Name, string? Reference, SmartArtIteration Iteration, bool HideLastTransition,
                                           IReadOnlyList<SmartArtAtom> Steps) : SmartArtAtom;

/// <summary>
/// A test (<c>dgm:if</c>): a function of the point it stands at — how many points its iteration reaches, the point's position among its
/// siblings, its depth, a layout variable — compared with a value.
/// </summary>
internal sealed record SmartArtCondition(SmartArtIteration Iteration, string Function, string? Argument, string Operator, string Value,
                                         IReadOnlyList<SmartArtAtom> Steps);

/// <summary>A choice (<c>dgm:choose</c>): the steps of its first test that holds, else of its <c>dgm:else</c>.</summary>
internal sealed record SmartArtChooseAtom(IReadOnlyList<SmartArtCondition> Conditions, IReadOnlyList<SmartArtAtom> Otherwise) : SmartArtAtom;

/// <summary>
/// A diagram's layout definition (21.4.2 <c>dgm:layoutDef</c>): its name, the layout node its shapes grow from, and its walks by name, for the
/// walks that refer to them.
/// </summary>
internal sealed class SmartArtLayoutDefinition
{
    private readonly Dictionary<string, SmartArtForEachAtom> _walks = new(StringComparer.Ordinal);

    private SmartArtLayoutDefinition(string? uniqueId) => UniqueId = uniqueId;

    /// <summary>The name it is known by (<c>uniqueId</c>) — <c>urn:microsoft.com/office/officeart/2005/8/layout/default</c>.</summary>
    public string? UniqueId { get; }

    /// <summary>Its outermost layout node, or null where it writes none.</summary>
    public SmartArtLayoutNodeAtom? Root { get; private set; }

    /// <summary>The walk named <paramref name="name"/>, or null.</summary>
    public SmartArtForEachAtom? Walk(string name) => _walks.TryGetValue(name, out var walk) ? walk : null;

    /// <summary>The definition <paramref name="definition"/> (<c>dgm:layoutDef</c>) writes.</summary>
    public static SmartArtLayoutDefinition Of(DocxElement definition)
    {
        var read = new SmartArtLayoutDefinition(definition.Attribute("uniqueId"));
        if (definition.Child(DocxSpaces.Dgm, "layoutNode") is { } root) read.Root = read.LayoutNode(root);
        return read;
    }

    private SmartArtLayoutNodeAtom LayoutNode(DocxElement node)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var variable in node.Child(DocxSpaces.Dgm, "varLst")?.Elements() ?? [])
            if (variable.Space == DocxSpaces.Dgm) variables[variable.Local] = variable.Attribute("val") ?? string.Empty;

        return new SmartArtLayoutNodeAtom(
            node.Attribute("name") ?? string.Empty,
            node.Attribute("styleLbl") is { Length: > 0 } label ? label : null,
            node.Attribute("chOrder") == "t",
            variables,
            Steps(node));
    }

    private List<SmartArtAtom> Steps(DocxElement holder)
    {
        var steps = new List<SmartArtAtom>();
        foreach (var step in holder.Elements())
        {
            if (step.Space != DocxSpaces.Dgm) continue;

            SmartArtAtom? read = step.Local switch
            {
                "layoutNode" => LayoutNode(step),
                "alg" => new SmartArtAlgorithmAtom(SmartArtAlgorithm.Of(step)),
                "shape" => new SmartArtShapeAtom(SmartArtShapeKind.Of(step)),
                "presOf" => new SmartArtPresentationOfAtom(SmartArtIteration.Of(step)),
                "constrLst" => new SmartArtConstraintsAtom([.. step.Elements(DocxSpaces.Dgm, "constr").Select(SmartArtConstraint.Of)]),
                "ruleLst" => new SmartArtRulesAtom([.. step.Elements(DocxSpaces.Dgm, "rule").Select(SmartArtRule.Of)]),
                "forEach" => ForEach(step),
                "choose" => Choose(step),
                _ => null,
            };

            if (read is not null) steps.Add(read);
        }

        return steps;
    }

    private SmartArtForEachAtom ForEach(DocxElement walk)
    {
        var read = new SmartArtForEachAtom(
            walk.Attribute("name") is { Length: > 0 } name ? name : null,
            walk.Attribute("ref") is { Length: > 0 } reference ? reference : null,
            SmartArtIteration.Of(walk),
            SmartArtNumbers.Switch(walk.Attribute("hideLastTrans"), true),
            Steps(walk));

        if (read.Name is { } named) _walks.TryAdd(named, read);
        return read;
    }

    private SmartArtChooseAtom Choose(DocxElement choice)
    {
        var conditions = new List<SmartArtCondition>();
        foreach (var test in choice.Elements(DocxSpaces.Dgm, "if"))
            conditions.Add(new SmartArtCondition(
                SmartArtIteration.Of(test),
                test.Attribute("func") ?? "cnt",
                test.Attribute("arg") is { Length: > 0 } argument && argument != "none" ? argument : null,
                test.Attribute("op") ?? "equ",
                test.Attribute("val") ?? string.Empty,
                Steps(test)));

        var otherwise = choice.Child(DocxSpaces.Dgm, "else") is { } fallback ? Steps(fallback) : [];
        return new SmartArtChooseAtom(conditions, otherwise);
    }
}
