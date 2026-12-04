using System.Globalization;
using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Pdf;

/// <summary>A colour space as painting holds it: what it is, as the document wrote it, and how many components a colour in it has.</summary>
/// <param name="Kind">Which kind.</param>
/// <param name="Written">The space as written, for whoever read the document to measure colours in.</param>
/// <param name="Count">How many components a colour has.</param>
/// <param name="Indexed">Whether a colour is an index into a table.</param>
/// <param name="Tints">Whether a colour is tints of colourants — whose starting colour is all of them in full.</param>
/// <param name="Underlying">For a pattern space, the space an uncoloured pattern's colour is in.</param>
internal sealed record PdfColourSpace(PdfColourSpaceKind Kind, string Written, int Count, bool Indexed = false, bool Tints = false, PdfColourSpace? Underlying = null)
{
    public static PdfColourSpace Gray { get; } = new(PdfColourSpaceKind.Gray, "/DeviceGray", 1);

    public static PdfColourSpace Rgb { get; } = new(PdfColourSpaceKind.Rgb, "/DeviceRGB", 3);

    public static PdfColourSpace Cmyk { get; } = new(PdfColourSpaceKind.Cmyk, "/DeviceCMYK", 4);

    public static PdfColourSpace Pattern(PdfColourSpace? underlying) => new(PdfColourSpaceKind.Pattern, "/Pattern", underlying?.Count ?? 0, Underlying: underlying);

    /// <summary>The colour every space starts at (8.6.5–8.6.6): black, or every colourant in full.</summary>
    public double[] Initial => Kind switch
    {
        PdfColourSpaceKind.Cmyk => [0, 0, 0, 1],
        _ when Tints => Enumerable.Repeat(1.0, Count).ToArray(),
        _ => new double[Math.Max(0, Count)],
    };
}
