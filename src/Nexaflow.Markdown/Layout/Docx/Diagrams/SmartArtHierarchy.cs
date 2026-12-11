using Nexaflow.Markdown.Docx.Diagrams;

namespace Nexaflow.Markdown.Layout.Docx.Diagrams;

/// <summary>
/// The hierarchy algorithms (21.4.2 <c>hierRoot</c>, <c>hierChild</c>) — organisation charts and trees — laid as one from their outermost node:
/// every node of the hierarchy constrained first, then each measured from what it holds, the deepest first — a root its shape above its
/// children's block, a block of children its subtrees side by side (or one under another) — then placed from the top at the size it came to,
/// and the whole scaled down to fit the outermost node's box and centred in it; only then is each shape laid inside. The connectors
/// between parents and children are run with the diagram's others, once everything is placed.
/// </summary>
internal static class SmartArtHierarchy
{
    /// <summary>Whether <paramref name="laid"/> is a node of a hierarchy.</summary>
    public static bool IsHierarchy(SmartArtLaid laid) => laid.Node.Algorithm.Type is "hierRoot" or "hierChild";

    /// <summary>
    /// Lays the hierarchy whose outermost node is <paramref name="top"/>, filling its box; <paramref name="layInside"/> lays what is inside each
    /// shape the hierarchy places.
    /// </summary>
    public static void Lay(SmartArtLaid top, SmartArtFit fit, Action<SmartArtLaid> layInside)
    {
        var nodes = top.SelfAndDescendants().Where(IsHierarchyBelow(top)).ToList();
        foreach (var node in nodes) SmartArtConstraining.Apply(node, fit);

        var sizes = new Dictionary<SmartArtLaid, (double Width, double Height)>();
        var (width, height) = Measure(top, fit, sizes);

        var (boxX, boxY, boxWidth, boxHeight) = (top.X, top.Y, top.Width, top.Height);
        Place(top, boxX, boxY, fit, sizes);

        var scale = Math.Min(1, Math.Min(width > 0 ? boxWidth / width : 1, height > 0 ? boxHeight / height : 1));
        top.Scale(scale, boxX, boxY);
        top.Move((boxWidth - (width * scale)) / 2, (boxHeight - (height * scale)) / 2);

        foreach (var node in nodes)
        {
            node.PlacedByHierarchy = true;
            foreach (var child in node.Children)
                if (!IsHierarchy(child) && child.Node.Algorithm.Type != "conn") layInside(child);
        }
    }

    /// <summary>Whether a shape is a node of the hierarchy <paramref name="top"/> heads: a hierarchy node every shape between it and the top is one of.</summary>
    private static Func<SmartArtLaid, bool> IsHierarchyBelow(SmartArtLaid top) => laid =>
    {
        for (var at = laid; at is not null; at = at.Parent)
        {
            if (!IsHierarchy(at)) return false;
            if (ReferenceEquals(at, top)) return true;
        }

        return false;
    };

    /// <summary>The shapes standing for a root of the hierarchy: what a <c>hierRoot</c> holds that is no hierarchy and no connector.</summary>
    private static IEnumerable<SmartArtLaid> Shapes(SmartArtLaid root) =>
        root.Children.Where(child => !IsHierarchy(child) && child.Node.Algorithm.Type != "conn");

    private static IEnumerable<SmartArtLaid> Blocks(SmartArtLaid root) => root.Children.Where(child => child.Node.Algorithm.Type == "hierChild");

    private static IEnumerable<SmartArtLaid> Subtrees(SmartArtLaid block) => block.Children.Where(child => child.Node.Algorithm.Type == "hierRoot");

    /// <summary>Whether a block of children lays them one under another (<c>linDir</c> from the top or bottom) rather than side by side.</summary>
    private static bool Stacked(SmartArtLaid block) => block.Node.Algorithm.Parameter("linDir", "fromL") is "fromT" or "fromB";

    /// <summary>The room between a root's shape and the blocks under it: as constrained, else half the shape's height.</summary>
    private static double Below(SmartArtLaid root, double shapeHeight) => root.Value("sp") ?? root.Value("secSp") ?? shapeHeight / 2;

    /// <summary>The room between neighbouring subtrees of a block: as constrained, else a sixth of their average width.</summary>
    private static double Between(SmartArtLaid block, IReadOnlyList<(double Width, double Height)> subtrees) =>
        block.Value(Stacked(block) ? "secSibSp" : "sibSp") ?? block.Value("sibSp")
        ?? (subtrees.Count == 0 ? 0 : subtrees.Average(size => Stacked(block) ? size.Height : size.Width) / 6);

    /// <summary>The size <paramref name="laid"/> comes to with all it holds, the deepest measured first.</summary>
    private static (double Width, double Height) Measure(SmartArtLaid laid, SmartArtFit fit, Dictionary<SmartArtLaid, (double, double)> sizes)
    {
        (double Width, double Height) size;
        switch (laid.Node.Algorithm.Type)
        {
            case "hierRoot":
                var (shapeWidth, shapeHeight) = Shape(laid, fit);
                var blocks = Blocks(laid).Select(block => Measure(block, fit, sizes)).Where(block => block.Width > 0 && block.Height > 0).ToList();
                var gap = Below(laid, shapeHeight);
                size = (Math.Max(shapeWidth, blocks.Select(block => block.Width).DefaultIfEmpty(0).Max()),
                        shapeHeight + blocks.Sum(block => gap + block.Height));
                break;

            case "hierChild":
                var subtrees = Subtrees(laid).Select(subtree => Measure(subtree, fit, sizes)).ToList();
                var between = Between(laid, subtrees) * Math.Max(0, subtrees.Count - 1);
                size = Stacked(laid)
                    ? (subtrees.Select(subtree => subtree.Width).DefaultIfEmpty(0).Max(), subtrees.Sum(subtree => subtree.Height) + between)
                    : (subtrees.Sum(subtree => subtree.Width) + between, subtrees.Select(subtree => subtree.Height).DefaultIfEmpty(0).Max());
                break;

            default:
                size = laid.Parent is { } holder ? SmartArtConstraining.Wanted(laid, holder, fit) : (laid.Width, laid.Height);
                break;
        }

        sizes[laid] = size;
        return size;
    }

    /// <summary>How big a root's own shape is: the widest of the shapes standing for it, and the tallest.</summary>
    private static (double Width, double Height) Shape(SmartArtLaid root, SmartArtFit fit)
    {
        var (width, height) = (0.0, 0.0);
        foreach (var shape in Shapes(root))
        {
            var wanted = SmartArtConstraining.Wanted(shape, root, fit);
            (width, height) = (Math.Max(width, wanted.Width), Math.Max(height, wanted.Height));
        }

        return (width, height);
    }

    /// <summary>Places <paramref name="laid"/> and all it holds at the size it was measured, its top left at <paramref name="x"/>, <paramref name="y"/>.</summary>
    private static void Place(SmartArtLaid laid, double x, double y, SmartArtFit fit, Dictionary<SmartArtLaid, (double Width, double Height)> sizes)
    {
        var (width, height) = sizes.TryGetValue(laid, out var measured) ? measured : (0, 0);
        (laid.X, laid.Y, laid.Width, laid.Height) = (x, y, width, height);

        switch (laid.Node.Algorithm.Type)
        {
            case "hierRoot":
                var (shapeWidth, shapeHeight) = Shape(laid, fit);
                var align = laid.Node.Algorithm.Parameter("hierAlign", "tCtrCH");
                var shapeX = align switch
                {
                    "tL" or "lT" or "lCtrCH" or "lCtrDes" or "lB" => x,
                    "tR" or "rT" or "rCtrCH" or "rCtrDes" or "rB" => x + width - shapeWidth,
                    _ => x + ((width - shapeWidth) / 2),
                };

                foreach (var shape in Shapes(laid))
                {
                    var (wanted, tall) = SmartArtConstraining.Wanted(shape, laid, fit);
                    (shape.X, shape.Y, shape.Width, shape.Height) = (shapeX + ((shapeWidth - wanted) / 2), y, wanted, tall);
                    shape.Rotation = shape.Node.Shape?.Rotation ?? 0;
                }

                var below = y + shapeHeight;
                var gap = Below(laid, shapeHeight);
                foreach (var block in Blocks(laid))
                {
                    var (blockWidth, blockHeight) = sizes.TryGetValue(block, out var size) ? size : (0, 0);
                    if (blockWidth <= 0 || blockHeight <= 0)
                    {
                        (block.X, block.Y, block.Width, block.Height) = (x + (width / 2), below, 0, 0);
                        continue;
                    }

                    below += gap;
                    var blockX = align switch
                    {
                        "tL" or "lT" => x,
                        "tR" or "rT" => x + width - blockWidth,
                        _ => x + ((width - blockWidth) / 2),
                    };

                    Place(block, blockX, below, fit, sizes);
                    below += blockHeight;
                }

                break;

            case "hierChild":
                var subtrees = Subtrees(laid).ToList();
                var measuredSubtrees = subtrees.Select(subtree => sizes.TryGetValue(subtree, out var size) ? size : (0, 0)).ToList();
                var between = Between(laid, measuredSubtrees);
                var stacked = Stacked(laid);
                var reversed = laid.Node.Algorithm.Parameter("linDir", "fromL") is "fromR" or "fromB";
                var childAlign = laid.Node.Algorithm.Parameter("chAlign", stacked ? "l" : "t");
                var at = 0.0;

                for (var index = 0; index < subtrees.Count; index++)
                {
                    var (subtreeWidth, subtreeHeight) = measuredSubtrees[index];
                    if (stacked)
                    {
                        var offset = childAlign switch { "r" => width - subtreeWidth, "ctr" => (width - subtreeWidth) / 2, _ => 0 };
                        var position = reversed ? height - at - subtreeHeight : at;
                        Place(subtrees[index], x + offset, y + position, fit, sizes);
                        at += subtreeHeight + between;
                    }
                    else
                    {
                        var offset = childAlign switch { "b" => height - subtreeHeight, "mid" or "ctr" => (height - subtreeHeight) / 2, _ => 0 };
                        var position = reversed ? width - at - subtreeWidth : at;
                        Place(subtrees[index], x + position, y + offset, fit, sizes);
                        at += subtreeWidth + between;
                    }
                }

                break;
        }
    }
}
