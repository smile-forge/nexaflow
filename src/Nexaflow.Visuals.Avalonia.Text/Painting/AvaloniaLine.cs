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

    /// <summary>The line's letters.</summary>
    private readonly string _text;

    public AvaloniaLine(string line, AvaloniaFace face, double size)
    {
        var setting = Run(face, size);
        (_text, _length) = (line, line.Length);
        _line = TextFormatter.Current.FormatLine(new RunSource(line, FacedStretches.Of(line, [(0, setting)])), 0, double.PositiveInfinity,
                                                 new LineSetting(setting, TextAlignment.Left, TextWrapping.NoWrap), null)
                ?? throw new InvalidOperationException("a line set to nothing");
        _height = face.Tables is { } tables ? tables.LineSpacing * size : _line.Height;
    }

    public override double Height => _height;

    /// <summary>
    /// Every letter's box, from one walk along the line's runs: each glyph's advance credited to the letter its cluster starts at — counted from
    /// where its run's text stands in the line, since a run's clusters count from its own first letter — a letter set in several glyphs standing
    /// over all of them, one set in none of its own (a ligature's second letter, a mark set with its base) standing over its cluster's, a run not
    /// shaped into glyphs (a tab) standing over the letters it holds, and a letter that takes no room — in a glyph of no width, in a run drawing
    /// nothing at all, or a control character the engine folded into a cluster — left empty, as one drawing nothing is. The
    /// runs stand in the order they are seen, which for text read right to left is not the order of its letters, so where each run's letters
    /// begin is read from its text, a piece of the line's own.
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
            var from = FirstLetter(run, at);
            if (run is ShapedTextRun shaped)
            {
                var first = int.MaxValue;
                foreach (var glyph in shaped.ShapedBuffer) first = Math.Min(first, glyph.GlyphCluster);

                foreach (var glyph in shaped.ShapedBuffer)
                {
                    var letter = from + glyph.GlyphCluster - first;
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
                for (var inside = from; inside < from + run.Length && inside < _length; inside++)
                {
                    starts[inside] = true;
                    if (width > 0) letters[inside] = new LayoutRect(x, 0, width, _height);
                }

                x += width;
            }
            else
            {
                // A run the engine neither shaped nor draws — control characters it sets nothing for — holds letters that take no room.
                for (var inside = from; inside < from + run.Length && inside < _length; inside++) starts[inside] = true;
            }

            at += run.Length;
        }

        // A letter its cluster's first letter was set for stands where that letter does — but a control character, folded into a cluster by
        // the engine though it draws nothing, takes no room.
        for (var letter = 1; letter < _length; letter++)
            if (!starts[letter]) letters[letter] = char.IsControl(_text[letter]) ? LayoutRect.Empty : letters[letter - 1];

        return letters;
    }

    /// <summary>
    /// Where in the line <paramref name="run"/>'s letters begin: where its text — a piece of the line's own string — stands in it; or, for a run
    /// holding no text of the line's, <paramref name="counted"/>, the letters of the runs before it.
    /// </summary>
    private static int FirstLetter(TextRun run, int counted) =>
        System.Runtime.InteropServices.MemoryMarshal.TryGetString(run.Text, out _, out var start, out _) ? start : counted;

    public override void Dispose() => _line.Dispose();

    /// <summary>How a line's characters are set: one face, one size, in no colour of their own — only where they stand is asked.</summary>
    internal static TextRunProperties Run(AvaloniaFace face, double size, LayoutFontFeatures features = LayoutFontFeatures.FontsOwn) =>
        new GenericTextRunProperties(face.Typeface, size, null, Brushes.Black, null, BaselineAlignment.Baseline, CultureInfo.CurrentCulture, Features(features));

    /// <summary>
    /// What Avalonia is told of <paramref name="features"/>: each a font turns on of itself and that is not wanted, turned off, and each wanted
    /// that it does not, turned on — nothing at all for the font's own. One collection for each, shared by every run shaped with it.
    /// </summary>
    internal static FontFeatureCollection? Features(LayoutFontFeatures features) =>
        features == LayoutFontFeatures.FontsOwn ? null : Told.GetOrAdd(features, static wanted =>
        {
            var told = new FontFeatureCollection();
            foreach (var (feature, tag) in Tags)
            {
                var on = wanted.HasFlag(feature);
                if (on != LayoutFontFeatures.FontsOwn.HasFlag(feature)) told.Add(new FontFeature { Tag = tag, Value = on ? 1 : 0 });
            }

            return told;
        });

    private static readonly (LayoutFontFeatures Feature, string Tag)[] Tags =
    [
        (LayoutFontFeatures.Kerning, "kern"), (LayoutFontFeatures.StandardLigatures, "liga"), (LayoutFontFeatures.ContextualLigatures, "clig"),
        (LayoutFontFeatures.DiscretionalLigatures, "dlig"), (LayoutFontFeatures.HistoricalLigatures, "hlig"), (LayoutFontFeatures.ContextualAlternates, "calt"),
    ];

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<LayoutFontFeatures, FontFeatureCollection> Told = new();
}

/// <summary>Words measured by the same cache every Avalonia builder measures words by.</summary>
internal sealed class AvaloniaMeasure(TextWidths.In widths) : TextMeasure
{
    public override (double Width, double Advance) Of(ReadOnlySpan<char> text) => widths.Of(text);
}
