using SkiaSharp;

namespace Nexaflow.Features.Svg.Models;

/// <summary>
/// What an SVG file came to: the picture Svg.Skia recorded of it — vector, so it is drawn crisp at any zoom — and what the file's root
/// declares of itself. Made off the UI thread by <see cref="Loaders.SvgLoader"/>, and read from any thread: a recorded picture is
/// immutable, and Skia plays one back on several canvases at once.
/// <para>
/// The picture is native memory the page owns, and the compositor plays it back on its render thread from a frame recorded earlier,
/// which may still be in flight when the page closes. So whoever draws it takes a <see cref="Hold"/> for as long as it may draw, and
/// <see cref="Dispose"/> lets the picture go once the last hold is released — never under a frame that still means to draw it.
/// </para>
/// </summary>
public sealed class SvgArtwork : IDisposable
{
    private readonly object _gate = new();
    private readonly SKRect _cull;
    private SKPicture? _picture;
    private int _holds;
    private readonly bool _drawsSomething;
    private bool _disposed;

    internal SvgArtwork(SKPicture picture, bool drawsSomething, string? declaredWidth, string? declaredHeight, string? viewBox, int elementCount)
    {
        _picture        = picture;
        _drawsSomething = drawsSomething;
        _cull          = picture.CullRect;
        DeclaredWidth  = declaredWidth;
        DeclaredHeight = declaredHeight;
        ViewBox        = viewBox;
        ElementCount   = elementCount;
    }

    /// <summary>The drawn extent in device-independent pixels: the artwork's own size, which the view fits and centres.</summary>
    public double Width => Math.Max(0, _cull.Width);

    /// <inheritdoc cref="Width"/>
    public double Height => Math.Max(0, _cull.Height);

    /// <summary>Whether there is anything to draw at all: a document that parsed but holds no shape draws nothing, whatever its size.</summary>
    public bool IsEmpty => !_drawsSomething || Width <= 0 || Height <= 0;

    /// <summary>The root's <c>width</c> and <c>height</c> as authored ("512", "24px", "100%"); null where the document gives none.</summary>
    public string? DeclaredWidth { get; }

    /// <inheritdoc cref="DeclaredWidth"/>
    public string? DeclaredHeight { get; }

    /// <summary>The root's <c>viewBox</c> as authored; null where the document gives none.</summary>
    public string? ViewBox { get; }

    /// <summary>How many drawable shapes the file holds (path, rect, circle, ellipse, line, polyline, polygon, text, image, use).</summary>
    public int ElementCount { get; }

    /// <summary>A hold on the picture for as long as the holder may draw it; null once the artwork has been let go.</summary>
    public ArtworkHold? Hold()
    {
        lock (_gate)
        {
            if (_disposed || _picture is null) return null;
            _holds++;
            return new ArtworkHold(this, _picture);
        }
    }

    /// <summary>
    /// The artwork as a PNG whose long side is <paramref name="longestSide"/> pixels, backed with white so transparent art is still
    /// seen — what the assistant is shown. Null when there is nothing to draw, or the artwork has been let go.
    /// </summary>
    public byte[]? ToPng(int longestSide)
    {
        if (IsEmpty || longestSide <= 0) return null;
        using var hold = Hold();
        if (hold is null) return null;

        var scale  = longestSide / Math.Max(Width, Height);
        var width  = Math.Max(1, (int)Math.Ceiling(Width * scale));
        var height = Math.Max(1, (int)Math.Ceiling(Height * scale));

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null) return null;

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale((float)(width / Width), (float)(height / Height));
        hold.Draw(canvas);

        using var image = surface.Snapshot();
        using var png   = image.Encode(SKEncodedImageFormat.Png, 100);
        return png?.ToArray();
    }

    private void Release()
    {
        SKPicture? gone = null;
        lock (_gate)
        {
            if (--_holds == 0 && _disposed) (gone, _picture) = (_picture, null);
        }
        gone?.Dispose();
    }

    /// <summary>The page is done with the artwork: the picture goes now, or as soon as the last frame holding it has drawn.</summary>
    public void Dispose()
    {
        SKPicture? gone = null;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_holds == 0) (gone, _picture) = (_picture, null);
        }
        gone?.Dispose();
    }

    /// <summary>
    /// The picture held for a drawing: kept alive until this is disposed. It draws the artwork with its top-left corner at the canvas's
    /// origin, at its own size, through whatever transform the canvas already carries.
    /// </summary>
    public sealed class ArtworkHold : IDisposable
    {
        private readonly SvgArtwork _artwork;
        private readonly SKPicture _picture;
        private int _released;

        internal ArtworkHold(SvgArtwork artwork, SKPicture picture)
        {
            _artwork = artwork;
            _picture = picture;
        }

        /// <summary>Plays the artwork back onto <paramref name="canvas"/>.</summary>
        public void Draw(SKCanvas canvas)
        {
            if (Volatile.Read(ref _released) != 0) return;
            canvas.DrawPicture(_picture, -_artwork._cull.Left, -_artwork._cull.Top);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) _artwork.Release();
        }
    }
}
