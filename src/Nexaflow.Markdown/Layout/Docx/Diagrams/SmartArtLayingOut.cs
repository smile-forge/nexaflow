using Nexaflow.Markdown.Docx.Diagrams;

namespace Nexaflow.Markdown.Layout.Docx.Diagrams;

/// <summary>What a diagram's text asks of its shapes, as the builder measures it: whether a shape's text fits it, and how tall it needs to be for it to.</summary>
internal interface ISmartArtTextFit
{
    /// <summary>Whether the text <paramref name="laid"/> shows fits inside it, in the sizes its fitting has settled.</summary>
    bool Fits(SmartArtLaid laid);

    /// <summary>How tall <paramref name="laid"/> needs to be, in points, for its text to fit at its width.</summary>
    double Needed(SmartArtLaid laid);
}

/// <summary>
/// Lays a diagram out in the room it is given, as Office does (21.4.2): its presentation tree laid from the outermost node — each node's
/// constraints worked out, its children placed by its algorithm, each laid in turn — its connectors run between the shapes they join, and the
/// whole scaled down to fit the room and centred in it. Then its text is fitted, as the rules allow: a shape whose text does not fit grows
/// where a rule lets it, else its text — and every shape's its size is shared with — is set a size smaller, and the diagram laid again, until
/// every text fits or nothing is left to move.
/// </summary>
internal sealed class SmartArtLayingOut(SmartArtPresentationNode presentation, SmartArtData data, ISmartArtTextFit text)
{
    /// <summary>The most times a diagram is laid while its text is fitted.</summary>
    private const int MostRounds = 64;

    /// <summary>The most times one shape grows before its text is set smaller.</summary>
    private const int MostGrowths = 4;

    /// <summary>
    /// The text sizes a rule steps a shape's text down through, as Office's own list of sizes runs: from the size it is set in to the next
    /// below it, and so on to the rule's least.
    /// </summary>
    private static readonly double[] Steps = [96, 88, 80, 72, 66, 60, 54, 48, 44, 40, 36, 32, 28, 24, 20, 18, 16, 14, 12, 11, 10.5, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1];

    /// <summary>The diagram laid in <paramref name="width"/> by <paramref name="height"/> points, its text fitted.</summary>
    public SmartArtLaid Lay(double width, double height)
    {
        var fit = new SmartArtFit();
        var (laid, scale) = Once(width, height, fit);

        for (var round = 0; round < MostRounds; round++)
        {
            // A line running past its room is narrowed first, by the rules of what stands along it; then any text that does not fit is.
            if (!Narrow(laid, fit))
            {
                var misfits = laid.SelfAndDescendants().Where(shape => shape.Shows && !text.Fits(shape)).ToList();
                if (misfits.Count == 0) break;
                if (!this.Ruled(laid, misfits, fit, scale)) break;
            }

            (laid, scale) = Once(width, height, fit);
        }

        return laid;
    }

    /// <summary>The diagram laid once with what its fitting has settled; and how far the whole was scaled down to fit the room.</summary>
    private (SmartArtLaid Root, double Scale) Once(double width, double height, SmartArtFit fit)
    {
        fit.Overflowing.Clear();
        var root = new SmartArtLaid(presentation, null) { Width = width, Height = height };
        Lay(root, fit);

        foreach (var holder in root.SelfAndDescendants().ToList()) SmartArtArranging.Connect(holder, root, data, fit);
        return (root, Fitted(root, width, height));
    }

    private void Lay(SmartArtLaid laid, SmartArtFit fit)
    {
        if (SmartArtHierarchy.IsHierarchy(laid))
        {
            if (!laid.PlacedByHierarchy) SmartArtHierarchy.Lay(laid, fit, inside => Lay(inside, fit));
            return;
        }

        SmartArtConstraining.Apply(laid, fit);
        SmartArtArranging.Arrange(laid, fit);
        foreach (var child in laid.Children)
            if (child.Node.Algorithm.Type != "conn") Lay(child, fit);

        SmartArtArranging.Finish(laid);
    }

    /// <summary>
    /// Scales everything the diagram draws down to fit <paramref name="width"/> by <paramref name="height"/> where it reaches past it, and
    /// centres it there; how far it was scaled.
    /// </summary>
    private static double Fitted(SmartArtLaid root, double width, double height)
    {
        var (left, top, right, bottom) = (double.MaxValue, double.MaxValue, double.MinValue, double.MinValue);
        foreach (var laid in root.SelfAndDescendants())
        {
            if (!laid.Draws && !laid.Shows) continue;

            var (halfWidth, halfHeight) = Turned(laid);
            left = Math.Min(left, laid.CentreX - halfWidth);
            top = Math.Min(top, laid.CentreY - halfHeight);
            right = Math.Max(right, laid.CentreX + halfWidth);
            bottom = Math.Max(bottom, laid.CentreY + halfHeight);
        }

        if (left > right || top > bottom) return 1;

        var scale = Math.Min(1, Math.Min(right - left > 0 ? width / (right - left) : 1, bottom - top > 0 ? height / (bottom - top) : 1));
        root.Scale(scale, left, top);
        root.Move(((width - ((right - left) * scale)) / 2) - left, ((height - ((bottom - top) * scale)) / 2) - top);
        return scale;
    }

    /// <summary>Half the width and height of the box a shape covers turned as it is.</summary>
    private static (double HalfWidth, double HalfHeight) Turned(SmartArtLaid laid)
    {
        var radians = laid.Rotation * Math.PI / 180;
        var (cos, sin) = (Math.Abs(Math.Cos(radians)), Math.Abs(Math.Sin(radians)));
        return (((laid.Width * cos) + (laid.Height * sin)) / 2, ((laid.Width * sin) + (laid.Height * cos)) / 2);
    }

    /// <summary>
    /// Moves each shape whose text does not fit on by its rules, in the order they are written (21.4.2 <c>dgm:ruleLst</c>): the first that can act
    /// does, once — its text set a size smaller toward the rule's bound, for every shape its size is shared with, or its height grown toward what its
    /// text needs as far as the rule lets it. A rule that has done all it can cannot act, so the order is kept; and one that could not help before —
    /// a taller box, for text too wide — is tried again once a later rule has changed what does not fit. What an earlier rule did stays as a later one
    /// acts, so a box grown before its text shrinks again keeps its height. Whether any rule acted.
    /// </summary>
    private bool Ruled(SmartArtLaid root, List<SmartArtLaid> misfits, SmartArtFit fit, double scale)
    {
        var acted = false;
        var shrunk = new HashSet<SmartArtPresentationNode>();

        foreach (var misfit in misfits)
        {
            var group = fit.Group(misfit.Node);
            var rules = Rules(misfit).ToList();
            for (var stage = 0; stage < rules.Count; stage++)
            {
                var rule = rules[stage];
                if (rule.Type == "primFontSz" && (shrunk.Contains(group) || Shrunk(root, group, misfit, rule, fit)))
                {
                    shrunk.Add(group);
                    acted = true;
                    break;
                }

                if (rule.Type == "h" && this.Grown(misfit, rule, fit, scale))
                {
                    acted = true;
                    break;
                }
            }

        }

        return acted;
    }

    /// <summary>
    /// Narrows what stands along each line that ran past its room (<see cref="SmartArtFit.Overflowing"/>) as far as its rules let it (21.4.2
    /// <c>dgm:rule type="w"</c>, or <c>"h"</c> down a line that runs down): each shape a rule covers by the share the room holds, no further than the
    /// rule's value — or its factor of what its constraint gave it — so what its neighbours' constraints take from it narrows with it. Whether any was.
    /// </summary>
    private static bool Narrow(SmartArtLaid root, SmartArtFit fit)
    {
        var narrowed = false;
        foreach (var holder in root.SelfAndDescendants())
        {
            if (!fit.Overflowing.TryGetValue(holder.Node, out var share) || share >= 1) continue;

            var type = holder.Node.Algorithm.Parameter("linDir", "fromL") is "fromL" or "fromR" ? "w" : "h";
            foreach (var child in holder.Children)
            {
                if (child.Value(type) is not { } current || current <= 0) continue;

                foreach (var rule in Rules(child))
                {
                    if (rule.Type != type) continue;

                    var original = fit.Unnarrowed.GetValueOrDefault((child.Node, type), current);
                    var bound = double.IsFinite(rule.Value) ? rule.Value : double.IsFinite(rule.Factor) ? original * rule.Factor : double.NaN;
                    if (double.IsNaN(bound)) continue;

                    var next = Math.Max(bound, current * share);
                    if (next >= current - 0.01) continue;

                    fit.Narrowed[(child.Node, type)] = next;
                    narrowed = true;
                    break;
                }
            }
        }

        return narrowed;
    }

    /// <summary>
    /// Sets the text of <paramref name="misfit"/>'s group a size smaller, down Office's list of sizes, as far as <paramref name="rule"/>'s bound — its
    /// value, or its factor of the size the constraint set; whether it could.
    /// </summary>
    private static bool Shrunk(SmartArtLaid root, SmartArtPresentationNode group, SmartArtLaid misfit, SmartArtRule rule, SmartArtFit fit)
    {
        var constrained = fit.Constrained.TryGetValue(misfit.Node, out var size) ? size : misfit.FontSize;
        var bound = double.IsFinite(rule.Value) ? rule.Value : double.IsFinite(rule.Factor) ? constrained * rule.Factor : double.NaN;
        if (!double.IsFinite(bound) || bound <= 0) return false;

        var current = root.SelfAndDescendants().Where(laid => ReferenceEquals(fit.Group(laid.Node), group)).Max(member => member.FontSize);
        var next = Math.Max(Steps.FirstOrDefault(step => step < current - 0.01, 0), bound);
        if (next >= current - 0.01) return false;

        fit.Fonts[group] = next;
        return true;
    }

    /// <summary>
    /// Grows <paramref name="misfit"/>'s height toward what its text needs, measured back through the scaling the diagram was fitted with, as far as
    /// <paramref name="rule"/> lets it — its value, or its factor of the height its constraints gave it, no further than its most; whether it grew.
    /// </summary>
    private bool Grown(SmartArtLaid misfit, SmartArtRule rule, SmartArtFit fit, double scale)
    {
        if (misfit.Parent is not { } holder) return false;

        fit.Grown.TryGetValue(misfit.Node, out var times);
        if (times >= MostGrowths) return false;

        var original = misfit.Value("h") ?? misfit.Height;
        var target = double.IsNaN(rule.Value) ? (double.IsFinite(rule.Factor) ? original * rule.Factor : double.NaN) : rule.Value;
        if (double.IsNaN(target) || target <= original) return false;

        var limit = double.IsFinite(rule.Max) ? Math.Min(target, rule.Max) : target;
        var (_, asked) = SmartArtConstraining.Wanted(misfit, holder, fit);
        var shrunk = asked > 0 && misfit.Height > 0 ? misfit.Height / asked : scale;
        var needed = Math.Min(text.Needed(misfit) / Math.Max(shrunk, 1e-6), limit);
        if (needed <= asked + 0.5) return false;

        fit.Heights[misfit.Node] = needed;
        fit.Grown[misfit.Node] = times + 1;
        return true;
    }

    /// <summary>The rules that are for <paramref name="laid"/>: its own, and those of the shapes holding it that name it as a child or descendant.</summary>
    private static IEnumerable<SmartArtRule> Rules(SmartArtLaid laid)
    {
        foreach (var rule in laid.Node.Rules)
            if (rule.For == "self") yield return rule;

        var depth = 1;
        for (var holder = laid.Parent; holder is not null; holder = holder.Parent, depth++)
            foreach (var rule in holder.Node.Rules)
            {
                if (!(rule.For == "des" || (rule.For == "ch" && depth == 1))) continue;
                if (rule.ForName is { } name && name != laid.Node.Name) continue;
                if (!SmartArtPointTypes.Taken(laid.Node.Point.Type, rule.PointType)) continue;

                yield return rule;
            }
    }
}
