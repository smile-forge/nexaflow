using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A pen: its own ink where it has one, and otherwise whatever ink it is handed when it is painted, which is the theme's.
///
/// <para>
/// <strong>Ends as WPF draws them.</strong> WPF's pen caps its two ends and every dash each in a way of its own; Skia's caps everything one
/// way. A pen whose ends and dashes are capped alike is Skia's pen. A dashed pen with flat ends and square dashes — WPF's own default — is
/// Skia's pen too, flat everywhere, its dashes lengthened and its gaps shortened by its thickness and started half a thickness early, which
/// inks exactly what square dash caps ink. Anything else is outlined (<see cref="StrokeOutline"/>) and filled.
/// </para>
/// </summary>
public sealed class AvaloniaStroke : LayoutStroke
{
    private readonly AvaloniaInk? _ink;
    private readonly double _thickness;
    private readonly double[]? _dashes;
    private readonly StrokeEnds _ends;
    private readonly Lazy<SKPathEffect?> _dashing;

    public AvaloniaStroke(AvaloniaInk? ink, double thickness, double[]? dashes, StrokeEnds? ends)
    {
        _ink = ink;
        _thickness = thickness;
        _dashes = dashes is { Length: > 0 } ? dashes : null;
        _ends = ends ?? Default;
        HasEnds = ends is not null;
        _dashing = new Lazy<SKPathEffect?>(Dashing, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>A pen's own ends: flat at either end, square at every dash, mitred corners.</summary>
    private static readonly StrokeEnds Default = new();

    public override LayoutInk? Ink => _ink;

    public override double Thickness => _thickness;

    /// <summary>The dashes it is broken into, in thicknesses, or null for a solid line.</summary>
    public double[]? Dashes => _dashes;

    /// <summary>How its ends, corners and dashes are drawn — a pen's own defaults where it was given none.</summary>
    public StrokeEnds Ends => _ends;

    /// <summary>Whether it was given ends of its own.</summary>
    public bool HasEnds { get; }

    /// <summary>Whether Skia's pen draws it as WPF's would; where not, it is outlined (<see cref="Outlined"/>) and filled.</summary>
    public bool Penned => Cap is not null;

    /// <summary>
    /// Sets <paramref name="paint"/> to stroke as this pen does, as Avalonia's Skia drawing sets a pen: its thickness, its one cap, its
    /// corners and their mitre limit, and its dashes in thicknesses — false where it draws nothing, being no thickness at all.
    /// </summary>
    internal bool Stroking(SKPaint paint)
    {
        if (_thickness <= 0) return false;

        var (cap, _, _) = Cap ?? (StrokeCap.Flat, _dashes, _ends.DashOffset);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = (float)_thickness;
        paint.StrokeCap = cap switch
        {
            StrokeCap.Round => SKStrokeCap.Round,
            StrokeCap.Square => SKStrokeCap.Square,
            _ => SKStrokeCap.Butt,
        };
        paint.StrokeJoin = _ends.Join switch
        {
            StrokeJoin.Round => SKStrokeJoin.Round,
            StrokeJoin.Bevel => SKStrokeJoin.Bevel,
            _ => SKStrokeJoin.Miter,
        };
        paint.StrokeMiter = (float)_ends.MiterLimit;
        paint.PathEffect = _dashing.Value;
        return true;
    }

    /// <summary>The outline it inks tracing <paramref name="path"/>, every end and dash capped as WPF caps it.</summary>
    public SKPath Outlined(SKPath path) => StrokeOutline.Of(path, _thickness, _dashes, _ends);

    /// <summary>Its dashes as Skia breaks a line, or null for a solid line (<see cref="Dashed"/>).</summary>
    private SKPathEffect? Dashing() => Dashed is { } dashed ? SKPathEffect.CreateDash(dashed.Intervals, dashed.Phase) : null;

    /// <summary>
    /// Its dashes as Skia breaks a line: each a number of thicknesses long, an odd count said twice over, begun as far along as its offset in
    /// thicknesses — null for a solid line.
    /// </summary>
    internal (float[] Intervals, float Phase)? Dashed
    {
        get
        {
            var (_, dashes, offset) = Cap ?? (StrokeCap.Flat, _dashes, _ends.DashOffset);
            if (dashes is null) return null;

            var intervals = new float[dashes.Length % 2 == 0 ? dashes.Length : dashes.Length * 2];
            for (var at = 0; at < intervals.Length; at++) intervals[at] = (float)dashes[at % dashes.Length] * (float)_thickness;

            return (intervals, (float)(offset * _thickness));
        }
    }

    /// <summary>
    /// The one cap Skia's pen draws everything with, and how its dashes are said for it — or null where no one cap draws it as WPF's pen would.
    /// </summary>
    private (StrokeCap Cap, double[]? Dashes, double Offset)? Cap
    {
        get
        {
            var (start, end, dash) = (_ends.StartCap, _ends.EndCap, _ends.DashCap);
            if (start != end || start == StrokeCap.Triangle) return null;

            if (_dashes is null) return (start, null, 0);
            if (dash == start) return (start, _dashes, _ends.DashOffset);
            if (start != StrokeCap.Flat || dash != StrokeCap.Square) return null;

            // Square dashes with flat ends: each dash a thickness longer, each gap a thickness shorter, begun half a thickness early.
            var squared = new double[_dashes.Length % 2 == 0 ? _dashes.Length : _dashes.Length * 2];
            for (var at = 0; at < squared.Length; at++)
                squared[at] = Math.Max(0, _dashes[at % _dashes.Length] + (at % 2 == 0 ? 1 : -1));

            return (StrokeCap.Flat, squared, _ends.DashOffset + 0.5);
        }
    }
}
