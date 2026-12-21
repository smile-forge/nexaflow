using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// What an ink paints with in Skia: a colour, a gradient, or a shader made of a picture — and how much of it shows, a fraction the paint's
/// alpha is multiplied by, as Avalonia's Skia drawing multiplies a brush's opacity. Immutable once made, so any thread may lay with it and
/// any draw with it; a shader is made the first time it is painted and kept.
/// </summary>
internal abstract class InkPaint(double opacity)
{
    /// <summary>How much of it shows, nought to one.</summary>
    public double Opacity { get; } = opacity;

    /// <summary>It at <paramref name="by"/> of the opacity it has.</summary>
    public abstract InkPaint Faded(double by);

    /// <summary>
    /// Sets <paramref name="paint"/>'s colour and shader to fill <paramref name="target"/> — the box of what is filled, which an ink measured
    /// in that box reads — leaving the rest of it as it is; false where it paints nothing there.
    /// </summary>
    public abstract bool Into(SKPaint paint, SKRect target);

    /// <summary>The brush Avalonia would paint it with, for what is drawn by Avalonia rather than by the painter; null where it has none.</summary>
    public virtual IBrush? Brush() => null;

    /// <summary>Its colour, where it is one colour.</summary>
    public virtual LayoutColor Color => default;

    /// <summary>Whether it is one colour.</summary>
    public virtual bool Solid => false;

    /// <summary>
    /// <paramref name="brush"/> as the painter paints it: a colour, or a gradient as Avalonia's Skia drawing draws it — every brush a theme
    /// hands the painter for words with no ink of their own.
    /// </summary>
    /// <exception cref="NotSupportedException">A brush of any other kind, which nothing hands the painter.</exception>
    public static InkPaint Of(IBrush brush) => brush switch
    {
        ISolidColorBrush solid => new SolidPaint(solid.Color, solid.Opacity),
        ILinearGradientBrush linear => new GradientPaint(linear.GradientStops, linear.Opacity, linear.SpreadMethod, linear.Transform?.Value, linear.TransformOrigin,
                                                         linear.StartPoint, linear.EndPoint),
        IRadialGradientBrush radial => new GradientPaint(radial.GradientStops, radial.Opacity, radial.SpreadMethod, radial.Transform?.Value, radial.TransformOrigin,
                                                         radial.Center, radial.GradientOrigin, radial.RadiusX, radial.RadiusY),
        _ => throw new NotSupportedException($"a {brush.GetType().Name} is no brush the painter paints with"),
    };

    /// <summary>The paint's colour for a shader, at this opacity: white, as much of it showing as the ink does.</summary>
    protected bool Shaded(SKPaint paint, SKShader? shader)
    {
        var alpha = (byte)(255 * Opacity);
        if (shader is null || alpha == 0) return false;

        paint.Color = new SKColor(255, 255, 255, alpha);
        paint.Shader = shader;
        return true;
    }
}

/// <summary>One colour.</summary>
internal sealed class SolidPaint(Color color, double opacity) : InkPaint(opacity)
{
    public Color Colour { get; } = color;

    public override InkPaint Faded(double by) => new SolidPaint(Colour, Opacity * by);

    public override bool Into(SKPaint paint, SKRect target)
    {
        var alpha = (byte)(Colour.A * Opacity);
        if (alpha == 0) return false;

        paint.Color = new SKColor(Colour.R, Colour.G, Colour.B, alpha);
        paint.Shader = null;
        return true;
    }

    public override IBrush Brush() => new ImmutableSolidColorBrush(Colour, Opacity);

    public override LayoutColor Color => new(Colour.A, Colour.R, Colour.G, Colour.B);

    public override bool Solid => true;
}

/// <summary>
/// A gradient, linear or radial, said as Avalonia's brushes say one — its points in the box of what it fills or where that is drawn, and its
/// transform about an origin — and drawn as Avalonia's Skia drawing draws it: a radial one out from its focus to the ellipse round its centre.
/// One said entirely where things are drawn is made into a shader once; one said in a box, each time it fills one.
/// </summary>
internal sealed class GradientPaint : InkPaint
{
    private readonly ImmutableGradientStop[] _stops;
    private readonly SKColor[] _colours;
    private readonly float[] _at;
    private readonly GradientSpreadMethod _spread;
    private readonly Matrix? _transform;
    private readonly RelativePoint _origin;
    private readonly RelativePoint _from;
    private readonly RelativePoint _to;
    private readonly RelativeScalar? _radiusX;
    private readonly RelativeScalar? _radiusY;
    private readonly bool _boxed;
    private SKShader? _shader;
    private bool _made;

    /// <summary>A linear gradient from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public GradientPaint(IReadOnlyList<IGradientStop> stops, double opacity, GradientSpreadMethod spread, Matrix? transform, RelativePoint origin,
                         RelativePoint from, RelativePoint to)
        : this(stops, opacity, spread, transform, origin, from, to, null, null)
    {
    }

    /// <summary>
    /// A radial gradient out from <paramref name="focus"/> to the ellipse of <paramref name="radiusX"/> by <paramref name="radiusY"/> round
    /// <paramref name="centre"/>.
    /// </summary>
    public GradientPaint(IReadOnlyList<IGradientStop> stops, double opacity, GradientSpreadMethod spread, Matrix? transform, RelativePoint origin,
                         RelativePoint centre, RelativePoint focus, RelativeScalar? radiusX, RelativeScalar? radiusY)
        : base(opacity)
    {
        _stops = [.. stops.Select(static stop => new ImmutableGradientStop(stop.Offset, stop.Color))];
        _colours = [.. _stops.Select(static stop => new SKColor(stop.Color.R, stop.Color.G, stop.Color.B, stop.Color.A))];
        _at = [.. _stops.Select(static stop => (float)stop.Offset)];
        _spread = spread;
        _transform = transform is { IsIdentity: false } carried ? carried : null;
        _origin = origin;
        _from = centre;
        _to = focus;
        _radiusX = radiusX;
        _radiusY = radiusY;
        _boxed = centre.Unit == RelativeUnit.Relative || focus.Unit == RelativeUnit.Relative
                 || radiusX is { Unit: RelativeUnit.Relative } || radiusY is { Unit: RelativeUnit.Relative }
                 || (_transform is not null && origin.Unit == RelativeUnit.Relative);
    }

    private GradientPaint(GradientPaint gradient, double opacity) : base(opacity)
    {
        (_stops, _colours, _at, _spread, _transform, _origin) = (gradient._stops, gradient._colours, gradient._at, gradient._spread, gradient._transform, gradient._origin);
        (_from, _to, _radiusX, _radiusY, _boxed) = (gradient._from, gradient._to, gradient._radiusX, gradient._radiusY, gradient._boxed);
    }

    private bool Radial => _radiusX is not null;

    public override InkPaint Faded(double by) => new GradientPaint(this, Opacity * by);

    public override bool Into(SKPaint paint, SKRect target)
    {
        if (_colours.Length == 0) return false;

        if (_boxed)
        {
            var shader = Made(new Rect(target.Left, target.Top, target.Width, target.Height));
            var painted = Shaded(paint, shader);
            shader?.Dispose();
            return painted;
        }

        if (!Volatile.Read(ref _made))
        {
            var made = Made(default);
            if (Interlocked.CompareExchange(ref _shader, made, null) is not null) made?.Dispose();
            Volatile.Write(ref _made, true);
        }

        return Shaded(paint, _shader);
    }

    /// <summary>The shader for a fill of <paramref name="box"/>, or null where the gradient paints nothing.</summary>
    private SKShader? Made(Rect box)
    {
        var carried = Matrix.Identity;
        if (_transform is { } transform)
        {
            var origin = _origin.ToPixels(box);
            carried = Matrix.CreateTranslation(-origin.X, -origin.Y) * transform * Matrix.CreateTranslation(origin.X, origin.Y);
        }

        var mode = _spread switch
        {
            GradientSpreadMethod.Reflect => SKShaderTileMode.Mirror,
            GradientSpreadMethod.Repeat => SKShaderTileMode.Repeat,
            _ => SKShaderTileMode.Clamp,
        };

        if (!Radial)
        {
            var (start, end) = (_from.ToPixels(box), _to.ToPixels(box));
            return SKShader.CreateLinearGradient(new SKPoint((float)start.X, (float)start.Y), new SKPoint((float)end.X, (float)end.Y), _colours, _at, mode,
                                                 carried.ToSkia());
        }

        var centre = _from.ToPixels(box);
        var focus = _to.ToPixels(box);
        var radiusX = _radiusX!.Value.ToValue(box.Width);
        var radiusY = _radiusY!.Value.ToValue(box.Height);
        if (radiusX <= 0 || radiusY <= 0) return null;

        // Drawn round a circle of the ellipse's width, squeezed into the ellipse about its centre, and then carried as the gradient is.
        var squeezed = Matrix.CreateTranslation(-centre.X, -centre.Y) * Matrix.CreateScale(1, radiusY / radiusX) * Matrix.CreateTranslation(centre.X, centre.Y);
        var local = (squeezed * carried).ToSkia();
        var circleFocus = new SKPoint((float)focus.X, (float)(centre.Y + ((focus.Y - centre.Y) * radiusX / radiusY)));
        var circleCentre = new SKPoint((float)centre.X, (float)centre.Y);

        return circleFocus == circleCentre
            ? SKShader.CreateRadialGradient(circleCentre, (float)radiusX, _colours, _at, mode, local)
            : SKShader.CreateTwoPointConicalGradient(circleFocus, 0, circleCentre, (float)radiusX, _colours, _at, mode, local);
    }

    public override IBrush Brush()
    {
        var transform = _transform is { } carried ? new ImmutableTransform(carried) : null;
        var spread = _spread;

        return Radial
            ? new ImmutableRadialGradientBrush(_stops, Opacity, transform, _origin, spread, _from, _to, _radiusX!.Value, _radiusY!.Value)
            : new ImmutableLinearGradientBrush(_stops, Opacity, transform, _origin, spread, _from, _to);
    }
}

/// <summary>A shader made of a picture — a picture stretched over a box, a cell repeated, a mask's levels — made the first time it is painted.</summary>
internal sealed class ShaderPaint(Lazy<SKShader?> shader, double opacity) : InkPaint(opacity)
{
    public ShaderPaint(Func<SKShader?> make) : this(new Lazy<SKShader?>(make, LazyThreadSafetyMode.ExecutionAndPublication), 1)
    {
    }

    public override InkPaint Faded(double by) => new ShaderPaint(shader, Opacity * by);

    public override bool Into(SKPaint paint, SKRect target) => Shaded(paint, shader.Value);
}
