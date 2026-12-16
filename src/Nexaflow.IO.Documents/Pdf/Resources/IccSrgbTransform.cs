using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Colour;
using UglyToad.PdfPig.Graphics.Colors.Icc;
using UglyToad.PdfPig.Graphics.Core;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// One profile's colours converted to sRGB under one rendering intent by the system's colour engine (<see cref="IColourEngine"/>, bound for
/// the process as <see cref="NativeBinding.ColourEngine"/>). Single colours go through it sixteen bits a component and are kept, since a
/// page asks for the same few again and again; samples go through it a whole image at a time.
/// <para>
/// Relative colorimetric rendering keeps colours as they are, white to white, and the engine does nothing about black: a press's black is
/// a dark grey, and drawn as itself on a screen, whose black is black, every page of it looks washed out. So, as Acrobat and every
/// colour-managed reader do, its black point is compensated: where a device profile's darkest colour is lighter than black, colours go
/// through CIELAB, are scaled there so that its black is sRGB's, and go on to sRGB (<see cref="Compensated"/>). Every other conversion is
/// one of the engine's transforms (<see cref="Direct"/>).
/// </para>
/// </summary>
internal abstract class IccSrgbTransform : IIccTransform
{
    private const int SolidsKept = 4096;

    private readonly IccProfileRead _profile;
    private readonly ColourKind _colours;
    private readonly ConcurrentDictionary<ulong, (double R, double G, double B)> _solids = new();

    private IccSrgbTransform(IccProfileRead profile)
    {
        _profile = profile;
        _colours = profile.Space switch
        {
            IccSpace.Gray => ColourKind.Gray,
            IccSpace.Rgb => ColourKind.Rgb,
            IccSpace.Cmyk => ColourKind.Cmyk,
            IccSpace.Lab => ColourKind.Lab,
            _ => ColourKind.Xyz,
        };
        Samples = profile.Space switch
        {
            IccSpace.Gray => SampleLayout.Gray,
            IccSpace.Rgb => SampleLayout.Rgb,
            IccSpace.Cmyk => SampleLayout.Cmyk,
            IccSpace.Lab => SampleLayout.Lab,
            _ => SampleLayout.Xyz,
        };
    }

    public int NumberOfComponents => _profile.NumberOfComponents;

    /// <summary>How the profile's samples lie.</summary>
    private protected SampleLayout Samples { get; }

    /// <summary>
    /// The transform from <paramref name="profile"/> to sRGB under <paramref name="intent"/>, or <see langword="null"/> where the engine
    /// cannot read the profile.
    /// </summary>
    public static IccSrgbTransform? TryCreate(IccProfileRead profile, RenderingIntent intent, IccTargets targets)
    {
        if (intent == RenderingIntent.RelativeColorimetric && profile.Space is IccSpace.Gray or IccSpace.Rgb or IccSpace.Cmyk
            && Compensated.TryCreate(profile, targets) is { } compensated)
        {
            return compensated;
        }

        var transform = Link(profile.Bytes, targets.Srgb, intent);
        return transform is null ? null : new Direct(profile, transform);
    }

    public (double r, double g, double b) ToRgb(ReadOnlySpan<double> values)
    {
        // Sixteen bits a component, each across its span in the profile's encoding, is how the engine takes one colour; the (at most) four
        // of them are the key it is kept under.
        Span<ushort> words = stackalloc ushort[4];
        ulong key = 0;
        for (var c = 0; c < NumberOfComponents; c++)
        {
            var (min, max) = _profile.EncodingRange(c);
            words[c] = Word((values[c] - min) / (max - min));
            key = key << 16 | words[c];
        }

        if (!_solids.TryGetValue(key, out var rgb))
        {
            rgb = Translate(new ColourWords(words[0], words[1], words[2], words[3]), _colours);
            if (_solids.Count >= SolidsKept) _solids.Clear();
            _solids[key] = rgb;
        }

        return rgb;
    }

    public void Transform(ReadOnlySpan<byte> src, Span<byte> dstRgb)
    {
        var pixels = src.Length / NumberOfComponents;
        if (pixels > 0) Translate(src[..(pixels * NumberOfComponents)], pixels, dstRgb[..(pixels * 3)]);
    }

    /// <summary>One colour, of kind <paramref name="kind"/>, in sRGB.</summary>
    private protected abstract (double R, double G, double B) Translate(ColourWords colour, ColourKind kind);

    /// <summary><paramref name="pixels"/> samples laid as the profile's, into RGB three bytes a pixel.</summary>
    private protected abstract void Translate(ReadOnlySpan<byte> samples, int pixels, Span<byte> rgb);

    private protected static ushort Word(double unit) => (ushort)Math.Round(Math.Clamp(unit, 0, 1) * ushort.MaxValue);

    private protected static (double R, double G, double B) Rgb(ColourWords rgb) =>
        (rgb.First / (double)ushort.MaxValue, rgb.Second / (double)ushort.MaxValue, rgb.Third / (double)ushort.MaxValue);

    /// <summary>
    /// The engine's transform from the profile <paramref name="from"/> holds to the one <paramref name="to"/> holds, or
    /// <see langword="null"/> where it cannot read either.
    /// </summary>
    private protected static IColourTransform? Link(byte[] from, byte[] to, RenderingIntent intent)
        => NativeBinding.ColourEngine.Link(from, to, Intent(intent));

    private static ColourIntent Intent(RenderingIntent intent) => intent switch
    {
        RenderingIntent.Perceptual => ColourIntent.Perceptual,
        RenderingIntent.Saturation => ColourIntent.Saturation,
        RenderingIntent.AbsoluteColorimetric => ColourIntent.AbsoluteColorimetric,
        _ => ColourIntent.RelativeColorimetric,
    };

    /// <summary>A profile's colours through one of the engine's transforms straight to sRGB.</summary>
    private sealed class Direct(IccProfileRead profile, IColourTransform transform) : IccSrgbTransform(profile)
    {
        private protected override (double R, double G, double B) Translate(ColourWords colour, ColourKind kind)
            => Rgb(transform.Translate(colour, kind, ColourKind.Rgb));

        private protected override void Translate(ReadOnlySpan<byte> samples, int pixels, Span<byte> rgb)
            => transform.Translate(samples, Samples, pixels, rgb, SampleLayout.Rgb);
    }

    /// <summary>
    /// A device profile's colours, relative colorimetrically, with its black point compensated: each goes to CIELAB, is scaled in CIEXYZ so
    /// that the profile's darkest colour becomes black while white stays white (Adobe's black point compensation, sRGB's own black point
    /// being black), and goes on from CIELAB to sRGB.
    /// </summary>
    private sealed class Compensated : IccSrgbTransform
    {
        private readonly IColourTransform _toLab;
        private readonly IColourTransform _fromLab;
        private readonly double _black;

        private Compensated(IccProfileRead profile, IColourTransform toLab, IColourTransform fromLab, double black)
            : base(profile)
        {
            _toLab = toLab;
            _fromLab = fromLab;
            _black = black;
        }

        /// <summary>
        /// The compensated transform for <paramref name="profile"/>, or <see langword="null"/> where its darkest colour is already black,
        /// and the engine's own transform is all it needs, or the engine cannot read it.
        /// </summary>
        public static Compensated? TryCreate(IccProfileRead profile, IccTargets targets)
        {
            var toLab = Link(profile.Bytes, targets.Lab, RenderingIntent.RelativeColorimetric);
            var fromLab = Link(targets.Lab, targets.Srgb, RenderingIntent.RelativeColorimetric);
            if (toLab is null || fromLab is null)
            {
                toLab?.Dispose();
                fromLab?.Dispose();
                return null;
            }

            var black = BlackPoint(profile, toLab);
            if (black < 0.0005)
            {
                toLab.Dispose();
                fromLab.Dispose();
                return null;
            }

            return new Compensated(profile, toLab, fromLab, black);
        }

        /// <summary>
        /// The luminance of the profile's darkest colour — no light for grey and RGB, every ink for CMYK, the darker of a grey's two ends
        /// where which is which depends on the device — taken as neutral and no lighter than L* 50, as black point detection takes it.
        /// </summary>
        private static double BlackPoint(IccProfileRead profile, IColourTransform toLab)
        {
            ColourWords[] darkest = profile.Space switch
            {
                IccSpace.Gray => [new(0, 0, 0, 0), new(ushort.MaxValue, 0, 0, 0)],
                IccSpace.Cmyk => [new(ushort.MaxValue, ushort.MaxValue, ushort.MaxValue, ushort.MaxValue)],
                _ => [default],
            };
            var kind = profile.Space switch
            {
                IccSpace.Gray => ColourKind.Gray,
                IccSpace.Cmyk => ColourKind.Cmyk,
                _ => ColourKind.Rgb,
            };

            var lightness = 100.0;
            foreach (var colour in darkest)
            {
                var lab = toLab.Translate(colour, kind, ColourKind.Lab);
                lightness = Math.Min(lightness, lab.First / (double)ushort.MaxValue * 100);
            }

            return Inverse((Math.Min(lightness, 50) + 16) / 116);
        }

        private protected override (double R, double G, double B) Translate(ColourWords colour, ColourKind kind)
        {
            var lab = _toLab.Translate(colour, kind, ColourKind.Lab);
            var (l, a, b) = (lab.First, lab.Second, lab.Third);
            Compensate(ref l, ref a, ref b);
            return Rgb(_fromLab.Translate(new ColourWords(l, a, b, 0), ColourKind.Lab, ColourKind.Rgb));
        }

        private protected override void Translate(ReadOnlySpan<byte> samples, int pixels, Span<byte> rgb)
        {
            var lab = new ushort[pixels * 3];
            var bytes = MemoryMarshal.AsBytes(lab.AsSpan());
            _toLab.Translate(samples, Samples, pixels, bytes, SampleLayout.Lab16);

            for (var p = 0; p < lab.Length; p += 3) Compensate(ref lab[p], ref lab[p + 1], ref lab[p + 2]);

            _fromLab.Translate(bytes, SampleLayout.Lab16, pixels, rgb, SampleLayout.Rgb);
        }

        /// <summary>
        /// A CIELAB colour, sixteen bits a component (L* across [0, 100], a* and b* across [-128, 127]), scaled in CIEXYZ so that the
        /// profile's black point becomes black and white stays white.
        /// </summary>
        private void Compensate(ref ushort l, ref ushort a, ref ushort b)
        {
            var fy = (l / (double)ushort.MaxValue * 100 + 16) / 116;
            var fx = fy + (a / (double)ushort.MaxValue * 255 - 128) / 500;
            var fz = fy - (b / (double)ushort.MaxValue * 255 - 128) / 200;

            var scale = 1 / (1 - _black);
            var x = Math.Max(0, (Inverse(fx) - _black) * scale);
            var y = Math.Max(0, (Inverse(fy) - _black) * scale);
            var z = Math.Max(0, (Inverse(fz) - _black) * scale);

            fx = Forward(x);
            fy = Forward(y);
            fz = Forward(z);
            l = Word((116 * fy - 16) / 100);
            a = Word((500 * (fx - fy) + 128) / 255);
            b = Word((200 * (fy - fz) + 128) / 255);
        }

        // CIELAB's f and its inverse (CIE 15), over each component relative to the white: x, y and z here are X/Xw, Y/Yw and Z/Zw, so the
        // white is 1, 1, 1 and the neutral black point _black throughout.
        private static double Forward(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : t * 841.0 / 108 + 4.0 / 29;

        private static double Inverse(double f) => f > 6.0 / 29 ? f * f * f : (f - 4.0 / 29) * 108.0 / 841;
    }
}
