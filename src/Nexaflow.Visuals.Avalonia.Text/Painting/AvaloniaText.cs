using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Media.TextFormatting.Unicode;
using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A run of words Avalonia set, and a run of words a renderer-free layout holds — one object, set as WPF sets a formatted text.
///
/// <para>
/// <strong>Avalonia shapes; the lines break and stand where WPF's do.</strong> Avalonia's type engine shapes the words and breaks them
/// into lines over the room the run is given, between words. A word wider than that room is set on a line of its own and cut short with
/// an ellipsis, as WPF sets it — Avalonia would break the word itself — so every line break is found against the run's own break
/// opportunities. The lines are then stacked by WPF's measures: each as tall as its faces' Windows ascent and descent, its baseline at
/// their ascent (<see cref="FaceTables"/>), and its ink measured from the glyphs' own outlines (<see cref="GlyphOutlines.Ink"/>). So a
/// document is as tall here as there, and every letter sits on the same line.
/// </para>
/// <para>
/// <strong>Drawn by itself.</strong> Its glyph runs are drawn in whatever ink the mark asks for, and its rules — under, through and
/// dotted — from its faces' own measures, so drawing it in another colour sets nothing again, and its words are never shaped twice.
/// </para>
/// <para>
/// Everything it works out is worked out when first asked and kept until it is given other room or another alignment.
/// </para>
/// </summary>
public sealed class AvaloniaText : IShapedText
{
    /// <summary>What a word too wide for its room is cut short with.</summary>
    private const string Ellipsis = "…";

    private readonly AvaloniaFace _face;
    private readonly double _size;
    private readonly AvaloniaInk _ink;
    private readonly TextLines _lines;
    private readonly AvaloniaInk? _dots;
    private readonly IReadOnlyList<(int Start, int Length, AvaloniaFace Face)> _faces;
    private readonly CultureInfo _culture;

    /// <summary>Room added after each letter (<see cref="ILayoutMedium.Shape"/>).</summary>
    private readonly double _letterSpacing;

    /// <summary>The font features it is shaped with, as Avalonia is told them — null for the font's own.</summary>
    private readonly FontFeatureCollection? _features;

    private double _room = double.PositiveInfinity;
    private LayoutAlign _align = LayoutAlign.Left;
    private Laying? _set;
    private LayoutRect[]? _letters;
    private int[]? _breaks;

    /// <param name="faces">Stretches set in a face of their own, from where each starts and for how many characters.</param>
    public AvaloniaText(string text, AvaloniaFace face, double size, AvaloniaInk ink, TextLines lines, AvaloniaInk? dots,
                        IReadOnlyList<(int Start, int Length, AvaloniaFace Face)>? faces, CultureInfo culture, double letterSpacing = 0,
                        LayoutFontFeatures features = LayoutFontFeatures.FontsOwn)
    {
        _letterSpacing = letterSpacing;
        _features = AvaloniaLine.Features(features);
        Text = text;
        _face = face;
        _size = size;
        _ink = ink;
        _lines = lines;
        _dots = dots;
        _faces = faces ?? [];
        _culture = culture;
    }

    public string Text { get; }

    /// <summary>The face the run is set in, but for its stretches set in faces of their own.</summary>
    public AvaloniaFace Face => _face;

    /// <summary>The size it is set at.</summary>
    public double Size => _size;

    public double Width => Set.Width;

    public double WidthWithSpace => Set.WidthWithSpace;

    public double Height => Set.Height;

    public double Baseline => Set.Lines.Length > 0 ? Set.Lines[0].Baseline : 0;

    /// <inheritdoc/>
    /// <remarks>As WPF's: from the topmost drawn pixel to the bottommost, nothing where nothing is drawn.</remarks>
    public double Extent => Set.InkBottom - Set.InkTop;

    /// <inheritdoc/>
    /// <remarks>As WPF's: how far the ink reaches past the run's foot — the whole height short of it where nothing is drawn.</remarks>
    public double Overhang => Set.InkBottom - Set.Height;

    public double Room => _room;

    public LayoutAlign Align => _align;

    /// <inheritdoc/>
    /// <remarks>As WPF's: a word wider than the room the run is broken to fit, which is set on a line of its own cut short with an ellipsis.</remarks>
    public bool CutShort => double.IsFinite(_room) && Set.CutShort;

    public void Bound(double room, LayoutAlign align)
    {
        var most = double.IsFinite(room) ? Math.Max(1, room) : _room;
        if (most == _room && align == _align) return;

        (_room, _align) = (most, align);
        (_set, _letters) = (null, null);
    }

    public LayoutRect Covers(LayoutPoint at, int from, int count)
    {
        var covered = LayoutRect.Empty;
        foreach (var box in Boxes(from, count)) covered = LayoutRect.Union(covered, box);

        return covered.IsEmpty ? covered : LayoutRect.Offset(covered, at.X, at.Y);
    }

    /// <inheritdoc/>
    /// <remarks>Every letter is worked out the first time one is asked for, and again only once the run is given other room or alignment.</remarks>
    public LayoutRect LetterAt(int index)
    {
        if ((uint)index >= (uint)Text.Length) return LayoutRect.Empty;

        if (_letters is null)
        {
            var letters = new LayoutRect[Text.Length];
            for (var letter = 0; letter < letters.Length; letter++) letters[letter] = Covers(default, letter, 1);
            _letters = letters;
        }

        return _letters[index];
    }

    /// <summary>
    /// A box round each line a stretch of the run covers, measured from the run's top left. Letters a word cut short does not show stand
    /// where its ellipsis does, no wider than nothing, as WPF stands them — and a stretch running from what is shown into what is not
    /// covers the ellipsis standing for it.
    /// </summary>
    internal IEnumerable<LayoutRect> Boxes(int from, int count)
    {
        if (count <= 0) yield break;

        var end = from + count;
        foreach (var line in Set.Lines)
        {
            var first = Math.Max(from, line.Start);
            var last = Math.Min(end, line.End);
            if (last <= first) continue;

            var shown = Math.Min(last, line.Kept);
            if (shown > first)
                foreach (var bounds in line.Line.GetTextBounds(first, shown - first))
                {
                    var box = bounds.Rectangle;
                    if (box.Width < 0) continue;

                    yield return new LayoutRect(box.X + line.Shift, line.Top, box.Width, line.Height);
                }

            if (last > line.Kept)
            {
                var cut = line.Line.GetDistanceFromCharacterHit(new CharacterHit(line.Kept));
                var ellipsis = first < line.Kept ? Math.Max(0, line.Line.Start + line.Line.WidthIncludingTrailingWhitespace - cut) : 0;

                yield return new LayoutRect(cut + line.Shift, line.Top, ellipsis, line.Height);
            }
        }
    }

    /// <summary>
    /// Draws the run with its top left at <paramref name="at"/>, in <paramref name="ink"/>: each glyph run as <paramref name="letters"/> draw
    /// letters, placed where Avalonia would draw it, and its rules — and says how far what it drew reaches, where it is <paramref name="measuring"/>
    /// it: each glyph run's box and each rule.
    /// </summary>
    internal SKRect Draw(SKCanvas canvas, SKPaint paint, LayoutPoint at, AvaloniaInk ink, PaintedLetters letters, bool measuring)
    {
        var reached = SKRect.Empty;

        foreach (var line in Set.Lines)
        {
            var x = at.X + line.Line.Start + line.Shift;
            var baseline = at.Y + line.Top + line.Baseline;

            // By place, not by enumerator: the runs are a list behind an interface, whose enumerator is made anew for every line painted.
            var runs = line.Line.TextRuns;
            for (var each = 0; each < runs.Count; each++)
            {
                if (runs[each] is not ShapedTextRun shaped) continue;

                // Where Avalonia draws a glyph run: its baseline origin, in a frame moved so that origin's height is the line's baseline.
                var glyphs = shaped.GlyphRun;
                var top = baseline - glyphs.BaselineOrigin.Y;
                var bounds = glyphs.Bounds;
                var area = SKRect.Create((float)(x + bounds.X), (float)(top + bounds.Y), (float)bounds.Width, (float)bounds.Height);

                if (letters.Blob(glyphs) is { } blob && Filling(paint, ink, area))
                {
                    if (letters.WordGreys) paint.MaskFilter = PaintedLetters.WordLevels;
                    canvas.DrawText(blob, (float)(x + glyphs.BaselineOrigin.X), (float)baseline, paint);
                    if (measuring) reached = Joined(reached, area);
                }

                if (_lines != TextLines.None) reached = Joined(reached, Rules(canvas, paint, shaped, x, baseline, ink));

                x += shaped.Size.Width;
            }
        }

        return reached;
    }

    /// <summary>
    /// The rules drawn through and under one shaped run, at the place and thickness its face's tables say — strike, then underline,
    /// then dots a little below the underline, as a document's builder asks for them — and how far they reach.
    /// </summary>
    private SKRect Rules(SKCanvas canvas, SKPaint paint, ShapedTextRun run, double x, double baseline, AvaloniaInk ink)
    {
        var tables = run.Properties.Typeface.GlyphTypeface is { } typeface ? FaceTables.Of(typeface) : null;
        var size = run.Properties.FontRenderingEmSize;
        var width = run.Size.Width;
        var reached = SKRect.Empty;

        if (_lines.HasFlag(TextLines.Through))
        {
            var (position, thickness) = tables is { } strike ? (strike.StrikeoutPosition, strike.StrikeoutThickness) : (0.25, 0.05);
            reached = Joined(reached, Rule(canvas, paint, ink, x, baseline - (position * size), width, Math.Max(thickness * size, 1)));
        }

        if (_lines.HasFlag(TextLines.Under))
        {
            var (position, thickness) = tables is { } under ? (under.UnderlinePosition, under.UnderlineThickness) : (-0.1, 0.05);
            reached = Joined(reached, Rule(canvas, paint, ink, x, baseline - (position * size), width, Math.Max(thickness * size, 1)));
        }

        if (_lines.HasFlag(TextLines.Dotted) && _dots is { } dots)
        {
            var position = tables?.UnderlinePosition ?? -0.1;
            var y = (float)(baseline - (position * size) + DotsBelow);
            var area = SKRect.Create((float)x, y - 0.5f, (float)width, 1);
            if (Filling(paint, dots, area))
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 1;
                paint.PathEffect = Dots;
                canvas.DrawLine((float)x, y, (float)(x + width), y, paint);
                reached = Joined(reached, area);
            }
        }

        return reached;
    }

    /// <summary>How far below the underline a rule of dots is set, so it reads as a hint rather than as a link.</summary>
    private const double DotsBelow = 2;

    /// <summary>A rule <paramref name="thickness"/> thick about <paramref name="centre"/>, filled in <paramref name="ink"/>; how far it reaches.</summary>
    private static SKRect Rule(SKCanvas canvas, SKPaint paint, AvaloniaInk ink, double x, double centre, double width, double thickness)
    {
        var area = SKRect.Create((float)x, (float)(centre - (thickness / 2)), (float)width, (float)thickness);
        if (!Filling(paint, ink, area)) return SKRect.Empty;

        canvas.DrawRect(area, paint);
        return area;
    }

    /// <summary>Readies <paramref name="paint"/> to fill <paramref name="target"/> with <paramref name="ink"/>, smoothed; false where it paints nothing there.</summary>
    private static bool Filling(SKPaint paint, AvaloniaInk ink, SKRect target)
    {
        paint.Reset();
        paint.IsAntialias = true;
        return ink.Paint.Into(paint, target);
    }

    /// <summary><paramref name="area"/> taken into <paramref name="reached"/>, an empty one adding nothing.</summary>
    private static SKRect Joined(SKRect reached, SKRect area)
    {
        if (area.IsEmpty) return reached;
        if (reached.IsEmpty) return area;

        reached.Union(area);
        return reached;
    }

    /// <summary>How a rule of dots is broken: a dot, then a gap twice as long, a pixel each.</summary>
    private static readonly SKPathEffect Dots = SKPathEffect.CreateDash([1, 2], 0);

    /// <summary>The outline of every letter of the run, with its top left at <paramref name="origin"/> — or null where it has none.</summary>
    internal SKPath? Outline(LayoutPoint origin)
    {
        var outline = new SKPath();

        foreach (var line in Set.Lines)
        {
            var x = origin.X + line.Line.Start + line.Shift;
            var baseline = origin.Y + line.Top + line.Baseline;

            foreach (var run in line.Line.TextRuns)
            {
                if (run is not ShapedTextRun shaped) continue;

                GlyphOutlines.Into(outline, shaped.GlyphRun, x, baseline);
                x += shaped.Size.Width;
            }
        }

        if (!outline.IsEmpty) return outline;

        outline.Dispose();
        return null;
    }

    private Laying Set => _set ??= Laid();

    /// <summary>The run set for the room and alignment it has now, and every measure of it worked out.</summary>
    private Laying Laid()
    {
        var lines = Lines(_room, _align);

        var stood = new StoodLine[lines.Count];
        var (top, width, withSpace, cut) = (0.0, 0.0, 0.0, false);
        var (inkTop, inkBottom, inked) = (double.PositiveInfinity, double.NegativeInfinity, false);

        for (var at = 0; at < lines.Count; at++)
        {
            var (line, start, end, kept) = lines[at];
            var (ascent, descent) = Measures(start, end);
            stood[at] = new StoodLine(line, start, end, kept, top, ascent, ascent + descent);

            width = Math.Max(width, line.Width);
            withSpace = Math.Max(withSpace, line.WidthIncludingTrailingWhitespace);
            cut |= kept < end;

            if (Ink(line) is { } ink)
            {
                (inkTop, inkBottom, inked) = (Math.Min(inkTop, top + ascent - ink.Above), Math.Max(inkBottom, top + ascent + ink.Below), true);
            }

            top += ascent + descent;
        }

        if (!inked) (inkTop, inkBottom) = (0, 0);

        // A run set in room stands each line by its letters, as WPF does: the spaces after its last word hang past the room's edge rather
        // than holding the words off it — which Avalonia does for a line set to the right, and not for one set in the middle.
        if (double.IsFinite(_room) && _align is LayoutAlign.Right or LayoutAlign.Centre)
            for (var at = 0; at < stood.Length; at++)
            {
                var line = stood[at].Line;
                var start = _align == LayoutAlign.Right ? _room - line.Width : (_room - line.Width) / 2;
                stood[at] = stood[at] with { Shift = start - line.Start };
            }

        // A run set in no room has its lines aligned in the widest of them, as WPF aligns a formatted text with no width of its own.
        if (!double.IsFinite(_room) && _align != LayoutAlign.Left && stood.Length > 1)
            for (var at = 0; at < stood.Length; at++)
            {
                var spare = width - stood[at].Line.Width;
                var shift = _align == LayoutAlign.Right ? spare : _align == LayoutAlign.Centre ? spare / 2 : 0;
                stood[at] = stood[at] with { Shift = shift };
            }

        return new Laying(stood, top, width, withSpace, inkTop, inkBottom, cut);
    }

    /// <summary>
    /// The run broken into lines for <paramref name="room"/>: Avalonia breaks each between words, and where it found no word to break
    /// after and broke one instead, the word is set on its line whole — to the run's next break opportunity — and cut short to the room
    /// with an ellipsis, as WPF sets it. Each line with the stretch of the run it holds, and whether it is a word cut short.
    /// </summary>
    private List<(TextLine Line, int Start, int End, int Kept)> Lines(double room, LayoutAlign align)
    {
        var lines = new List<(TextLine Line, int Start, int End, int Kept)>();
        if (Text.Length == 0) return lines;

        var setting = Setting(_face);
        var stretches = FacedStretches.Of(Text, Stretches(setting));
        var source = new RunSource(Text, stretches);
        var bounded = double.IsFinite(room);
        var width = bounded ? room : double.PositiveInfinity;
        var paragraph = new LineSetting(setting, Alignment(align), bounded ? TextWrapping.Wrap : TextWrapping.NoWrap, _letterSpacing);
        var unbroken = new LineSetting(setting, Alignment(align), TextWrapping.NoWrap, _letterSpacing);

        TextLineBreak? previous = null;

        for (var index = 0; index < Text.Length;)
        {
            var line = TextFormatter.Current.FormatLine(source, index, width, paragraph, previous);
            if (line is null) break;

            var end = Math.Min(Text.Length, index + Math.Max(1, line.Length));
            var kept = end;

            if (bounded && end < Text.Length && Hung(line, index, end, width, stretches, unbroken) is { } hung)
            {
                line.Dispose();
                (line, end, kept) = (hung.Line, hung.End, hung.End);
                previous = null;
            }
            else if (bounded && end < Text.Length && !Breaks(end))
            {
                // Avalonia broke inside a word: the line ends at the last place before it that a line may, or — where the word is the line's
                // first, too wide for the room — the word is set whole on a line of its own, and cut short.
                line.Dispose();
                var back = LastBreak(index, end);
                end = back > index ? back : NextBreak(index);
                line = TextFormatter.Current.FormatLine(new RunSource(Text, stretches, end), index, width, unbroken, null)
                       ?? throw new InvalidOperationException("a word set to nothing");
                kept = end;
                if (line.Width > width + 0.01) line = Shortened(line, index, end, width, setting, out kept);
                previous = null;
            }
            else
            {
                previous = line.TextLineBreak;
            }

            lines.Add((line, index, end, kept));
            index = end;
        }

        if (align == LayoutAlign.Justify && bounded)
            for (var at = 0; at < lines.Count - 1; at++)
                if (!EndsParagraph(lines[at].End) && lines[at].Kept == lines[at].End) lines[at].Line.Justify(new WordSpacing(width));

        return lines;
    }

    /// <summary>
    /// The line from <paramref name="index"/> set to the furthest place it may end whose letters fit <paramref name="room"/>, where that is past
    /// <paramref name="end"/> — or null where Avalonia's end stands. Avalonia counts the spaces after a line's last word into its width, so it
    /// moves a word that fits on to the next line, or breaks it, where only the spaces after it do not; those spaces hang past the room
    /// instead, as WPF and typesetting hang them. A place is only tried where the words up to it, by their remembered widths, could fit, so a
    /// line Avalonia ended well is set no second time.
    /// </summary>
    private (TextLine Line, int End)? Hung(TextLine line, int index, int end, double room, FacedStretches stretches, LineSetting unbroken)
    {
        if (Text[end - 1] is '\n' or '\r') return null;

        var measure = TextWidths.Set(_face, _size);
        var slack = _size / 4;
        (TextLine Line, int End)? hung = null;
        var (reach, from) = (line.WidthIncludingTrailingWhitespace, end);

        for (var next = Breaks(end) ? NextBreak(end) : NextBreak(end - 1); next > from && next <= Text.Length; next = NextBreak(next))
        {
            // A stretch between two places a line may end holds a line end only as its last character, which ends the line there.
            if (reach + measure.Of(Text.AsSpan(from, next - from)).Width > room + slack) break;

            var tried = TextFormatter.Current.FormatLine(new RunSource(Text, stretches, next), index, room, unbroken, null);
            if (tried is null) break;

            if (tried.Width > room)
            {
                tried.Dispose();
                break;
            }

            hung?.Line.Dispose();
            hung = (tried, next);
            (reach, from) = (tried.WidthIncludingTrailingWhitespace, next);

            if (next >= Text.Length || Text[next - 1] is '\n' or '\r') break;
        }

        return hung;
    }

    /// <summary>The last place after <paramref name="index"/> and before <paramref name="end"/> a line may end, or <paramref name="index"/> where there is none.</summary>
    private int LastBreak(int index, int end)
    {
        var found = Array.BinarySearch(Opportunities, end);
        var at = (found >= 0 ? found : ~found) - 1;

        return at >= 0 && Opportunities[at] > index ? Opportunities[at] : index;
    }

    /// <summary>
    /// A word too wide for its room cut short with an ellipsis, as WPF cuts one: as many of its letters as the room holds, the ellipsis after
    /// them — and never fewer than its first, past the room where it must be, so a word cut short still says how it starts.
    /// <paramref name="kept"/> is where the letters it shows end.
    /// </summary>
    private TextLine Shortened(TextLine line, int start, int end, double width, TextRunProperties setting, out int kept)
    {
        double Along(int at) => line.GetDistanceFromCharacterHit(new CharacterHit(at)) - line.GetDistanceFromCharacterHit(new CharacterHit(start));

        var ellipsis = TextWidths.Set(_face, _size).Of(Ellipsis).Advance;
        kept = start + Math.Max(1, StringInfo.GetNextTextElementLength(Text.AsSpan(start, end - start)));
        var room = Math.Max(width, Along(kept) + ellipsis);

        for (var next = kept; next < end;)
        {
            next += Math.Max(1, StringInfo.GetNextTextElementLength(Text.AsSpan(next, end - next)));
            if (Along(next) + ellipsis > room) break;
            kept = next;
        }

        return line.Collapse(new TextTrailingCharacterEllipsis(Ellipsis, room, setting, FlowDirection.LeftToRight));
    }

    /// <summary>Whether a line may end before <paramref name="at"/>: a break opportunity of the run, or just after one of its line ends.</summary>
    private bool Breaks(int at) => Array.BinarySearch(Opportunities, at) >= 0 || (at > 0 && Text[at - 1] is '\n' or '\r');

    /// <summary>The first place after <paramref name="from"/> a line may end, or the run's end.</summary>
    private int NextBreak(int from)
    {
        var found = Array.BinarySearch(Opportunities, from + 1);
        var at = found >= 0 ? found : ~found;

        return at < Opportunities.Length ? Opportunities[at] : Text.Length;
    }

    /// <summary>Where the run may be broken into lines, by Unicode's line breaking rules — found once.</summary>
    private int[] Opportunities
    {
        get
        {
            if (_breaks is { } known) return known;

            var found = new List<int>();
            var breaking = new LineBreakEnumerator(Text.AsSpan());
            while (breaking.MoveNext(out var opportunity)) found.Add(opportunity.PositionWrap);

            return _breaks = [.. found];
        }
    }

    /// <summary>Whether a line ending at <paramref name="end"/> ends where its paragraph does — a line WPF never stretches to justify it.</summary>
    private bool EndsParagraph(int end) => end >= Text.Length || (end > 0 && Text[end - 1] is '\n' or '\r');

    /// <summary>Where each face the run is set in starts, the run's own first.</summary>
    private List<(int Start, TextRunProperties Setting)> Stretches(TextRunProperties own)
    {
        var stretches = new List<(int Start, TextRunProperties Setting)> { (0, own) };
        if (_faces.Count == 0) return stretches;

        var at = 0;
        foreach (var (start, length, face) in _faces.OrderBy(stretch => stretch.Start))
        {
            if (length <= 0 || start < at || start >= Text.Length) continue;

            if (start > at && stretches[^1].Start != at) stretches.Add((at, own));
            if (stretches[^1].Start == start) stretches[^1] = (start, Setting(face));
            else stretches.Add((start, Setting(face)));

            at = Math.Min(Text.Length, start + length);
            if (at < Text.Length) stretches.Add((at, own));
        }

        return stretches;
    }

    private TextRunProperties Setting(AvaloniaFace face) =>
        new GenericTextRunProperties(face.Typeface, _size, null, null, null, BaselineAlignment.Baseline, _culture, _features);

    /// <summary>
    /// How far above and below its baseline a line holding <paramref name="from"/> to <paramref name="to"/> reaches, as WPF stands it: the
    /// most any face it is set in reaches, by that face's Windows ascent and descent — the faces asked for, whatever face the shaper fell
    /// back on for a letter one of them lacks.
    /// </summary>
    private (double Ascent, double Descent) Measures(int from, int to)
    {
        var (ascent, descent) = Measure(_face);
        if (_faces.Count == 0) return (ascent, descent);

        foreach (var (start, length, face) in _faces)
        {
            if (start >= to || start + length <= from) continue;

            var (above, below) = Measure(face);
            (ascent, descent) = (Math.Max(ascent, above), Math.Max(descent, below));
        }

        return (ascent, descent);
    }

    private (double Ascent, double Descent) Measure(AvaloniaFace face) =>
        face.Tables is { } tables ? (tables.Ascent * _size, tables.Descent * _size) : (_size * 0.9, _size * 0.25);

    /// <summary>
    /// How far a line's ink reaches above and below its baseline once drawn — its glyphs' own outlines and the pixel smoothing their edges
    /// touches — or null where it draws nothing.
    /// </summary>
    private static (double Above, double Below)? Ink(TextLine line)
    {
        (double Above, double Below)? reach = null;
        var runs = line.TextRuns;
        for (var each = 0; each < runs.Count; each++)
        {
            if (runs[each] is not ShapedTextRun shaped || GlyphOutlines.Ink(shaped.GlyphRun) is not { } ink) continue;

            var smoothed = GlyphOutlines.Smoothed(shaped.GlyphRun.FontRenderingEmSize);
            var (above, below) = (smoothed - ink.Top, ink.Bottom + smoothed);
            reach = reach is { } known ? (Math.Max(known.Above, above), Math.Max(known.Below, below)) : (above, below);
        }

        return reach;
    }

    private static TextAlignment Alignment(LayoutAlign align) => align switch
    {
        LayoutAlign.Right => TextAlignment.Right,
        LayoutAlign.Centre => TextAlignment.Center,
        LayoutAlign.Justify => TextAlignment.Justify,
        _ => TextAlignment.Left,
    };

    /// <summary>
    /// One line of the run, where it stands: the stretch of the run it holds, its top, its baseline below that, how tall it is, and how far
    /// its alignment moves it.
    /// </summary>
    private readonly record struct StoodLine(TextLine Line, int Start, int End, int Kept, double Top, double Baseline, double Height, double Shift = 0);

    /// <summary>The run as it is set for one room and alignment.</summary>
    private sealed record Laying(StoodLine[] Lines, double Height, double Width, double WidthWithSpace, double InkTop, double InkBottom, bool CutShort);
}
