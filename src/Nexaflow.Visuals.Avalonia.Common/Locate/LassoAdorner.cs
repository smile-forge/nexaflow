using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.Threading;
using Path = Avalonia.Controls.Shapes.Path;

namespace Nexaflow.Visuals.Avalonia.Common.Locate;

/// <summary>
/// One lasso, round the control it adorns: thrown wide, it draws itself on as it pulls tight round the control, then
/// breathes until it is dismissed, when it fades. When it is one of a chain its step rides on the loop ("2 / 3").
/// <para>
/// Its colours are the theme's — <c>Locate.Stroke</c> for the loop, its glow and the step's badge, <c>Locate.BadgeText</c>
/// for the number — looked up as it is made, with a loud red as the last resort. It takes no input: a click lands on
/// whatever is under it, which is the point. It does answer UI Automation, as <c>Locate_Lasso</c>, so a journey can see
/// that a locate link drew one. It is not clipped to what it adorns: it runs clear of it on every side.
/// </para>
/// </summary>
internal sealed class LassoAdorner : Canvas
{
    public const string AutomationIdValue = "Locate_Lasso";

    private const double StrokeWidth = 3;
    private static readonly TimeSpan DrawOn  = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan Breath  = TimeSpan.FromMilliseconds(650);
    private static readonly TimeSpan FadeOut = TimeSpan.FromMilliseconds(160);
    private static readonly Color LastResort = Color.FromRgb(0xFF, 0x2E, 0x4D);

    private readonly Path _loop;
    private readonly Border? _badge;
    /// <summary>The class the loop carries while it breathes: Avalonia runs a looping animation only as a style's, for as long as
    /// its selector matches, never as a task.</summary>
    private const string Breathing = "breathing";
    private CancellationTokenSource? _drawingOn;
    private Size? _drawnFor;

    public LassoAdorner(Control target, int step, int of)
    {
        Target = target;
        IsHitTestVisible = false;
        AdornerLayer.SetAdornedElement(this, target);
        AdornerLayer.SetIsClipEnabled(this, false);
        AutomationProperties.SetAutomationId(this, AutomationIdValue);
        if (of > 1) AutomationProperties.SetName(this, $"{step} / {of}");

        var stroke = ThemeBrush(target, "Locate.Stroke", LastResort);
        _loop = new Path
        {
            Stroke          = stroke,
            StrokeThickness = StrokeWidth,
            StrokeLineCap   = PenLineCap.Round,
            StrokeJoin      = PenLineJoin.Round,
            // A glow in its own colour, so it reads over busy content as well as over plain surfaces.
            Effect = new DropShadowEffect
            {
                Color      = (stroke as ISolidColorBrush)?.Color ?? LastResort,
                OffsetX    = 0,
                OffsetY    = 0,
                BlurRadius = 12,
                Opacity    = 0.9,
            },
        };
        _loop.Styles.Add(BreathingStyle());
        Children.Add(_loop);

        if (of > 1)
        {
            _badge = new Border
            {
                Background   = stroke,
                CornerRadius = new CornerRadius(9),
                Padding      = new Thickness(6, 1, 6, 1),
                Child        = new TextBlock
                {
                    Text       = $"{step} / {of}",
                    FontSize   = 11,
                    FontWeight = FontWeight.Bold,
                    Foreground = ThemeBrush(target, "Locate.BadgeText", Colors.White),
                },
            };
            Children.Add(_badge);
        }

        // Pulled tight round the middle of the control it adorns, whose size it takes.
        RenderTransformOrigin = RelativePoint.Center;
        RenderTransform = new ScaleTransform(1, 1);
    }

    /// <summary>The control the lasso is round.</summary>
    public Control Target { get; }

    /// <summary>The loop as drawn: for a test to see its shape.</summary>
    internal Path Loop => _loop;

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_drawnFor != finalSize) Draw(finalSize);
        return base.ArrangeOverride(finalSize);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LassoPeer(this);

    /// <summary>Fades the lasso out, then takes it off <paramref name="layer"/>. On a timer rather than on the fade's
    /// completion, which never comes where nothing is rendering.</summary>
    public void Dismiss(AdornerLayer layer)
    {
        _loop.Classes.Remove(Breathing);
        _drawingOn?.Cancel();
        _ = Fade(Opacity, 0, FadeOut).RunAsync(this);
        DispatcherTimer.RunOnce(() => layer.Children.Remove(this), FadeOut);
    }

    private void Draw(Size size)
    {
        var first = _drawnFor is null;
        _drawnFor = size;

        var points = LassoGeometry.Loop(new Rect(size));
        var geometry = new StreamGeometry();
        using (var pen = geometry.Open())
        {
            pen.BeginFigure(points[0], isFilled: false);
            for (var i = 1; i < points.Count; i++) pen.LineTo(points[i]);
            pen.EndFigure(isClosed: false);
        }
        _loop.Data = geometry;

        if (_badge is not null)
        {
            _badge.Measure(Size.Infinity);
            var anchor = LassoGeometry.BadgeAnchor(points);
            SetLeft(_badge, anchor.X - _badge.DesiredSize.Width / 2);
            SetTop(_badge,  anchor.Y - _badge.DesiredSize.Height / 2);
        }

        if (first)
        {
            Throw(LassoGeometry.Length(points));
        }
        else
        {
            // The control changed size mid-step: the loop is redrawn whole, since the dash that drew it on was cut to
            // the old length.
            _drawingOn?.Cancel();
            _loop.StrokeDashArray = null;
        }
    }

    // Thrown wide and pulled tight: one dash as long as the loop slides in along it — dash lengths count in stroke
    // widths — while the whole loop shrinks onto the control. Then it breathes, so an eye that missed the throw still
    // finds it.
    private void Throw(double length)
    {
        var dash = length / StrokeWidth;
        var ease = new CubicEaseOut();
        _drawingOn = new CancellationTokenSource();

        _loop.StrokeDashArray = new AvaloniaList<double> { dash, dash };
        _ = new Animation
        {
            Duration = DrawOn, Easing = ease,
            Children = { Frame(0, Shape.StrokeDashOffsetProperty, dash), Frame(1, Shape.StrokeDashOffsetProperty, 0d) },
        }.RunAsync(_loop, _drawingOn.Token);

        _ = new Animation
        {
            Duration = DrawOn, Easing = ease,
            Children =
            {
                Frame(0, ScaleTransform.ScaleXProperty, 1.2), Frame(0, ScaleTransform.ScaleYProperty, 1.2),
                Frame(1, ScaleTransform.ScaleXProperty, 1d),  Frame(1, ScaleTransform.ScaleYProperty, 1d),
            },
        }.RunAsync(this, _drawingOn.Token);

        _loop.Classes.Add(Breathing);
    }

    /// <summary>The breath, from the moment the loop is drawn on until it is dismissed: a style's animation, on the loop's class.</summary>
    private static Style BreathingStyle() => new(x => x.OfType<Path>().Class(Breathing))
        {
            Animations =
            {
                new Animation
                {
                    Delay = DrawOn, Duration = Breath, IterationCount = IterationCount.Infinite, PlaybackDirection = PlaybackDirection.Alternate,
                    Children = { Frame(0, OpacityProperty, 1d), Frame(1, OpacityProperty, 0.55) },
                },
            },
        };

    private static Animation Fade(double from, double to, TimeSpan over) => new()
    {
        Duration = over, FillMode = FillMode.Forward,
        Children = { Frame(0, OpacityProperty, from), Frame(1, OpacityProperty, to) },
    };

    private static KeyFrame Frame(double cue, AvaloniaProperty property, object value)
        => new() { Cue = new Cue(cue), Setters = { new Setter(property, value) } };

    private static IBrush ThemeBrush(Control scope, string key, Color lastResort)
        => scope.TryFindResource(key, scope.ActualThemeVariant, out var found) && found is IBrush brush
            ? brush
            : new ImmutableSolidColorBrush(lastResort);

    private sealed class LassoPeer(LassoAdorner owner) : ControlAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(LassoAdorner);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        protected override IReadOnlyList<AutomationPeer> GetOrCreateChildrenCore() => [];   // the badge's number is the lasso's name
    }
}
