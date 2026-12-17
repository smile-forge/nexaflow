using Avalonia.Platform;
using Nexaflow.Fonts;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Icons;
using SkiaSharp;

namespace Nexaflow.Tests.Visuals.Avalonia.Icons;

/// <summary>
/// Every glyph of every face the app ships, its outline read by Nexaflow.Fonts (<see cref="FontOutlines"/>) from the tables Skia holds,
/// is the outline Skia draws it with, to a thousandth of an em: the same contours, each walked along its length in the same steps, a
/// step at least every two thousandths of an em. TrueType faces (Fluent, the maths faces) and a CFF one (Bravura) between them run every
/// path the reader has; where Segoe UI Emoji is installed its glyphs that Skia gives an outline for are held to the same. (Skia's own
/// tight bounds are no oracle: on a quadratic whose control and end meet they leave out points its path passes through.)
/// </summary>
[TestClass]
[CoversNode("fonts-library")]
public class FontOutlinesOracleTests
{
    /// <summary>The size glyphs are compared at: an em of a thousand, so a unit is the thousandth of an em the outlines must agree to.</summary>
    private const float Em = 1000;

    /// <summary>How far two outlines may part, in units at <see cref="Em"/>: a thousandth of an em, with room for float rounding.</summary>
    private const double Tolerance = 1.01;

    /// <summary>The fewest steps a contour is walked in, its points compared at each.</summary>
    private const int Steps = 64;

    /// <summary>The longest step along a contour, in units at <see cref="Em"/>.</summary>
    private const float Stride = 2;

    [TestMethod]
    public void EveryShippedFace_IsOutlinedAsSkiaOutlinesIt() => AvaloniaSession.Run(() =>
    {
        var shelf = new Uri($"avares://{typeof(AvaloniaFonts).Assembly.GetName().Name}/Fonts/");
        var files = AssetLoader.GetAssets(shelf, null)
            .Where(asset => asset.Segments[^1].EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)
                            || asset.Segments[^1].EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
            .ToList();
        CollectionAssert.IsSubsetOf(new[] { "Bravura.otf", "cmr10.ttf", "FluentSystemIcons-Resizable.ttf" }, files.Select(file => file.Segments[^1]).ToList());

        foreach (var file in files)
        {
            using var stream = AssetLoader.Open(file);
            using var typeface = SKTypeface.FromStream(stream);
            Assert.IsNotNull(typeface, $"Skia does not open {file}");

            var (compared, wrong) = Compare(typeface, everyGlyphOutlined: true);
            Assert.IsGreaterThan(0, compared, $"{file}: no glyph was compared");
            Assert.IsEmpty(wrong, $"{file}: {string.Join("; ", wrong.Take(5))}");
        }
    });

    [TestMethod]
    public void TheColourEmojiFace_IsOutlinedAsSkiaOutlinesIt_WhereSkiaGivesAnOutline()
    {
        using var typeface = SKFontManager.Default.MatchFamily("Segoe UI Emoji");
        if (typeface is null || typeface.FamilyName != "Segoe UI Emoji") Assert.Inconclusive("Segoe UI Emoji is not installed");

        var (_, wrong) = Compare(typeface, everyGlyphOutlined: false);
        Assert.IsEmpty(wrong, string.Join("; ", wrong.Take(5)));
    }

    /// <summary>
    /// Each glyph of <paramref name="typeface"/> read and held against Skia's: how many were compared, and what differed. A face whose
    /// every glyph Skia outlines must have each one outlined; a colour face is compared only where Skia gives an outline.
    /// </summary>
    private static (int Compared, List<string> Wrong) Compare(SKTypeface typeface, bool everyGlyphOutlined)
    {
        var outlines = FontOutlines.Read(tag => typeface.TryGetTableData(SfntTags.Of(tag), out var data) ? data : ReadOnlyMemory<byte>.Empty);
        Assert.IsNotNull(outlines, $"{typeface.FamilyName}: its outline tables do not read");

        using var font = new SKFont(typeface, Em) { Hinting = SKFontHinting.None, Subpixel = true, LinearMetrics = true };
        var wrong = new List<string>();
        var compared = 0;
        for (var glyph = 0; glyph < typeface.GlyphCount; glyph++)
        {
            using var skia = font.GetGlyphPath((ushort)glyph) ?? new SKPath();
            using var ours = Path(outlines.Glyph((ushort)glyph));
            if (skia.IsEmpty && !everyGlyphOutlined) continue;

            compared++;
            if (skia.IsEmpty != ours.IsEmpty)
            {
                wrong.Add($"glyph {glyph}: Skia's {(skia.IsEmpty ? "is" : "is not")} empty, ours {(ours.IsEmpty ? "is" : "is not")}");
                continue;
            }
            if (skia.IsEmpty) continue;

            if (Apart(skia, ours) is not { } apart) wrong.Add($"glyph {glyph}: its contours differ in number");
            else if (apart > Tolerance) wrong.Add($"glyph {glyph}: its outline parts from Skia's by {apart / Em:0.####} em");
        }
        return (compared, wrong);
    }

    /// <summary>An outline as a path at <see cref="Em"/>, y down as Skia's are.</summary>
    private static SKPath Path(IReadOnlyList<GlyphContour> contours)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        static SKPoint At(OutlinePoint point) => new((float)(point.X * Em), (float)(-point.Y * Em));

        foreach (var contour in contours)
        {
            path.MoveTo(At(contour.Start));
            foreach (var segment in contour.Segments)
            {
                switch (segment.Kind)
                {
                    case GlyphSegmentKind.Line: path.LineTo(At(segment.First)); break;
                    case GlyphSegmentKind.Quadratic: path.QuadTo(At(segment.First), At(segment.Second)); break;
                    default: path.CubicTo(At(segment.First), At(segment.Second), At(segment.Third)); break;
                }
            }
            path.Close();
        }
        return path;
    }

    /// <summary>
    /// The farthest the two outlines come apart, in units: each pair of contours walked along its length in at least <see cref="Steps"/>
    /// steps, none longer than <see cref="Stride"/>, their points compared at each; null where one has a contour the other does not. A
    /// contour of no length is passed over in both.
    /// </summary>
    private static double? Apart(SKPath skia, SKPath ours)
    {
    using var theirs = new SKPathMeasure(skia, forceClosed: true);
    using var mine = new SKPathMeasure(ours, forceClosed: true);
    var farthest = 0.0;
    while (true)
        {
        var steps = Math.Max(Steps, (int)Math.Ceiling(Math.Max(theirs.Length, mine.Length) / Stride));
        for (var step = 0; step <= steps; step++)
            {
            theirs.GetPosition(theirs.Length * step / steps, out var a);
            mine.GetPosition(mine.Length * step / steps, out var b);
            farthest = Math.Max(farthest, SKPoint.Distance(a, b));
            }

            var (more, alsoMore) = (theirs.NextContour(), mine.NextContour());
            if (more != alsoMore) return null;
            if (!more) return farthest;
        }
    }
}
