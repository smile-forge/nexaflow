using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Nexaflow.Features.Video.Rendering;

namespace Nexaflow.Features.Video.Controls;

/// <summary>
/// Paints a playing video's decoded frames (<see cref="Frames"/>), fitted into its bounds with its proportions kept, on black.
/// <para>
/// A frame arriving on the decoding thread only posts its copy to the UI thread at render priority — once, however many arrive
/// before it runs — so frames the UI thread had no time for are skipped rather than queued, and nothing is done while the video is
/// paused. The copy goes into this control's own bitmap, made again when the video's size changes; any number of these may paint
/// the same frames.
/// </para>
/// </summary>
public sealed class VideoPicture : Control
{
    public static readonly StyledProperty<IVideoFrames?> FramesProperty =
        AvaloniaProperty.Register<VideoPicture, IVideoFrames?>(nameof(Frames));

    private WriteableBitmap? _bitmap;
    private long _seen;
    private int _requested;      // 1 while a copy is posted and not yet run
    private bool _attached;
    private IVideoFrames? _source;

    static VideoPicture() => AffectsRender<VideoPicture>(FramesProperty);

    public IVideoFrames? Frames { get => GetValue(FramesProperty); set => SetValue(FramesProperty, value); }

    /// <summary>The size of the frame painted now, in pixels; empty before the first.</summary>
    public PixelSize PictureSize => _bitmap?.PixelSize ?? default;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FramesProperty) Listen();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Listen();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        Listen();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Hears the frames bound while this is in a window, and nothing otherwise; a newly heard source paints its latest frame.</summary>
    private void Listen()
    {
        var wanted = _attached ? Frames : null;
        if (ReferenceEquals(wanted, _source)) return;
        if (_source is not null) _source.FrameArrived -= OnFrameArrived;
        _source = wanted;
        _seen = 0;
        if (_source is null) return;
        _source.FrameArrived += OnFrameArrived;
        OnFrameArrived();
    }

    /// <summary>On the decoding thread: have the latest frame copied before the window next renders, unless that is already asked for.</summary>
    private void OnFrameArrived()
    {
        if (Interlocked.Exchange(ref _requested, 1) == 1) return;
        Dispatcher.UIThread.Post(Present, DispatcherPriority.Render);
    }

    /// <summary>Copies the latest frame into the bitmap, if there is a newer one, and repaints.</summary>
    private void Present()
    {
        Interlocked.Exchange(ref _requested, 0);
        if (_source is not { } source) return;

        int width = source.Width, height = source.Height;
        if (width <= 0 || height <= 0) return;

        if (_bitmap is null || _bitmap.PixelSize.Width != width || _bitmap.PixelSize.Height != height)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            _seen = 0;
        }

        bool copied;
        using (var buffer = _bitmap.Lock())
            copied = source.CopyLatest(buffer.Address, buffer.RowBytes, width, height, ref _seen);
        if (copied) InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var room = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Black, room);
        if (_bitmap is not { } bitmap || _source is null) return;

        var picture = bitmap.Size;
        if (picture.Width <= 0 || picture.Height <= 0) return;
        var scale = Math.Min(room.Width / picture.Width, room.Height / picture.Height);
        var shown = new Size(picture.Width * scale, picture.Height * scale);
        var at = new Point((room.Width - shown.Width) / 2, (room.Height - shown.Height) / 2);
        context.DrawImage(bitmap, new Rect(picture), new Rect(at, shown));
    }
}
