using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Drawing;

/// <summary>
/// One thing a page draws. A page's drawing is its content as objects rather than operators: what is drawn, with what, through
/// which clip and transparency, in painting order — worked out by the stage that reads a page's operations, and laid by the
/// builder. Every one is immutable and placed in page space — points, origin at the top left of the page as shown, y down.
/// </summary>
public abstract class PdfDrawn
{
    /// <summary>
    /// Where it can leave ink, in page space; <see cref="LayoutRect.Empty"/> when it leaves none, and
    /// <see cref="PdfGeometry.Everywhere"/> when it paints whatever its clip lets it (a shading painted with <c>sh</c>).
    /// </summary>
    public abstract LayoutRect Bounds { get; }
}

/// <summary>Why a group exists — what in the document made its children belong together.</summary>
public enum PdfDrawingRole
{
    /// <summary>The page's own content, or a pattern cell's, a mask's or a glyph procedure's.</summary>
    Root,

    /// <summary>Content drawn after a clip was set (<c>W</c>, <c>W*</c>, or text in a clipping mode).</summary>
    Clip,

    /// <summary>A form's content.</summary>
    Form,

    /// <summary>A transparency group: its children are composited together before its opacity and mask apply.</summary>
    Transparency,

    /// <summary>One drawable wrapped so a soft mask or blend mode from the graphics state applies to it.</summary>
    Effects,

    /// <summary>Content between <c>BMC</c>/<c>BDC</c> and <c>EMC</c>, kept with its tag.</summary>
    Marked,

    /// <summary>What a Type 3 font's glyph procedure draws.</summary>
    Glyph,

    /// <summary>An annotation's appearance.</summary>
    Appearance,
}

/// <summary>Content that shares a clip, a transparency treatment, or an origin in the document.</summary>
public sealed class PdfDrawing : PdfDrawn
{
    /// <summary>A group with nothing in it.</summary>
    public static PdfDrawing Nothing { get; } = new(PdfDrawingRole.Root, []);

    /// <param name="role">What made it a group.</param>
    /// <param name="children">What it draws, in painting order.</param>
    /// <param name="clip">The clip its children are drawn through, in page space; null for none.</param>
    /// <param name="clipEvenOdd">Whether <paramref name="clip"/> decides what is inside by the even-odd rule, rather than non-zero winding.</param>
    /// <param name="opacity">Applied to the composited children, 0..1.</param>
    /// <param name="mask">A soft mask over the composited children.</param>
    /// <param name="blend">How the composited children combine with what is beneath them.</param>
    /// <param name="isolated">Whether what its children blend with stops at the group, rather than reaching what is under it.</param>
    /// <param name="tag">The marked-content tag or the form's name, when the document gave one.</param>
    public PdfDrawing(PdfDrawingRole role, IReadOnlyList<PdfDrawn> children, PdfContour? clip = null, bool clipEvenOdd = false,
                      double opacity = 1, PdfMaskDrawn? mask = null, LayoutBlend blend = LayoutBlend.Normal, bool isolated = false,
                      string? tag = null)
    {
        Role = role;
        Children = children;
        Clip = clip;
        ClipEvenOdd = clipEvenOdd;
        Opacity = opacity;
        Mask = mask;
        Blend = blend;
        Isolated = isolated;
        Tag = tag;
        Bounds = Measure(children, clip);
    }

    public PdfDrawingRole Role { get; }

    public IReadOnlyList<PdfDrawn> Children { get; }

    public PdfContour? Clip { get; }

    public bool ClipEvenOdd { get; }

    public double Opacity { get; }

    public PdfMaskDrawn? Mask { get; }

    public LayoutBlend Blend { get; }

    public bool Isolated { get; }

    public string? Tag { get; }

    public override LayoutRect Bounds { get; }

    /// <summary>Whether the group changes how its children look, rather than only keeping them together.</summary>
    public bool Affects => Clip is not null || Opacity < 1 || Mask is not null || Blend != LayoutBlend.Normal || Isolated;

    /// <summary>The same group drawing <paramref name="children"/> instead.</summary>
    public PdfDrawing WithChildren(IReadOnlyList<PdfDrawn> children) => new(Role, children, Clip, ClipEvenOdd, Opacity, Mask, Blend, Isolated, Tag);

    private static LayoutRect Measure(IReadOnlyList<PdfDrawn> children, PdfContour? clip)
    {
        var ink = LayoutRect.Empty;
        foreach (var child in children) ink = LayoutRect.Union(ink, child.Bounds);

        return clip is null || ink.IsEmpty ? ink : LayoutRect.Intersect(ink, clip.Bounds(LayoutMatrix.Identity));
    }
}

/// <summary>A filled and/or stroked path.</summary>
public sealed class PdfDrawnPath : PdfDrawn
{
    /// <param name="contour">The outline, in the user space it was drawn in.</param>
    /// <param name="toPage">From that user space to page space.</param>
    /// <param name="evenOdd">Whether filling decides what is inside by the even-odd rule, rather than non-zero winding.</param>
    /// <param name="fill">What the inside is painted with; null when the path is only stroked.</param>
    /// <param name="stroke">What the outline is stroked with; null when the path is only filled.</param>
    /// <param name="style">How the stroke is shaped, in user space.</param>
    public PdfDrawnPath(PdfContour contour, LayoutMatrix toPage, bool evenOdd, PdfFill? fill, PdfFill? stroke, PdfStrokeStyle style)
    {
        Contour = contour;
        ToPage = toPage;
        EvenOdd = evenOdd;
        Fill = fill;
        Stroke = stroke;
        Style = style;
        Bounds = Measure(contour, toPage, stroke is null ? null : style.Width);
    }

    public PdfContour Contour { get; }

    public LayoutMatrix ToPage { get; }

    public bool EvenOdd { get; }

    public PdfFill? Fill { get; }

    public PdfFill? Stroke { get; }

    public PdfStrokeStyle Style { get; }

    public override LayoutRect Bounds { get; }

    private static LayoutRect Measure(PdfContour contour, LayoutMatrix toPage, double? strokeWidth)
    {
        var ink = contour.Bounds(toPage);
        if (ink.IsEmpty || strokeWidth is not { } width) return ink;

        // Half the stroke can fall outside the outline, scaled the way the page scales the user space; a zero-width stroke is
        // still a hairline a device pixel wide.
        var reach = Math.Max(width * PdfGeometry.LargestScale(toPage), 1) / 2;

        return LayoutRect.Inflate(ink, reach, reach);
    }
}

/// <summary>One glyph as a page sets it.</summary>
/// <param name="Outline">The glyph's outline in glyph space (one em to the unit), or null when it is drawn otherwise — a Type 3
/// glyph's procedure — or leaves no ink, such as a space.</param>
/// <param name="ToPage">From glyph space to page space.</param>
/// <param name="Text">What the glyph says, as Unicode; empty when the document gives no mapping.</param>
/// <param name="Advance">How far the glyph moves the pen along the line, in glyph space (ems).</param>
/// <param name="Box">The glyph's advance box in page space — where a reader's selection of it lies.</param>
/// <param name="Written">The string that showed the glyph, or null where it is no part of the page's own reading (a form the pages share).</param>
/// <param name="Spelled">Which of <paramref name="Written"/>'s characters spell the glyph's code: where they start among them, and how many.</param>
public readonly record struct PdfDrawnGlyph(PdfContour? Outline, LayoutMatrix ToPage, string Text, double Advance, LayoutRect Box,
                                            ContentNode? Written, (int Start, int Length) Spelled);

/// <summary>A run of glyphs set one after another in one font and one paint — what one text-showing operator draws.</summary>
public sealed class PdfDrawnText : PdfDrawn
{
    /// <param name="glyphs">The glyphs, in the order they were set.</param>
    /// <param name="fill">What the glyphs are filled with; null when the rendering mode does not fill.</param>
    /// <param name="stroke">What the glyphs are outlined with; null when the rendering mode does not stroke.</param>
    /// <param name="style">How the outline is shaped, its width in page space.</param>
    /// <param name="fontName">The font's name as the document gave it, without a subset prefix.</param>
    /// <param name="vertical">Whether the font writes top to bottom.</param>
    /// <param name="ascent">How far above the baseline the font's letters reach, in ems.</param>
    /// <param name="descent">How far below it, in ems: less than nothing.</param>
    public PdfDrawnText(IReadOnlyList<PdfDrawnGlyph> glyphs, PdfFill? fill, PdfFill? stroke, PdfStrokeStyle style, string fontName, bool vertical,
                        double ascent, double descent)
    {
        Glyphs = glyphs;
        Fill = fill;
        Stroke = stroke;
        Style = style;
        FontName = fontName;
        Vertical = vertical;
        Ascent = ascent;
        Descent = descent;
        Text = string.Concat(glyphs.Select(static g => g.Text));
        Bounds = Measure(glyphs);
    }

    public IReadOnlyList<PdfDrawnGlyph> Glyphs { get; }

    public PdfFill? Fill { get; }

    public PdfFill? Stroke { get; }

    public PdfStrokeStyle Style { get; }

    public string FontName { get; }

    public bool Vertical { get; }

    /// <summary>How far above the baseline the font's letters reach, in ems.</summary>
    public double Ascent { get; }

    /// <summary>How far below the baseline the font's letters reach, in ems: less than nothing.</summary>
    public double Descent { get; }

    /// <summary>The run's text: every glyph's, in order.</summary>
    public string Text { get; }

    public override LayoutRect Bounds { get; }

    private static LayoutRect Measure(IReadOnlyList<PdfDrawnGlyph> glyphs)
    {
        var ink = LayoutRect.Empty;
        foreach (var glyph in glyphs)
        {
            ink = LayoutRect.Union(ink, glyph.Box);
            if (glyph.Outline is { IsEmpty: false } outline) ink = LayoutRect.Union(ink, outline.Bounds(glyph.ToPage));
        }

        return ink;
    }
}

/// <summary>A picture drawn into the unit square of the space it was placed in.</summary>
public sealed class PdfDrawnPicture : PdfDrawn
{
    /// <param name="picture">The picture, as the document's reader decoded it.</param>
    /// <param name="toPage">From the unit square (0,0 bottom left, 1,1 top right, as PDF places pictures) to page space.</param>
    /// <param name="opacity">The graphics state's fill alpha.</param>
    /// <param name="stencil">For a picture that is a mask, the paint that shows through its set samples; null for an ordinary picture.</param>
    /// <param name="named">The picture's object number where it is an object the page names; null for one written into the content.</param>
    public PdfDrawnPicture(PdfRaster picture, LayoutMatrix toPage, double opacity, PdfFill? stencil, long? named)
    {
        Picture = picture;
        ToPage = toPage;
        Opacity = opacity;
        Stencil = stencil;
        Named = named;
        Bounds = PdfGeometry.UnitSquare.Bounds(toPage);
    }

    public PdfRaster Picture { get; }

    public LayoutMatrix ToPage { get; }

    public double Opacity { get; }

    public PdfFill? Stencil { get; }

    public long? Named { get; }

    public override LayoutRect Bounds { get; }
}

/// <summary>A shading painted over everything its clip allows (<c>sh</c>).</summary>
public sealed class PdfDrawnShading : PdfDrawn
{
    /// <param name="shading">The shading, in its own space.</param>
    /// <param name="toPage">From the shading's space to page space.</param>
    /// <param name="opacity">The graphics state's fill alpha.</param>
    public PdfDrawnShading(PdfSmooth shading, LayoutMatrix toPage, double opacity)
    {
        Shading = shading;
        ToPage = toPage;
        Opacity = opacity;
        Bounds = shading.Bounds is { } box ? PdfGeometry.Transform(box, toPage)
               : shading.Mesh is { } mesh ? PdfGeometry.Transform(mesh.Bounds, toPage)
               : PdfGeometry.Everywhere;
    }

    public PdfSmooth Shading { get; }

    public LayoutMatrix ToPage { get; }

    public double Opacity { get; }

    public override LayoutRect Bounds { get; }
}
