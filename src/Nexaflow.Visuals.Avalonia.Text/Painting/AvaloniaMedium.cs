using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Prose;
using Nexaflow.Visuals.Avalonia.Icons;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using SkiaSharp;
using Nexaflow.Markdown.Layout.Maths;
using Nexaflow.Visuals.Avalonia.Text.Fonts;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// Avalonia as a medium a renderer-free layout is made in: every handle a builder holds is Avalonia's own object, or wraps one made
/// once, so measuring and drawing share one shaping and painting converts nothing — and Skia's, where Avalonia keeps what an outline
/// is to itself (<see cref="AvaloniaShape"/>).
///
/// <para>
/// One to a thread, as the WPF medium is: what it keeps — the inks, the faces, the glyphs cut from them — is kept for everything laid
/// on that thread, and nothing it keeps is reached from another without a lock. What it makes is immutable once made, so a layout made
/// on one thread is drawn on another.
/// </para>
/// </summary>
public sealed class AvaloniaMedium : ILayoutMedium, ILayoutFontTables
{
    /// <summary>The medium everything laid on this thread is made in.</summary>
    public static AvaloniaMedium OnThisThread => _onThisThread ??= new AvaloniaMedium();

    [ThreadStatic]
    private static AvaloniaMedium? _onThisThread;

    /// <summary>How many device pixels a unit of the layout is drawn across — one, since a layout is measured where it is shown.</summary>
    public const double Density = 1.0;

    private readonly Dictionary<Color, AvaloniaInk> _inks = [];
    private readonly Dictionary<(string Family, int Weight, bool Italic), AvaloniaFace> _faces = [];
    private readonly Dictionary<string, LayoutFace> _fonts = [];
    private readonly Dictionary<(Typeface Face, int Codepoint, double Size), (AvaloniaShape Outline, double Advance)?> _cuts = [];
    private readonly Dictionary<(AvaloniaInk Ink, double Opacity), AvaloniaInk> _faded = [];

    public LayoutInk Ink(LayoutColor color)
    {
        var avalonia = Color.FromArgb(color.A, color.R, color.G, color.B);
        if (_inks.TryGetValue(avalonia, out var known)) return known;

        return _inks[avalonia] = new AvaloniaInk(new SolidPaint(avalonia, 1), LayoutRect.Empty);
    }

    /// <summary>
    /// An ink for a brush a theme already holds — a colour or a gradient — the same ink each time it is asked for the same brush, since a picture
    /// a piece keeps is kept by the ink it was painted with, and the ink itself for the brush of an ink.
    /// </summary>
    public AvaloniaInk Ink(IBrush brush) => AvaloniaInk.Of(brush);

    public LayoutFace Face(string family, int weight = 400, bool italic = false)
    {
        if (_faces.TryGetValue((family, weight, italic), out var known)) return known;

        return _faces[(family, weight, italic)] =
            new AvaloniaFace(new Typeface(Typefaces.Family(family), italic ? FontStyle.Italic : FontStyle.Normal, (FontWeight)weight, FontStretch.Normal));
    }

    public bool Holds(string family) => SystemFaces.Instance.Holds(family);

    /// <summary>A face for a typeface a theme already holds.</summary>
    public AvaloniaFace Face(Typeface typeface) => new(typeface);

    public IShapedText Shape(string text, LayoutFace face, double size, LayoutInk ink, TextLines lines = TextLines.None, LayoutInk? dots = null,
                             IReadOnlyList<(int Start, int Length, LayoutFace Face)>? faces = null, double letterSpacing = 0,
                             LayoutFontFeatures features = LayoutFontFeatures.FontsOwn) =>
        new AvaloniaText(text, (AvaloniaFace)face, size, (AvaloniaInk)ink, lines, (AvaloniaInk?)dots,
                         faces?.Select(stretch => (stretch.Start, stretch.Length, (AvaloniaFace)stretch.Face)).ToList(), CultureInfo.CurrentCulture, letterSpacing,
                         features);

    /// <summary>The same, said in Avalonia's own terms by something that already holds them.</summary>
    public AvaloniaText Shape(string text, AvaloniaFace face, double size, IBrush ink, TextLines lines = TextLines.None, IBrush? dots = null) =>
        new(text, face, size, AvaloniaInk.Of(ink), lines, dots is null ? null : AvaloniaInk.Of(dots), null, CultureInfo.CurrentCulture);

    public TextMeasure Measuring(LayoutFace face, double size, LayoutFontFeatures features = LayoutFontFeatures.FontsOwn) =>
        new AvaloniaMeasure(TextWidths.Set((AvaloniaFace)face, size, features));

    public ShapedLine Line(string line, LayoutFace face, double size) => new AvaloniaLine(line, (AvaloniaFace)face, size);

    public IShapedGlyphs Glyphs(LayoutFace face, double size, LayoutPoint origin, ushort[] indices, double[] advances, LayoutVector[]? offsets = null)
    {
        var glyphs = ((AvaloniaFace)face).Glyphs ?? throw new InvalidOperationException("a face with no font to place glyphs from");
        return new AvaloniaGlyphs(glyphs, size, origin, indices, advances, offsets);
    }

    /// <summary>The maths and music faces, opened from the resources every Avalonia face the app ships is opened from, once each.</summary>
    public LayoutFace Font(string file)
    {
        if (_fonts.TryGetValue(file, out var known)) return known;

        return _fonts[file] = new AvaloniaFace(AvaloniaFonts.Instance.Face(file), AvaloniaFonts.Instance.Glyphs(file));
    }

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> Table(LayoutFace face, string tag) =>
        face is AvaloniaFace { Tables: { } tables } ? tables.Table(tag) : ReadOnlyMemory<byte>.Empty;

    public IShapedGlyphs? Character(LayoutFace face, char character, double size, LayoutPoint origin)
    {
        var glyphs = ((AvaloniaFace)face).Glyphs;
        if (glyphs is null || !glyphs.CharacterToGlyphMap.TryGetGlyph(character, out var index) || index == 0) return null;

        var advance = glyphs.TryGetHorizontalGlyphAdvance(index, out var designed) ? designed * size / Math.Max(1.0, glyphs.Metrics.DesignEmHeight) : 0;
        return new AvaloniaGlyphs(glyphs, size, origin, [index], [advance], null);
    }

    /// <summary>The ink a letter is set in where only its shape is asked for.</summary>
    private static readonly AvaloniaInk Black = AvaloniaInk.Of(Brushes.Black);

    /// <summary>
    /// Where one letter's ink reaches, as WPF's type engine sets it at a size of one — the box a set letter takes, less the room above
    /// its ink, scaled by the face's line spacing against its baseline as WPF reads both. Set large and scaled down, so the shaper's
    /// rounding at a size of one is never what is read.
    /// </summary>
    public LetterInk Letter(LayoutFace face, char character)
    {
        var avalonia = (AvaloniaFace)face;
        var set = new AvaloniaText(character.ToString(), avalonia, 1, Black, TextLines.None, null, null, CultureInfo.CurrentUICulture);

        var depth = set.Height - set.Baseline + set.Overhang;
        var above = set.Height + set.Overhang - set.Extent;
        var spacing = avalonia.Tables is { Ascent: > 0 } tables ? tables.LineSpacing / tables.Ascent : 1;
        var height = (set.Baseline - above) / spacing;

        return new LetterInk(set.Width, height, depth);
    }

    /// <summary>
    /// A glyph's outline, cut once for each face, glyph and size by setting it from the top of its line and moving it up by its ascent so
    /// its origin is its baseline — then placed by a matrix of its own, the cut shared by every copy.
    /// </summary>
    public LayoutShape? GlyphOutline(LayoutFace face, int codepoint, double size, LayoutPoint baseline) =>
        Cut(face, codepoint, size) is { } cut ? new TransformedShape(cut.Outline, LayoutMatrix.Translation(baseline.X, baseline.Y)) : null;

    public double GlyphAdvance(LayoutFace face, int codepoint, double size) => Cut(face, codepoint, size)?.Advance ?? 0;

    private (AvaloniaShape Outline, double Advance)? Cut(LayoutFace face, int codepoint, double size)
    {
        var avalonia = (AvaloniaFace)face;
        if (_cuts.TryGetValue((avalonia.Typeface, codepoint, size), out var known)) return known;
        if (size <= 0) return null;

        var set = new AvaloniaText(char.ConvertFromUtf32(codepoint), avalonia, size, Black, TextLines.None, null, null, CultureInfo.InvariantCulture);
        var outline = set.Outline(new LayoutPoint(0, -set.Baseline));

        return _cuts[(avalonia.Typeface, codepoint, size)] = outline is null ? null : (AvaloniaShape.Of(outline), set.WidthWithSpace);
    }

    public ShapeBuilder Outline(bool evenOdd = true) => new AvaloniaShapeBuilder(evenOdd);

    public LayoutShape Rectangle(LayoutRect box, double radiusX = 0, double radiusY = 0)
    {
        var path = new SKPath();
        if (box.IsEmpty) return AvaloniaShape.Of(path);

        if (radiusX > 0 || radiusY > 0) path.AddRoundRect(box.ToSkia(), (float)radiusX, (float)radiusY);
        else path.AddRect(box.ToSkia());

        return AvaloniaShape.Of(path);
    }

    public LayoutShape Ellipse(LayoutPoint centre, double radiusX, double radiusY) =>
        Ellipse(new LayoutRect(centre.X - radiusX, centre.Y - radiusY, 2 * radiusX, 2 * radiusY));

    public LayoutShape Ellipse(LayoutRect box)
    {
        var path = new SKPath();
        if (!box.IsEmpty) path.AddOval(box.ToSkia());

        return AvaloniaShape.Of(path);
    }

    public LayoutShape Line(LayoutPoint from, LayoutPoint to)
    {
        var path = new SKPath();
        path.MoveTo(from.ToSkia());
        path.LineTo(to.ToSkia());

        return AvaloniaShape.Of(path);
    }

    public LayoutShape Group(IReadOnlyList<LayoutShape> shapes, bool evenOdd = true) => new GroupShape([.. shapes.Cast<AvaloniaShape>()], evenOdd);

    public LayoutShape Transformed(LayoutShape shape, LayoutMatrix matrix) => new TransformedShape((AvaloniaShape)shape, matrix);

    public LayoutInk Gradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint from, LayoutPoint to) =>
        new AvaloniaInk(new GradientPaint(Stops(stops), 1, GradientSpreadMethod.Pad, null, Drawn,
                                          new RelativePoint(from.X, from.Y, RelativeUnit.Relative), new RelativePoint(to.X, to.Y, RelativeUnit.Relative)),
                        LayoutRect.Empty);

    public LayoutInk LinearGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint from, LayoutPoint to, LayoutMatrix transform) =>
        new AvaloniaInk(new GradientPaint(Stops(stops), 1, GradientSpreadMethod.Pad, Carried(transform), Drawn,
                                          new RelativePoint(from.X, from.Y, RelativeUnit.Absolute), new RelativePoint(to.X, to.Y, RelativeUnit.Absolute)),
                        LayoutRect.Empty);

    /// <summary>
    /// Where the transform of a gradient or a picture an ink is made of carries it about: the origin of where what it fills is drawn, as the
    /// contract measures it — not the box of what it fills.
    /// </summary>
    private static readonly RelativePoint Drawn = new(0, 0, RelativeUnit.Absolute);

    public LayoutInk RadialGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint centre, double radiusX, double radiusY, LayoutPoint focus,
                                    LayoutMatrix transform) =>
        Radial(stops, centre, radiusX, radiusY, focus, transform);

    /// <inheritdoc/>
    /// <remarks>
    /// As the WPF medium draws it: Avalonia's radial gradient runs out from a focus to one ellipse, which is the two circles exactly where
    /// one holds the other — the shape nearly everything is written in: the larger is the ellipse, the smaller's centre the focus, and the
    /// stops moved out to where the smaller's edge falls. Two circles apart are drawn the same way, as near as that comes.
    /// </remarks>
    public LayoutInk RadialGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint fromCentre, double fromRadius, LayoutPoint toCentre,
                                    double toRadius, LayoutMatrix transform)
    {
        var outward = toRadius >= fromRadius;
        var (inner, innerRadius, outer, outerRadius) = outward
            ? (fromCentre, fromRadius, toCentre, toRadius)
            : (toCentre, toRadius, fromCentre, fromRadius);
        if (outerRadius <= 0) return Ink(new LayoutColor(0, 0, 0, 0));

        var start = innerRadius / outerRadius;
        var placed = new List<(LayoutColor Color, double At)>(stops.Count);
        if (outward)
            foreach (var (color, at) in stops) placed.Add((color, start + ((1 - start) * at)));
        else
            for (var at = stops.Count - 1; at >= 0; at--) placed.Add((stops[at].Color, start + ((1 - start) * (1 - stops[at].At))));

        return Radial(placed, outer, outerRadius, outerRadius, inner, transform);
    }

    private static AvaloniaInk Radial(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint centre, double radiusX, double radiusY,
                                      LayoutPoint focus, LayoutMatrix transform) =>
        new(new GradientPaint(Stops(stops), 1, GradientSpreadMethod.Pad, Carried(transform), Drawn,
                              new RelativePoint(centre.X, centre.Y, RelativeUnit.Absolute), new RelativePoint(focus.X, focus.Y, RelativeUnit.Absolute),
                              new RelativeScalar(radiusX, RelativeUnit.Absolute), new RelativeScalar(radiusY, RelativeUnit.Absolute)),
            LayoutRect.Empty);

    private static ImmutableGradientStop[] Stops(IReadOnlyList<(LayoutColor Color, double At)> stops) =>
        [.. stops.Select(stop => new ImmutableGradientStop(stop.At, Color.FromArgb(stop.Color.A, stop.Color.R, stop.Color.G, stop.Color.B)))];

    private static Matrix? Carried(LayoutMatrix transform) => transform.IsIdentity ? null : transform.ToAvalonia();

    public LayoutShape Combine(LayoutShape a, LayoutShape b, ShapeCombine combine) => new CombinedShape((AvaloniaShape)a, (AvaloniaShape)b, combine);

    public LayoutShape Widen(LayoutShape shape, double thickness) =>
        AvaloniaShape.Of(StrokeOutline.Of(((AvaloniaShape)shape).StrokedPath, thickness, null, new StrokeEnds()));

    /// <inheritdoc/>
    public LayoutShape Widen(LayoutShape shape, LayoutStroke stroke) => AvaloniaShape.Of(((AvaloniaStroke)stroke).Outlined(((AvaloniaShape)shape).StrokedPath));

    /// <inheritdoc/>
    /// <remarks>An outline's combination is worked out the first time it is asked about and kept, so resolving one is asking it now.</remarks>
    public LayoutShape Resolved(LayoutShape shape)
    {
        var avalonia = (AvaloniaShape)shape;
        _ = avalonia.Filled;
        _ = avalonia.Bounds;

        return avalonia;
    }

    public LayoutStroke Stroke(LayoutInk? ink, double thickness, ReadOnlySpan<double> dashes = default, StrokeEnds? ends = null) =>
        new AvaloniaStroke((AvaloniaInk?)ink, thickness, dashes.IsEmpty ? null : dashes.ToArray(), ends);

    public LayoutTurn Turn(LayoutMatrix matrix) => new AvaloniaTurn(matrix);

    public LayoutTurn Rotation(double degrees, LayoutPoint about) => new AvaloniaTurn(LayoutMatrix.Rotation(degrees, about.X, about.Y));

    public LayoutGuides Guides(double[] across, double[] down) => new AvaloniaGuides(across, down);

    /// <summary>A picture a host handed over — the same handle each time it is handed the same picture.</summary>
    public LayoutPicture Picture(Bitmap picture) => AvaloniaPicture.Of(picture);

    /// <inheritdoc/>
    public LayoutPicture Picture(LayoutPixels pixels) => new AvaloniaPicture(AvaloniaPicture.Skia(pixels));

    /// <inheritdoc/>
    public LayoutInk PictureInk(LayoutPicture picture, LayoutRect box, LayoutMatrix placement)
    {
        if (box.Width <= 0 || box.Height <= 0) return Ink(new LayoutColor(0, 0, 0, 0));

        var drawn = (AvaloniaPicture)picture;
        // The picture drawn over the box, as a picture is drawn — its edges its own colour to the box's edge — and nothing past the box.
        return new AvaloniaInk(new ShaderPaint(() =>
        {
            var image = drawn.Image;
            using var recorder = new SKPictureRecorder();
            var canvas = recorder.BeginRecording(box.ToSkia());
            using (var paint = new SKPaint { IsAntialias = false })
                canvas.DrawImage(image, new SKRect(0, 0, image.Width, image.Height), box.ToSkia(), Sampled, paint);

            using var stretched = recorder.EndRecording();
            return PictureShader(stretched, SKShaderTileMode.Decal, box.ToSkia(), placement.ToSkia());
        }), LayoutRect.Empty);
    }

    /// <summary>What a picture an ink is made of is sampled with: blended linearly between its samples, as Avalonia samples a bitmap it is told nothing of.</summary>
    private static readonly SKSamplingOptions Sampled = new(SKFilterMode.Linear, SKMipmapMode.None);

    /// <inheritdoc/>
    /// <remarks>
    /// As the WPF medium draws it: where no more than one of a cell's repeats reaches <paramref name="reach"/>, that one is drawn on its
    /// own, as it would be by itself, rather than tiled — a picture repeated 99999 apart so that it shows once is not drawn so small it blurs.
    /// </remarks>
    public LayoutInk TileInk(LayoutPiece cell, LayoutRect cellBox, LayoutVector step, LayoutMatrix placement, LayoutRect reach, LayoutInk? tint = null)
    {
        var stride = new LayoutVector(Math.Abs(step.X), Math.Abs(step.Y));
        if (stride.X <= 0 || stride.Y <= 0) return Ink(new LayoutColor(0, 0, 0, 0));

        var repeats = Repeats(cellBox, stride, placement, reach);
        if (repeats.Count == 0) return Ink(new LayoutColor(0, 0, 0, 0));

        // What one cell keeps of its drawing is its box; the tile is the step, which may be larger (gaps) or smaller (overlap, which a tile
        // cannot show — the overlap is cut).
        var (drawn, reached) = AvaloniaPainter.Recording(cell, cellBox);
        var painted = tint is AvaloniaInk tinting ? Tinted(drawn, reached, tinting.Paint) : drawn;
        var tile = new LayoutRect(cellBox.Left, cellBox.Top, stride.X, stride.Y);

        return new AvaloniaInk(new ShaderPaint(() => repeats.Count == 1
            ? PictureShader(painted, SKShaderTileMode.Decal, cellBox.ToSkia(),
                            SKMatrix.CreateTranslation((float)repeats.Offset.X, (float)repeats.Offset.Y).PostConcat(placement.ToSkia()))
            : PictureShader(painted, SKShaderTileMode.Repeat, tile.ToSkia(), placement.ToSkia())), LayoutRect.Empty);
    }

    /// <summary>A cell in <paramref name="tint"/>: the colour shown wherever it paints, by how much it paints there.</summary>
    private static SKPicture Tinted(SKPicture cell, LayoutRect reached, InkPaint tint)
    {
        if (reached.IsEmpty) return cell;

        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(cell.CullRect);
        canvas.SaveLayer();
        canvas.DrawPicture(cell);

        using var paint = new SKPaint { IsAntialias = true };
        if (!tint.Into(paint, reached.ToSkia())) paint.Color = SKColors.Transparent;
        paint.BlendMode = SKBlendMode.SrcIn;
        canvas.DrawPaint(paint);
        canvas.Restore();

        return recorder.EndRecording();
    }

    /// <summary>
    /// How many of a cell's repeats — <paramref name="bounds"/> moved by whole steps of <paramref name="stride"/>, in the cell's own frame —
    /// reach <paramref name="reach"/> through <paramref name="placement"/>, counted no further than two; and, where it is one, how far that
    /// one is moved.
    /// </summary>
    private static (int Count, LayoutVector Offset) Repeats(LayoutRect bounds, LayoutVector stride, LayoutMatrix placement, LayoutRect reach)
    {
        if (!placement.HasInverse || reach.IsEmpty) return (2, default);

        var within = LayoutRect.Transform(reach, placement.Inverted());

        static (long From, long To) Steps(double cellFrom, double cellTo, double reachFrom, double reachTo, double step) =>
            ((long)Math.Ceiling((reachFrom - cellTo) / step), (long)Math.Floor((reachTo - cellFrom) / step));

        var (fromX, toX) = Steps(bounds.Left, bounds.Right, within.Left, within.Right, stride.X);
        var (fromY, toY) = Steps(bounds.Top, bounds.Bottom, within.Top, within.Bottom, stride.Y);
        var across = Math.Max(0, toX - fromX + 1);
        var down = Math.Max(0, toY - fromY + 1);

        if (across == 0 || down == 0) return (0, default);
        if (across > 1 || down > 1) return (2, default);

        return (1, new LayoutVector(fromX * stride.X, fromY * stride.Y));
    }

    /// <summary>How finely a mask read as levels is sampled, in pixels to a device-independent pixel: twice the layout's, so its soft edges stay clean when it is read close up.</summary>
    private const double MaskResolution = 2;

    /// <summary>The most pixels one mask read as levels is drawn into, however large it is.</summary>
    private const double MaskPixels = 8_000_000;

    /// <inheritdoc/>
    /// <remarks>
    /// As the WPF medium makes it: a mask read as its alpha with nothing to go through is its drawing, whose alpha is what an opacity mask
    /// reads. Read as luminosity, or through a transfer, it is painted into a picture — over its backdrop where it is read as luminosity —
    /// whose alpha is each pixel's level (<see cref="LayoutCompositing.Levels"/>).
    /// </remarks>
    public LayoutInk MaskInk(LayoutPiece drawn, LayoutMaskReads reads, LayoutColor backdrop, byte[]? transfer, LayoutRect reach)
    {
        var (picture, bounds) = AvaloniaPainter.Recording(drawn);
        var outside = LayoutCompositing.Transferred(
            reads == LayoutMaskReads.Luminosity ? LayoutCompositing.Luma(backdrop.R, backdrop.G, backdrop.B) : (byte)0, transfer);

        InkPaint? ink = null;
        if (!bounds.IsEmpty)
        {
            if (reads == LayoutMaskReads.Alpha && transfer is null)
                ink = new ShaderPaint(() => PictureShader(picture, SKShaderTileMode.Decal, bounds.ToSkia(), SKMatrix.Identity));
            else if (LayoutRect.Intersect(bounds, reach) is { IsEmpty: false, Width: > 0, Height: > 0 } shown)
                ink = Around(Levels(picture, shown, reads, backdrop, transfer), shown, outside, reach);
        }

        ink ??= new SolidPaint(Color.FromArgb(outside, 0, 0, 0), 1);

        var covers = reach.IsEmpty ? bounds : reach;
        return new AvaloniaInk(ink, covers);
    }

    /// <summary>A mask's drawing over <paramref name="shown"/> as the levels it masks with: a picture whose alpha is each level.</summary>
    private static SKImage Levels(SKPicture drawing, LayoutRect shown, LayoutMaskReads reads, LayoutColor backdrop, byte[]? transfer)
    {
        var resolution = Math.Min(MaskResolution, Math.Sqrt(MaskPixels / (shown.Width * shown.Height)));
        var width = Math.Max(1, (int)Math.Ceiling(shown.Width * resolution));
        var height = Math.Max(1, (int)Math.Ceiling(shown.Height * resolution));

        var pixels = AvaloniaPainter.Rastered(width, height, canvas =>
        {
            if (reads == LayoutMaskReads.Luminosity) canvas.Clear(new SKColor(backdrop.R, backdrop.G, backdrop.B));

            canvas.Scale((float)resolution);
            canvas.Translate((float)-shown.X, (float)-shown.Y);
            canvas.DrawPicture(drawing);
        });

        return AvaloniaPicture.Skia(new LayoutPixels(LayoutCompositing.Levels(pixels, reads, transfer), width, height, LayoutPixelFormat.Pbgra32));
    }

    /// <summary>
    /// <paramref name="levels"/> drawn over <paramref name="shown"/> as a picture is drawn, and the level <paramref name="outside"/> over the rest
    /// of <paramref name="reach"/> — just the levels where the rest hides everything anyway.
    /// </summary>
    private static InkPaint Around(SKImage levels, LayoutRect shown, byte outside, LayoutRect reach)
    {
        var whole = outside == 0 || reach.IsEmpty ? shown : reach;

        return new ShaderPaint(() =>
        {
            using var recorder = new SKPictureRecorder();
            var canvas = recorder.BeginRecording(whole.ToSkia());

            if (whole != shown)
                using (var level = new SKPaint { Color = new SKColor(0, 0, 0, outside) })
                {
                    canvas.Save();
                    canvas.ClipRect(shown.ToSkia(), SKClipOperation.Difference);
                    canvas.DrawRect(whole.ToSkia(), level);
                    canvas.Restore();
                }

            using (var inner = new SKPaint { IsAntialias = false })
                canvas.DrawImage(levels, new SKRect(0, 0, levels.Width, levels.Height), shown.ToSkia(), Sampled, inner);

            using var drawn = recorder.EndRecording();
            return PictureShader(drawn, SKShaderTileMode.Decal, whole.ToSkia(), SKMatrix.Identity);
        });
    }

    /// <summary>
    /// A shader of <paramref name="picture"/>'s <paramref name="tile"/>, standing where the picture drew it and then carried by
    /// <paramref name="placement"/> — and repeated past it, or nothing past it, as <paramref name="mode"/> says. Skia stands a picture's tile at its
    /// shader's origin, whatever corner of the picture the tile is, so the tile is moved back to where it was drawn first.
    /// </summary>
    private static SKShader PictureShader(SKPicture picture, SKShaderTileMode mode, SKRect tile, SKMatrix placement) =>
        picture.ToShader(mode, mode, SKFilterMode.Linear, SKMatrix.CreateTranslation(tile.Left, tile.Top).PostConcat(placement), tile);

    /// <inheritdoc/>
    public LayoutPicture? Decoded(EmbeddedPicture picture, double textSize) => EmbeddedPictures.Drawn(picture, textSize);

    public LayoutInk Faded(LayoutInk ink, double opacity)
    {
        if (opacity >= 1) return ink;

        var faded = (AvaloniaInk)ink;
        if (_faded.TryGetValue((faded, opacity), out var known)) return known;

        return _faded[(faded, opacity)] = new AvaloniaInk(faded.Paint.Faded(Math.Max(0, opacity)), faded.Reach);
    }

    public LayoutShape? TextOutline(IShapedText text, LayoutPoint origin) =>
        ((AvaloniaText)text).Outline(origin) is { } outline ? AvaloniaShape.Of(outline) : null;

    public LayoutShape? Covering(IShapedText text, LayoutPoint at, int from, int count)
    {
        var path = new SKPath();
        foreach (var box in ((AvaloniaText)text).Boxes(from, count)) path.AddRect(LayoutRect.Offset(box, at.X, at.Y).ToSkia());

        if (!path.IsEmpty) return AvaloniaShape.Of(path);

        path.Dispose();
        return null;
    }

    public IReadOnlyList<LayoutFigure> Flattened(LayoutShape shape, double tolerance) => Flattening.Of(((AvaloniaShape)shape).Path, tolerance);

    /// <inheritdoc/>
    public byte[]? PaintedPng(LayoutPiece laid, LayoutRect area, double scale, LayoutInk text) =>
        AvaloniaPainter.Painted(laid, area, scale, ((AvaloniaInk)text).Brush, null) is { } painted ? AvaloniaPainter.Png(painted) : null;
}
