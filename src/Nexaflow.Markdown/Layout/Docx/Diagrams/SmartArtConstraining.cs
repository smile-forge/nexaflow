using Nexaflow.Markdown.Docx.Diagrams;

namespace Nexaflow.Markdown.Layout.Docx.Diagrams;

/// <summary>
/// Works out a layout node's constraints (21.4.2 <c>dgm:constr</c>) over the shapes they are for: each value set as a factor of the value it
/// refers to — of the node itself, a child or a descendant by name and kind — or as written, in order, so a later constraint reads what an
/// earlier one set; equalities kept as groups, bounds as the least and most a value may be. A length written as a value is in millimetres, and
/// one referred to is in points, as are text sizes.
/// </summary>
internal static class SmartArtConstraining
{
    /// <summary>The kinds of value that are lengths: a value written for one is in millimetres.</summary>
    private static readonly HashSet<string> Lengths = new(StringComparer.Ordinal)
    {
        "w", "h", "l", "t", "r", "b", "ctrX", "ctrY", "lOff", "tOff", "rOff", "bOff", "wOff", "hOff", "ctrXOff", "ctrYOff",
        "sp", "sibSp", "secSibSp", "lMarg", "tMarg", "rMarg", "bMarg", "begMarg", "endMarg", "begPad", "endPad", "connDist", "diam",
        "stemThick", "bendDist", "alignOff", "hArH", "wArH",
    };

    private const double PointsPerMillimetre = 72 / 25.4;

    /// <summary>Applies the constraints of <paramref name="holder"/>'s layout node to it and the shapes inside it.</summary>
    public static void Apply(SmartArtLaid holder, SmartArtFit fit)
    {
        if (holder.ConstraintsApplied) return;
        holder.ConstraintsApplied = true;

        foreach (var constraint in holder.Node.Constraints)
        {
            // The distance between what a connector joins is the connector's to measure, not a constraint's to set.
            if (constraint.Type is "none" or "connDist") continue;

            var targets = Targets(holder, constraint.For, constraint.ForName, constraint.PointType);
            if (targets.Count == 0) continue;

            // A constraint naming neither a value nor one to refer to says only that what it is for are alike — an equality — and sets nothing;
            // one with no operator either declares the value: nought, the schema's, where nothing has set it, and what was set where something
            // has — as Office reads a layout that sets a value of its own and then declares it.
            var declared = constraint.ReferenceType == "none" && constraint.Value is null;
            double? value;
            if (constraint.ReferenceType != "none")
            {
                var references = Targets(holder, constraint.ReferenceFor, constraint.ReferenceForName, constraint.ReferencePointType);
                var reference = references.Count > 0 ? references[0] : holder;
                value = ValueOf(reference, constraint.ReferenceType, holder, fit) * (double.IsFinite(constraint.Factor) ? constraint.Factor : 1);
            }
            else if ((constraint.Value ?? (constraint.Operator == "none" ? 0 : null)) is { } written)
                value = Lengths.Contains(constraint.Type) ? written * PointsPerMillimetre : written;
            else
                value = null;

            if (value is { } some && !double.IsFinite(some)) continue;

            switch (constraint.Operator)
            {
                case "gte":
                    if (value is { } least)
                        foreach (var target in targets) Bound(target.Least, constraint.Type, least, Math.Max);
                    break;

                case "lte":
                    if (value is { } most)
                        foreach (var target in targets) Bound(target.Most, constraint.Type, most, Math.Min);
                    break;

                default:
                    if (value is { } set)
                        foreach (var target in targets)
                            if (!declared || target.Value(constraint.Type) is null) Set(target, constraint.Type, set, fit);

                    // One side set equal to the other of the same shape ties them: what bounds one bounds both.
                    if (constraint.Operator == "equ" && constraint.Type is "w" or "h" && constraint.ReferenceType is "w" or "h"
                        && constraint.Type != constraint.ReferenceType)
                        foreach (var target in targets)
                            if (Targets(holder, constraint.ReferenceFor, constraint.ReferenceForName, constraint.ReferencePointType) is [var only]
                                && ReferenceEquals(only, target))
                                target.Square = true;

                    if (constraint.Operator == "equ" && targets.Count > 1)
                    {
                        if (constraint.Type is "primFontSz" or "secFontSz") fit.Share([.. targets.Select(target => target.Node)]);
                        else holder.Equal.Add((constraint.Type, targets));
                    }

                    break;
            }
        }
    }

    private static void Bound(Dictionary<string, double> bounds, string type, double value, Func<double, double, double> tighter) =>
        bounds[type] = bounds.TryGetValue(type, out var known) ? tighter(known, value) : value;

    /// <summary>Sets <paramref name="type"/> on <paramref name="target"/> — a text size as its fitting has settled it where it has.</summary>
    private static void Set(SmartArtLaid target, string type, double value, SmartArtFit fit)
    {
        if (type == "primFontSz")
        {
            fit.Constrained[target.Node] = value;
            if (target.Node.Presentation?.Settings.Customised.OwnText != true && fit.FontOf(target.Node) is { } settled) value = settled;
        }

        if (type is "w" or "h" && fit.Narrowed.TryGetValue((target.Node, type), out var narrowed))
        {
            fit.Unnarrowed[(target.Node, type)] = value;
            value = Math.Min(value, narrowed);
        }

        target.Values[type] = value;
    }

    /// <summary>
    /// The shapes a constraint is for: the node itself; its children; or every shape inside it — those of them made by the layout node
    /// <paramref name="name"/> where one is named, and presenting points of the kind <paramref name="pointType"/>.
    /// </summary>
    public static List<SmartArtLaid> Targets(SmartArtLaid holder, string relation, string? name, string pointType)
    {
        var targets = new List<SmartArtLaid>();
        switch (relation)
        {
            case "self":
                targets.Add(holder);
                break;

            case "ch":
                foreach (var child in holder.Children)
                    if (Matches(child, name, pointType)) targets.Add(child);
                break;

            case "des":
                foreach (var below in holder.SelfAndDescendants().Skip(1))
                    if (Matches(below, name, pointType)) targets.Add(below);
                break;
        }

        return targets;
    }

    private static bool Matches(SmartArtLaid laid, string? name, string pointType) =>
        (name is null || laid.Node.Name == name) && SmartArtPointTypes.Taken(laid.Node.Point.Type, pointType);

    /// <summary>
    /// The value <paramref name="type"/> of <paramref name="laid"/>, for a constraint of <paramref name="holder"/> to refer to: as set, else what
    /// it is where unset — the size it has where it is the holder, the holder's size for one inside it not yet sized, its edges from its size.
    /// </summary>
    public static double ValueOf(SmartArtLaid laid, string type, SmartArtLaid holder, SmartArtFit fit)
    {
        // A value as set, grown as far as its text needed it to grow — so what refers to a box that grew to fit its text reads it as grown.
        if (laid.Value(type) is { } set)
        {
            if (type == "h" && fit.Heights.TryGetValue(laid.Node, out var grownHeight)) set = Math.Max(set, grownHeight);
            if (type == "w" && fit.Widths.TryGetValue(laid.Node, out var grownWidth)) set = Math.Max(set, grownWidth);
            return set;
        }

        var self = ReferenceEquals(laid, holder);
        double Width() => laid.Value("w") ?? (self ? laid.Width : holder.Width);
        double Height() => laid.Value("h") ?? (self ? laid.Height : holder.Height);

        return type switch
        {
            "w" => Width(),
            "h" => Height(),
            "l" or "t" => 0,
            "r" => (laid.Value("l") ?? 0) + Width(),
            "b" => (laid.Value("t") ?? 0) + Height(),
            "ctrX" => (laid.Value("l") ?? 0) + (Width() / 2),
            "ctrY" => (laid.Value("t") ?? 0) + (Height() / 2),
            "primFontSz" => laid.FontSize,
            "secFontSz" => Math.Round(laid.FontSize * SmartArtFit.SecondaryShare),
            _ => 0,
        };
    }

    /// <summary>
    /// The size <paramref name="child"/> asks for inside <paramref name="holder"/>: its constrained width and height — the holder's where none —
    /// grown where its text needed more, kept within its bounds, and held to the size of any it is constrained equal to.
    /// </summary>
    public static (double Width, double Height) Wanted(SmartArtLaid child, SmartArtLaid holder, SmartArtFit fit)
    {
        var (width, height) = Own(child, holder, fit);
        foreach (var (type, members) in holder.Equal)
        {
            if (!members.Contains(child) || type is not ("w" or "h")) continue;

            foreach (var member in members)
            {
                var (otherWidth, otherHeight) = Own(member, holder, fit);
                if (type == "w") width = Math.Max(width, otherWidth);
                else height = Math.Max(height, otherHeight);
            }
        }

        return (width, height);
    }

    private static (double Width, double Height) Own(SmartArtLaid child, SmartArtLaid holder, SmartArtFit fit)
    {
        var width = child.Value("w") ?? (child.Value("l") is { } left && child.Value("r") is { } right ? right - left : holder.Width);
        var height = child.Value("h") ?? (child.Value("t") is { } top && child.Value("b") is { } bottom ? bottom - top : holder.Height);

        if (fit.Widths.TryGetValue(child.Node, out var grownWidth)) width = Math.Max(width, grownWidth);
        if (fit.Heights.TryGetValue(child.Node, out var grownHeight)) height = Math.Max(height, grownHeight);

        if (child.Least.TryGetValue("w", out var leastWidth)) width = Math.Max(width, leastWidth);
        if (child.Most.TryGetValue("w", out var mostWidth)) width = Math.Min(width, mostWidth);
        if (child.Least.TryGetValue("h", out var leastHeight)) height = Math.Max(height, leastHeight);
        if (child.Most.TryGetValue("h", out var mostHeight)) height = Math.Min(height, mostHeight);

        if (child.Square) width = height = Math.Min(width, height);

        var custom = child.Node.Presentation?.Settings.Customised;
        if (custom?.SizeX is { } sizeX) width = sizeX;
        if (custom?.SizeY is { } sizeY) height = sizeY;

        return (Math.Max(0, width), Math.Max(0, height));
    }
}
