using System.Globalization;
using System.Text;
using Nexaflow.Fonts;

namespace Nexaflow.Tests.Components.Fonts;

/// <summary>An outline written out in a face's units — M, L, Q, C and Z, as a path is — so a test states the outline it expects.</summary>
internal static class OutlineText
{
    public static string Of(IReadOnlyList<GlyphContour> contours, int unitsPerEm = 1000)
    {
        var text = new StringBuilder();
        foreach (var contour in contours)
        {
            if (text.Length > 0) text.Append(' ');
            text.Append("M").Append(Point(contour.Start, unitsPerEm));
            foreach (var segment in contour.Segments)
            {
                text.Append(segment.Kind switch
                {
                    GlyphSegmentKind.Line => $" L{Point(segment.First, unitsPerEm)}",
                    GlyphSegmentKind.Quadratic => $" Q{Point(segment.First, unitsPerEm)} {Point(segment.Second, unitsPerEm)}",
                    _ => $" C{Point(segment.First, unitsPerEm)} {Point(segment.Second, unitsPerEm)} {Point(segment.Third, unitsPerEm)}",
                });
            }
            text.Append(" Z");
        }
        return text.ToString();
    }

    private static string Point(OutlinePoint point, int unitsPerEm) =>
        string.Create(CultureInfo.InvariantCulture, $"{Units(point.X, unitsPerEm)},{Units(point.Y, unitsPerEm)}");

    private static string Units(double em, int unitsPerEm) =>
        Math.Round(em * unitsPerEm, 3).ToString("0.###", CultureInfo.InvariantCulture);
}
