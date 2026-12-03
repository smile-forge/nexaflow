using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;
using UglyToad.PdfPig.Core;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>A glyph's outline as PdfPig reads it — subpaths of moves, lines, curves and closes — written into the engine's <see cref="PdfContour"/>.</summary>
internal static class PdfSubpathWriting
{
    /// <summary><paramref name="path"/> carried by <paramref name="through"/>, as a contour.</summary>
    public static PdfContour Contour(IReadOnlyList<PdfSubpath> path, LayoutMatrix through)
    {
        var writer = new PdfContour.Writer();
        Write(path, writer, through);
        return writer.Take();
    }

    /// <summary><paramref name="path"/> carried by <paramref name="through"/>, written on into <paramref name="into"/>.</summary>
    public static void Write(IReadOnlyList<PdfSubpath> path, PdfContour.Writer into, LayoutMatrix through)
    {
        foreach (var subpath in path)
        {
            foreach (var command in subpath.Commands)
            {
                switch (command)
                {
                    case PdfSubpath.Move move:
                        var start = At(through, move.Location);
                        into.MoveTo(start.X, start.Y);
                        break;
                    case PdfSubpath.Line line:
                        var to = At(through, line.To);
                        into.LineTo(to.X, to.Y);
                        break;
                    case PdfSubpath.CubicBezierCurve cubic:
                        var (first, second, end) = (At(through, cubic.FirstControlPoint), At(through, cubic.SecondControlPoint), At(through, cubic.EndPoint));
                        into.CubicTo(first.X, first.Y, second.X, second.Y, end.X, end.Y);
                        break;
                    case PdfSubpath.QuadraticBezierCurve quadratic:
                        var (control, reached) = (At(through, quadratic.ControlPoint), At(through, quadratic.EndPoint));
                        into.QuadraticTo(control.X, control.Y, reached.X, reached.Y);
                        break;
                    case PdfSubpath.Close:
                        into.Close();
                        break;
                }
            }
        }
    }

    private static LayoutPoint At(LayoutMatrix through, PdfPoint point) => through.Transform(new LayoutPoint(point.X, point.Y));
}
