using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// The picture going away, laid over the one coming and faded out once that one is drawn — so stepping through a set dissolves
/// from one picture to the next instead of snapping, and a quick preview gives way to the sharp picture without a jump. It holds a
/// snapshot of <see cref="Target"/> as it is drawn the moment before the change (<see cref="Hold"/>), and fades it when the new
/// picture is there (<see cref="Release"/>) — or after <see cref="LongestHold"/>, so a picture slow to decode is never hidden
/// behind the old one for long. It takes no input: everything beneath it works as if it were not there.
/// </summary>
public sealed class PictureCrossFade : Control
{
    /// <summary>How long the old picture takes to fade out.</summary>
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(200);

    /// <summary>The longest the old picture waits for the new one before it fades anyway.</summary>
    private static readonly TimeSpan LongestHold = TimeSpan.FromMilliseconds(450);

    /// <summary>What is snapshotted: the picture as the reader sees it, frame and all, and no chrome above it.</summary>
    public static readonly StyledProperty<Visual?> TargetProperty =
        AvaloniaProperty.Register<PictureCrossFade, Visual?>(nameof(Target));

    private readonly DispatcherTimer _giveUp;
    private RenderTargetBitmap? _snapshot;
    private bool _holding;

    public PictureCrossFade()
    {
        IsHitTestVisible = false;
        Opacity = 0;
        Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = FadeTime, Easing = new CubicEaseOut() }];
        _giveUp = new DispatcherTimer(LongestHold, DispatcherPriority.Background, (_, _) => Release());
    }

    public Visual? Target
    {
        get => GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    /// <summary>The picture as drawn now is laid over everything beneath, at once, until <see cref="Release"/>.</summary>
    public void Hold()
    {
        if (Target is not { Bounds: { Width: > 0, Height: > 0 } bounds } target || TopLevel.GetTopLevel(this) is not { } top) return;

        var scaling = top.RenderScaling;
        var pixels = new PixelSize(Math.Max(1, (int)Math.Ceiling(bounds.Width * scaling)), Math.Max(1, (int)Math.Ceiling(bounds.Height * scaling)));
        if (_snapshot is null || _snapshot.PixelSize != pixels)
        {
            _snapshot?.Dispose();
            _snapshot = new RenderTargetBitmap(pixels, new Vector(96 * scaling, 96 * scaling));
        }
        _snapshot.Render(target);

        // In place at once, not faded in: the reader sees no change until the new picture is ready to take over.
        var transitions = Transitions;
        Transitions = null;
        Opacity = 1;
        Transitions = transitions;
        _holding = true;
        InvalidateVisual();
        _giveUp.Stop();
        _giveUp.Start();
    }

    /// <summary>The new picture is drawn: the old one fades away from over it.</summary>
    public void Release()
    {
        _giveUp.Stop();
        if (!_holding) return;
        _holding = false;
        Opacity = 0;
    }

    public override void Render(DrawingContext context)
    {
        if (_snapshot is null || Opacity <= 0 || Target is not { } target) return;
        // Where the target sits under this overlay, so the old picture lies exactly where it was drawn.
        var at = target.TranslatePoint(default, this) ?? default;
        context.DrawImage(_snapshot, new Rect(at, target.Bounds.Size));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _giveUp.Stop();
        _holding = false;
        Opacity = 0;
        _snapshot?.Dispose();
        _snapshot = null;
        base.OnDetachedFromVisualTree(e);
    }
}
