using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;
using UglyToad.PdfPig.Functions;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Core;
using UglyToad.PdfPig.Tokens;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// A document's smooth shading sampled into the <see cref="PdfSmooth"/> the engine draws, which no longer needs the document:
/// axial and radial shadings into colour stops across their domain, mesh shadings into triangles (<see cref="PdfMeshReading"/>).
/// A function-based shading (type 1) is not sampled here: its colour varies over two dimensions, which stops along one cannot say.
/// </summary>
internal static class PdfSmoothReading
{
    /// <summary>
    /// How many colours a shading whose function is not a straight line is sampled into — enough that a stitched or sampled
    /// function's steps land within a pixel of where they belong across a full page.
    /// </summary>
    private const int Samples = 64;

    private static readonly NameToken Exponent = NameToken.Create("N");

    /// <summary><paramref name="shading"/> sampled, its colours under <paramref name="intent"/>; null where it is no axial, radial or mesh shading.</summary>
    public static PdfSmooth? Read(Shading shading, RenderingIntent intent = RenderingIntent.RelativeColorimetric) => shading switch
    {
        AxialShading axial when axial.Coords is { Length: >= 4 } => new PdfSmooth(
            PdfSmoothKind.Axial, axial.Coords[..4], Stops(shading, axial.Domain, axial.Functions, intent),
            Extends(axial.Extend, 0), Extends(axial.Extend, 1), Background(shading, intent), Box(shading)),

        RadialShading radial when radial.Coords is { Length: >= 6 } => new PdfSmooth(
            PdfSmoothKind.Radial, radial.Coords[..6], Stops(shading, radial.Domain, radial.Functions, intent),
            Extends(radial.Extend, 0), Extends(radial.Extend, 1), Background(shading, intent), Box(shading)),

        FreeFormGouraudShading or LatticeFormGouraudShading or CoonsPatchMeshesShading or TensorProductPatchMeshesShading =>
            PdfMeshReading.Read(shading, intent) is { } mesh
                ? new PdfSmooth(PdfSmoothKind.Mesh, [], [], false, false, Background(shading, intent), Box(shading), mesh)
                : null,

        _ => null,
    };

    private static bool Extends(bool[]? extend, int index) => extend is not null && extend.Length > index && extend[index];

    private static IReadOnlyList<PdfColourAt> Stops(Shading shading, double[]? domain, PdfFunction[]? functions, RenderingIntent intent)
    {
        var start = domain is { Length: >= 2 } ? domain[0] : 0;
        var end = domain is { Length: >= 2 } ? domain[1] : 1;
        var count = IsLinear(functions) ? 2 : Samples;

        var stops = new PdfColourAt[count];
        for (var i = 0; i < count; i++)
        {
            var offset = (double)i / (count - 1);
            stops[i] = new PdfColourAt(offset, PdfScreenColours.Of(shading.ColorSpace, shading.Eval(start + (end - start) * offset), intent));
        }

        return stops;
    }

    /// <summary>
    /// Whether the shading's colour is a straight line between its ends — one exponential function with exponent 1, the commonest
    /// shading there is — so its two ends say everything.
    /// </summary>
    private static bool IsLinear(PdfFunction[]? functions) =>
        functions is [{ FunctionType: FunctionTypes.Exponential } function] &&
        function.GetDictionary() is { } dictionary && dictionary.TryGet(Exponent, out NumericToken exponent) && exponent.Double == 1;

    private static LayoutColor? Background(Shading shading, RenderingIntent intent) =>
        shading.Background is { Length: > 0 } background ? PdfScreenColours.Of(shading.ColorSpace, background, intent) : null;

    private static LayoutRect? Box(Shading shading) =>
        shading.BBox is { } box ? new LayoutRect(new LayoutPoint(box.Left, box.Bottom), new LayoutPoint(box.Right, box.Top)) : null;
}
