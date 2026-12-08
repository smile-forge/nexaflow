using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Nexaflow.Terminal;

namespace Nexaflow.Visuals.Avalonia.Terminal;

/// <summary>
/// One <see cref="TerminalLine"/> ready to draw: the backgrounds its runs paint, its characters as glyph runs — each in its run's brush,
/// every glyph one cell wide whatever face it came from — and the lines under, through and over them. Laid from the line's own origin,
/// so it is drawn wherever the line comes to stand, and kept for as long as the line is the same object.
/// </summary>
internal sealed class ShapedTerminalLine : IDisposable
{
    public List<(Rect Box, IBrush Brush)> Backgrounds { get; } = [];

    public List<(GlyphRun Run, IBrush Brush)> Glyphs { get; } = [];

    public List<(Point From, Point To, IBrush Brush)> Strokes { get; } = [];

    public void Dispose()
    {
        foreach (var (run, _) in Glyphs) run.Dispose();
        Glyphs.Clear();
    }
}

/// <summary>
/// How a terminal's characters are set: one family at one size, in its regular, bold, italic and bold italic faces, every cell the width of
/// the regular face's <c>M</c> and every line its line spacing, rounded up to a whole unit so backgrounds meet. A character the face lacks
/// is set in the face the system finds for it — once per character — and still takes its cell, so the grid never drifts. A surrogate pair
/// is one character over two cells, as a terminal shows a wide one.
/// </summary>
internal sealed class TerminalShaper
{
    private readonly FontFamily _family;
    private readonly double _size;
    private readonly GlyphTypeface[] _faces = new GlyphTypeface[4];
    private readonly Dictionary<(int Codepoint, int Face), (GlyphTypeface Face, ushort Glyph)> _fallbacks = [];

    public TerminalShaper(FontFamily family, double size)
    {
        _family = family;
        _size   = size;
        for (int face = 0; face < 4; face++)
            _faces[face] = Load(family, Weight(face), Slant(face)) ?? Load(family, FontWeight.Normal, FontStyle.Normal)
                           ?? Load(FontFamily.Default, Weight(face), Slant(face))!;

        var regular = _faces[0];
        var metrics = regular.Metrics;
        double scale = size / metrics.DesignEmHeight;
        ushort em = regular.CharacterToGlyphMap.TryGetGlyph('M', out var m) ? m : (ushort)0;
        CellWidth = regular.TryGetHorizontalGlyphAdvance(em, out var advance) && advance > 0 ? advance * scale : size * 0.6;

        double ascent  = Math.Abs(metrics.Ascent) * scale;
        double descent = Math.Abs(metrics.Descent) * scale;
        double spacing = Math.Max(metrics.LineSpacing * scale, ascent + descent);
        LineHeight = Math.Ceiling(spacing);
        Baseline   = Math.Round(ascent + ((LineHeight - ascent - descent) / 2));

        UnderlineAt    = Baseline + Math.Max(1, Math.Abs(metrics.UnderlinePosition) * scale);
        StrikeAt       = Baseline - Math.Max(1, Math.Abs(metrics.StrikethroughPosition) * scale);
        StrokeWidth    = Math.Max(1, metrics.UnderlineThickness * scale);
    }

    public FontFamily Family => _family;

    public double Size => _size;

    /// <summary>The width of one cell.</summary>
    public double CellWidth { get; }

    /// <summary>The height of one line.</summary>
    public double LineHeight { get; }

    /// <summary>Where the baseline stands, down from the line's top.</summary>
    public double Baseline { get; }

    public double UnderlineAt { get; }

    public double StrikeAt { get; }

    public double StrokeWidth { get; }

    /// <summary><paramref name="line"/> laid for drawing in <paramref name="inks"/>.</summary>
    public ShapedTerminalLine Shape(TerminalLine line, TerminalInks inks)
    {
        var shaped = new ShapedTerminalLine();
        var text   = line.Text;
        foreach (var run in line.Runs)
        {
            var style = run.Style;
            double x  = run.Start * CellWidth;
            double width = run.Length * CellWidth;

            if (inks.Background(style) is { } behind) shaped.Backgrounds.Add((new Rect(x, 0, width, LineHeight), behind));
            if (style.Has(TerminalAttributes.Hidden)) continue;

            var ink = inks.Foreground(style);
            Glyphs(shaped, text, run, FaceOf(style), ink);

            if (style.Has(TerminalAttributes.Underline))
                shaped.Strokes.Add((new Point(x, UnderlineAt), new Point(x + width, UnderlineAt), ink));
            if (style.Has(TerminalAttributes.Strikethrough))
                shaped.Strokes.Add((new Point(x, StrikeAt), new Point(x + width, StrikeAt), ink));
            if (style.Has(TerminalAttributes.Overline))
                shaped.Strokes.Add((new Point(x, StrokeWidth / 2), new Point(x + width, StrokeWidth / 2), ink));
        }
        return shaped;
    }

    /// <summary>One character alone, at the origin, in <paramref name="style"/>'s face — the cell the cursor stands on, drawn over its
    /// block.</summary>
    public GlyphRun? Cell(char character, TerminalStyle style)
    {
        if (character is '\0' or ' ' || char.IsSurrogate(character)) return null;
        var (face, glyph) = GlyphOf(character, FaceOf(style));
        return new GlyphRun(face, _size, ReadOnlyMemory<char>.Empty, [new GlyphInfo(glyph, 0, CellWidth, default)], new Point(0, Baseline));
    }

    /// <summary>The run's characters as glyph runs, a new one wherever the face changes; blanks are only advanced over.</summary>
    private void Glyphs(ShapedTerminalLine shaped, string text, TerminalRun run, int face, IBrush ink)
    {
        GlyphTypeface? current = null;
        var glyphs = new List<GlyphInfo>();
        double start = 0;

        for (int at = run.Start; at < run.End && at < text.Length; at++)
        {
            char ch = text[at];
            int cells = 1;
            int codepoint = ch;
            if (char.IsHighSurrogate(ch) && at + 1 < text.Length && char.IsLowSurrogate(text[at + 1]))
            {
                codepoint = char.ConvertToUtf32(ch, text[at + 1]);
                cells = 2;
            }
            else if (char.IsSurrogate(ch) || ch == ' ')
            {
                Flush();
                continue;
            }

            var (typeface, glyph) = GlyphOf(codepoint, face);
            if (!ReferenceEquals(typeface, current)) Flush();
            if (glyphs.Count == 0)
            {
                current = typeface;
                start   = at * CellWidth;
            }
            glyphs.Add(new GlyphInfo(glyph, at - run.Start, cells * CellWidth, default));
            at += cells - 1;

            // A blank cell inside the run breaks it, so a glyph always stands in its own cell.
            if (cells == 2) Flush();
        }
        Flush();

        void Flush()
        {
            if (glyphs.Count == 0 || current is null) return;
            shaped.Glyphs.Add((new GlyphRun(current, _size, ReadOnlyMemory<char>.Empty, [.. glyphs], new Point(start, Baseline)), ink));
            glyphs.Clear();
            current = null;
        }
    }

    /// <summary>The face and glyph <paramref name="codepoint"/> is set in: the asked face's own, else the face the system finds for it.</summary>
    private (GlyphTypeface Face, ushort Glyph) GlyphOf(int codepoint, int face)
    {
        var own = _faces[face];
        if (own.CharacterToGlyphMap.TryGetGlyph(codepoint, out var glyph)) return (own, glyph);
        if (_fallbacks.TryGetValue((codepoint, face), out var found)) return found;

        found = (own, 0);
        if (FontManager.Current.TryMatchCharacter(codepoint, Slant(face), Weight(face), FontStretch.Normal, _family,
                                                  CultureInfo.CurrentUICulture, out var typeface)
            && FontManager.Current.TryGetGlyphTypeface(typeface, out var other)
            && other.CharacterToGlyphMap.TryGetGlyph(codepoint, out var otherGlyph))
            found = (other, otherGlyph);

        if (_fallbacks.Count > 4096) _fallbacks.Clear();
        return _fallbacks[(codepoint, face)] = found;
    }

    private static int FaceOf(TerminalStyle style)
        => (style.Has(TerminalAttributes.Bold) ? 1 : 0) + (style.Has(TerminalAttributes.Italic) ? 2 : 0);

    private static FontWeight Weight(int face) => (face & 1) != 0 ? FontWeight.Bold : FontWeight.Normal;

    private static FontStyle Slant(int face) => (face & 2) != 0 ? FontStyle.Italic : FontStyle.Normal;

    private static GlyphTypeface? Load(FontFamily family, FontWeight weight, FontStyle style)
        => FontManager.Current.TryGetGlyphTypeface(new Typeface(family, style, weight), out var face) ? face : null;
}
