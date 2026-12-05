using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

using Nexaflow.Visuals.Avalonia.Common.Controls;

using static Nexaflow.Shell.Themes.Scenes.SceneMotion;
using Path = Avalonia.Controls.Shapes.Path;

namespace Nexaflow.Shell.Themes.Scenes;

/// <summary>
/// The Sunny theme's bright, playful backdrop, realised by <c>ThemedRegion</c> from the theme's <c>Scene.Window</c> template: a
/// cheerful sky with a warm sun, drifting clouds, rising colourful balloons and a sprinkle of confetti — "fun is here", but soft
/// enough to sit behind content. Procedural, so it fits the region; never hit-tested.
/// </summary>
public partial class SunnyScene : AnimatedScene
{
    private static readonly Color[] Playful =
    [
        Color.FromRgb(0xFF, 0x6B, 0x6B), // coral
        Color.FromRgb(0xFF, 0xD2, 0x3F), // yellow
        Color.FromRgb(0x4D, 0xA8, 0xFF), // sky blue
        Color.FromRgb(0x3D, 0xD6, 0x8C), // green
        Color.FromRgb(0xB1, 0x7D, 0xFF), // purple
        Color.FromRgb(0xFF, 0x9F, 0x45), // orange
        Color.FromRgb(0xFF, 0x7E, 0xB6), // pink
    ];

    private readonly Random _rng = new();

    public SunnyScene() => InitializeComponent();

    protected override Panel SceneLayer => Layer;

    protected override void BuildScene(double w, double h)
    {
        var area = w * h;

        AddSun(w, h);
        AddClouds(w, h, Math.Clamp((int)(w / 520.0), 2, 4));
        AddConfetti(w, h, Math.Clamp((int)(area / 45_000.0), 18, 40));
        AddBalloons(w, h, Math.Clamp((int)(area / 120_000.0), 8, 16));
    }

    // ── Sun: a warm glow in the corner that gently breathes ────────────────────
    private void AddSun(double w, double h)
    {
        var d = Math.Min(w, h) * 0.9;
        var glow = new RadialGradientBrush { Center = Rel(0.5, 0.5), GradientOrigin = Rel(0.5, 0.5) };
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(235, 0xFF, 0xF4, 0xC2), 0));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(120, 0xFF, 0xE6, 0x8C), 0.32));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xE6, 0x8C), 1));

        var sun = new Ellipse { Width = d, Height = d, Fill = Frozen(glow) };
        Canvas.SetLeft(sun, w - d * 0.62);
        Canvas.SetTop(sun, -d * 0.34);
        Layer.Children.Add(sun);
        Loop(sun, OpacityProperty, 0.82, 1.0, 6, 0, AmbientFrameRate);
    }

    // ── Clouds: soft white puffs drifting slowly across ───────────────────────
    private void AddClouds(double w, double h, int n)
    {
        for (var i = 0; i < n; i++)
        {
            var cloud = new Canvas { Opacity = 0.85 };
            var s = 0.8 + _rng.NextDouble() * 0.8;
            void Puff(double cx, double cy, double r)
            {
                var soft = new RadialGradientBrush();
                soft.GradientStops.Add(new GradientStop(Color.FromArgb(235, 0xFF, 0xFF, 0xFF), 0));
                soft.GradientStops.Add(new GradientStop(Color.FromArgb(180, 0xFF, 0xFF, 0xFF), 0.6));
                soft.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 1));
                var e = new Ellipse { Width = r * 2, Height = r * 2, Fill = Frozen(soft) };
                Canvas.SetLeft(e, cx - r);
                Canvas.SetTop(e, cy - r);
                cloud.Children.Add(e);
            }
            Puff(50 * s, 34 * s, 34 * s);
            Puff(96 * s, 30 * s, 40 * s);
            Puff(146 * s, 36 * s, 30 * s);
            Puff(96 * s, 50 * s, 30 * s);

            Canvas.SetTop(cloud, h * (0.06 + 0.4 * _rng.NextDouble()));
            var drift = new TranslateTransform();
            cloud.RenderTransform = drift;
            Canvas.SetLeft(cloud, -200);
            Layer.Children.Add(cloud);

            double seconds = 70 + _rng.Next(60);
            Animate(drift, TranslateTransform.XProperty, Ramp(0, w + 260, seconds), AmbientFrameRate, _rng.NextDouble() * seconds);
        }
    }

    // ── Confetti: small colourful flecks drifting down, twirling ───────────────
    private void AddConfetti(double w, double h, int n)
    {
        for (var i = 0; i < n; i++)
        {
            double size = 5 + _rng.Next(7);
            var fleck = new Rectangle
            {
                Width   = size,
                Height  = size * (0.5 + _rng.NextDouble() * 0.6),
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill    = Solid(Playful[_rng.Next(Playful.Length)]),
                Opacity = 0,
            };
            var spin = new RotateTransform(_rng.Next(360), fleck.Width / 2, fleck.Height / 2);
            var move = new TranslateTransform();
            fleck.RenderTransform = new TransformGroup { Children = { spin, move } };
            Canvas.SetLeft(fleck, _rng.NextDouble() * w);
            Canvas.SetTop(fleck, -20);
            Layer.Children.Add(fleck);

            double seconds = 9 + _rng.Next(9);
            var phase = _rng.NextDouble() * seconds;   // travel and fade share one phase
            Animate(move, TranslateTransform.YProperty, Ramp(0, h + 40, seconds), phaseSeconds: phase);
            Loop(move, TranslateTransform.XProperty, -16, 16, 2.5 + _rng.NextDouble() * 2, _rng.NextDouble());
            Animate(spin, RotateTransform.AngleProperty, Ramp(0, 360, 1.5 + _rng.NextDouble() * 2));
            Animate(fleck, OpacityProperty, Keys(seconds, (0, 0), (0.12, 0.85), (0.82, 0.85), (1, 0)), phaseSeconds: phase);
        }
    }

    // ── Balloons: colourful balloons rising, swaying, fading in and out ────────
    private void AddBalloons(double w, double h, int n)
    {
        for (var i = 0; i < n; i++)
        {
            var color = Playful[i % Playful.Length];
            var scale = 0.95 + _rng.NextDouble() * 0.85;
            var balloon = MakeBalloon(color);

            var move = new TranslateTransform();
            balloon.RenderTransform = new TransformGroup { Children = { new ScaleTransform(scale, scale), move } };
            Canvas.SetLeft(balloon, _rng.NextDouble() * w);
            Canvas.SetTop(balloon, h + 40);
            Cache(balloon, scale);
            Layer.Children.Add(balloon);

            double seconds = 26 + _rng.Next(22);
            var phase = _rng.NextDouble() * seconds;   // travel and fade share one phase
            Animate(move, TranslateTransform.YProperty, Ramp(0, -(h + 120), seconds), phaseSeconds: phase);
            Loop(move, TranslateTransform.XProperty, -14, 14, 3 + _rng.NextDouble() * 2.5, _rng.NextDouble());
            Animate(balloon, OpacityProperty, Keys(seconds, (0, 0), (0.12, 0.92), (0.8, 0.92), (1, 0)), phaseSeconds: phase);
        }
    }

    private static Control MakeBalloon(Color color)
    {
        var c = new Canvas { Width = 40, Height = 60 };

        var body = new RadialGradientBrush { GradientOrigin = Rel(0.36, 0.3), Center = Rel(0.5, 0.45) };
        body.GradientStops.Add(new GradientStop(Lighten(color, 0.45), 0));
        body.GradientStops.Add(new GradientStop(color, 0.6));
        body.GradientStops.Add(new GradientStop(Darken(color, 0.12), 1));

        var bulb = new Ellipse { Width = 36, Height = 44, Fill = Frozen(body) };
        Canvas.SetLeft(bulb, 2);
        Canvas.SetTop(bulb, 2);

        var knot = new Polygon
        {
            Points = [new Point(20, 44), new Point(16, 50), new Point(24, 50)],
            Fill   = Solid(Darken(color, 0.1)),
        };
        var stringLine = new Path
        {
            Data            = Geometry.Parse("M20,50 Q24,56 19,60"),
            Stroke          = Solid(Color.FromArgb(120, 0x55, 0x55, 0x55)),
            StrokeThickness = 1,
        };
        var shine = new Ellipse { Width = 8, Height = 12, Fill = Solid(Color.FromArgb(150, 0xFF, 0xFF, 0xFF)) };
        Canvas.SetLeft(shine, 10);
        Canvas.SetTop(shine, 9);

        c.Children.Add(bulb);
        c.Children.Add(knot);
        c.Children.Add(stringLine);
        c.Children.Add(shine);
        return c;
    }

    private static Color Lighten(Color c, double f) => Color.FromRgb(
        (byte)Math.Clamp(c.R + (255 - c.R) * f, 0, 255),
        (byte)Math.Clamp(c.G + (255 - c.G) * f, 0, 255),
        (byte)Math.Clamp(c.B + (255 - c.B) * f, 0, 255));

    private static Color Darken(Color c, double f) => Color.FromRgb(
        (byte)Math.Clamp(c.R * (1 - f), 0, 255),
        (byte)Math.Clamp(c.G * (1 - f), 0, 255),
        (byte)Math.Clamp(c.B * (1 - f), 0, 255));
}
