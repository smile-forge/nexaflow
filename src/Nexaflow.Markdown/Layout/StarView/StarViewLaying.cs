using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Layout.StarView;

/// <summary>
/// A StarView metafile — the picture LibreOffice keeps standing for a chart, a formula or another object it embeds — laid as the marks it
/// draws, so whatever shows a document's pictures draws it as it draws anything laid: at any size, as sharp as the device it lands on.
/// </summary>
public static class StarViewPictures
{
    /// <summary>Whether <paramref name="bytes"/> are a StarView metafile.</summary>
    public static bool Names(ReadOnlySpan<byte> bytes) => StarViewReader.Names(bytes);

    /// <summary>
    /// The metafile <paramref name="bytes"/> hold, laid with <paramref name="medium"/> in device-independent pixels from its own top left
    /// corner, with how wide and tall it says it is — or null where they are not one.
    /// </summary>
    public static (LayoutTree Tree, double Width, double Height)? Laid(ILayoutMedium medium, byte[] bytes) =>
        StarViewReader.Read(bytes) is { } picture ? new StarViewLaying(medium, picture).Lay() : null;
}

/// <summary>
/// Plays a metafile's actions into marks, keeping the drawing state they change as VCL keeps it — the line, fill and text colours, the font,
/// where words stand by the point given, the map mode and the clip — and what a push keeps until its pop.
/// </summary>
internal sealed class StarViewLaying(ILayoutMedium medium, StarViewPicture picture)
{
    private const double DipsPerMillimetre = 96 / 25.4;

    /// <summary>What a push keeps of the state, by the flags VCL names each part with.</summary>
    private const int KeepsLine = 0x1, KeepsFill = 0x2, KeepsFont = 0x4, KeepsText = 0x8, KeepsMap = 0x10, KeepsClip = 0x20, KeepsAlign = 0x100;

    private sealed record State(uint? Line, uint? Fill, uint Text, int Align, StarViewMapMode Map, StarViewFont Font, LayoutRect? Clip);

    // Black lines and words on white, as a device starts: a colour's top byte is how transparent it is, nought for not at all.
    private State _state = new(0x000000u, 0xFFFFFFu, 0x000000u, 0, picture.MapMode, StarViewFont.Usual, null);
    private readonly Stack<(int Kept, State Was)> _kept = [];
    private readonly LayoutBuilder _into = new(medium);

    public (LayoutTree Tree, double Width, double Height) Lay()
    {
        var map = picture.MapMode;
        var width = Math.Max(Length(picture.Width, map, across: true), 1);
        var height = Math.Max(Length(picture.Height, map, across: false), 1);

        _into.Open("svm-picture", stops: LayoutStops.None, paints: new LayoutPaint(Clip: medium.Rectangle(new LayoutRect(0, 0, width, height))));
        foreach (var action in picture.Actions) Act(action);
        _into.Covers(new LayoutRect(0, 0, width, height));
        _into.Close();

        return (_into.Seal(), width, height);
    }

    private void Act(StarViewAction action)
    {
        switch (action)
        {
            case StarViewLineColour line: _state = _state with { Line = line.Colour }; break;
            case StarViewFillColour fill: _state = _state with { Fill = fill.Colour }; break;
            case StarViewTextColour text: _state = _state with { Text = text.Colour }; break;
            case StarViewTextAlign align: _state = _state with { Align = align.Align }; break;
            case StarViewSetFont font: _state = _state with { Font = font.Font }; break;
            case StarViewSetMapMode map: _state = _state with { Map = Mapped(map.MapMode) }; break;
            case StarViewPush push: _kept.Push((push.Kept, _state)); break;
            case StarViewPop when _kept.TryPop(out var kept): _state = Restored(kept.Kept, kept.Was); break;
            case StarViewClip clip: _state = _state with { Clip = Clipped(clip) }; break;
            case StarViewLined lined: Lined(lined); break;
            case StarViewFilled filled: Filled(filled); break;
            case StarViewWords words: Worded(words); break;
            case StarViewBitmap bitmap: Bitmapped(bitmap); break;
        }
    }

    /// <summary>The state a pop puts back: what the push kept, as it was then, and the rest as it is now.</summary>
    private State Restored(int kept, State was) => new(
        (kept & KeepsLine) != 0 ? was.Line : _state.Line,
        (kept & KeepsFill) != 0 ? was.Fill : _state.Fill,
        (kept & KeepsText) != 0 ? was.Text : _state.Text,
        (kept & KeepsAlign) != 0 ? was.Align : _state.Align,
        (kept & KeepsMap) != 0 ? was.Map : _state.Map,
        (kept & KeepsFont) != 0 ? was.Font : _state.Font,
        (kept & KeepsClip) != 0 ? was.Clip : _state.Clip);

    /// <summary>A map mode set: as it says, or — relative — the one before it, scaled and moved by it.</summary>
    private StarViewMapMode Mapped(StarViewMapMode map) =>
        map.Unit != StarViewMapMode.Relative ? map
        : _state.Map with
        {
            ScaleX = _state.Map.ScaleX * map.ScaleX,
            ScaleY = _state.Map.ScaleY * map.ScaleY,
            Origin = new StarViewPoint(_state.Map.Origin.X + map.Origin.X, _state.Map.Origin.Y + map.Origin.Y),
        };

    private LayoutRect? Clipped(StarViewClip clip)
    {
        if (clip.From is not { } from || clip.To is not { } to) return null;

        var (a, b) = (Point(from), Point(to));
        var box = new LayoutRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));

        if (!clip.Intersect || _state.Clip is not { } now) return box;

        var left = Math.Max(box.X, now.X);
        var top = Math.Max(box.Y, now.Y);
        return new LayoutRect(left, top, Math.Max(0, Math.Min(box.Right, now.Right) - left), Math.Max(0, Math.Min(box.Bottom, now.Bottom) - top));
    }

    // ── Drawing ─────────────────────────────────────────────────────────────

    private void Lined(StarViewLined lined)
    {
        if (_state.Line is not { } colour || lined.Line.Style == StarViewLine.None || lined.Points.Count < 2) return;

        var outline = Outline(lined.Points, lined.Flags, closed: false);
        Draw(new GeometryMark(outline, null, Stroke(colour, lined.Line)));
    }

    private void Filled(StarViewFilled filled)
    {
        var fill = _state.Fill is { } paint ? Ink(paint, filled.Transparence) : null;
        var line = _state.Line is { } edge && filled.Transparence == 0 ? Stroke(edge, StarViewLine.Hair) : null;
        if (fill is null && line is null) return;

        LayoutShape shape;
        if (filled.Shape != StarViewShape.Points)
        {
            var (from, to) = (Point(filled.Figures[0].Points[0]), Point(filled.Figures[0].Points[1]));
            var box = new LayoutRect(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y), Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));

            shape = filled.Shape == StarViewShape.Ellipse
                ? medium.Ellipse(box)
                : medium.Rectangle(box, Length(filled.RoundX, _state.Map, across: true), Length(filled.RoundY, _state.Map, across: false));
        }
        else
        {
            var figures = filled.Figures.Where(figure => figure.Points.Count > 1).Select(figure => Outline(figure.Points, figure.Flags, closed: true)).ToList();
            if (figures.Count == 0) return;

            shape = figures.Count == 1 ? figures[0] : medium.Group(figures);
        }

        Draw(new GeometryMark(shape, fill, line));
    }

    private void Worded(StarViewWords words)
    {
        var said = words.Said.Replace("\u0001", string.Empty, StringComparison.Ordinal);
        if (said.Trim().Length == 0) return;

        var font = _state.Font;
        var size = Math.Max(Length(font.Height, _state.Map, across: false), 1);
        var face = medium.Face(font.Family, font.FaceWeight, font.Italic);
        var ink = Ink(_state.Text, 0);
        var glyphs = medium.Shape(said, face, size, ink);

        // Stretched — or set character by character, which the metafile gives — to the width it was set at.
        var wanted = words.Width is { } stretched ? Length(stretched, _state.Map, across: true)
            : words.Ends is { Count: > 0 } ends ? Length(ends[^1], _state.Map, across: true)
            : glyphs.Width;
        var widen = glyphs.Width > 0 && wanted > 0 ? wanted / glyphs.Width : 1;

        var at = Point(words.At);
        var top = _state.Align switch
        {
            1 => -glyphs.Baseline,
            2 => -glyphs.Height,
            _ => 0,
        };

        // Turned by the font's orientation, tenths of a degree counter-clockwise, about the point the words are given at.
        var turns = new List<LayoutTurn>();
        if (font.Orientation != 0) turns.Add(medium.Rotation(-font.Orientation / 10.0, at));
        if (Math.Abs(widen - 1) > 0.02) turns.Add(medium.Turn(new LayoutMatrix(widen, 0, 0, 1, at.X - (at.X * widen), 0)));

        Clipping();
        if (turns.Count > 0) _into.Open("svm-words", stops: LayoutStops.None, paints: new LayoutPaint(turns));
        _into.Draw(new TextMark(glyphs, new LayoutPoint(at.X, at.Y + top), ink));
        if (turns.Count > 0) _into.Close();
        Unclipping();
    }

    /// <summary>A bitmap drawn into its rectangle, as the medium reads a BMP file's bytes; nothing where it reads none.</summary>
    private void Bitmapped(StarViewBitmap bitmap)
    {
        var (from, size) = (Point(bitmap.At), Point(new StarViewPoint(bitmap.At.X + bitmap.Size.X, bitmap.At.Y + bitmap.Size.Y)));
        var box = new LayoutRect(Math.Min(from.X, size.X), Math.Min(from.Y, size.Y), Math.Abs(size.X - from.X), Math.Abs(size.Y - from.Y));
        if (box.Width <= 0 || box.Height <= 0 || medium.Decoded(new EmbeddedPicture("image/bmp", bitmap.Bmp, null, null), 12) is not { } decoded) return;

        Draw(new PictureMark(decoded, box));
    }

    private void Draw(LayoutMark mark)
    {
        Clipping();
        _into.Draw(mark);
        Unclipping();
    }

    private void Clipping()
    {
        if (_state.Clip is { } clip) _into.Open("svm-clip", stops: LayoutStops.None, paints: new LayoutPaint(Clip: medium.Rectangle(clip)));
    }

    private void Unclipping()
    {
        if (_state.Clip is not null) _into.Close();
    }

    /// <summary>A figure through <paramref name="points"/>: straight from one to the next, or curved where two control points stand between.</summary>
    private LayoutShape Outline(IReadOnlyList<StarViewPoint> points, IReadOnlyList<byte>? flags, bool closed)
    {
        const byte Control = 2;

        var outline = medium.Outline();
        outline.Begin(Point(points[0]), filled: closed, closed: closed);

        for (var at = 1; at < points.Count; at++)
        {
            if (flags is not null && at + 2 < points.Count && flags[at] == Control && flags[at + 1] == Control)
            {
                outline.BezierTo(Point(points[at]), Point(points[at + 1]), Point(points[at + 2]));
                at += 2;
                continue;
            }

            outline.LineTo(Point(points[at]));
        }

        return outline.Close();
    }

    // ── Units ───────────────────────────────────────────────────────────────

    /// <summary>A point in the metafile's units as it stands in the picture, in device-independent pixels.</summary>
    private LayoutPoint Point(StarViewPoint point)
    {
        var map = _state.Map;
        return new LayoutPoint((point.X + map.Origin.X) * map.ScaleX * map.Millimetres * DipsPerMillimetre,
                               (point.Y + map.Origin.Y) * map.ScaleY * map.Millimetres * DipsPerMillimetre);
    }

    /// <summary>A length in <paramref name="map"/>'s units, in device-independent pixels.</summary>
    private static double Length(int length, StarViewMapMode map, bool across) =>
        Math.Abs(length * (across ? map.ScaleX : map.ScaleY) * map.Millimetres * DipsPerMillimetre);

    private LayoutStroke Stroke(uint colour, StarViewLine line) =>
        medium.Stroke(Ink(colour, 0), Math.Max(Length(line.Width, _state.Map, across: true), 0.75),
                      line.Style == StarViewLine.Dash ? [4, 3] : default);

    /// <summary>
    /// A colour as a metafile writes one — its top byte how transparent it is, nought for not at all — and as much more transparent again as
    /// <paramref name="transparence"/> per cent.
    /// </summary>
    private LayoutInk Ink(uint colour, int transparence)
    {
        var opacity = (255 - (int)(colour >> 24)) * (100 - Math.Clamp(transparence, 0, 100)) / 100;
        return medium.Ink(new LayoutColor((byte)opacity, (byte)(colour >> 16), (byte)(colour >> 8), (byte)colour));
    }
}
