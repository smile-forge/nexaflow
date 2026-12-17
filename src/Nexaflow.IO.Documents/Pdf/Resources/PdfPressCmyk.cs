using Nexaflow.IO.Common.Colour;
using Nexaflow.Markdown.Layout;
using UglyToad.PdfPig.Graphics.Colors.Icc;
using UglyToad.PdfPig.Graphics.Core;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// Device CMYK as a screen shows it. Device CMYK names inks, not colours: what the inks look like depends on the press, and a
/// document that says nothing more means the press most documents are made for. That press is US Web Coated (SWOP), the profile
/// the system installs for it (<see cref="SystemProfile.PressCmyk"/>; Windows' own <c>RSWOP.icm</c>), and colours go through it with
/// the system's colour engine (<see cref="IccColourEngine"/>) under the page's rendering intent, so a CMYK page looks as it does in any colour-managed reader
/// rather than the oversaturated <c>(1 - c)(1 - k)</c> arithmetic gives. Only where the profile cannot be found does that
/// arithmetic stand in.
/// </summary>
internal static class PdfPressCmyk
{
    private static readonly Lazy<IccProfileRead?> Swop = new(static () => IccColourEngine.Shared.Installed(SystemProfile.PressCmyk));

    /// <summary>One CMYK colour, each ink 0..1, as an opaque sRGB colour.</summary>
    public static LayoutColor Colour(double c, double m, double y, double k, RenderingIntent intent)
    {
        if (Press(intent) is { } swop)
        {
            var (red, green, blue) = swop.ToRgb([c, m, y, k]);
            return LayoutColor.Of(PdfScreenColours.ToByte(red), PdfScreenColours.ToByte(green), PdfScreenColours.ToByte(blue));
        }

        PdfScreenColours.CmykToRgb(PdfScreenColours.ToByte(c), PdfScreenColours.ToByte(m), PdfScreenColours.ToByte(y), PdfScreenColours.ToByte(k),
            out var r, out var g, out var b);
        return LayoutColor.Of(r, g, b);
    }

    /// <summary>CMYK samples, four bytes a pixel, as RGB samples three bytes a pixel.</summary>
    public static byte[] Convert(ReadOnlySpan<byte> cmyk, int width, int height, RenderingIntent intent)
    {
        var count = width * height;
        var rgb = new byte[count * 3];
        if (Press(intent) is { } swop)
        {
            swop.Transform(cmyk[..(count * 4)], rgb);
            return rgb;
        }

        for (var p = 0; p < count; p++)
        {
            PdfScreenColours.CmykToRgb(cmyk[p * 4], cmyk[p * 4 + 1], cmyk[p * 4 + 2], cmyk[p * 4 + 3], out var r, out var g, out var b);
            rgb[p * 3] = r;
            rgb[p * 3 + 1] = g;
            rgb[p * 3 + 2] = b;
        }

        return rgb;
    }

    /// <summary>The press's transform under <paramref name="intent"/>, or under relative colorimetric, the PDF default.</summary>
    private static IIccTransform? Press(RenderingIntent intent) =>
        Swop.Value is { } press
        && (press.TryGetTransform(intent, out var transform) || press.TryGetTransform(RenderingIntent.RelativeColorimetric, out transform))
            ? transform
            : null;
}
