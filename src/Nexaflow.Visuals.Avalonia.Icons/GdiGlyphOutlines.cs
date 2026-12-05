using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Media;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// A glyph's outline as the font's own outline tables give it, read through GDI. Skia draws a colour font's glyph from its colour
/// layers and gives no path for it, so a colour emoji has no outline to tint there; its monochrome outline — the one WPF draws,
/// through DirectWrite — is still in the font, and GDI, a monochrome renderer, reads exactly that. Read once per face and glyph,
/// at a large em so the outline keeps its precision, and kept in em units.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class GdiGlyphOutlines
{
    /// <summary>The em the outline is read at, in pixels: large, so the fixed-point coordinates GDI hands back lose nothing.</summary>
    private const int Em = 2048;

    private const uint GgoNative = 2, GgoGlyphIndex = 0x80, GgoUnhinted = 0x100, GdiError = 0xFFFFFFFF;
    private const ushort LinePrimitive = 1, QuadraticPrimitive = 2, CubicPrimitive = 3;

    private static readonly ConcurrentDictionary<(string Family, int Weight, bool Italic, ushort Glyph), Contour[]> Read = new();

    /// <summary>The faces opened, each once for the process: a handful — the emoji and symbol faces, and a surrounding face or two.</summary>
    private static readonly ConcurrentDictionary<(string Family, int Weight, bool Italic), FaceContext> Faces = new();

    /// <summary>
    /// One face opened in GDI at <see cref="Em"/>, selected into a device context of its own and kept for the process, so reading a
    /// glyph is one call rather than a font made and freed around it. GDI objects are not shared across threads, so reads take turns.
    /// </summary>
    private sealed class FaceContext
    {
        public FaceContext(string family, int weight, bool italic)
        {
            var font = CreateFontW(-Em, 0, 0, 0, weight, italic ? 1u : 0u, 0, 0, 1 /* DEFAULT_CHARSET */, 0, 0, 0, 0, family);
            Dc = CreateCompatibleDC(IntPtr.Zero);
            SelectObject(Dc, font);
        }

        public IntPtr Dc { get; }

        public Lock Gate { get; } = new();
    }

    /// <summary>One closed figure of an outline, in em units with y downward from the baseline.</summary>
    private sealed record Contour(Point Start, Segment[] Segments);

    /// <summary>A line (one point), a quadratic curve (control, end) or a cubic one (two controls, end).</summary>
    private sealed record Segment(Point[] Points);

    /// <summary>
    /// The outlines of <paramref name="run"/>'s glyphs, placed as the run draws them with its baseline at
    /// (<paramref name="x"/>, <paramref name="baseline"/>); null where the run's face is not one GDI can open.
    /// </summary>
    public static Geometry? Of(GlyphRun run, double x, double baseline)
    {
        var face = run.GlyphTypeface;
        var scale = run.FontRenderingEmSize;
        var geometry = new StreamGeometry();
        var drewAny = false;
        using (var context = geometry.Open())
        {
            context.SetFillRule(FillRule.NonZero);
            var pen = x;
            foreach (var glyph in run.GlyphInfos)
            {
                var contours = Read.GetOrAdd((face.FamilyName, (int)face.Weight, face.Style != FontStyle.Normal, glyph.GlyphIndex), ReadOutline);
                var origin = new Point(pen + glyph.GlyphOffset.X, baseline + glyph.GlyphOffset.Y);
                foreach (var contour in contours)
                {
                    drewAny = true;
                    context.BeginFigure(Place(contour.Start, origin, scale), isFilled: true);
                    foreach (var segment in contour.Segments)
                    {
                        var p = segment.Points;
                        switch (p.Length)
                        {
                            case 1: context.LineTo(Place(p[0], origin, scale)); break;
                            case 2: context.QuadraticBezierTo(Place(p[0], origin, scale), Place(p[1], origin, scale)); break;
                            default: context.CubicBezierTo(Place(p[0], origin, scale), Place(p[1], origin, scale), Place(p[2], origin, scale)); break;
                        }
                    }
                    context.EndFigure(isClosed: true);
                }
                pen += glyph.GlyphAdvance;
            }
        }
        return drewAny ? geometry : null;
    }

    private static Point Place(Point em, Point origin, double scale) => new(origin.X + em.X * scale, origin.Y + em.Y * scale);

    private static Contour[] ReadOutline((string Family, int Weight, bool Italic, ushort Glyph) key)
    {
        var face = Faces.GetOrAdd((key.Family, key.Weight, key.Italic), named => new FaceContext(named.Family, named.Weight, named.Italic));
        lock (face.Gate)
        {
            var identity = new Mat2(new Fixed(0, 1), default, default, new Fixed(0, 1));
            const uint format = GgoNative | GgoGlyphIndex | GgoUnhinted;
            var size = GetGlyphOutlineW(face.Dc, key.Glyph, format, out _, 0, IntPtr.Zero, ref identity);
            if (size == GdiError || size == 0) return [];

            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetGlyphOutlineW(face.Dc, key.Glyph, format, out _, size, buffer, ref identity) == GdiError) return [];
                return Parse(buffer, (int)size);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    /// <summary>
    /// GDI's native outline: polygons, each a header (its size, its type, its start) and then lines, quadratic B-splines — whose
    /// on-curve points between controls are implied at their midpoints — or cubic Béziers, all in 16.16 fixed point, y upward.
    /// </summary>
    private static Contour[] Parse(IntPtr buffer, int size)
    {
        var contours = new List<Contour>();
        var polygon = 0;
        while (polygon < size)
        {
            var polygonSize = Marshal.ReadInt32(buffer, polygon);
            var start = ReadPoint(buffer, polygon + 8);
            var segments = new List<Segment>();
            var at = polygon + 16;
            while (at < polygon + polygonSize)
            {
                var kind = (ushort)Marshal.ReadInt16(buffer, at);
                var count = (ushort)Marshal.ReadInt16(buffer, at + 2);
                var points = new Point[count];
                for (var i = 0; i < count; i++) points[i] = ReadPoint(buffer, at + 4 + i * 8);
                at += 4 + count * 8;

                switch (kind)
                {
                    case LinePrimitive:
                        foreach (var point in points) segments.Add(new Segment([point]));
                        break;
                    case QuadraticPrimitive:
                        for (var i = 0; i < count - 1; i++)
                        {
                            var end = i == count - 2 ? points[i + 1] : Midpoint(points[i], points[i + 1]);
                            segments.Add(new Segment([points[i], end]));
                        }
                        break;
                    case CubicPrimitive:
                        for (var i = 0; i + 2 < count; i += 3) segments.Add(new Segment([points[i], points[i + 1], points[i + 2]]));
                        break;
                }
            }
            contours.Add(new Contour(start, [.. segments]));
            polygon += polygonSize;
        }
        return [.. contours];
    }

    private static Point Midpoint(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    /// <summary>A POINTFX at <paramref name="offset"/>, in em units with y turned downward.</summary>
    private static Point ReadPoint(IntPtr buffer, int offset)
    {
        static double Fixed(IntPtr buffer, int offset)
            => (short)Marshal.ReadInt16(buffer, offset + 2) + (ushort)Marshal.ReadInt16(buffer, offset) / 65536.0;
        return new Point(Fixed(buffer, offset) / Em, -Fixed(buffer, offset + 4) / Em);
    }

    /// <summary>A 16.16 fixed-point number, as GDI passes one.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Fixed(ushort Fract, short Value);

    /// <summary>The transform a glyph is read through: here the identity.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Mat2(Fixed M11, Fixed M12, Fixed M21, Fixed M22);

    /// <summary>GLYPHMETRICS, which GDI fills and nothing here reads: its 20 bytes.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 20)]
    private struct GlyphMetrics { }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic,
                                             uint underline, uint strikeOut, uint charSet, uint outPrecision, uint clipPrecision,
                                             uint quality, uint pitchAndFamily, string faceName);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    private static extern uint GetGlyphOutlineW(IntPtr dc, uint glyph, uint format, out GlyphMetrics metrics, uint bufferSize,
                                                IntPtr buffer, ref Mat2 transform);
}
