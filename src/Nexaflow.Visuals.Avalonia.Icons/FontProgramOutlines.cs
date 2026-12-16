using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.TrueType;
using UglyToad.PdfPig.Fonts.TrueType.Parser;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// A glyph's outline as the font's own outline tables give it — TrueType's <c>glyf</c> or OpenType's <c>CFF</c> — read from the face's
/// bytes by PdfPig's parsers. Skia draws a colour font's glyph from its colour layers and gives no path for it, so a colour emoji has no
/// outline to tint there; its monochrome outline — the one WPF draws, through DirectWrite — is still in the font. Each face is parsed
/// once and each of its glyphs read once, kept in em units.
/// </summary>
internal static class FontProgramOutlines
{
    private static readonly ConditionalWeakTable<GlyphTypeface, Face> Faces = [];

    /// <summary>One closed figure of an outline, in em units with y downward from the baseline.</summary>
    private sealed record Contour(Point Start, Segment[] Segments);

    /// <summary>A line (one point), a quadratic curve (control, end) or a cubic one (two controls, end).</summary>
    private sealed record Segment(Point[] Points);

    /// <summary>
    /// The outlines of <paramref name="run"/>'s glyphs, placed as the run draws them with its baseline at
    /// (<paramref name="x"/>, <paramref name="baseline"/>); null where the run's face holds no outline its parsers read.
    /// </summary>
    public static Geometry? Of(GlyphRun run, double x, double baseline)
    {
        var face = Faces.GetValue(run.GlyphTypeface, static glyphs => new Face(Parse(glyphs)));
        var scale = run.FontRenderingEmSize;
        var geometry = new StreamGeometry();
        var drewAny = false;
        using (var context = geometry.Open())
        {
            context.SetFillRule(FillRule.NonZero);
            var pen = x;
            foreach (var glyph in run.GlyphInfos)
            {
                var origin = new Point(pen + glyph.GlyphOffset.X, baseline + glyph.GlyphOffset.Y);
                foreach (var contour in face.Glyph(glyph.GlyphIndex))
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

    /// <summary>
    /// The face's outline program, parsed from the bytes Avalonia holds for it — of a collection, the face whose family, weight and
    /// slant it is; null where there are no bytes, or none PdfPig reads.
    /// </summary>
    private static TrueTypeFont? Parse(GlyphTypeface glyphs)
    {
        if (!glyphs.PlatformTypeface.TryGetStream(out var stream)) return null;
        byte[] bytes;
        using (stream)
        using (var copy = new MemoryStream())
        {
            stream.CopyTo(copy);
            bytes = copy.ToArray();
        }

        try
        {
            if (!bytes.AsSpan().StartsWith("ttcf"u8)) return TrueTypeFontParser.Parse(new TrueTypeDataBytes(bytes));

            var faces = TrueTypeFontParser.ParseCollection(new TrueTypeDataBytes(bytes));
            var italic = glyphs.Style != FontStyle.Normal;
            return faces.FirstOrDefault(f => Named(f, glyphs.FamilyName) && f.TableRegister.Os2Table?.WeightClass == (int)glyphs.Weight && Slanted(f) == italic)
                   ?? faces.FirstOrDefault(f => Named(f, glyphs.FamilyName))
                   ?? faces.FirstOrDefault();
        }
        catch (Exception)
        {
            // A font is outside data: one PdfPig cannot read, however it fails, draws no outline rather than taking the icon down.
            return null;
        }
    }

    private static bool Named(TrueTypeFont face, string family)
        => string.Equals(face.TableRegister.NameTable?.FontFamilyName, family, StringComparison.OrdinalIgnoreCase);

    private static bool Slanted(TrueTypeFont face)
        => face.TableRegister.NameTable?.FontSubFamilyName is { } style
           && (style.Contains("Italic", StringComparison.OrdinalIgnoreCase) || style.Contains("Oblique", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// One face's outline program and the glyphs read from it. PdfPig reads a glyph's outline the first time it is asked for, so reads
    /// take turns; each glyph is read once.
    /// </summary>
    private sealed class Face(TrueTypeFont? font)
    {
        private readonly ConcurrentDictionary<ushort, Contour[]> _glyphs = new();
        private readonly Lock _gate = new();

        /// <summary>From the program's units to ems: one em in the font's units per em, which OpenType holds a CFF program's font matrix to
        /// as well as glyf outlines.</summary>
        private readonly TransformationMatrix _toEm = TransformationMatrix.FromValues(1.0 / Math.Max(1, font?.GetUnitsPerEm() ?? 1), 0, 0,
                                                                                      1.0 / Math.Max(1, font?.GetUnitsPerEm() ?? 1), 0, 0);

        public Contour[] Glyph(ushort index) => font is null ? [] : _glyphs.GetOrAdd(index, Read);

        private Contour[] Read(ushort index)
        {
            IReadOnlyList<PdfSubpath>? paths;
            lock (_gate)
            {
                // The glyph index is the code: the outline is asked for by glyph, not by character.
                if (!font!.TryGetPath(index, static code => code, out paths) || paths is null) return [];
            }
            var contours = new List<Contour>(paths.Count);
            foreach (var path in paths)
                if (Traced(path) is { } contour) contours.Add(contour);
            return [.. contours];
        }

        /// <summary>One subpath as a closed figure: from where it starts, each line or curve to its end.</summary>
        private Contour? Traced(PdfSubpath path)
        {
            Point? start = null;
            var segments = new List<Segment>();
            foreach (var command in path.Commands)
            {
                switch (command)
                {
                    case PdfSubpath.Move move:
                        start ??= Em(move.Location);
                        break;
                    case PdfSubpath.Line line:
                        start ??= Em(line.From);
                        segments.Add(new Segment([Em(line.To)]));
                        break;
                    case PdfSubpath.QuadraticBezierCurve quadratic:
                        start ??= Em(quadratic.StartPoint);
                        segments.Add(new Segment([Em(quadratic.ControlPoint), Em(quadratic.EndPoint)]));
                        break;
                    case PdfSubpath.CubicBezierCurve cubic:
                        start ??= Em(cubic.StartPoint);
                        segments.Add(new Segment([Em(cubic.FirstControlPoint), Em(cubic.SecondControlPoint), Em(cubic.EndPoint)]));
                        break;
                }
            }
            return start is { } from && segments.Count > 0 ? new Contour(from, [.. segments]) : null;
        }

        /// <summary>A point of the program, in ems with y turned downward.</summary>
        private Point Em(PdfPoint point)
        {
            var em = _toEm.Transform(point);
            return new Point(em.X, -em.Y);
        }
    }
}
