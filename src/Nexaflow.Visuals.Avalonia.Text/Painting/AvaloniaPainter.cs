using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// Paints a layout tree with Skia — every mark of every piece, in the frame that piece was measured in, each handed back to the medium that
/// made what it holds.
///
/// <para>
/// It never asks what it is walking, which is the point of it. A canvas holding a bar of music beside a fraction beside a paragraph is
/// one tree of pieces that drew marks, so it paints in one descent and no content type has a painter of its own.
/// </para>
/// <para>
/// Descended rather than flattened, because a mark is recorded relative to its own piece's anchor and an anchor is relative to its
/// parent's. Where each piece stands is carried down the descent and handed to its marks rather than pushed as a transform; only a
/// piece drawn in a frame of its own — turned, snapped to a pixel grid, clipped or masked — pushes one. The same relationship answers a
/// hit test, so the picture and the answers cannot disagree about where anything is.
/// </para>
/// <para>
/// <strong>Skia, as Avalonia draws with it.</strong> Everything is drawn onto a Skia canvas, each thing as Avalonia's own Skia drawing would
/// draw it — the same paints, pens, samplings and clips — but for letters, which are drawn as Word's screen shows them
/// (<see cref="PaintedLetters"/>), and a fade, which fades what it holds as one. An Avalonia drawing context is handed a recording of the
/// paint, played onto its canvas when it is drawn; a kept picture is a recording too, played inside it.
/// </para>
/// <para>
/// <strong>Pixel grids.</strong> A piece snapped to a grid (<see cref="AvaloniaGuides"/>) is drawn in a frame stretched and moved by less
/// than a pixel, so its outermost lines across and down land on whole device pixels — which is what WPF's guidelines do to the edges they
/// name — for a frame that is not turned; a turned frame is drawn as it is, as WPF draws it.
/// </para>
/// </summary>
public static class AvaloniaPainter
{
    /// <summary>
    /// Paints <paramref name="piece"/> and everything inside it, in its parent's frame — in two descents, always: every wash in the tree
    /// goes down, and then everything else over it. A wash is a background a piece asked for behind it, so it has to be under the ink of
    /// everything, not merely its own, and boxes overlap. A selection is not one of the layers: it goes on last, over everything.
    /// </summary>
    /// <param name="showing">
    /// The part of the page on screen, where only that is being looked at: a piece keeping a picture is painted only near it
    /// (<see cref="Around"/>), so a long document costs a screen of pictures however long it is. Null paints everything.
    /// </param>
    /// <param name="by">
    /// How far along the page is drawn from where it stands — minus the top of the view, for a page drawn from there. It is added where each
    /// piece is placed, in full, so what is drawn stands near nought however far down a long document it is: drawing takes its places in
    /// single precision, and a place millions of pixels down comes out somewhere else, or not at all.
    /// </param>
    /// <param name="device">
    /// How what is drawn lands on device pixels: the surface's own scaling, so a piece snapped to a pixel grid lands on the screen's
    /// pixels. Null for one device pixel to a unit.
    /// </param>
    /// <param name="holding">
    /// What holds the kept pictures drawn, for a caller that keeps what it painted — a surface, until it paints again — so they are drawn
    /// from what was kept the next time rather than recorded anew. Null for a paint nothing keeps.
    /// </param>
    /// <param name="letters">How the letters are drawn — the options the visual painted draws in (<see cref="PaintedLetters.Inherited"/>).</param>
    public static void Paint(DrawingContext dc, LayoutPiece piece, IBrush ink, LayoutRect? showing = null, LayoutVector by = default, Matrix? device = null,
                             PaintedPictures? holding = null, TextOptions letters = default)
    {
        if (!piece.Exists) return;

        var near = showing is { } shown ? LayoutRect.Offset(Around(shown), by) : (LayoutRect?)null;
        var covers = near is { } around ? LayoutRect.Intersect(around, Everywhere) : Everywhere;
        if (covers.IsEmpty) return;

        var foreground = AvaloniaInk.Of(ink);
        var drawn = PaintedLetters.Of(letters);
        var frame = device ?? Matrix.Identity;

        var recorded = Recorded(covers, canvas =>
        {
            using var walk = new Walk(canvas, foreground, drawn, Matrix.Identity, frame) { Holding = holding };
            walk.Layers(piece, by, near);
        });

        dc.Custom(new PlayedPicture(recorded, covers.ToAvalonia()));
    }

    /// <summary>What is painted round the part of the page on screen: a screen's worth above and below it, and the whole width.</summary>
    public static LayoutRect Around(LayoutRect showing) => new(-Wide, showing.Y - showing.Height, Wide * 2, showing.Height * 3);

    /// <summary>Wider than any page, and finite: a rectangle running to infinity has no right-hand edge to be inside.</summary>
    private const double Wide = 1e9;

    /// <summary>
    /// As far as anything painted reaches, either way, where nothing says less: as far as single precision still places a pixel where it is
    /// meant to go, which is far past any screen.
    /// </summary>
    private static readonly LayoutRect Everywhere = new(-1e7, -1e7, 2e7, 2e7);

    /// <summary>
    /// Paints one piece where it sits on the page, rather than where it sits in its parent — for a caller redrawing part of a tree on its
    /// own. Everything holding it is entered first and draws nothing, because a piece's place is relative and its frame is therefore the
    /// thing above it. The page is drawn moved along by <paramref name="by"/>, as <see cref="Paint(DrawingContext, LayoutPiece, IBrush, LayoutRect?, LayoutVector, Matrix?, PaintedPictures?, TextOptions)"/> draws it.
    /// </summary>
    public static void PaintOne(DrawingContext dc, LayoutPiece piece, IBrush ink, LayoutVector by = default, Matrix? device = null,
                                PaintedPictures? holding = null, TextOptions letters = default)
    {
        if (!piece.Exists) return;

        var foreground = AvaloniaInk.Of(ink);
        var drawn = PaintedLetters.Of(letters);
        var frame = device ?? Matrix.Identity;

        var recorded = Recorded(Everywhere, canvas =>
        {
            using var walk = new Walk(canvas, foreground, drawn, Matrix.Identity, frame) { Holding = holding };
            Alone(walk, piece, by);
        });

        dc.Custom(new PlayedPicture(recorded, Everywhere.ToAvalonia()));
    }

    /// <summary>One piece painted where it sits on the page — everything holding it entered first, drawing nothing — moved along by <paramref name="by"/>.</summary>
    private static void Alone(Walk walk, LayoutPiece piece, LayoutVector by)
    {
        var above = new List<LayoutPiece>();
        for (var up = piece.DrawnHolder; up.Exists; up = up.DrawnHolder) above.Add(up);

        var offset = by;
        var entered = walk.Mark;

        for (var at = above.Count - 1; at >= 0; at--)
        {
            offset += above[at].Offset;
            walk.Enter(above[at].Painting, above[at].Box, ref offset);
        }

        walk.Descend(piece, washes: true, offset);
        walk.Descend(piece, washes: false, offset);
        walk.Leave(entered);
    }

    /// <summary>
    /// How far what <see cref="Paint(DrawingContext, LayoutPiece, IBrush, LayoutRect?, LayoutVector, Matrix?, PaintedPictures?, TextOptions)"/> paints of
    /// <paramref name="piece"/> reaches — or, <paramref name="alone"/>, what <see cref="PaintOne"/> paints of it: everything it draws, as far as the
    /// clips standing let it, in the frame it is painted in; empty where it draws nothing.
    /// </summary>
    internal static LayoutRect Reach(LayoutPiece piece, LayoutRect? showing = null, bool alone = false)
    {
        if (!piece.Exists) return LayoutRect.Empty;

        var reach = LayoutRect.Empty;
        using var _ = Recorded(Everywhere, canvas =>
        {
            using var walk = new Walk(canvas, Black, PaintedLetters.Picture, Matrix.Identity, Matrix.Identity) { Reaching = true };
            if (alone) Alone(walk, piece, default);
            else walk.Layers(piece, default, showing is { } shown ? Around(shown) : null);
            reach = walk.Reach;
        });

        return reach;
    }

    /// <summary>
    /// Paints <paramref name="piece"/> straight onto <paramref name="canvas"/>, standing in <paramref name="frame"/> there — for what is drawn
    /// onto a canvas of Skia's own, a sheet of a document for the printer.
    /// </summary>
    internal static void Paint(SKCanvas canvas, LayoutPiece piece, AvaloniaInk ink, PaintedLetters letters, Matrix frame)
    {
        if (!piece.Exists) return;

        using var walk = new Walk(canvas, ink, letters, frame, Matrix.Identity);
        walk.Layers(piece, default, null);
    }

    /// <summary>
    /// <paramref name="root"/> painted into a picture of <paramref name="box"/>, <paramref name="scale"/> times as large, on
    /// <paramref name="ground"/> where one is said — what a figure is exported as, what a block is copied as, and what paper is printed from.
    /// Its letters are smoothed in grey, never in the colours one screen's pixels are made of: a picture is seen on another screen, on paper or
    /// on a ground not yet chosen, where those colours only fringe the letters. A page painted to be held against one screen's picture of it is
    /// given that screen's <paramref name="letters"/> instead (<see cref="ScreenLetters"/>).
    /// </summary>
    public static Bitmap? Painted(LayoutPiece root, LayoutRect box, double scale, IBrush ink, IBrush? ground, double dpiX = 96, double dpiY = 96,
                                  TextOptions? letters = null)
    {
        if (box.IsEmpty || box.Width <= 0 || box.Height <= 0 || scale <= 0) return null;

        var (width, height) = (Math.Max(1, (int)Math.Ceiling(box.Width * scale * dpiX / 96)), Math.Max(1, (int)Math.Ceiling(box.Height * scale * dpiY / 96)));
        var drawn = letters is { } said ? PaintedLetters.Of(said) : PaintedLetters.Picture;
        var foreground = AvaloniaInk.Of(ink);
        var under = ground is null ? null : AvaloniaInk.Of(ground);

        var pixels = Rastered(width, height, canvas =>
        {
            var onDevice = Matrix.CreateScale(dpiX / 96, dpiY / 96);
            if (under is not null)
            {
                using var paint = new SKPaint { IsAntialias = true };
                var area = new SKRect(0, 0, (float)(box.Width * scale), (float)(box.Height * scale));
                canvas.SetMatrix(onDevice.ToSkia());
                if (under.Paint.Into(paint, area)) canvas.DrawRect(area, paint);
            }

            var frame = Matrix.CreateTranslation(-box.X, -box.Y) * Matrix.CreateScale(scale, scale) * onDevice;
            canvas.SetMatrix(frame.ToSkia());
            canvas.ClipRect(box.ToSkia());

            using var walk = new Walk(canvas, foreground, drawn, frame, frame);
            walk.Layers(root, default, null);
        }, drawn.Edging == SKFontEdging.SubpixelAntialias ? SKPixelGeometry.RgbHorizontal : SKPixelGeometry.Unknown);

        var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormats.Bgra8888, AlphaFormat.Premul, held.AddrOfPinnedObject(), new PixelSize(width, height), new Vector(dpiX, dpiY), width * 4);
        }
        finally
        {
            held.Free();
        }
    }

    /// <summary>The options a picture's letters are drawn with: smoothed in grey.</summary>
    private static readonly TextOptions PictureLetters = new() { TextRenderingMode = TextRenderingMode.Antialias };

    /// <summary>
    /// How a screen sets letters: smoothed by <paramref name="smoothing"/> — in the colours its pixels are made of where the system smooths
    /// letters so (ClearType), in grey where it smooths them in grey — with every baseline on a whole pixel. What every window of the shell
    /// draws its words with, and what a page painted to be held against a screen's picture of it is painted with.
    /// </summary>
    public static TextOptions ScreenLetters(TextRenderingMode smoothing) =>
        new() { TextRenderingMode = smoothing, BaselinePixelAlignment = BaselinePixelAlignment.Aligned };

    /// <summary>A picture, as the bytes of a PNG file.</summary>
    public static byte[] Png(Bitmap picture)
    {
        using var bytes = new MemoryStream();
        picture.Save(bytes, PngBitmapEncoderOptions.Default);

        return bytes.ToArray();
    }

    /// <summary><paramref name="pixels"/> written as a PNG file, as they are.</summary>
    public static byte[] Png(LayoutPixels pixels)
    {
        using var picture = AvaloniaPicture.Bitmap(pixels);
        return Png(picture);
    }

    /// <summary>
    /// What <paramref name="draw"/> draws into a picture <paramref name="width"/> by <paramref name="height"/>, premultiplied, four bytes a pixel —
    /// its letters smoothed in colour only where <paramref name="geometry"/> says how the colours of a pixel lie.
    /// </summary>
    internal static byte[] Rastered(int width, int height, Action<SKCanvas> draw, SKPixelGeometry geometry = SKPixelGeometry.Unknown)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixels = new byte[info.BytesSize];
        var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var surface = SKSurface.Create(info, held.AddrOfPinnedObject(), info.RowBytes, new SKSurfaceProperties(geometry))
                                ?? throw new InvalidOperationException($"Skia draws no picture of {width} by {height} pixels");
            draw(surface.Canvas);
            surface.Flush();
        }
        finally
        {
            held.Free();
        }

        return pixels;
    }

    /// <summary>
    /// <paramref name="piece"/> and everything it holds recorded as one picture, in its holder's frame — cut to <paramref name="clip"/> where one
    /// is said — words with no ink of their own in black and smoothed in grey, as what is read as levels or rastered into a tile is: what an
    /// ink made of a drawing is painted from (<see cref="AvaloniaMedium.TileInk"/>, <see cref="AvaloniaMedium.MaskInk"/>). With it, how far
    /// what it draws reaches — empty where it draws nothing.
    /// </summary>
    internal static (SKPicture Picture, LayoutRect Reach) Recording(LayoutPiece piece, LayoutRect? clip = null)
    {
        var reach = LayoutRect.Empty;
        var picture = Recorded(clip ?? Everywhere, canvas =>
        {
            if (!piece.Exists) return;

            if (clip is { } cut) canvas.ClipRect(cut.ToSkia());
            using var walk = new Walk(canvas, Black, PaintedLetters.Picture, Matrix.Identity, Matrix.Identity) { Reaching = true };
            walk.Layers(piece, default, null);
            reach = walk.Reach;
        });

        return (picture, reach);
    }

    /// <summary>What words with no ink of their own are drawn in where something is recorded to be read rather than seen.</summary>
    private static readonly AvaloniaInk Black = AvaloniaInk.Of(Brushes.Black);

    /// <summary>What <paramref name="draw"/> draws, recorded as a picture that reaches as far as <paramref name="cull"/>.</summary>
    private static SKPicture Recorded(LayoutRect cull, Action<SKCanvas> draw)
    {
        using var recorder = new SKPictureRecorder();
        draw(recorder.BeginRecording(cull.ToSkia(), true));
        return recorder.EndRecording();
    }

    /// <summary>How finely a blend is worked, in pixels to a device-independent pixel: twice the layout's, so a page read at up to twice its size shows no step where it was blended.</summary>
    private const double BlendResolution = 2;

    /// <summary>The most pixels one blend is worked in, however large the piece blended.</summary>
    private const double BlendPixels = 8_000_000;

    /// <summary>The blends worked out for each tree, kept while the tree is, and remade only for another ink or other letters.</summary>
    private static readonly ConditionalWeakTable<LayoutTree, Dictionary<LayoutPiece, Composite>> Composites = new();

    /// <summary>A blended piece as the picture of it blended with what is under it, in its holder's frame, and what it was painted with.</summary>
    private sealed record Composite(PaintedWith With, SKImage Picture, LayoutRect Region);

    /// <summary>What a kept picture or a blend was painted with: the ink of words with none of their own, and how letters were drawn.</summary>
    private sealed record PaintedWith(AvaloniaInk Ink, PaintedLetters Letters);

    /// <summary>
    /// What a picture drawn smaller than its pixels is sampled with, as Avalonia samples at its high quality: averaged from the level of detail
    /// nearest its size, so a scan's dither shows as grey.
    /// </summary>
    private static readonly SKSamplingOptions Averaged = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    /// <summary>What a picture is sampled with where Avalonia's high quality enlarges it in the frame it is said in: Mitchell's cubic.</summary>
    private static readonly SKSamplingOptions Cubic = new(SKCubicResampler.Mitchell);

    /// <summary>
    /// A recorded paint, played onto the canvas of the Avalonia drawing context it was handed to — faded as that context fades what it draws.
    /// </summary>
    private sealed class PlayedPicture(SKPicture picture, Rect bounds) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;

        public bool HitTest(Point p) => false;

        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

        public void Render(ImmediateDrawingContext context)
        {
            var leasing = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()
                          ?? throw new NotSupportedException("the painter draws with Skia, and this drawing context has none");

            using var lease = leasing.Lease();
            var canvas = lease.SkCanvas;

            if (lease.CurrentOpacity >= 1)
            {
                canvas.DrawPicture(picture);
                return;
            }

            using var fade = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(255 * lease.CurrentOpacity)) };
            canvas.SaveLayer(fade);
            canvas.DrawPicture(picture);
            canvas.Restore();
        }

        public void Dispose() => picture.Dispose();
    }

    /// <summary>
    /// One painting of a tree: the canvas and everything pushed onto it, the frame it stands in on the device, and — while what is under a
    /// blended piece is painted — where painting stops and which piece is painted alone.
    /// </summary>
    private sealed class Walk : IDisposable
    {
        private readonly SKCanvas _canvas;
        private readonly AvaloniaInk _foreground;
        private readonly PaintedLetters _letters;
        private readonly PaintedWith _with;
        private readonly SKPaint _paint = new();
        private readonly List<Pushed> _pushed = [];

        /// <summary>Where each frame pushed stands on the device: what a pixel grid is snapped against.</summary>
        private readonly List<Matrix> _frames;

        /// <summary>Each frame pushed as the canvas stands in it, worked in double precision and handed to the canvas whole.</summary>
        private readonly List<Matrix> _drawn;

        /// <param name="root">How the canvas stands where the walk begins — set on it.</param>
        /// <param name="device">Where the walk's frame stands on the device.</param>
        public Walk(SKCanvas canvas, AvaloniaInk foreground, PaintedLetters letters, Matrix root, Matrix device)
        {
            _canvas = canvas;
            _foreground = foreground;
            _letters = letters;
            _with = new PaintedWith(foreground, letters);
            _frames = [device];
            _drawn = [root];
            if (!root.IsIdentity) canvas.SetMatrix(root.ToSkia());
        }

        public void Dispose() => _paint.Dispose();

        /// <summary>The piece painting stops at, while what is under a blended piece is painted: everything before it and nothing after.</summary>
        public LayoutPiece? Until { get; init; }

        /// <summary>Whether painting has come to <see cref="Until"/>.</summary>
        private bool _reached;

        /// <summary>
        /// The blended piece being painted on its own, its blend left out — and where what anything inside it blends with stops, since it is
        /// blended as a whole.
        /// </summary>
        public LayoutPiece? Alone { get; init; }

        /// <summary>What holds the kept pictures this walk draws, for as long as what it painted is kept; none, for a paint nothing keeps.</summary>
        public PaintedPictures? Holding { get; init; }

        /// <summary>
        /// Whether this walk measures how far what it draws reaches (<see cref="Reach"/>) — drawing every piece's marks, since a kept picture
        /// says nothing of how far it reaches.
        /// </summary>
        public bool Reaching { get; init; }

        /// <summary>How far what was drawn reaches, in the frame the walk began in, cut to its clips — where <see cref="Reaching"/>.</summary>
        public LayoutRect Reach { get; private set; } = LayoutRect.Empty;

        /// <summary>How many pushes are standing — handed back to <see cref="Leave"/> to undo everything pushed since.</summary>
        public int Mark => _pushed.Count;

        /// <summary>Undoes every push made since <paramref name="mark"/>, the last first: a mask is drawn through what it masks as it goes.</summary>
        public void Leave(int mark)
        {
            for (var at = _pushed.Count - 1; at >= mark; at--)
            {
                var pushed = _pushed[at];
                if (pushed.Mask is { } mask)
                {
                    _paint.Reset();
                    if (!mask.Into(_paint, pushed.Masked)) _paint.Color = SKColors.Transparent;
                    _paint.BlendMode = SKBlendMode.DstIn;
                    _canvas.DrawPaint(_paint);
                }

                _canvas.RestoreToCount(pushed.Restore);
                _pushed.RemoveAt(at);
                _frames.RemoveAt(_frames.Count - 1);
                _drawn.RemoveAt(_drawn.Count - 1);
            }
        }

        /// <summary>Both layers of <paramref name="piece"/> — every wash, then everything over them — standing <paramref name="offset"/> along.</summary>
        public void Layers(LayoutPiece piece, LayoutVector offset, LayoutRect? near)
        {
            Descend(piece, washes: true, offset, near);
            Descend(piece, washes: false, offset, near);
        }

        /// <summary>One layer of one subtree — see <see cref="Paint(DrawingContext, LayoutPiece, IBrush, LayoutRect?, LayoutVector, Matrix?, PaintedPictures?, TextOptions)"/>, which is both of them.</summary>
        /// <param name="offset">Where the frame <paramref name="piece"/> is measured in stands, against what was last pushed.</param>
        /// <param name="near">What is painted of the pieces keeping pictures, on the page — null for all of them.</param>
        public void Descend(LayoutPiece piece, bool washes, LayoutVector offset, LayoutRect? near = null)
        {
            if (_reached) return;

            if (Until is { } until && piece == until)
            {
                _reached = true;
                return;
            }

            var painting = piece.Painting;
            if (painting is { Opacity: <= 0 }) return;

            // A piece blended with what is under it is painted as the picture of the two blended, on the second descent, where it stands
            // among the ink of everything else.
            if (painting is { Blend: not LayoutBlend.Normal } && piece != Alone)
            {
                if (!washes) Blended(piece, offset);
                return;
            }

            offset += piece.Offset;
            var standing = offset;
            var entered = Mark;
            Enter(painting, piece.Box, ref offset);

            if (painting?.Turn is { Count: > 0 }) near = null;
            else
            {
                if (offset != standing) near = Moved(near, offset - standing);

                // A piece drawn larger or smaller holds a frame scaled by as much, so what is near is that much smaller or larger in it.
                if (painting is { Scale: > 0 and not 1 } && near is { } scaled)
                    near = new LayoutRect(scaled.X / painting.Scale, scaled.Y / painting.Scale, scaled.Width / painting.Scale, scaled.Height / painting.Scale);
            }

            // A tree put down whole — a unit of a long document, a line of code — that stands nowhere near what is painted is not gone into:
            // what it holds stands where it does, so none of it is near either, however much it holds.
            var box = piece.Box.IsEmpty ? LayoutRect.Empty : LayoutRect.Offset(piece.Box, offset);

            if (piece.IsMountRoot && near is { } around && !box.IsEmpty && !around.IntersectsWith(box))
            {
                Leave(entered);
                return;
            }

            // A kept picture is of all of the piece: painting part of it, for what is under a blend, paints it as it is.
            if (painting?.Kept is { } kept && Until is null && Alone is null && !Reaching)
            {
                if (washes && (near is not { } painted || painted.IntersectsWith(box)))
                {
                    var picture = kept.For(_with, (Walk: this, Piece: piece), static held => held.Walk.Record(held.Piece));
                    Holding?.Hold(picture);
                    Placed(picture, offset);
                }
            }
            else
            {
                foreach (var mark in piece.Marks)
                    if (mark is WashMark == washes) PaintMark(mark, offset);

                foreach (var child in piece.DrawnChildren)
                {
                    if (_reached) break;
                    Descend(child, washes, offset, near);
                }
            }

            Leave(entered);
        }

        /// <summary>A kept picture, recorded from everything the piece holds.</summary>
        private SKPicture Record(LayoutPiece piece) => AvaloniaPainter.Recorded(Everywhere, canvas =>
        {
            using var inside = new Walk(canvas, _foreground, _letters, Matrix.Identity, Matrix.Identity);
            inside.Inside(piece);
        });

        /// <summary>Everything a piece holds, both layers, in the piece's own frame — what a kept picture is recorded from.</summary>
        private void Inside(LayoutPiece piece)
        {
            foreach (var mark in piece.Marks)
                if (mark is WashMark) PaintMark(mark, default);

            foreach (var child in piece.DrawnChildren) Descend(child, washes: true, default);

            foreach (var mark in piece.Marks)
                if (mark is not WashMark) PaintMark(mark, default);

            foreach (var child in piece.DrawnChildren) Descend(child, washes: false, default);
        }

        /// <summary>A kept picture, set down where its piece stands.</summary>
        private void Placed(SKPicture picture, LayoutVector offset)
        {
            var standing = Shifted(offset);
            _canvas.DrawPicture(picture);
            Unshifted(standing);
        }

        /// <summary>
        /// One mark, drawn moved along by <paramref name="offset"/>: what can be drawn further along is, and what cannot is moved by a
        /// frame of its own.
        /// </summary>
        private void PaintMark(LayoutMark mark, LayoutVector offset)
        {
            switch (mark)
            {
                case TextMark text:
                {
                    var reached = ((AvaloniaText)text.Glyphs).Draw(_canvas, _paint, text.At + offset, Ink(text.Ink), _letters, Reaching);
                    Reached(reached);
                    break;
                }

                case GeometryMark shape:
                {
                    var outline = (AvaloniaShape)shape.Shape;
                    var stroke = shape.Stroke as AvaloniaStroke;
                    var fill = shape.Fill is null && stroke is not null ? null : Ink(shape.Fill);
                    var target = outline.Bounds.ToSkia();

                    var standing = Shifted(offset);

                    if (fill is not null && Filling(fill, target))
                    {
                        _canvas.DrawPath(outline.Filled, _paint);
                        Reached(outline.Filled.TightBounds);
                    }

                    if (stroke is { Penned: true } && Filling(Ink(stroke.Ink), target) && stroke.Stroking(_paint))
                    {
                        _canvas.DrawPath(outline.StrokedPath, _paint);
                        if (Reaching)
                        {
                            using var inked = _paint.GetFillPath(outline.StrokedPath);
                            if (inked is not null) Reached(inked.TightBounds);
                        }
                    }

                    // A stroke whose ends no Skia pen caps as WPF does is filled as the outline it inks.
                    if (stroke is { Penned: false } && Filling(Ink(stroke.Ink), target))
                    {
                        var inks = Outlined.GetOrCreateValue(outline).GetValue(stroke, held => held.Outlined(outline.StrokedPath));
                        _canvas.DrawPath(inks, _paint);
                        Reached(inks.TightBounds);
                    }

                    Unshifted(standing);
                    break;
                }

                case RuleMark rule:
                {
                    var area = LayoutRect.Offset(rule.Bounds, offset).ToSkia();
                    if (!Filling(Ink(rule.Ink), area)) break;

                    _canvas.DrawRect(area, _paint);
                    Reached(area);
                    break;
                }

                case LineMark line:
                {
                    var (from, to) = ((line.From + offset).ToSkia(), (line.To + offset).ToSkia());
                    var area = SKRect.Create(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y), Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
                    if (!Filling(Ink(line.Ink), area)) break;

                    // A line is a pixel wide whatever it is drawn in, its ends flat.
                    _paint.Style = SKPaintStyle.Stroke;
                    _paint.StrokeWidth = 1;
                    _canvas.DrawLine(from, to, _paint);
                    Reached(SKRect.Inflate(area, 0.5f, 0.5f));
                    break;
                }

                case GlyphMark glyphs:
                {
                    var run = ((AvaloniaGlyphs)glyphs.Run).Run;
                    if (_letters.Blob(run) is not { } blob) break;

                    var standing = Shifted(offset);
                    var bounds = run.Bounds;
                    var area = SKRect.Create((float)bounds.X, (float)bounds.Y, (float)bounds.Width, (float)bounds.Height);
                    if (Filling(Ink(glyphs.Ink), area))
                    {
                        if (_letters.WordGreys) _paint.MaskFilter = PaintedLetters.WordLevels;
                        _canvas.DrawText(blob, (float)run.BaselineOrigin.X, (float)run.BaselineOrigin.Y, _paint);
                        Reached(area);
                    }

                    Unshifted(standing);
                    break;
                }

                case WashMark wash:
                {
                    var area = LayoutRect.Offset(wash.Bounds, offset).ToSkia();
                    if (!Filling((AvaloniaInk)wash.Fill, area)) break;

                    _canvas.DrawRect(area, _paint);
                    Reached(area);
                    break;
                }

                case PictureMark picture:
                    Picture(((AvaloniaPicture)picture.Picture).Image, LayoutRect.Offset(picture.Bounds, offset).ToSkia());
                    break;
            }
        }

        /// <summary>
        /// Readies the paint to fill <paramref name="target"/> with <paramref name="ink"/>, smoothed — false where the ink paints nothing there,
        /// so nothing is drawn.
        /// </summary>
        private bool Filling(AvaloniaInk ink, SKRect target)
        {
            _paint.Reset();
            _paint.IsAntialias = true;
            return ink.Paint.Into(_paint, target);
        }

        /// <summary>The ink a mark is drawn in: its own, or the foreground where it has none.</summary>
        private AvaloniaInk Ink(LayoutInk? ink) => (AvaloniaInk?)ink ?? _foreground;

        /// <summary>
        /// Moves what is drawn next along by <paramref name="offset"/> where it is not drawn where it was made — the frame worked in double
        /// precision, as every other is. The save to restore to, or null where nothing moved.
        /// </summary>
        private int? Shifted(LayoutVector offset)
        {
            if (offset is { X: 0, Y: 0 }) return null;

            var restore = _canvas.Save();
            _canvas.SetMatrix((Matrix.CreateTranslation(offset.X, offset.Y) * _drawn[^1]).ToSkia());
            return restore;
        }

        private void Unshifted(int? restore)
        {
            if (restore is { } count) _canvas.RestoreToCount(count);
        }

        /// <summary>
        /// <paramref name="image"/> drawn over <paramref name="bounds"/>, the whole of it, with its edges unsmoothed — sampled as Avalonia samples a
        /// bitmap: averaged where it is drawn smaller than its pixels in the frame it is said in, Mitchell's cubic where larger, and blended
        /// linearly between its samples, each exactly its own colour at its centre, where it comes out at least as large as its own pixels on
        /// the device — where a cubic would mix every sample with its neighbours, a picture's colours with the samples beside them and a mask's
        /// edge with what it hides.
        /// </summary>
        private void Picture(SKImage image, SKRect bounds)
        {
            var source = new SKRect(0, 0, image.Width, image.Height);
            var sampling = Enlarged(image, bounds) ? Averaged
                : bounds.Width > source.Width || bounds.Height > source.Height ? Cubic
                : Averaged;

            _paint.Reset();
            _paint.Color = SKColors.White;
            _paint.IsAntialias = false;
            _canvas.DrawImage(image, source, bounds, sampling, _paint);
            Reached(bounds);
        }

        /// <summary>
        /// Whether <paramref name="image"/>, drawn over <paramref name="bounds"/> in the frame painted in now, comes out at least as large as its
        /// own pixels on the device, across and down — so it is enlarged, not averaged.
        /// </summary>
        private bool Enlarged(SKImage image, SKRect bounds)
        {
            if (image.Width <= 0 || image.Height <= 0) return false;

            var frame = _frames[^1];
            var across = bounds.Width * Math.Sqrt((frame.M11 * frame.M11) + (frame.M12 * frame.M12));
            var down = bounds.Height * Math.Sqrt((frame.M21 * frame.M21) + (frame.M22 * frame.M22));
            return across >= image.Width && down >= image.Height;
        }

        /// <summary>
        /// Adds <paramref name="local"/>, said in the frame drawn in now, to how far what is drawn reaches — as far as the clips standing let it,
        /// in the frame the walk began in — where the walk measures it.
        /// </summary>
        private void Reached(SKRect local)
        {
            if (!Reaching || local.IsEmpty) return;

            var placed = _canvas.TotalMatrix.MapRect(local);
            if (!placed.IntersectsWith(_canvas.DeviceClipBounds)) return;

            placed.Intersect(_canvas.DeviceClipBounds);
            Reach = Reach.IsEmpty ? placed.ToLayout() : LayoutRect.Union(Reach, placed.ToLayout());
        }

        /// <summary>
        /// Puts the canvas into a piece's own frame where it is drawn in one — turned, scaled, snapped to a pixel grid, clipped or masked — and
        /// scopes how much of it shows. Where it sits first, then how it is drawn: a piece turned inside whatever holds it is turned about its
        /// own anchor, and a drawing set smaller is scaled inside the turn. A clip and a mask are said in the piece's own frame, inside however
        /// it is turned and scaled; a fade is the same in any frame, and fades what the piece holds as one. Undone by <see cref="Leave"/>.
        /// </summary>
        public void Enter(LayoutPaint? painting, LayoutRect box, ref LayoutVector offset)
        {
            if (painting is null) return;

            if (Framed(painting) && offset is not { X: 0, Y: 0 })
            {
                Transform(Matrix.CreateTranslation(offset.X, offset.Y));
                offset = default;
            }

            if (painting.Turn is { } turns)
                foreach (var turn in turns) Transform(((AvaloniaTurn)turn).Transform);

            if (painting.Scale != 1) Transform(Matrix.CreateScale(painting.Scale, painting.Scale));

            if (painting.Snap is AvaloniaGuides snap && Snapped(snap) is { } snapping) Transform(snapping);

            if (painting.Clip is AvaloniaShape clip)
            {
                Push(_canvas.Save());
                _canvas.ClipPath(clip.Filled, SKClipOperation.Intersect, true);
            }

            if (painting.Opacity < 1)
            {
                using var fade = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(255 * painting.Opacity)) };
                Push(_canvas.SaveLayer(fade));
            }

            if (painting.Mask is AvaloniaInk mask)
            {
                var covers = !mask.Reach.IsEmpty ? mask.Reach : box;
                var area = covers.IsEmpty ? SKRect.Empty : covers.ToSkia();
                Push(_canvas.SaveLayer(area, null), mask.Paint, area);
            }
        }

        private void Transform(Matrix matrix)
        {
            Push(_canvas.Save(), drawn: matrix * _drawn[^1], device: matrix * _frames[^1]);
            _canvas.SetMatrix(_drawn[^1].ToSkia());
        }

        private void Push(int restore, InkPaint? mask = null, SKRect masked = default, Matrix? drawn = null, Matrix? device = null)
        {
            _pushed.Add(new Pushed(restore, mask, masked));
            _drawn.Add(drawn ?? _drawn[^1]);
            _frames.Add(device ?? _frames[^1]);
        }

        /// <summary>A push: the save to restore to, and the mask drawn through what it holds before it is, where it is one.</summary>
        private readonly record struct Pushed(int Restore, InkPaint? Mask, SKRect Masked);

        /// <summary>
        /// The stretch and move, less than a pixel, that lands a grid's outermost lines across and down on whole device pixels in the frame
        /// standing now — null where the frame is turned or skewed, where WPF snaps nothing either, or where nothing moves.
        /// </summary>
        private Matrix? Snapped(AvaloniaGuides guides)
        {
            var frame = _frames[^1];
            if (frame.M12 != 0 || frame.M21 != 0 || frame.M11 == 0 || frame.M22 == 0) return null;

            var (scaleX, moveX) = Axis(guides.Across, frame.M11, frame.M31);
            var (scaleY, moveY) = Axis(guides.Down, frame.M22, frame.M32);
            if (scaleX == 1 && moveX == 0 && scaleY == 1 && moveY == 0) return null;

            return new Matrix(scaleX, 0, 0, scaleY, moveX, moveY);
        }

        /// <summary>
        /// For one axis, the stretch and move in the local frame that put its first and last line on whole device pixels: a move alone where
        /// there is one line, or two that land on the same pixel.
        /// </summary>
        private static (double Scale, double Move) Axis(double[] lines, double scale, double move)
        {
            if (lines.Length == 0) return (1, 0);

            var (low, high) = (lines.Min(), lines.Max());
            var (from, to) = ((low * scale) + move, (high * scale) + move);
            var (snappedFrom, snappedTo) = (Math.Round(from), Math.Round(to));

            if (high - low <= 0 || snappedTo == snappedFrom || to == from)
                return (1, (snappedFrom - from) / scale);

            // Local x is carried to (stretch * x + shift), which lands on the device at that times the frame's scale plus its move: the first
            // line on its snapped pixel and the last on its own.
            var stretch = (snappedTo - snappedFrom) / (to - from);
            return (stretch, ((snappedFrom - move) / scale) - (stretch * low));
        }

        /// <summary>
        /// <paramref name="piece"/> blended with what is under it (<see cref="LayoutPaint.Blend"/>), drawn where it stands. What is under it is
        /// everything painted before it inside the nearest piece that isolates blends, or the root: painted to a picture over the part of the
        /// page the piece reaches, as the piece is on its own, and the two blended a pixel at a time (<see cref="LayoutCompositing.Blended"/>).
        /// </summary>
        private void Blended(LayoutPiece piece, LayoutVector offset)
        {
            if (Composed(piece) is not { } composite) return;

            Picture(composite.Picture, LayoutRect.Offset(composite.Region, offset).ToSkia());
        }

        /// <summary>The blend of <paramref name="piece"/>, worked out once for each ink and letters it is painted with.</summary>
        private Composite? Composed(LayoutPiece piece)
        {
            if (piece.Tree is not { } tree) return null;

            var kept = Composites.GetValue(tree, static _ => []);
            lock (kept)
                if (kept.TryGetValue(piece, out var known) && known.With == _with) return known;

            var own = piece.Box;
            if (own.IsEmpty) return null;

            var region = LayoutRect.Transform(own, Placing(piece));
            if (region.IsEmpty || region.Width <= 0 || region.Height <= 0) return null;

            // Where the frame the piece is held in stands in the frame of what blends stop at.
            var holder = piece.DrawnHolder;
            var toGround = LayoutMatrix.Identity;
            var ground = holder;

            for (var up = holder; up.Exists; up = up.DrawnHolder)
            {
                toGround *= Placing(up);
                ground = up;
                if (up.Painting is { Isolated: true } || up == Alone || !up.DrawnHolder.Exists) break;
            }

            var resolution = Math.Min(BlendResolution, Math.Sqrt(BlendPixels / (region.Width * region.Height)));
            var width = Math.Max(1, (int)Math.Ceiling(region.Width * resolution));
            var height = Math.Max(1, (int)Math.Ceiling(region.Height * resolution));

            if (!toGround.HasInverse) return null;
            var fromGround = toGround.Inverted();
            var intoPixels = Matrix.CreateTranslation(-region.X, -region.Y) * Matrix.CreateScale(resolution, resolution);

            var under = holder.Exists
                ? Rastered(width, height, into =>
                {
                    var frame = fromGround.ToAvalonia() * intoPixels;
                    using var below = new Walk(into, _foreground, _letters, frame, frame) { Until = piece, Alone = Alone };
                    below.Descend(ground, washes: true, default);
                    below.Restart();
                    below.Descend(ground, washes: false, default);
                })
                : new byte[width * height * 4];

            var over = Rastered(width, height, into =>
            {
                using var alone = new Walk(into, _foreground, _letters, intoPixels, intoPixels) { Alone = piece };
                alone.Descend(piece, washes: true, default);
                alone.Descend(piece, washes: false, default);
            });

            var picture = AvaloniaPicture.Skia(new LayoutPixels(LayoutCompositing.Blended(under, over, piece.Painting!.Blend), width, height));
            var composite = new Composite(_with, picture, new LayoutRect(region.X, region.Y, width / resolution, height / resolution));
            lock (kept) kept[piece] = composite;

            return composite;
        }

        /// <summary>Painting begun again after it reached where it stops, for the second of the two layers.</summary>
        private void Restart() => _reached = false;
    }

    /// <summary>The outlines a stroke no Skia pen draws inks, worked out once for each outline it traces.</summary>
    private static readonly ConditionalWeakTable<AvaloniaShape, ConditionalWeakTable<AvaloniaStroke, SKPath>> Outlined = new();

    /// <summary>Where a piece's own frame stands in its holder's: turned and scaled about its anchor, then moved to where it sits.</summary>
    private static LayoutMatrix Placing(LayoutPiece piece)
    {
        var placing = piece.Painting?.Applied ?? LayoutMatrix.Identity;
        var by = piece.Offset;

        return placing * LayoutMatrix.Translation(by.X, by.Y);
    }

    /// <summary>Whether what a piece holds is painted measured from its own anchor rather than carried down to it.</summary>
    private static bool Framed(LayoutPaint painting) =>
        painting.Applies || painting.Snap is not null || painting.Clip is not null || painting.Mask is not null;

    /// <summary>A stretch of the page, said in a frame standing <paramref name="by"/> from the one it was said in.</summary>
    private static LayoutRect? Moved(LayoutRect? area, LayoutVector by) => area is { } rect ? LayoutRect.Offset(rect, by) : null;
}
