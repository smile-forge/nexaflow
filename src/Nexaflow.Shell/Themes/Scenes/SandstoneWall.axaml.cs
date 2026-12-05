using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

using Nexaflow.Visuals.Avalonia.Common.Controls;

using static Nexaflow.Shell.Themes.Scenes.SceneMotion;

namespace Nexaflow.Shell.Themes.Scenes;

/// <summary>
/// The Sandstone theme's cut-sandstone wall, realised by <c>ThemedRegion</c> from the theme's <c>Scene.Window</c> template: an ashlar
/// masonry of tone-varied blocks with recessed mortar joints and lit top edges, given life by a large warm sun glow travelling
/// slowly across the wall and a few soft shadows drifting over the stone. Procedural, so it fits the region; never hit-tested.
/// </summary>
public partial class SandstoneWall : AnimatedScene
{
    private readonly Random _rng = new();

    public SandstoneWall() => InitializeComponent();

    protected override Panel SceneLayer => Layer;

    protected override void BuildScene(double w, double h)
    {
        AddBlocks(w, h);
        AddSunSweep(w, h);
        AddShadowPlay(w, h);
    }

    // ── Masonry: courses of tone-varied ashlar blocks, recessed joints, lit top edges ─
    private void AddBlocks(double w, double h)
    {
        var mortar    = Solid(Color.FromArgb(165, 0x5A, 0x46, 0x30));
        var highlight = Solid(Color.FromArgb(70, 0xFF, 0xF2, 0xD4));
        const double courseH = 78;
        var row = 0;

        for (var y = -courseH * 0.35; y < h; y += courseH, row++)
        {
            double offset = row % 2 == 0 ? 0 : -(150 + _rng.Next(90));
            for (var x = offset; x < w;)
            {
                double bw = 140 + _rng.Next(120);
                // Natural stone tone variation around a warm sandstone base.
                var dv = _rng.Next(-20, 16);
                var fill = Color.FromRgb(
                    Clamp(0xC4 + dv + _rng.Next(-6, 6)),
                    Clamp(0xA8 + dv),
                    Clamp(0x7A + dv - _rng.Next(0, 9)));

                var block = new Rectangle
                {
                    Width           = bw + 1.5,
                    Height          = courseH + 1.5,
                    Fill            = Solid(fill),
                    Stroke          = mortar,
                    StrokeThickness = 1.5,
                };
                Canvas.SetLeft(block, x);
                Canvas.SetTop(block, y);
                Layer.Children.Add(block);

                // Sunlit top lip of the cut stone.
                var lip = new Rectangle { Width = Math.Max(0, bw - 4), Height = 1.5, Fill = highlight };
                Canvas.SetLeft(lip, x + 2);
                Canvas.SetTop(lip, y + 2.5);
                Layer.Children.Add(lip);

                x += bw;
            }
        }
    }

    // ── Sun sweep: a broad warm glow that travels slowly across the wall ───────
    private void AddSunSweep(double w, double h)
    {
        var glow = new RadialGradientBrush
        {
            Center         = Rel(0.5, 0.4),
            GradientOrigin = Rel(0.5, 0.35),
            RadiusX        = Radius(0.6),
            RadiusY        = Radius(0.85),
        };
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(155, 0xFF, 0xE7, 0xB0), 0));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(52, 0xFF, 0xD7, 0x8E), 0.5));
        glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xD7, 0x8E), 1));

        var drift = new TranslateTransform();
        var sun = new Rectangle { Width = w * 0.95, Height = h * 1.3, Fill = Frozen(glow), RenderTransform = drift };
        Canvas.SetLeft(sun, 0);
        Canvas.SetTop(sun, -h * 0.15);
        Layer.Children.Add(sun);

        // One slow drift right, then back — the sun progressing across the wall over ~75s each way.
        Animate(drift, TranslateTransform.XProperty, Swing(-w * 0.42, w * 0.5, 75, SineInOut), AmbientFrameRate);
        Loop(sun, OpacityProperty, 0.72, 1.0, 19, 0, AmbientFrameRate);
    }

    // ── Shadow play: a few soft shadows drifting slowly over the stone ─────────
    private void AddShadowPlay(double w, double h)
    {
        for (var i = 0; i < 3; i++)
        {
            var soft = new RadialGradientBrush();
            soft.GradientStops.Add(new GradientStop(Color.FromArgb(70, 0x28, 0x1B, 0x0F), 0));
            soft.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0x28, 0x1B, 0x0F), 1));

            double sw = w * (0.42 + _rng.NextDouble() * 0.3), sh = h * (0.42 + _rng.NextDouble() * 0.3);
            var drift = new TranslateTransform();
            var shade = new Ellipse { Width = sw, Height = sh, Fill = Frozen(soft), Opacity = 0, RenderTransform = drift };
            Canvas.SetLeft(shade, _rng.NextDouble() * w - sw / 2);
            Canvas.SetTop(shade, _rng.NextDouble() * h - sh / 2);
            Layer.Children.Add(shade);

            Loop(shade, OpacityProperty, 0.1, 0.42, 12 + _rng.Next(8), i * 3, AmbientFrameRate);
            Loop(drift, TranslateTransform.XProperty, -w * 0.12, w * 0.12, 32 + _rng.Next(20), i * 4, AmbientFrameRate);
            Loop(drift, TranslateTransform.YProperty, -h * 0.06, h * 0.06, 26 + _rng.Next(16), i * 5, AmbientFrameRate);
        }
    }

    private static byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);
}
