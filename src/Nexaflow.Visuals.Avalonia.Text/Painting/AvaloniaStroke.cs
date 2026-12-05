using Avalonia.Media;
using Avalonia.Media.Immutable;
using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A pen, built the first time it is painted — not when it is laid, since most of what is laid is never on screen — with its own ink
/// where it has one, and otherwise for the last ink it was handed, which is the theme's and hardly ever changes.
///
/// <para>
/// <strong>Ends as WPF draws them.</strong> WPF's pen caps its two ends and every dash each in a way of its own; Avalonia's caps
/// everything one way. A pen whose ends and dashes are capped alike is Avalonia's pen. A dashed pen with flat ends and square dashes
/// — WPF's own default — is Avalonia's pen too, flat everywhere, its dashes lengthened and its gaps shortened by its thickness and
/// started half a thickness early, which inks exactly what square dash caps ink. Anything else is outlined by Skia
/// (<see cref="StrokeOutline"/>) and filled.
/// </para>
/// </summary>
public sealed class AvaloniaStroke : LayoutStroke
{
    private readonly AvaloniaInk? _ink;
    private readonly double _thickness;
    private readonly double[]? _dashes;
    private readonly StrokeEnds _ends;
    private (IBrush Ink, IPen Pen)? _built;

    public AvaloniaStroke(AvaloniaInk? ink, double thickness, double[]? dashes, StrokeEnds? ends)
    {
        _ink = ink;
        _thickness = thickness;
        _dashes = dashes is { Length: > 0 } ? dashes : null;
        _ends = ends ?? Default;
        HasEnds = ends is not null;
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

    /// <summary>Whether Avalonia's pen draws it as WPF's would; where not, it is outlined (<see cref="Outlined"/>) and filled.</summary>
    public bool Penned => Cap is not null;

    /// <summary>The pen it strokes with where it is handed <paramref name="fallback"/> for an ink it has none of.</summary>
    public IPen PenFor(IBrush fallback)
    {
        var ink = _ink?.Brush ?? fallback;
        if (_built is { } built && ReferenceEquals(built.Ink, ink)) return built.Pen;

        var pen = Built(ink);
        _built = (ink, pen);
        return pen;
    }

    /// <summary>The outline it inks tracing <paramref name="path"/>, every end and dash capped as WPF caps it.</summary>
    public SKPath Outlined(SKPath path) => StrokeOutline.Of(path, _thickness, _dashes, _ends);

    /// <summary>
    /// The one cap Avalonia's pen draws everything with, and how its dashes are said for it — or null where no one cap draws it as
    /// WPF's pen would.
    /// </summary>
    private (PenLineCap Cap, double[]? Dashes, double Offset)? Cap
    {
        get
        {
            var (start, end, dash) = (_ends.StartCap, _ends.EndCap, _ends.DashCap);
            if (start != end || start == StrokeCap.Triangle) return null;

            if (_dashes is null) return (Avalonia(start), null, 0);
            if (dash == start) return (Avalonia(start), _dashes, _ends.DashOffset);
            if (start != StrokeCap.Flat || dash != StrokeCap.Square) return null;

            // Square dashes with flat ends: each dash a thickness longer, each gap a thickness shorter, begun half a thickness early.
            var squared = new double[_dashes.Length % 2 == 0 ? _dashes.Length : _dashes.Length * 2];
            for (var at = 0; at < squared.Length; at++)
                squared[at] = Math.Max(0, _dashes[at % _dashes.Length] + (at % 2 == 0 ? 1 : -1));

            return (PenLineCap.Flat, squared, _ends.DashOffset + 0.5);
        }
    }

    private IPen Built(IBrush ink)
    {
        var immutable = ink is IImmutableBrush held ? held : ink.ToImmutable();
        var (cap, dashes, offset) = Cap ?? (PenLineCap.Flat, _dashes, _ends.DashOffset);
        var join = _ends.Join switch
        {
            StrokeJoin.Round => PenLineJoin.Round,
            StrokeJoin.Bevel => PenLineJoin.Bevel,
            _ => PenLineJoin.Miter,
        };

        return new ImmutablePen(immutable, _thickness, dashes is null ? null : new ImmutableDashStyle(dashes, offset), cap, join, _ends.MiterLimit);
    }

    private static PenLineCap Avalonia(StrokeCap cap) => cap switch
    {
        StrokeCap.Round => PenLineCap.Round,
        StrokeCap.Square => PenLineCap.Square,
        _ => PenLineCap.Flat,
    };
}
