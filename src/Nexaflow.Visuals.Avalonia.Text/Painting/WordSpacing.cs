using Avalonia.Media.TextFormatting;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A line justified as WPF justifies one: the room it falls short of its width by shared out among the spaces between its words — not
/// the spaces it ends with — each made that much wider. Asked before anything has read the line's glyph runs, which are made from its
/// shaped glyphs the first time they are read.
/// </summary>
internal sealed class WordSpacing(double width) : JustificationProperties
{
    public override double Width => width;

    public override void Justify(TextLine textLine)
    {
        var spare = width - textLine.Width;
        if (spare <= 0) return;

        var runs = new List<ShapedTextRun>();
        foreach (var run in textLine.TextRuns)
            if (run is ShapedTextRun shaped) runs.Add(shaped);

        // The spaces that count: every one between words, so none after the last word.
        var spaces = new List<(ShapedBuffer Buffer, int Glyph)>();
        var trailing = new List<(ShapedBuffer Buffer, int Glyph)>();

        foreach (var run in runs)
        {
            var buffer = run.ShapedBuffer;
            var text = buffer.Text.Span;
            var start = int.MaxValue;
            for (var glyph = 0; glyph < buffer.Length; glyph++) start = Math.Min(start, buffer[glyph].GlyphCluster);

            for (var glyph = 0; glyph < buffer.Length; glyph++)
            {
                var at = buffer[glyph].GlyphCluster - start;
                if ((uint)at >= (uint)text.Length) continue;

                if (char.IsWhiteSpace(text[at]) && text[at] is not ('\n' or '\r'))
                    trailing.Add((buffer, glyph));
                else if (trailing.Count > 0)
                {
                    spaces.AddRange(trailing);
                    trailing.Clear();
                }
            }
        }

        if (spaces.Count == 0) return;

        var each = spare / spaces.Count;
        foreach (var (buffer, glyph) in spaces)
        {
            var info = buffer[glyph];
            buffer[glyph] = new GlyphInfo(info.GlyphIndex, info.GlyphCluster, info.GlyphAdvance + each, info.GlyphOffset);
        }
    }
}
