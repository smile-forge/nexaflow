using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Drawing;

/// <summary>
/// What an area is painted with: one colour, a shading, or a tile repeated across it. The alpha a graphics state carries
/// (<c>ca</c> / <c>CA</c>) is folded in here, so a drawable needs no separate opacity.
/// </summary>
public abstract record PdfFill
{
    /// <summary>How opaque the paint is, 0..1, from the graphics state's constant alpha.</summary>
    public abstract double Alpha { get; }
}

/// <summary>One colour, already converted out of whatever colour space the document named it in.</summary>
public sealed record PdfFillColour(LayoutColor Colour) : PdfFill
{
    public override double Alpha => Colour.A / 255.0;

    /// <summary>Opaque black, the colour every graphics state starts with.</summary>
    public static PdfFillColour Black { get; } = new(LayoutColor.Of(0, 0, 0));
}

/// <summary>A smooth shading used as a paint (a shading pattern).</summary>
/// <param name="Shading">The shading itself, in its own space.</param>
/// <param name="ToPage">From the shading's space to page space.</param>
/// <param name="Alpha">The graphics state's constant alpha when the paint was set.</param>
public sealed record PdfFillShading(PdfSmooth Shading, LayoutMatrix ToPage, double Alpha) : PdfFill
{
    public override double Alpha { get; } = Alpha;
}

/// <summary>A tiling pattern: one cell's drawing repeated on a lattice.</summary>
/// <param name="Cell">What one cell draws, in pattern space.</param>
/// <param name="Bounds">The cell's bounding box in pattern space — what is kept of each repetition.</param>
/// <param name="Step">How far apart repetitions are, in pattern space.</param>
/// <param name="ToPage">From pattern space to page space.</param>
/// <param name="Alpha">The graphics state's constant alpha when the paint was set.</param>
/// <param name="Tint">
/// For an uncoloured pattern (<c>/PaintType 2</c>), the colour its cell is painted in, chosen by the operands beside the pattern's
/// name (8.7.3.3): the cell gives only shapes. Null for a coloured pattern, whose cell carries its own colours.
/// </param>
public sealed record PdfFillTiles(PdfDrawing Cell, LayoutRect Bounds, LayoutVector Step, LayoutMatrix ToPage, double Alpha, LayoutColor? Tint = null) : PdfFill
{
    public override double Alpha { get; } = Alpha;
}

/// <summary>How a line is stroked: the parts of a graphics state that shape the stroke.</summary>
/// <param name="Width">Line width in the space the path is drawn in. Zero means the thinnest line the device can draw.</param>
/// <param name="Cap">How open ends and dashes finish.</param>
/// <param name="Join">How corners meet.</param>
/// <param name="MiterLimit">The ratio past which a mitered corner is bevelled instead.</param>
/// <param name="Dashes">Dash and gap lengths, in the same space as <paramref name="Width"/>; empty for a solid line.</param>
/// <param name="DashPhase">How far into the dash pattern the line starts.</param>
public sealed record PdfStrokeStyle(double Width, StrokeCap Cap, StrokeJoin Join, double MiterLimit, IReadOnlyList<double> Dashes, double DashPhase)
{
    /// <summary>A solid line one unit wide, mitered — every graphics state's starting pen.</summary>
    public static PdfStrokeStyle Default { get; } = new(1, StrokeCap.Flat, StrokeJoin.Miter, 10, [], 0);
}

/// <summary>Which of a smooth shading's kinds this is, by the <c>ShadingType</c> it was read from.</summary>
public enum PdfSmoothKind
{
    /// <summary>Type 2: colour varies along a line between two points.</summary>
    Axial,

    /// <summary>Type 3: colour varies between two circles.</summary>
    Radial,

    /// <summary>Types 4 to 7: triangles, given or made from patches, their colour varying across each (<see cref="PdfTriangles"/>).</summary>
    Mesh,
}

/// <summary>A smooth shading, sampled into colour stops — or, a mesh, into triangles — so it no longer needs the document to be drawn.</summary>
/// <param name="Kind">Axial, radial or a mesh.</param>
/// <param name="Coordinates">Axial: <c>x0 y0 x1 y1</c>. Radial: <c>x0 y0 r0 x1 y1 r1</c>. In the shading's own space. A mesh: none.</param>
/// <param name="Stops">Colours along the shading, at offsets 0..1 across its domain; none for a mesh.</param>
/// <param name="ExtendStart">Whether the first colour carries on before the start.</param>
/// <param name="ExtendEnd">Whether the last colour carries on past the end.</param>
/// <param name="Background">What fills outside the shading's extent, when the shading names one.</param>
/// <param name="Bounds">The shading's own bounding box, when it names one, in its own space.</param>
/// <param name="Mesh">A mesh shading's triangles; null for an axial or radial shading.</param>
public sealed record PdfSmooth(PdfSmoothKind Kind, IReadOnlyList<double> Coordinates, IReadOnlyList<PdfColourAt> Stops, bool ExtendStart, bool ExtendEnd,
                               LayoutColor? Background, LayoutRect? Bounds, PdfTriangles? Mesh = null);

/// <summary>One colour along a shading.</summary>
/// <param name="Offset">Where, 0 at the shading's start and 1 at its end.</param>
/// <param name="Colour">The colour there.</param>
public readonly record struct PdfColourAt(double Offset, LayoutColor Colour);

/// <summary>
/// A mesh shading as triangles, each corner its own colour, the colour between them blended across the triangle — what every
/// mesh kind comes to, a patch cut into as many as it takes to follow its curves.
/// </summary>
/// <param name="Corners">Every corner: its place in the shading's space and its colour.</param>
/// <param name="Triangles">Three indices into <paramref name="Corners"/> a triangle.</param>
public sealed record PdfTriangles(IReadOnlyList<(LayoutPoint At, LayoutColor Colour)> Corners, IReadOnlyList<int> Triangles)
{
    /// <summary>Where the mesh reaches, in the shading's space.</summary>
    public LayoutRect Bounds { get; } = Corners.Aggregate(LayoutRect.Empty, static (box, corner) => LayoutRect.Union(box, corner.At));
}

/// <summary>A soft mask: a drawing whose alpha or brightness says how much of what it masks shows through.</summary>
/// <param name="Reads">Whether the mask is read from the drawing's alpha or its luminosity.</param>
/// <param name="Group">The mask's drawing, in page space.</param>
/// <param name="Backdrop">For a luminosity mask, what the drawing is painted over.</param>
/// <param name="Transfer">What each of the 256 levels the drawing gives becomes before it masks, or null where it masks as it is.</param>
public sealed record PdfMaskDrawn(LayoutMaskReads Reads, PdfDrawing Group, LayoutColor Backdrop, byte[]? Transfer = null);
