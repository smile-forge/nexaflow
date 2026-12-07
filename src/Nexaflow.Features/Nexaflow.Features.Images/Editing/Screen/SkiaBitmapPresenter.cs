using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Features.Images.Editing.Rendering;
using SkiaSharp;

namespace Nexaflow.Features.Images.Editing.Screen;

/// <summary>
/// Puts Skia renders on screen. Renders run off the UI thread, latest-wins — while one is in flight, further
/// requests replace each other, so a slider drag renders as often as the machine allows and never queues behind
/// itself — and each finished frame is written into one reused <see cref="WriteableBitmap"/>.
/// </summary>
/// <remarks>
/// A frame is copied out of Skia as 8-bit premultiplied sRGB — what the compositor draws — into a staging buffer on the
/// render thread, then into the bitmap on the UI thread. The bitmap is replaced only when the frame's size or
/// density changes. The presenter reaches the UI thread only through the delegate it is given, so it never touches
/// a dispatcher itself. A frame asked for with a reader is read on the render thread, from the picture as rendered —
/// at its own depth, before it is narrowed to 8 bits — and what the reader made of it is handed back with
/// <see cref="Presented"/>, while the render loop waits: whatever the reader reuses is that frame's until then. A bitmap
/// written in place looks the same to whatever shows it, so whoever does redraws on <see cref="Presented"/>.
/// </remarks>
public sealed class SkiaBitmapPresenter : IDisposable
{
    private readonly Func<Action, Task> _runOnUi;
    private readonly Lock _gate = new();
    private Frame? _pending;
    private bool _running;
    private bool _disposed;
    private SKBitmap? _staging;

    // The frame the staging buffer holds, and the part of it the next blit writes — all of it when the frame owed nothing to the
    // one before. Written by the render loop, read by the blit it then waits for.
    private FrameChange _staged;
    private SKRectI _toBlit;

    /// <param name="runOnUi">Runs an action on the UI thread.</param>
    public SkiaBitmapPresenter(Func<Action, Task> runOnUi) => _runOnUi = runOnUi;

    /// <summary>The bitmap frames land in; replaced (and <see cref="BitmapChanged"/> raised) when the size changes.</summary>
    public WriteableBitmap? Bitmap { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="Bitmap"/> is a new object, or none.</summary>
    public event Action? BitmapChanged;

    /// <summary>Raised on the UI thread after each frame lands, with the tag it was asked for with and what its reader made of
    /// it — none without a reader, or where the reading failed.</summary>
    public event Action<object?, object?>? Presented;

    /// <summary>
    /// Asks for a frame. <paramref name="render"/> runs off the UI thread, and hands its picture to the callback it is
    /// given while that picture is valid, with what it changed from the frame its source drew before; it returns false when
    /// there is nothing to show yet.
    /// </summary>
    /// <param name="dpi">The bitmap's density, so a frame rendered at more pixels keeps its layout size.</param>
    /// <param name="tag">Handed back with <see cref="Presented"/> — what the frame is a picture of, for whoever draws over it.</param>
    /// <param name="read">Reads the picture as rendered, on the render thread; what it returns is handed back with <see cref="Presented"/>.</param>
    public void Present(Func<Action<SKImage, FrameChange>, bool> render, double dpi = 96, object? tag = null, Func<SKImage, object?>? read = null)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _pending = new Frame(render, dpi, tag, read);
            if (_running) return;
            _running = true;
        }
        _ = Task.Run(RenderLoopAsync);
    }

    /// <summary>Shows nothing: the bitmap is dropped (on the UI thread, by the caller).</summary>
    public void Clear()
    {
        lock (_gate) _pending = null;
        if (Bitmap is null) return;
        Bitmap = null;
        BitmapChanged?.Invoke();
    }

    private async Task RenderLoopAsync()
    {
        while (true)
        {
            Frame frame;
            lock (_gate)
            {
                if (_pending is null || _disposed)
                {
                    _running = false;
                    if (_disposed) ReleaseStaging();
                    return;
                }
                frame = _pending.Value;
                _pending = null;
            }

            bool rendered;
            object? reading = null;
            try
            {
                rendered = frame.Render((picture, change) =>
                {
                    CopyToStaging(picture, change);
                    reading = ReadOf(frame, picture);
                });
            }
            catch (InvalidOperationException)
            {
                // A frame Skia could not allocate or draw: the last one stays on screen, and the next request tries again —
                // whole, since what the buffer holds is no longer known.
                _staged = FrameChange.Whole;
                rendered = false;
            }
            if (!rendered) continue;

            try
            {
                await _runOnUi(() => Blit(frame.Dpi, frame.Tag, reading));
            }
            catch (InvalidOperationException)
            {
                // A frame the screen could not take is skipped like one Skia could not draw: the loop must outlive
                // it, or no later frame would ever be shown. The screen missed it, so the next is shown whole.
                _staged = FrameChange.Whole;
            }
        }
    }

    /// <summary>What <paramref name="frame"/>'s reader made of its picture: a reading that fails leaves the frame to be shown without one.</summary>
    private static object? ReadOf(Frame frame, SKImage picture)
    {
        try
        {
            return frame.Read?.Invoke(picture);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // The frame into the staging buffer: only what changed where the buffer holds the frame its source drew just before — so a
    // stroke copies the brush's reach, not the screen — and all of it otherwise. What was copied is what the blit writes.
    private void CopyToStaging(SKImage picture, FrameChange change)
    {
        var info = new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());
        bool fresh = _staging is null || _staging.Width != info.Width || _staging.Height != info.Height;
        if (fresh)
        {
            _staging?.Dispose();
            _staging = new SKBitmap(info);
        }
        var whole = new SKRectI(0, 0, info.Width, info.Height);
        var area = !fresh && change.Continues(_staged) ? SKRectI.Intersect(change.Region!.Value, whole) : whole;
        _staged = FrameChange.Whole;
        if (!area.IsEmpty)
        {
            var staging = _staging!;
            var into = staging.GetPixels() + area.Top * staging.RowBytes + area.Left * staging.BytesPerPixel;
            if (!picture.ReadPixels(info.WithSize(area.Width, area.Height), into, staging.RowBytes, area.Left, area.Top))
                throw new InvalidOperationException("The rendered picture could not be read back.");
        }
        _staged = change;
        _toBlit = area;
    }

    private void Blit(double dpi, object? tag, object? reading)
    {
        if (_disposed || _staging is not { } staging) return;
        var area = _toBlit;
        if (Bitmap is null || Bitmap.PixelSize.Width != staging.Width || Bitmap.PixelSize.Height != staging.Height || Math.Abs(Bitmap.Dpi.X - dpi) > 0.01)
        {
            Bitmap = new WriteableBitmap(new PixelSize(staging.Width, staging.Height), new Vector(dpi, dpi), PixelFormat.Bgra8888, AlphaFormat.Premul);
            area = new SKRectI(0, 0, staging.Width, staging.Height);
            BitmapChanged?.Invoke();
        }
        if (!area.IsEmpty) Write(Bitmap, staging, area);
        Presented?.Invoke(tag, reading);
    }

    /// <summary><paramref name="area"/> of <paramref name="staging"/> into the same place in <paramref name="bitmap"/>, row by row.</summary>
    private static unsafe void Write(WriteableBitmap bitmap, SKBitmap staging, SKRectI area)
    {
        using var target = bitmap.Lock();
        int bytes = area.Width * staging.BytesPerPixel;
        byte* from = (byte*)staging.GetPixels() + area.Top * staging.RowBytes + area.Left * staging.BytesPerPixel;
        byte* into = (byte*)target.Address + area.Top * target.RowBytes + area.Left * 4;
        for (int y = 0; y < area.Height; y++)
            Buffer.MemoryCopy(from + y * staging.RowBytes, into + y * target.RowBytes, bytes, bytes);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _pending = null;
            // A running loop may be mid-copy into the staging buffer; it releases the buffer itself on the way out.
            if (!_running) ReleaseStaging();
        }
    }

    private void ReleaseStaging()
    {
        _staging?.Dispose();
        _staging = null;
    }

    private readonly record struct Frame(Func<Action<SKImage, FrameChange>, bool> Render, double Dpi, object? Tag, Func<SKImage, object?>? Read);
}
