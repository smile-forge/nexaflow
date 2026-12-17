namespace Nexaflow.Fonts;

/// <summary>A point of a glyph's outline, in ems with y up from the baseline.</summary>
public readonly record struct OutlinePoint(double X, double Y);

/// <summary>What a stretch of a glyph's outline is: a straight line, or a quadratic or cubic Bézier curve.</summary>
public enum GlyphSegmentKind
{
    Line,
    Quadratic,
    Cubic,
}

/// <summary>
/// One stretch of a glyph's outline from where the last one ended: to <see cref="First"/> for a line; through the control point
/// <see cref="First"/> to <see cref="Second"/> for a quadratic curve; through the controls <see cref="First"/> and <see cref="Second"/> to
/// <see cref="Third"/> for a cubic one.
/// </summary>
public readonly record struct GlyphSegment(GlyphSegmentKind Kind, OutlinePoint First, OutlinePoint Second, OutlinePoint Third)
{
    public static GlyphSegment Line(OutlinePoint end) => new(GlyphSegmentKind.Line, end, default, default);

    public static GlyphSegment Quadratic(OutlinePoint control, OutlinePoint end) => new(GlyphSegmentKind.Quadratic, control, end, default);

    public static GlyphSegment Cubic(OutlinePoint first, OutlinePoint second, OutlinePoint end) => new(GlyphSegmentKind.Cubic, first, second, end);

    /// <summary>Where the stretch ends.</summary>
    public OutlinePoint End => Kind switch
    {
        GlyphSegmentKind.Line => First,
        GlyphSegmentKind.Quadratic => Second,
        _ => Third,
    };
}

/// <summary>One closed figure of a glyph's outline: where it starts, and each stretch from there; it closes back to its start.</summary>
public sealed record GlyphContour(OutlinePoint Start, IReadOnlyList<GlyphSegment> Segments);
