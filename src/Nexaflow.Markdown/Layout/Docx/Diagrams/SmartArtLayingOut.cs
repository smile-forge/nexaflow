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
            var misfits = laid.SelfAndDescendants().Where(shape => shape.Shows && !text.Fits(shape)).ToList();
            if (misfits.Count == 0) break;
            if (!Grow(misfits, fit, scale) && !Shrink(laid, misfits, fit)) break;

            (laid, scale) = Once(width, height, fit);
        }

        return laid;
    }

    /// <summary>The diagram laid once with what its fitting has settled; and how far the whole was scaled down to fit the room.</summary>
    private (SmartArtLaid Root, double Scale) Once(double width, double height, SmartArtFit fit)
    {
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
    /// Grows each shape whose text does not fit where a rule lets its height grow (<c>dgm:rule type="h"</c>): to what its text needs, as far as
    /// the rule allows, measured back through the scaling the diagram was fitted with; whether any grew.
    /// </summary>
    private bool Grow(List<SmartArtLaid> misfits, SmartArtFit fit, double scale)
    {
        var grew = false;
        foreach (var misfit in misfits)
        {
            if (misfit.Parent is not { } holder || Limit(misfit, "h") is not { } limit) continue;

            fit.Grown.TryGetValue(misfit.Node, out var times);
            if (times >= MostGrowths) continue;

            var (_, asked) = SmartArtConstraining.Wanted(misfit, holder, fit);
            var shrunk = asked > 0 && misfit.Height > 0 ? misfit.Height / asked : scale;
            var needed = Math.Min(text.Needed(misfit) / Math.Max(shrunk, 1e-6), limit);
            if (needed <= asked + 0.5) continue;

            fit.Heights[misfit.Node] = needed;
            fit.Grown[misfit.Node] = times + 1;
            grew = true;
        }

        return grew;
    }

    /// <summary>
    /// Sets the text of each shape that does not fit a size smaller — and of every shape its size is shared with — down Office's list of sizes,
    /// as far as a rule on its text size allows (<c>dgm:rule type="primFontSz"</c>); whether any was. Shapes grown at the larger size are let
    /// go, to grow again only as far as the smaller text needs.
    /// </summary>
    private static bool Shrink(SmartArtLaid root, List<SmartArtLaid> misfits, SmartArtFit fit)
    {
        var shrunk = false;
        foreach (var group in misfits.Select(misfit => fit.Group(misfit.Node)).Distinct())
        {
            var members = root.SelfAndDescendants().Where(laid => ReferenceEquals(fit.Group(laid.Node), group)).ToList();
            var least = members.Select(member => Least(member, fit)).Where(value => value is not null).Select(value => value!.Value).DefaultIfEmpty(double.NaN).Min();
            if (double.IsNaN(least)) continue;

            var current = members.Max(member => member.FontSize);
            var next = Steps.FirstOrDefault(step => step < current - 0.01, 0);
            next = Math.Max(next, least);
            if (next >= current - 0.01) continue;

            fit.Fonts[group] = next;
            shrunk = true;
        }

        if (shrunk)
        {
            fit.Heights.Clear();
            fit.Widths.Clear();
            fit.Grown.Clear();
        }

        return shrunk;
    }

    /// <summary>The smallest a rule lets <paramref name="laid"/>'s text be set, or null where none lets it shrink.</summary>
    private static double? Least(SmartArtLaid laid, SmartArtFit fit)
    {
        double? least = null;
        foreach (var rule in Rules(laid))
        {
            if (rule.Type != "primFontSz") continue;

            var constrained = fit.Constrained.TryGetValue(laid.Node, out var size) ? size : laid.FontSize;
            var bound = double.IsFinite(rule.Value) ? rule.Value : double.IsFinite(rule.Factor) ? constrained * rule.Factor : double.NaN;
            if (double.IsFinite(bound) && bound > 0) least = least is null ? bound : Math.Min(least.Value, bound);
        }

        return least;
    }

    /// <summary>How far a rule lets <paramref name="laid"/>'s value <paramref name="type"/> grow, or null where none lets it.</summary>
    private static double? Limit(SmartArtLaid laid, string type)
    {
        double? limit = null;
        foreach (var rule in Rules(laid))
        {
            if (rule.Type != type) continue;

            var original = laid.Value(type) ?? (type == "h" ? laid.Height : laid.Width);
            var target = double.IsNaN(rule.Value) ? (double.IsFinite(rule.Factor) ? original * rule.Factor : double.NaN) : rule.Value;
            if (double.IsNaN(target) || target <= original) continue;

            var reach = double.IsFinite(rule.Max) ? Math.Min(target, rule.Max) : target;
            limit = limit is null ? reach : Math.Max(limit.Value, reach);
        }

        return limit;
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
