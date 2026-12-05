using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A brush made more see-through: a copy of it at a fraction of its opacity, of whichever kind it is — Avalonia's brushes cannot be
/// cloned, and an ink once made is shared, so its own opacity is never changed.
/// </summary>
internal static class BrushFading
{
    public static IBrush Of(IBrush brush, double opacity) => brush switch
    {
        ISolidColorBrush solid => new ImmutableSolidColorBrush(solid.Color, solid.Opacity * opacity),

        ILinearGradientBrush linear => new ImmutableLinearGradientBrush(Stops(linear), linear.Opacity * opacity, Carried(linear.Transform),
                                                                         linear.TransformOrigin, linear.SpreadMethod, linear.StartPoint, linear.EndPoint),

        IRadialGradientBrush radial => new ImmutableRadialGradientBrush(Stops(radial), radial.Opacity * opacity, Carried(radial.Transform),
                                                                         radial.TransformOrigin, radial.SpreadMethod, radial.Center, radial.GradientOrigin,
                                                                         radial.RadiusX, radial.RadiusY),

        ImageBrush picture => Copied(new ImageBrush(picture.Source), picture, opacity),

        DrawingBrush { Drawing: { } drawn } drawing => Copied(new DrawingBrush(drawn), drawing, opacity),

        _ => throw new NotSupportedException($"a {brush.GetType().Name} is no ink the medium made"),
    };

    private static ImmutableGradientStop[] Stops(IGradientBrush brush) =>
        [.. brush.GradientStops.Select(stop => new ImmutableGradientStop(stop.Offset, stop.Color))];

    private static ImmutableTransform? Carried(ITransform? transform) => transform is null ? null : new ImmutableTransform(transform.Value);

    private static TileBrush Copied(TileBrush copy, TileBrush from, double opacity)
    {
        copy.Opacity = from.Opacity * opacity;
        copy.Stretch = from.Stretch;
        copy.TileMode = from.TileMode;
        copy.AlignmentX = from.AlignmentX;
        copy.AlignmentY = from.AlignmentY;
        copy.SourceRect = from.SourceRect;
        copy.DestinationRect = from.DestinationRect;
        copy.Transform = from.Transform;
        copy.TransformOrigin = from.TransformOrigin;

        return copy;
    }
}
