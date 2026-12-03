using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// A page's words as a reader reads them (<see cref="IDrawnWords"/>): its glyphs in the order the page sets them, a line wherever one
/// is set off the line before it, and a space wherever the gap before a glyph is wider than letters leave — so a page that places
/// each word by itself, rather than spacing words with a space, still reads as words.
///
/// <para>
/// Only what was written on the page itself is read: a glyph a form the pages share sets stands for no source of this page, so
/// nothing found in it could be shown.
/// </para>
/// </summary>
internal static class PdfPageWords
{
    /// <summary>How far off the line before it, in ems, a glyph has to be set to start a line of its own.</summary>
    private const double OffTheLine = 0.5;

    /// <summary>How wide a gap before a glyph, in ems, reads as a space between words.</summary>
    private const double Spaced = 0.2;

    public static IReadOnlyList<IReadOnlyList<(string Says, SourcePlace From)>> Lines(PdfDrawing content)
    {
        var lines = new List<IReadOnlyList<(string Says, SourcePlace From)>>();
        List<(string Says, SourcePlace From)>? line = null;
        (LayoutPoint End, LayoutVector Along, double Em)? before = null;

        foreach (var text in Texts(content))
        {
            // Vertical writing is read a run at a time, its glyphs one after another down the run.
            if (text.Vertical)
            {
                line = null;
                before = null;
            }

            foreach (var glyph in text.Glyphs)
            {
                var along = glyph.ToPage.Transform(new LayoutVector(1, 0));
                var em = Length(glyph.ToPage.Transform(new LayoutVector(0, 1)));
                if (em <= 0 || Length(along) <= 0) continue;

                var origin = glyph.ToPage.Transform(new LayoutPoint(0, 0));
                var here = (End: glyph.ToPage.Transform(new LayoutPoint(glyph.Advance, 0)), Along: along / Length(along), Em: em);

                if (glyph.Text.Length == 0 || glyph.Written?.Offset is not { } written)
                {
                    before = here;
                    continue;
                }

                var place = new SourcePlace(written + glyph.Spelled.Start, glyph.Spelled.Length);

                if (!text.Vertical && before is { } last && line is not null)
                {
                    var gap = origin - last.End;
                    var size = Math.Max(em, last.Em);
                    var ahead = (gap.X * last.Along.X) + (gap.Y * last.Along.Y);
                    var across = Math.Abs((gap.X * last.Along.Y) - (gap.Y * last.Along.X));

                    if (across > OffTheLine * size || ahead < -size) line = null;
                    else if (ahead > Spaced * size && !char.IsWhiteSpace(glyph.Text[0]) && line is [.., var (said, _)] && !char.IsWhiteSpace(said[^1]))
                        line.Add((" ", place));
                }

                if (line is null)
                {
                    line = [];
                    lines.Add(line);
                }

                line.Add((glyph.Text, place));
                before = here;
            }
        }

        return lines;
    }

    /// <summary>Every run of text the drawing sets, in the order it sets them — but not what a Type 3 glyph draws, which is the glyph's.</summary>
    private static IEnumerable<PdfDrawnText> Texts(PdfDrawing drawing)
    {
        foreach (var drawn in drawing.Children)
        {
            switch (drawn)
            {
                case PdfDrawnText text:
                    yield return text;
                    break;

                case PdfDrawing { Role: not PdfDrawingRole.Glyph } group:
                    foreach (var inner in Texts(group)) yield return inner;
                    break;
            }
        }
    }

    private static double Length(LayoutVector vector) => Math.Sqrt((vector.X * vector.X) + (vector.Y * vector.Y));
}
