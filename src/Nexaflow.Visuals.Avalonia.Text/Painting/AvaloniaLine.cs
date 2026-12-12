using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>One line set by Avalonia's type engine, unbroken, asked where its letters stand — as tall as WPF stands a line of its face.</summary>
internal sealed class AvaloniaLine : ShapedLine
{
    private readonly TextLine _line;
    private readonly double _height;

    /// <summary>How many letters the line holds.</summary>
    private readonly int _length;

    public AvaloniaLine(string line, AvaloniaFace face, double size)
    {
        var setting = Run(face, size);
        _length = line.Length;
        _line = TextFormatter.Current.FormatLine(new RunSource(line, FacedStretches.Of(line, [(0, setting)])), 0, double.PositiveInfinity,
                                                 new LineSetting(setting, TextAlignment.Left, TextWrapping.NoWrap), null)
                ?? throw new InvalidOperationException("a line set to nothing");
        _height = face.Tables is { } tables ? tables.LineSpacing * size : _line.Height;
    }

    public override double Height => _height;

    /// <summary>
    /// Every letter's box, from one walk along the line's runs: each glyph's advance credited to the letter its cluster starts at — counted from
    /// where its run stands in the line, since a run's clusters count from its own first letter — a letter set in several glyphs standing over all of
    /// them, one set in none of its own (a ligature's second letter, a mark set with its base) standing over its cluster's, a run not shaped into
    /// glyphs (a tab) standing over the letters it holds, and a letter that takes no room left empty, as one drawing nothing is. The line is set
    /// unbroken from one run of text read left to right, so its runs stand in the order of its letters.
    /// </summary>
    public override IReadOnlyList<LayoutRect> Letters()
    {
        var letters = new LayoutRect[_length];
        Array.Fill(letters, LayoutRect.Empty);
        var starts = new bool[_length];
        var x = _line.Start;
        var at = 0;

        foreach (var run in _line.TextRuns)
        {
            if (run is ShapedTextRun shaped)
            {
                var first = int.MaxValue;
                foreach (var glyph in shaped.ShapedBuffer) first = Math.Min(first, glyph.GlyphCluster);

                foreach (var glyph in shaped.ShapedBuffer)
                {
                    var letter = at + glyph.GlyphCluster - first;
                    var advance = glyph.GlyphAdvance;
                    if (letter >= 0 && letter < _length)
                    {
                        starts[letter] = true;
                        if (advance > 0)
                        {
                            var box = new LayoutRect(x, 0, advance, _height);
                            letters[letter] = letters[letter].IsEmpty ? box : LayoutRect.Union(letters[letter], box);
                        }
                    }

                    x += advance;
                }
            }
            else if (run is DrawableTextRun drawn)
            {
                var width = drawn.Size.Width;
                for (var inside = at; inside < at + run.Length && inside < _length; inside++)
                {
                    starts[inside] = true;
                    if (width > 0) letters[inside] = new LayoutRect(x, 0, width, _height);
                }

                x += width;
            }

            at += run.Length;
        }

        // A letter its cluster's first letter was set for stands where that letter does.
        for (var letter = 1; letter < _length; letter++)
            if (!starts[letter]) letters[letter] = letters[letter - 1];

        return letters;
    }

    public override void Dispose() => _line.Dispose();

    /// <summary>How a line's characters are set: one face, one size, in no colour of their own — only where they stand is asked.</summary>
    internal static TextRunProperties Run(AvaloniaFace face, double size) =>
        new GenericTextRunProperties(face.Typeface, size, null, Brushes.Black, null, BaselineAlignment.Baseline, CultureInfo.CurrentCulture, null);
}

/// <summary>Words measured by the same cache every Avalonia builder measures words by.</summary>
internal sealed class AvaloniaMeasure(TextWidths.In widths) : TextMeasure
{
    public override (double Width, double Advance) Of(ReadOnlySpan<char> text) => widths.Of(text);
}
