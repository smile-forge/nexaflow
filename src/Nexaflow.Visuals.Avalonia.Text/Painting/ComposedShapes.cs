using Avalonia.Media;
using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// Several outlines held as one, each kept as it is — filled by one rule where they overlap — as WPF's geometry group holds them:
/// drawn as Avalonia's group of their own geometries, so a figure a pen skips is still skipped.
/// </summary>
internal sealed class GroupShape(IReadOnlyList<AvaloniaShape> shapes, bool evenOdd) : AvaloniaShape
{
    private SKPath? _path;

    public override SKPath Path => _path ??= Joined(shape => shape.Path);

    protected override SKPath MakeFilled() => Joined(shape => shape.Filled);

    protected override SKPath MakeStroked() => Joined(shape => shape.StrokedPath);

    protected override Geometry MakeGeometry()
    {
        var group = new GeometryGroup { FillRule = evenOdd ? FillRule.EvenOdd : FillRule.NonZero };
        foreach (var shape in shapes) group.Children.Add(shape.Geometry);

        return group;
    }

    private SKPath Joined(Func<AvaloniaShape, SKPath> part)
    {
        var path = new SKPath { FillType = evenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding };
        foreach (var shape in shapes) path.AddPath(part(shape));

        return path;
    }
}

/// <summary>An outline carried by a matrix — moved, turned or scaled as a whole — drawn as its own geometry under the matrix.</summary>
internal sealed class TransformedShape(AvaloniaShape shape, LayoutMatrix matrix) : AvaloniaShape
{
    private SKPath? _path;

    public override SKPath Path => _path ??= Carried(shape.Path);

    protected override SKPath MakeFilled() => ReferenceEquals(shape.Filled, shape.Path) ? Path : Carried(shape.Filled);

    protected override SKPath MakeStroked() => ReferenceEquals(shape.StrokedPath, shape.Path) ? Path : Carried(shape.StrokedPath);

    protected override Geometry MakeGeometry()
    {
        var carried = shape.Geometry.Clone();
        carried.Transform = carried.Transform is { Value: var inner } && !inner.IsIdentity
            ? new MatrixTransform(inner * matrix.ToAvalonia())
            : new MatrixTransform(matrix.ToAvalonia());

        return carried;
    }

    private SKPath Carried(SKPath path)
    {
        var carried = new SKPath(path);
        carried.Transform(matrix.ToSkia());

        return carried;
    }
}

/// <summary>
/// Two outlines made one by a boolean, worked out by Skia the first time anything asks — as WPF's combined geometry is — so a
/// combination laid and never asked about or seen costs nothing.
/// </summary>
internal sealed class CombinedShape(AvaloniaShape a, AvaloniaShape b, ShapeCombine combine) : AvaloniaShape
{
    private SKPath? _path;

    public override SKPath Path => _path ??= a.Filled.Op(b.Filled, combine switch
    {
        ShapeCombine.Intersect => SKPathOp.Intersect,
        ShapeCombine.Exclude => SKPathOp.Difference,
        ShapeCombine.Xor => SKPathOp.Xor,
        _ => SKPathOp.Union,
    }) ?? new SKPath();
}
