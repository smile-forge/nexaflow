namespace Nexaflow.Markdown.Layout;

/// <summary>
/// Compositing worked a pixel at a time, for a painter whose toolkit cannot do it while it draws: a piece blended onto what is
/// under it (<see cref="LayoutPaint.Blend"/>), and the levels a drawing masks with (<see cref="ILayoutMedium.MaskInk"/>). Pictures
/// are premultiplied blue, green, red and alpha, four bytes to a pixel, the same size each.
/// </summary>
public static class LayoutCompositing
{
    /// <summary>
    /// <paramref name="source"/>, transparent where it draws nothing, blended onto <paramref name="backdrop"/>, transparent where
    /// nothing is drawn under it, as <paramref name="mode"/> says: a picture the same size, its colour as it is however much of it
    /// shows, to draw over the backdrop.
    /// <para>
    /// Where the backdrop covers <c>αb</c> of a pixel, the blend applies to that much of it and the source shows as itself over the
    /// rest: the colour is <c>(1 - αb)·Cs + αb·B(Cb, Cs)</c>. Drawn over the backdrop that gives the blended result exactly, and it
    /// keeps the source's coverage, so a later blend reads it as what is under it in turn.
    /// </para>
    /// </summary>
    public static byte[] Blended(byte[] backdrop, byte[] source, LayoutBlend mode)
    {
        var result = new byte[source.Length];

        Span<double> cb = stackalloc double[3];
        Span<double> cs = stackalloc double[3];
        Span<double> blended = stackalloc double[3];

        for (var i = 0; i + 3 < result.Length && i + 3 < backdrop.Length; i += 4)
        {
            var alpha = source[i + 3];
            if (alpha == 0) continue;

            var a = alpha / 255.0;
            var ab = backdrop[i + 3] / 255.0;
            for (var c = 0; c < 3; c++)
            {
                // Blue, green, red in; red, green, blue to blend; each to 0..1 and no longer multiplied by how much shows.
                cb[2 - c] = ab == 0 ? 0 : Math.Min(1, backdrop[i + c] / 255.0 / ab);
                cs[2 - c] = Math.Min(1, source[i + c] / 255.0 / a);
            }

            if (ab == 0) cs.CopyTo(blended);
            else Blend(mode, cb, cs, blended);

            for (var c = 0; c < 3; c++)
            {
                var colour = (1 - ab) * cs[2 - c] + ab * Math.Clamp(blended[2 - c], 0, 1);
                result[i + c] = (byte)Math.Round(colour * 255);
            }

            result[i + 3] = alpha;
        }

        return result;
    }

    /// <summary>The blend <c>B(Cb, Cs)</c> of one pixel, each colour red, green and blue from 0 to 1.</summary>
    public static void Blend(LayoutBlend mode, ReadOnlySpan<double> cb, ReadOnlySpan<double> cs, Span<double> into)
    {
        switch (mode)
        {
            case LayoutBlend.Hue:
                Luminous(Saturated(cs, Saturation(cb), into), Luminance(cb), into);
                return;
            case LayoutBlend.Saturation:
                Luminous(Saturated(cb, Saturation(cs), into), Luminance(cb), into);
                return;
            case LayoutBlend.Color:
                Luminous(cs, Luminance(cb), into);
                return;
            case LayoutBlend.Luminosity:
                Luminous(cb, Luminance(cs), into);
                return;
        }

        for (var c = 0; c < 3; c++) into[c] = Separable(mode, cb[c], cs[c]);
    }

    /// <summary>
    /// What a drawing masks with: <paramref name="drawn"/> read as <paramref name="reads"/> says, each level through
    /// <paramref name="transfer"/> where one is said, as the alpha of a picture drawing nothing else — premultiplied, so black.
    /// </summary>
    public static byte[] Levels(byte[] drawn, LayoutMaskReads reads, byte[]? transfer)
    {
        var levels = new byte[drawn.Length];

        for (var i = 0; i + 3 < drawn.Length; i += 4)
        {
            var level = reads == LayoutMaskReads.Luminosity ? Luma(drawn[i + 2], drawn[i + 1], drawn[i]) : drawn[i + 3];
            levels[i + 3] = Transferred(level, transfer);
        }

        return levels;
    }

    /// <summary>A level through <paramref name="transfer"/>, where one is said.</summary>
    public static byte Transferred(byte level, byte[]? transfer) => transfer is { Length: 256 } ? transfer[level] : level;

    /// <summary>A colour's brightness as a mask reads it: Rec. 601 luma.</summary>
    public static byte Luma(byte red, byte green, byte blue) => (byte)((red * 299 + green * 587 + blue * 114) / 1000);

    private static double Separable(LayoutBlend mode, double b, double s) => mode switch
    {
        LayoutBlend.Multiply   => b * s,
        LayoutBlend.Screen     => Screen(b, s),
        LayoutBlend.Overlay    => HardLight(s, b),
        LayoutBlend.Darken     => Math.Min(b, s),
        LayoutBlend.Lighten    => Math.Max(b, s),
        LayoutBlend.ColorDodge => b == 0 ? 0 : s >= 1 ? 1 : Math.Min(1, b / (1 - s)),
        LayoutBlend.ColorBurn  => b >= 1 ? 1 : s <= 0 ? 0 : 1 - Math.Min(1, (1 - b) / s),
        LayoutBlend.HardLight  => HardLight(b, s),
        LayoutBlend.SoftLight  => SoftLight(b, s),
        LayoutBlend.Difference => Math.Abs(b - s),
        LayoutBlend.Exclusion  => b + s - 2 * b * s,
        _                      => s,
    };

    private static double HardLight(double b, double s) => s <= 0.5 ? b * 2 * s : Screen(b, 2 * s - 1);

    private static double Screen(double b, double s) => b + s - b * s;

    private static double SoftLight(double b, double s)
    {
        if (s <= 0.5) return b - (1 - 2 * s) * b * (1 - b);

        var d = b <= 0.25 ? ((16 * b - 12) * b + 4) * b : Math.Sqrt(b);
        return b + (2 * s - 1) * (d - b);
    }

    private static double Luminance(ReadOnlySpan<double> c) => 0.3 * c[0] + 0.59 * c[1] + 0.11 * c[2];

    private static double Saturation(ReadOnlySpan<double> c) => Math.Max(c[0], Math.Max(c[1], c[2])) - Math.Min(c[0], Math.Min(c[1], c[2]));

    /// <summary><paramref name="c"/> with its luminance moved to <paramref name="l"/>, kept in gamut.</summary>
    private static void Luminous(ReadOnlySpan<double> c, double l, Span<double> into)
    {
        var d = l - Luminance(c);
        for (var i = 0; i < 3; i++) into[i] = c[i] + d;

        var lum = Luminance(into);
        var least = Math.Min(into[0], Math.Min(into[1], into[2]));
        var most = Math.Max(into[0], Math.Max(into[1], into[2]));

        for (var i = 0; i < 3; i++)
        {
            if (least < 0 && lum - least != 0) into[i] = lum + (into[i] - lum) * lum / (lum - least);
            if (most > 1 && most - lum != 0) into[i] = lum + (into[i] - lum) * (1 - lum) / (most - lum);
        }
    }

    /// <summary><paramref name="c"/> with its saturation set to <paramref name="s"/>, its hue kept.</summary>
    private static Span<double> Saturated(ReadOnlySpan<double> c, double s, Span<double> into)
    {
        var most = Math.Max(c[0], Math.Max(c[1], c[2]));
        var least = Math.Min(c[0], Math.Min(c[1], c[2]));

        for (var i = 0; i < 3; i++) into[i] = most > least ? (c[i] - least) * s / (most - least) : 0;

        return into;
    }
}
