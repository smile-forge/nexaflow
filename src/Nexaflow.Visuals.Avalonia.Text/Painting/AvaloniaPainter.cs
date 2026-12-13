using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// Paints a layout tree with Avalonia — every mark of every piece, in the frame that piece was measured in, each handed back to the
/// medium that made what it holds.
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
/// <strong>Pixel grids.</strong> Avalonia has no guideline sets. A piece snapped to a grid (<see cref="AvaloniaGuides"/>) is drawn in a
/// frame stretched and moved by less than a pixel, so its outermost lines across and down land on whole device pixels — which is what
/// WPF's guidelines do to the edges they name — for a frame that is not turned; a turned frame is drawn as it is, as WPF draws it.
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
    /// piece is placed, in full, so what reaches the drawing context stands near nought however far down a long document it is: drawing
    /// takes its places in single precision, and a place millions of pixels down comes out somewhere else, or not at all.
    /// </param>
    /// <param name="device">
    /// How what is drawn lands on device pixels: the surface's own scaling, so a piece snapped to a pixel grid lands on the screen's
    /// pixels. Null for one device pixel to a unit.
    /// </param>
    /// <param name="holding">
    /// What holds the kept pictures drawn, for a caller that keeps what it painted — a surface, until it paints again — so they are drawn
    /// from what was kept the next time rather than recorded anew. Null for a paint nothing keeps.
    /// </param>
    public static void Paint(DrawingContext dc, LayoutPiece piece, IBrush ink, LayoutRect? showing = null, LayoutVector by = default, Matrix? device = null,
                             PaintedPictures? holding = null)
    {
        if (!piece.Exists) return;

        var near = showing is { } shown ? LayoutRect.Offset(Around(shown), by) : (LayoutRect?)null;
        new Walk(dc, AvaloniaMedium.OnThisThread.Ink(ink), device ?? Matrix.Identity) { Holding = holding }.Layers(piece, by, near);
    }

    /// <summary>
    /// What is painted round the part of the page on screen: a screen's worth above and below it, and the whole width, so a little
    /// scrolling shows what is already painted rather than asking for another paint.
    /// </summary>
    public static LayoutRect Around(LayoutRect showing) => new(-Wide, showing.Y - showing.Height, Wide * 2, showing.Height * 3);

    /// <summary>Wider than any page, and finite: a rectangle running to infinity has no right-hand edge to be inside.</summary>
    private const double Wide = 1e9;

    /// <summary>
    /// Paints one piece where it sits on the page, rather than where it sits in its parent — for a caller redrawing part of a tree on its
    /// own. Everything holding it is entered first and draws nothing, because a piece's place is relative and its frame is therefore the
    /// thing above it. The page is drawn moved along by <paramref name="by"/>, as <see cref="Paint"/> draws it.
    /// </summary>
    public static void PaintOne(DrawingContext dc, LayoutPiece piece, IBrush ink, LayoutVector by = default, Matrix? device = null,
                                PaintedPictures? holding = null)
    {
        if (!piece.Exists) return;

        var walk = new Walk(dc, AvaloniaMedium.OnThisThread.Ink(ink), device ?? Matrix.Identity) { Holding = holding };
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
    /// <paramref name="root"/> painted into a picture of <paramref name="box"/>, <paramref name="scale"/> times as large, on
    /// <paramref name="ground"/> where one is said — what a figure is exported as, and what a block is copied as.
    /// </summary>
    public static Bitmap? Painted(LayoutPiece root, LayoutRect box, double scale, IBrush ink, IBrush? ground, double dpiX = 96, double dpiY = 96)
    {
        if (box.IsEmpty || box.Width <= 0 || box.Height <= 0 || scale <= 0) return null;

        var picture = new RenderTargetBitmap(new PixelSize(Math.Max(1, (int)Math.Ceiling(box.Width * scale * dpiX / 96)),
                                                           Math.Max(1, (int)Math.Ceiling(box.Height * scale * dpiY / 96))),
                                             new Vector(dpiX, dpiY));

        using (var dc = picture.CreateDrawingContext())
        {
            if (ground is not null) dc.FillRectangle(ground, new Rect(0, 0, box.Width * scale, box.Height * scale));

            var frame = Matrix.CreateTranslation(-box.X, -box.Y) * Matrix.CreateScale(scale, scale);
            using (dc.PushTransform(frame))
            using (dc.PushClip(box.ToAvalonia()))
                Paint(dc, root, ink, device: frame * Matrix.CreateScale(dpiX / 96, dpiY / 96));
        }

        return picture;
    }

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

    /// <summary>What <paramref name="draw"/> draws into a picture <paramref name="width"/> by <paramref name="height"/>, premultiplied, four bytes a pixel.</summary>
    internal static byte[] Rastered(int width, int height, Action<DrawingContext> draw)
    {
        using var picture = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var dc = picture.CreateDrawingContext()) draw(dc);

        var pixels = new byte[width * 4 * height];
        unsafe
        {
            fixed (byte* into = pixels) picture.CopyPixels(new PixelRect(0, 0, width, height), (nint)into, pixels.Length, width * 4);
        }

        return pixels;
    }

    /// <summary>
    /// <paramref name="piece"/> and everything it holds as one drawing, in its holder's frame, words with no ink of their own in
    /// <paramref name="ink"/> — what an ink made of a drawing is painted from (<see cref="AvaloniaMedium.TileInk"/>, <see cref="AvaloniaMedium.MaskInk"/>).
    /// </summary>
    internal static DrawingGroup Recording(LayoutPiece piece, IBrush ink)
    {
        var recorded = new DrawingGroup();
        if (!piece.Exists) return recorded;

        using (var dc = recorded.Open())
            new Walk(dc, AvaloniaMedium.OnThisThread.Ink(ink), Matrix.Identity) { IntoDrawing = true }.Layers(piece, default, null);

        return recorded;
    }

    /// <summary>How finely a blend is worked, in pixels to a device-independent pixel: twice the layout's, so a page read at up to twice its size shows no step where it was blended.</summary>
    private const double BlendResolution = 2;

    /// <summary>The most pixels one blend is worked in, however large the piece blended.</summary>
    private const double BlendPixels = 8_000_000;

    /// <summary>The blends worked out for each tree, kept while the tree is, and remade only for another ink.</summary>
    private static readonly ConditionalWeakTable<LayoutTree, Dictionary<LayoutPiece, Composite>> Composites = new();

    /// <summary>A blended piece as the picture of it blended with what is under it, in its holder's frame.</summary>
    private sealed record Composite(IBrush Ink, Bitmap Picture, LayoutRect Region);

    /// <summary>Lines a mark draws, one pen for each ink: a line is a pixel wide whatever it is drawn in.</summary>
    private static readonly ConditionalWeakTable<IBrush, IPen> Lines = new();

    /// <summary>What a bitmap recorded into a drawing is filled in with: the bitmap stretched over the rectangle, one brush for each bitmap.</summary>
    private static readonly ConditionalWeakTable<Bitmap, IImmutableBrush> Fillings = new();

    /// <summary>The outlines a stroke no Avalonia pen draws inks, worked out once for each outline it traces.</summary>
    private static readonly ConditionalWeakTable<AvaloniaShape, ConditionalWeakTable<AvaloniaStroke, Geometry>> Outlined = new();

    /// <summary>What a picture drawn smaller than its pixels is drawn with: averaged, so a scan's dither shows as grey, its edges left sharp.</summary>
    private static readonly RenderOptions Pictured = new() { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality, EdgeMode = EdgeMode.Aliased };

    /// <summary>
    /// What a picture drawn larger than its pixels is drawn with: blended linearly between its samples, each exactly its own colour at its
    /// centre — where Skia's high quality, a bicubic filter, would mix every sample with its neighbours, a picture's colours with the samples
    /// beside them and a mask's edge with what it hides.
    /// </summary>
    private static readonly RenderOptions PicturedLarger = new() { BitmapInterpolationMode = BitmapInterpolationMode.MediumQuality, EdgeMode = EdgeMode.Aliased };

    /// <summary>
    /// One painting of a tree: the drawing context and everything pushed onto it, the frame it stands in on the device, and — while
    /// what is under a blended piece is painted — where painting stops and which piece is painted alone.
    /// </summary>
    private sealed class Walk(DrawingContext dc, AvaloniaInk foreground, Matrix device)
    {
        private readonly List<DrawingContext.PushedState> _pushed = [];
        private readonly List<Matrix> _frames = [device];

        /// <summary>The piece painting stops at, while what is under a blended piece is painted: everything before it and nothing after.</summary>
        public LayoutPiece? Until { get; init; }

        /// <summary>Whether painting has come to <see cref="Until"/>.</summary>
        private bool _reached;

        /// <summary>
        /// The blended piece being painted on its own, its blend left out — and where what anything inside it blends with stops, since it is
        /// blended as a whole.
        /// </summary>
        public LayoutPiece? Alone { get; init; }

        /// <summary>
        /// Whether this walk records into a drawing — a block's kept picture, an ink made of a drawing — rather than painting a page or a picture of
        /// one. A drawing holds a bitmap only as a brush (<see cref="Picture"/>).
        /// </summary>
        public bool IntoDrawing { get; init; }

        /// <summary>What holds the kept pictures this walk draws, for as long as what it painted is kept; none, for a paint nothing keeps.</summary>
        public PaintedPictures? Holding { get; init; }

        /// <summary>How many pushes are standing — handed back to <see cref="Leave"/> to undo everything pushed since.</summary>
        public int Mark => _pushed.Count;

        /// <summary>Undoes every push made since <paramref name="mark"/>, the last first.</summary>
        public void Leave(int mark)
        {
            for (var at = _pushed.Count - 1; at >= mark; at--)
            {
                _pushed[at].Dispose();
                _pushed.RemoveAt(at);
                _frames.RemoveAt(_frames.Count - 1);
            }
        }

        /// <summary>Both layers of <paramref name="piece"/> — every wash, then everything over them — standing <paramref name="offset"/> along.</summary>
        public void Layers(LayoutPiece piece, LayoutVector offset, LayoutRect? near)
        {
            Descend(piece, washes: true, offset, near);
            Descend(piece, washes: false, offset, near);
        }

        /// <summary>One layer of one subtree — see <see cref="Paint"/>, which is both of them.</summary>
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
            if (painting?.Kept is { } kept && Until is null && Alone is null)
            {
                if (washes && (near is not { } painted || painted.IntersectsWith(box)))
                    {
                        var picture = kept.For(foreground, (Walk: this, Piece: piece), static held => held.Walk.Record(held.Piece));
                        Holding?.Hold(picture);
                        Recorded(picture, offset);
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
        private DrawingGroup Record(LayoutPiece piece)
        {
            var recorded = new DrawingGroup();
            using (var into = recorded.Open())
            {
                var inside = new Walk(into, foreground, Matrix.Identity) { IntoDrawing = true };
                inside.Inside(piece);
            }

            return recorded;
        }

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
        private void Recorded(DrawingGroup picture, LayoutVector offset)
        {
            if (offset is { X: 0, Y: 0 })
            {
                picture.Draw(dc);
                return;
            }

            using (dc.PushTransform(Matrix.CreateTranslation(offset.X, offset.Y))) picture.Draw(dc);
        }

        /// <summary>
        /// One mark, drawn moved along by <paramref name="offset"/>: what can be drawn further along is, and what cannot is moved by a
        /// transform of its own.
        /// </summary>
        private void PaintMark(LayoutMark mark, LayoutVector offset)
        {
            var fallback = foreground.Brush;

            switch (mark)
            {
                case TextMark text:
                    ((AvaloniaText)text.Glyphs).Draw(dc, new Point(text.At.X + offset.X, text.At.Y + offset.Y), Brush(text.Ink) ?? fallback);
                    break;

                case GeometryMark shape:
                {
                    var outline = (AvaloniaShape)shape.Shape;
                    var stroke = shape.Stroke as AvaloniaStroke;
                    var pen = stroke is { Penned: true } ? stroke.PenFor(fallback) : null;
                    var fill = shape.Fill is null && stroke is not null ? null : Brush(shape.Fill) ?? fallback;

                    using (Shifted(offset))
                    {
                        if (fill is not null || pen is not null) dc.DrawGeometry(fill, pen, outline.Geometry);

                        // A stroke whose ends no Avalonia pen caps as WPF does is filled as the outline it inks.
                        if (stroke is { Penned: false })
                            dc.DrawGeometry(Brush(stroke.Ink) ?? fallback, null, Outlined.GetOrCreateValue(outline).GetValue(stroke, held => AvaloniaShape.Of(held.Outlined(outline.StrokedPath)).Geometry));
                    }

                    break;
                }

                case RuleMark rule:
                    dc.FillRectangle(Brush(rule.Ink) ?? fallback, LayoutRect.Offset(rule.Bounds, offset).ToAvalonia());
                    break;

                case LineMark line:
                    dc.DrawLine(Lines.GetValue(Brush(line.Ink) ?? fallback, static ink => new ImmutablePen(ink is IImmutableBrush held ? held : ink.ToImmutable(), 1)),
                                (line.From + offset).ToAvalonia(), (line.To + offset).ToAvalonia());
                    break;

                case GlyphMark glyphs:
                    using (Shifted(offset)) dc.DrawGlyphRun(Brush(glyphs.Ink) ?? fallback, ((AvaloniaGlyphs)glyphs.Run).Run);
                    break;

                case WashMark wash:
                    dc.FillRectangle(((AvaloniaInk)wash.Fill).Brush, LayoutRect.Offset(wash.Bounds, offset).ToAvalonia());
                    break;

                case PictureMark picture:
                {
                    var source = ((AvaloniaPicture)picture.Picture).Source;
                    var bounds = LayoutRect.Offset(picture.Bounds, offset).ToAvalonia();
                    using (dc.PushRenderOptions(Enlarged(source, bounds) ? PicturedLarger : Pictured))
                        Picture(source, bounds);
                    break;
                }
            }
        }

        /// <summary>Moves what is drawn next along by <paramref name="offset"/> where it is not drawn where it was made.</summary>
        private DrawingContext.PushedState? Shifted(LayoutVector offset) =>
            offset is { X: 0, Y: 0 } ? null : dc.PushTransform(Matrix.CreateTranslation(offset.X, offset.Y));

        /// <summary>
        /// <paramref name="source"/> drawn over <paramref name="bounds"/>. Recorded into a drawing, a bitmap is the rectangle filled with it: a drawing
        /// holds a bitmap only as a brush, and Avalonia's recorder draws no bitmap of its own. A drawing as a picture records as it paints.
        /// </summary>
        private void Picture(IImage source, Rect bounds)
        {
            if (IntoDrawing && source is Bitmap bitmap)
                dc.FillRectangle(Fillings.GetValue(bitmap, static held => new ImageBrush(held) { Stretch = Stretch.Fill }.ToImmutable()), bounds);
            else if (source is Bitmap whole)
                // The whole of it, at whatever pixel density it was made: the rectangle a bitmap is drawn from is counted in its pixels.
                dc.DrawImage(whole, new Rect(0, 0, whole.PixelSize.Width, whole.PixelSize.Height), bounds);
            else
                dc.DrawImage(source, bounds);
        }

        /// <summary>
        /// Whether <paramref name="source"/>, drawn over <paramref name="bounds"/> in the frame painted in now, comes out at least as large as its
        /// own pixels on the device, across and down — so it is enlarged, not averaged. A drawing has no pixels of its own, and is never enlarged.
        /// </summary>
        private bool Enlarged(IImage source, Rect bounds)
        {
            if (source is not Bitmap { PixelSize: { Width: > 0, Height: > 0 } pixels }) return false;

            var frame = _frames[^1];
            var across = bounds.Width * Math.Sqrt((frame.M11 * frame.M11) + (frame.M12 * frame.M12));
            var down = bounds.Height * Math.Sqrt((frame.M21 * frame.M21) + (frame.M22 * frame.M22));
            return across >= pixels.Width && down >= pixels.Height;
        }

        /// <summary>
        /// Puts the drawing context into a piece's own frame where it is drawn in one — turned, scaled, snapped to a pixel grid, clipped or
        /// masked — and scopes how much of it shows. Where it sits first, then how it is drawn: a piece turned inside whatever holds it is
        /// turned about its own anchor, and a drawing set smaller is scaled inside the turn. A clip and a mask are said in the piece's own
        /// frame, inside however it is turned and scaled; a fade is the same in any frame. Undone by <see cref="Leave"/>.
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

            if (painting.Clip is AvaloniaShape clip) Push(dc.PushGeometryClip(clip.Geometry));

            if (painting.Opacity < 1) Push(dc.PushOpacity(painting.Opacity));

            if (painting.Mask is AvaloniaInk mask)
            {
                var covers = !mask.Reach.IsEmpty ? mask.Reach : box;
                Push(dc.PushOpacityMask(mask.Brush, covers.IsEmpty ? default : covers.ToAvalonia()));
            }
        }

        private void Transform(Matrix matrix)
        {
            _pushed.Add(dc.PushTransform(matrix));
            _frames.Add(matrix * _frames[^1]);
        }

        private void Push(DrawingContext.PushedState pushed)
        {
            _pushed.Add(pushed);
            _frames.Add(_frames[^1]);
        }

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
        /// page the piece reaches, as the piece is on its own, and the two blended a pixel at a time (<see cref="LayoutCompositing.Blended"/>),
        /// since Avalonia puts one drawing over another only one way.
        /// </summary>
        private void Blended(LayoutPiece piece, LayoutVector offset)
        {
            if (Composed(piece) is not { } composite) return;

            Picture(composite.Picture, LayoutRect.Offset(composite.Region, offset).ToAvalonia());
        }

        /// <summary>The blend of <paramref name="piece"/>, worked out once for each ink it is painted with.</summary>
        private Composite? Composed(LayoutPiece piece)
        {
            if (piece.Tree is not { } tree) return null;

            var kept = Composites.GetValue(tree, static _ => []);
            lock (kept)
                if (kept.TryGetValue(piece, out var known) && ReferenceEquals(known.Ink, foreground.Brush)) return known;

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
                    using (into.PushTransform(frame))
                    {
                        var below = new Walk(into, foreground, frame) { Until = piece, Alone = Alone };
                        below.Descend(ground, washes: true, default);
                        below.Restart();
                        below.Descend(ground, washes: false, default);
                    }
                })
                : new byte[width * height * 4];

            var over = Rastered(width, height, into =>
            {
                using (into.PushTransform(intoPixels))
                {
                    var alone = new Walk(into, foreground, intoPixels) { Alone = piece };
                    alone.Descend(piece, washes: true, default);
                    alone.Descend(piece, washes: false, default);
                }
            });

            var picture = AvaloniaPicture.Bitmap(new LayoutPixels(LayoutCompositing.Blended(under, over, piece.Painting!.Blend), width, height));
            var composite = new Composite(foreground.Brush, picture, new LayoutRect(region.X, region.Y, width / resolution, height / resolution));
            lock (kept) kept[piece] = composite;

            return composite;
        }

        /// <summary>Painting begun again after it reached where it stops, for the second of the two layers.</summary>
        private void Restart() => _reached = false;
    }

    /// <summary>Where a piece's own frame stands in its holder's: turned and scaled about its anchor, then moved to where it sits.</summary>
    private static LayoutMatrix Placing(LayoutPiece piece)
    {
        var placing = piece.Painting?.Applied ?? LayoutMatrix.Identity;
        var by = piece.Offset;

        return placing * LayoutMatrix.Translation(by.X, by.Y);
    }

    /// <summary>The brush an ink paints with, or null where a mark has none of its own.</summary>
    private static IBrush? Brush(LayoutInk? ink) => ((AvaloniaInk?)ink)?.Brush;

    /// <summary>Whether what a piece holds is painted measured from its own anchor rather than carried down to it.</summary>
    private static bool Framed(LayoutPaint painting) =>
        painting.Applies || painting.Snap is not null || painting.Clip is not null || painting.Mask is not null;

    /// <summary>A stretch of the page, said in a frame standing <paramref name="by"/> from the one it was said in.</summary>
    private static LayoutRect? Moved(LayoutRect? area, LayoutVector by) => area is { } rect ? LayoutRect.Offset(rect, by) : null;
}
