using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// An icon's glyph laid out and painted the one way the icon controls draw it: set as text in its family
/// (<see cref="IconFonts.FamilyFor"/>), so it takes the room its text would, and painted either <see cref="IconInk.Tinted"/> — the
/// glyph's outline filled with the brush, which is how WPF draws every glyph, a colour font's included — or in the face's own
/// colours. The layout and the outline are kept until the glyph, its family or its size changes, so a redraw is a fill.
/// <para>
/// The outline is each shaped run's, in the face the run landed in: Skia's path for it; or — for a colour face, whose glyphs Skia
/// gives no path — the font's own outline, read from its glyf or CFF table (<see cref="FontProgramOutlines"/>); or, where the face
/// holds no outline at all, the run's text set in the bundled monochrome emoji face (<see cref="IconFonts.MonochromeEmoji"/>). No
/// system is asked which: Segoe UI Emoji answers at the second, a bitmap face such as Noto Color Emoji or Apple's at the third.
/// </para>
/// </summary>
internal sealed class IconGlyphPainter
{
    private string? _glyph;
    private Typeface _face;
    private double _size;
    private FlowDirection _flow;
    private TextLayout? _layout;
    private Geometry? _outline;
    private TextLayout? _coloured;
    private IBrush? _colouredWith;

    /// <summary>The glyph set as text: what it measures and where it is drawn from.</summary>
    public TextLayout Layout(string glyph, FontFamily family, double size, FlowDirection flow)
    {
        var face = new Typeface(family);
        if (_layout is null || glyph != _glyph || !face.Equals(_face) || size != _size || flow != _flow)
        {
            (_glyph, _face, _size, _flow) = (glyph, face, size, flow);
            _layout   = new TextLayout(glyph, face, size, Brushes.Black, flowDirection: flow);
            _outline  = null;
            _coloured = null;
        }
        return _layout;
    }

    /// <summary>Paints the glyph last laid out (<see cref="Layout"/>) with its top-left at <paramref name="origin"/>.</summary>
    public void Paint(DrawingContext context, Point origin, IBrush? brush, IconInk ink)
    {
        var layout = _layout ?? throw new InvalidOperationException("A glyph is painted after it is laid out.");
        if (brush is null) return;

        if (ink == IconInk.Colour)
        {
            if (_coloured is null || !ReferenceEquals(brush, _colouredWith))
            {
                _coloured     = new TextLayout(_glyph, _face, _size, brush, flowDirection: _flow);
                _colouredWith = brush;
            }
            _coloured.Draw(context, origin);
            return;
        }

        _outline ??= Outline(layout);
        using (context.PushTransform(Matrix.CreateTranslation(origin.X, origin.Y)))
            context.DrawGeometry(brush, null, _outline);
    }

    /// <summary>Every run's glyphs as outlines, placed where the layout sets them.</summary>
    private static Geometry Outline(TextLayout layout)
    {
    var outline = new GeometryGroup { FillRule = FillRule.NonZero };
    var top = 0.0;
    foreach (var line in layout.TextLines)
    {
    var x = line.Start;
    foreach (var run in line.TextRuns)
    {
    if (run is ShapedTextRun shaped)
    {
    var glyphs   = shaped.GlyphRun;
    var baseline = top + line.Baseline;
    if (Drawn(glyphs, x, baseline) is { } drawn) outline.Children.Add(drawn);
    else if (FontProgramOutlines.Of(glyphs, x, baseline) is { } read) outline.Children.Add(read);
    else if (Monochrome(shaped, x, baseline) is { } monochrome) outline.Children.Add(monochrome);
    }
    if (run is DrawableTextRun drawable) x += drawable.Size.Width;
    }
    top += line.Height;
    }
    return outline;
    }

    /// <summary>Skia's outline of <paramref name="glyphs"/>, its baseline at (<paramref name="x"/>, <paramref name="baseline"/>); null where it gives none.</summary>
    private static Geometry? Drawn(GlyphRun glyphs, double x, double baseline)
    {
    var drawn = glyphs.BuildGeometry();
    if (drawn.Bounds.Width <= 0 || drawn.Bounds.Height <= 0) return null;

    drawn.Transform = new TranslateTransform(x, baseline - glyphs.BaselineOrigin.Y);
    return drawn;
    }

    /// <summary>
    /// <paramref name="run"/>'s text set in the monochrome emoji face at the run's size, its baseline on the run's at <paramref name="x"/>;
    /// null where that face draws none of it either.
    /// </summary>
    private static Geometry? Monochrome(ShapedTextRun run, double x, double baseline)
    {
    var layout  = new TextLayout(run.Text.ToString(), new Typeface(IconFonts.MonochromeEmoji), run.GlyphRun.FontRenderingEmSize, Brushes.Black);
    var outline = new GeometryGroup { FillRule = FillRule.NonZero };
    foreach (var line in layout.TextLines)
    {
    var left = x + line.Start;
    foreach (var set in line.TextRuns)
    {
    if (set is ShapedTextRun shaped && Drawn(shaped.GlyphRun, left, baseline) is { } drawn) outline.Children.Add(drawn);
    if (set is DrawableTextRun drawable) left += drawable.Size.Width;
    }
    }
    return outline.Children.Count > 0 ? outline : null;
    }
}
