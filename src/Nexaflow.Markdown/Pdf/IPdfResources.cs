using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// What a PDF's pages are drawn with that its text does not say: the programs its fonts are drawn from, its pictures' data, the
/// profiles its colours are measured by, the functions its shadings and masks are worked through. Served by whoever read the
/// document (Nexaflow.IO.Documents), so the engine reads PDF's syntax and draws its pages without knowing how a font program or a
/// JPEG is read.
///
/// <para>
/// <strong>A value is asked for as written.</strong> Each question names what it asks about as the document's text spells it —
/// <c>6 0 R</c> for an object, <c>/DeviceRGB</c>, <c>[/ICCBased 7 0 R]</c>, <c>&lt;&lt; /ShadingType 2 … &gt;&gt;</c> — with every name
/// a page's resources give already put in its place. An object is answered from the document it was read from.
/// </para>
/// <para>
/// <strong>Pictures never keep a page waiting.</strong> A picture not yet decoded is answered null, decoded in the background, and
/// <see cref="Arrived"/> raised when it is ready, so the page is laid again with it; what must show a page whole — a picture of it, a
/// page printed — waits for <see cref="SettledAsync"/> and draws it again. Everything else is small, read once and kept, and answered
/// at once.
/// </para>
/// </summary>
public interface IPdfResources
{
    /// <summary>
    /// Reads the document as <paramref name="objects"/> — its text as it now stands — from now on: an object a question names is the
    /// one written there. Said by whatever draws the text, before it asks anything of it.
    /// </summary>
    void Reading(PdfObjects objects);

    /// <summary>Raised when a picture asked for and answered null is ready: whatever was laid without it is to be laid again.</summary>
    event EventHandler? Arrived;

    /// <summary>
    /// How many pictures have arrived since these resources were made, moved on each time <see cref="Arrived"/> is raised: a page drawn
    /// while a picture it draws was on its way is drawn again once this has moved on.
    /// </summary>
    long PicturesArrived { get; }

    /// <summary>Completes once no picture asked for is on its way: each arrived, or found unreadable.</summary>
    Task SettledAsync(CancellationToken ct);

    /// <summary>The font <paramref name="font"/> is, or null where it cannot be read.</summary>
    IPdfFont? Font(string font);

    /// <summary>The picture <paramref name="picture"/> — an image the page names — or null while it is decoded, or where it cannot be.</summary>
    /// <param name="begun">
    /// How many pictures had arrived (<see cref="PicturesArrived"/>) when the drawing asking began. A picture that arrives after that is
    /// kept for that drawing, however many bytes the pictures come to, until a drawing begun after it arrived asks for it — so a drawing
    /// that asks for a picture twice, and has it arrive between the two, still finds it when it is drawn again.
    /// </param>
    PdfRaster? Picture(string picture, long begun);

    /// <summary>
    /// A picture written into a page's content: its dictionary and its data as written, and the colour space its <c>/CS</c> names
    /// where that is one of the page's resources rather than a space of its own — kept for the drawing asking as
    /// <see cref="Picture"/> says of <paramref name="begun"/>.
    /// </summary>
    PdfRaster? Inline(string dictionary, string data, string? colourSpace, long begun);

    /// <summary>The colour <paramref name="components"/> are in the colour space <paramref name="space"/>.</summary>
    LayoutColor Colour(string space, ReadOnlySpan<double> components);

    /// <summary>The shading <paramref name="shading"/>, sampled — or null where it cannot be read.</summary>
    PdfSmooth? Shading(string shading);

    /// <summary>
    /// What the soft mask <paramref name="mask"/> — its dictionary as the document's text writes it — makes of each of 256 levels through
    /// its transfer function, or null where it cannot be read.
    /// </summary>
    byte[]? Transfer(string mask);
}

/// <summary>A font as a page sets it: the codes its strings are read as, and the glyph each code draws.</summary>
public interface IPdfFont
{
    /// <summary>The font's name as the document gives it, without a subset prefix.</summary>
    string Name { get; }

    /// <summary>Whether it writes top to bottom.</summary>
    bool Vertical { get; }

    /// <summary>From glyph space to text space — what a Type 3 glyph's procedure is drawn through.</summary>
    LayoutMatrix FontMatrix { get; }

    /// <summary>How far its glyphs reach above the baseline, in ems.</summary>
    double Ascent { get; }

    /// <summary>How far its glyphs reach below the baseline, in ems: below zero.</summary>
    double Descent { get; }

    /// <summary>Reads one code from the start of <paramref name="bytes"/>: how many bytes it took, at least one.</summary>
    int Code(ReadOnlySpan<byte> bytes, out int code);

    /// <summary>What <paramref name="code"/> draws.</summary>
    PdfGlyphShape Glyph(int code);

    /// <summary>For a Type 3 font, the name of the procedure <paramref name="code"/> is drawn by; null for any other font.</summary>
    string? Procedure(int code);
}

/// <summary>What one code of a font draws, in text space — an em to the unit.</summary>
/// <param name="Outline">The glyph's outline, or null where it leaves no ink or is drawn by a procedure.</param>
/// <param name="Text">What it says, as Unicode; empty where the document gives no way to tell.</param>
/// <param name="Advance">How far it moves the pen across.</param>
/// <param name="VerticalAdvance">How far it moves the pen down, for a font that writes top to bottom.</param>
/// <param name="VerticalOrigin">Where, from the pen, a glyph set top to bottom stands.</param>
public sealed record PdfGlyphShape(PdfContour? Outline, string Text, double Advance, double VerticalAdvance = 0, LayoutVector VerticalOrigin = default)
{
    /// <summary>A code the font draws nothing for and says nothing of.</summary>
    public static PdfGlyphShape Missing { get; } = new(null, string.Empty, 0);
}

/// <summary>A picture as the document's reader decoded it: its pixels, and whether they are a stencil that only says where to paint.</summary>
/// <param name="pixels">The pixels; for a stencil, their alpha says where it paints — opaque where the paint shows, clear where it does not — and their colour says nothing.</param>
/// <param name="stencil">Whether the picture is a mask the colour being filled with shows through, rather than a picture of its own.</param>
/// <param name="smooth">Whether it asks to be smoothed when drawn larger than its pixels.</param>
public sealed class PdfRaster(LayoutPixels pixels, bool stencil, bool smooth)
{
    private readonly ConditionalWeakTable<ILayoutMedium, LayoutPicture> _made = new();

    public LayoutPixels Pixels { get; } = pixels;

    public bool Stencil { get; } = stencil;

    public bool Smooth { get; } = smooth;

    /// <summary>The picture as <paramref name="medium"/> draws it, made once for each medium.</summary>
    public LayoutPicture For(ILayoutMedium medium) => _made.GetValue(medium, made => made.Picture(Pixels));

    private readonly ConditionalWeakTable<ILayoutMedium, ConcurrentDictionary<LayoutColor, LayoutPicture>> _tinted = new();

    /// <summary>
    /// A stencil as <paramref name="medium"/> draws it painted <paramref name="paint"/>: its bits over clear and that colour — the clear
    /// in the paint's own colour, so smoothing it where it is drawn smaller than its samples greys nothing. Made once for each medium and
    /// colour.
    /// </summary>
    public LayoutPicture Tinted(ILayoutMedium medium, LayoutColor paint) =>
        _tinted.GetValue(medium, static _ => new ConcurrentDictionary<LayoutColor, LayoutPicture>())
            .GetOrAdd(paint, static (colour, made) => made.Medium.Picture(made.Pixels with { Palette = [colour with { A = 0 }, colour] }),
                (Medium: medium, Pixels));
}
