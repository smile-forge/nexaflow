using Nexaflow.Markdown.Layout;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Graphics.Core;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// Colour out of a PDF's colour spaces into the screen's. Every space PdfPig reads converts its own colours — ICCBased through
/// the document's profile and Windows' colour engine (<see cref="IccColourEngine"/>), CIE-based Lab, CalRGB and CalGray by their
/// white points, Indexed through its table, Separation and DeviceN through their tint transforms — except where they come to
/// device CMYK, which names inks rather than a colour and goes through the press it means (<see cref="PdfPressCmyk"/>).
/// </summary>
internal static class PdfScreenColours
{
    /// <summary>Opaque black: what a colour that cannot be read is drawn as.</summary>
    public static LayoutColor Black { get; } = LayoutColor.Of(0, 0, 0);

    /// <summary>
    /// <paramref name="components"/> in <paramref name="space"/>, under <paramref name="intent"/>: as many as the space reads, a
    /// missing one taken as 0 and any past them left out.
    /// </summary>
    public static LayoutColor Of(ColorSpaceDetails space, ReadOnlySpan<double> components, RenderingIntent intent = RenderingIntent.RelativeColorimetric)
    {
        try
        {
            var count = space.NumberOfColorComponents;
            Span<double> values = count <= 32 ? stackalloc double[count] : new double[count];
            components[..Math.Min(count, components.Length)].CopyTo(values);
            return Of(space.GetColor(values, intent), intent);
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            return Black;
        }
    }

    /// <summary><paramref name="colour"/> as the screen shows it; black where the document gave none.</summary>
    public static LayoutColor Of(IColor? colour, RenderingIntent intent)
    {
        if (colour is null) return Black;
        if (colour is CMYKColor cmyk) return PdfPressCmyk.Colour(cmyk.C, cmyk.M, cmyk.Y, cmyk.K, intent);

        var (red, green, blue) = colour.ToRGBValues();
        return LayoutColor.Of(ToByte(red), ToByte(green), ToByte(blue));
    }

    /// <summary>
    /// A device CMYK sample as RGB by the specification's own arithmetic (10.4.2): <c>(1 - c)(1 - k)</c>, black generation and
    /// undercolour removal left at identity. What <see cref="PdfPressCmyk"/> falls back on where Windows' press profile cannot be found.
    /// </summary>
    public static void CmykToRgb(byte c, byte m, byte y, byte k, out byte r, out byte g, out byte b)
    {
        var white = 255 - k;
        r = (byte)((255 - c) * white / 255);
        g = (byte)((255 - m) * white / 255);
        b = (byte)((255 - y) * white / 255);
    }

    /// <summary>A 0..1 component as a byte, clamped.</summary>
    public static byte ToByte(double component) => (byte)Math.Round(Math.Clamp(component, 0, 1) * 255);
}
