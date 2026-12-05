using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

using Nexaflow.Visuals.Avalonia.Common.Controls;

using static Nexaflow.Shell.Themes.Scenes.SceneMotion;
using Path = Avalonia.Controls.Shapes.Path;

namespace Nexaflow.Shell.Themes.Scenes;

public enum GothicSceneVariant
{
    /// <summary>Full night — moon, stars, clouds, the tower skyline, fog and circling bats. Whole window.</summary>
    Full,
    /// <summary>Slim strip — a faint moon glow, a few stars and a couple of bats. For short regions.</summary>
    Strip,
}

/// <summary>
/// The Gothic theme's animated midnight cathedral, realised by <c>ThemedRegion</c> from the theme's <c>Scene.Window</c> template: a
/// bruised-purple night sky with a haloed full moon, faint twinkling stars, slow-drifting clouds, a silhouetted gothic tower skyline
/// (battlements, pointed spires, a handful of arcane-lit lancet windows), low drifting fog and a colony of bats flapping across the
/// dark. Procedural, so it fits the region; never hit-tested.
/// </summary>
public partial class GothicScene : AnimatedScene
{
    public static readonly StyledProperty<GothicSceneVariant> VariantProperty =
        AvaloniaProperty.Register<GothicScene, GothicSceneVariant>(nameof(Variant));

    private readonly Random _rng = new();

    public GothicScene() => InitializeComponent();

    public GothicSceneVariant Variant
    {
        get => GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    protected override Panel SceneLayer => Layer;

    protected override void BuildScene(double w, double h)
    {
        // The moon anchors the composition up in the right sky; the tower rises beneath it left of centre so the silhouette reads
        // backlit. Both scale with the region.
        double moonX = w * 0.74, moonY = h * 0.20;
        var moonR = Math.Clamp(Math.Min(w, h) * 0.085, 26, 88);

        if (Variant == GothicSceneVariant.Full)
        {
            var area   = w * h;
            var stars  = Math.Clamp((int)(area / 9_000.0), 30, 110);
            var clouds = Math.Clamp((int)(w / 300.0), 3, 6);
            var bats   = Math.Clamp((int)(w / 200.0), 6, 14);

            AddMoon(moonX, moonY, moonR);
            AddStars(w, h, stars);
            AddTowerBackdropGlow(w, h);
            AddSkyline(w, h);
            AddTower(w, h);
            AddClouds(w, h, clouds);
            AddFog(w, h);
            AddBats(w, h, bats);
        }
        else
        {
            AddMoon(moonX, moonY, moonR * 0.7);
            AddStars(w, h, 18);
            AddBats(w, h, 3);
        }
    }

    private static RadialGradientBrush Bloom(params (Color Color, double Offset)[] stops)
    {
        var brush = new RadialGradientBrush { Center = Rel(0.5, 0.5), GradientOrigin = Rel(0.5, 0.5), RadiusX = Radius(0.5), RadiusY = Radius(0.5) };
        foreach (var (color, offset) in stops) brush.GradientStops.Add(new GradientStop(color, offset));
        return brush;
    }

    // ── Moon: a pale disc behind a broad lilac halo, breathing slowly ──────────
    private void AddMoon(double cx, double cy, double r)
    {
        // Halo — a wide soft bloom of moonlight bleeding into the night.
        var halo = Bloom((Color.FromArgb(150, 0xCB, 0xBE, 0xF0), 0), (Color.FromArgb(60, 0x8E, 0x76, 0xC8), 0.4), (Color.FromArgb(0, 0x6E, 0x58, 0xA8), 1));
        var hd = r * 7;
        var bloom = new Ellipse { Width = hd, Height = hd, Fill = Frozen(halo) };
        Canvas.SetLeft(bloom, cx - hd / 2);
        Canvas.SetTop(bloom, cy - hd / 2);
        Layer.Children.Add(bloom);
        Loop(bloom, OpacityProperty, 0.55, 0.9, 9, 0, AmbientFrameRate);

        // Disc — lit from the upper-left, cool and bone-pale.
        var disc = new RadialGradientBrush { GradientOrigin = Rel(0.36, 0.32), Center = Rel(0.5, 0.5), RadiusX = Radius(0.6), RadiusY = Radius(0.6) };
        disc.GradientStops.Add(new GradientStop(Color.FromRgb(0xF4, 0xEE, 0xFF), 0));
        disc.GradientStops.Add(new GradientStop(Color.FromRgb(0xDE, 0xD3, 0xF2), 0.7));
        disc.GradientStops.Add(new GradientStop(Color.FromRgb(0xBE, 0xB0, 0xDE), 1));

        var moon = new Ellipse { Width = r * 2, Height = r * 2, Fill = Frozen(disc) };
        Canvas.SetLeft(moon, cx - r);
        Canvas.SetTop(moon, cy - r);
        Layer.Children.Add(moon);

        // A couple of faint craters so the disc isn't a flat circle.
        AddCrater(cx - r * 0.30, cy - r * 0.10, r * 0.26);
        AddCrater(cx + r * 0.28, cy + r * 0.22, r * 0.18);
        AddCrater(cx + r * 0.05, cy - r * 0.38, r * 0.12);
    }

    private void AddCrater(double cx, double cy, double rr)
    {
        var crater = new Ellipse { Width = rr * 2, Height = rr * 2, Fill = Solid(Color.FromArgb(40, 0x9A, 0x8C, 0xBE)) };
        Canvas.SetLeft(crater, cx - rr);
        Canvas.SetTop(crater, cy - rr);
        Layer.Children.Add(crater);
    }

    // ── Stars: faint cold pinpricks scattered across the upper sky, twinkling ──
    private void AddStars(double w, double h, int n)
    {
        for (var i = 0; i < n; i++)
        {
            var size = 1.0 + _rng.NextDouble() * 2.2;
            var star = new Ellipse { Width = size, Height = size, Fill = Solid(Color.FromArgb(235, 0xEC, 0xE6, 0xFF)), Opacity = 0 };
            Canvas.SetLeft(star, _rng.NextDouble() * w);
            Canvas.SetTop(star, _rng.NextDouble() * h * 0.62);   // clear of the tower mass below
            Layer.Children.Add(star);

            Loop(star, OpacityProperty, 0.1, 0.85, 1.4 + _rng.NextDouble() * 2.6, _rng.NextDouble() * 3, AmbientFrameRate);
        }
    }

    // ── A soft violet backlight behind the spire so the silhouette reads against the dark ─
    private void AddTowerBackdropGlow(double w, double h)
    {
        var backlight = Bloom((Color.FromArgb(120, 0x6E, 0x46, 0xB4), 0), (Color.FromArgb(0, 0x4A, 0x2C, 0x80), 1));
        double gw = w * 0.6, gh = h * 0.7;
        var glow = new Ellipse { Width = gw, Height = gh, Fill = Frozen(backlight) };
        Canvas.SetLeft(glow, w * 0.42 - gw / 2);
        Canvas.SetTop(glow, h - gh * 0.78);
        Layer.Children.Add(glow);
        Loop(glow, OpacityProperty, 0.5, 0.85, 11, 0, AmbientFrameRate);
    }

    // ── Skyline: low blunt towers in the distance for depth, anchored to the floor ──
    private void AddSkyline(double w, double h)
    {
        var fill = Solid(Color.FromRgb(0x08, 0x05, 0x12));
        var n = Math.Clamp((int)(w / 200.0), 4, 9);
        for (var i = 0; i < n; i++)
        {
            double tw = 50 + _rng.Next(90);
            var th = h * (0.10 + _rng.NextDouble() * 0.16);
            // The jittered x resolved once, so the body and its merlons share it.
            var x = w * (i / (double)n) + _rng.Next(40) - 20;
            var body = new Rectangle { Width = tw, Height = th, Fill = fill };
            Canvas.SetLeft(body, x);
            Canvas.SetTop(body, h - th);
            Layer.Children.Add(body);

            // A blunt merlon line so even the distant towers read as castellated.
            AddMerlons(x, h - th, tw, 5, fill);
        }
    }

    // ── The dominant gothic tower: tall body, battlements, a steep spire, side pinnacles, and a few lit lancet windows ─
    private void AddTower(double w, double h)
    {
        var stone = Solid(Color.FromRgb(0x05, 0x03, 0x0C));            // near-black silhouette
        var rim   = Solid(Color.FromArgb(90, 0x4A, 0x32, 0x78));       // faint moonlit edge

        var cx   = w * 0.42;
        var bw   = Math.Clamp(w * 0.11, 70, 150);   // body width
        var bh   = h * 0.50;                         // body height
        var left = cx - bw / 2;
        var top  = h - bh;

        var body = new Rectangle { Width = bw, Height = bh, Fill = stone, Stroke = rim, StrokeThickness = 1 };
        Canvas.SetLeft(body, left);
        Canvas.SetTop(body, top);
        Layer.Children.Add(body);

        AddMerlons(left, top, bw, 9, stone);

        // Steep spire rising from the battlements (a tall isosceles triangle and a finial).
        var spireH = bh * 0.55;
        var spireBaseY = top - 8;
        Layer.Children.Add(new Polygon
        {
            Points = [new Point(left - 4, spireBaseY), new Point(left + bw + 4, spireBaseY), new Point(cx, spireBaseY - spireH)],
            Fill = stone, Stroke = rim, StrokeThickness = 1,
        });

        AddFinial(cx, spireBaseY - spireH, stone, rim);

        // Side pinnacles flanking the body, each with its own little spire.
        AddPinnacle(left - bw * 0.32, h, bw * 0.34, bh * 0.62, stone, rim);
        AddPinnacle(left + bw + bw * 0.32 - bw * 0.34, h, bw * 0.34, bh * 0.62, stone, rim);

        // Lit lancet windows — arcane purple, one warm candle, all flickering slowly.
        var colGap = bw / 3;
        AddLancetWindow(left + colGap * 0.6, top + bh * 0.30, bw * 0.16, bh * 0.16, Color.FromRgb(0xC4, 0x9C, 0xFF));
        AddLancetWindow(left + colGap * 1.7, top + bh * 0.30, bw * 0.16, bh * 0.16, Color.FromRgb(0xFF, 0xBE, 0x7A));
        AddLancetWindow(left + colGap * 0.6, top + bh * 0.58, bw * 0.16, bh * 0.16, Color.FromRgb(0xB0, 0x8C, 0xF0));
        AddLancetWindow(left + colGap * 1.7, top + bh * 0.58, bw * 0.16, bh * 0.16, Color.FromRgb(0xC4, 0x9C, 0xFF));
    }

    // Small merlon teeth along the top edge of a tower body.
    private void AddMerlons(double left, double top, double width, double mh, IBrush fill)
    {
        var teeth = Math.Max(3, (int)(width / 16));
        var tw = width / (teeth * 2 - 1);
        for (var i = 0; i < teeth; i++)
        {
            var merlon = new Rectangle { Width = tw, Height = mh, Fill = fill };
            Canvas.SetLeft(merlon, left + i * tw * 2);
            Canvas.SetTop(merlon, top - mh);
            Layer.Children.Add(merlon);
        }
    }

    // A thin cross finial sitting on a spire tip.
    private void AddFinial(double cx, double tipY, IBrush fill, IBrush rim)
    {
        var vertical = new Rectangle { Width = 2.4, Height = 16, Fill = fill, Stroke = rim, StrokeThickness = 0.5 };
        Canvas.SetLeft(vertical, cx - 1.2);
        Canvas.SetTop(vertical, tipY - 16);
        Layer.Children.Add(vertical);
        var across = new Rectangle { Width = 9, Height = 2.4, Fill = fill, Stroke = rim, StrokeThickness = 0.5 };
        Canvas.SetLeft(across, cx - 4.5);
        Canvas.SetTop(across, tipY - 12);
        Layer.Children.Add(across);
    }

    // A slimmer flanking tower with a pointed roof.
    private void AddPinnacle(double left, double floorY, double pw, double ph, IBrush fill, IBrush rim)
    {
        var top = floorY - ph;
        var body = new Rectangle { Width = pw, Height = ph, Fill = fill, Stroke = rim, StrokeThickness = 0.75 };
        Canvas.SetLeft(body, left);
        Canvas.SetTop(body, top);
        Layer.Children.Add(body);

        var roofH = pw * 1.1;
        Layer.Children.Add(new Polygon
        {
            Points = [new Point(left - 2, top), new Point(left + pw + 2, top), new Point(left + pw / 2, top - roofH)],
            Fill = fill, Stroke = rim, StrokeThickness = 0.75,
        });
    }

    // A pointed-arch (lancet) window with a soft glow halo and a brighter core, flickering as if lit by candle or witch-light within.
    private void AddLancetWindow(double left, double top, double ww, double wh, Color light)
    {
        var archH = ww * 0.8;

        // Outer halo, so the light bleeds onto the surrounding stone.
        var halo = Bloom((Color.FromArgb(150, light.R, light.G, light.B), 0), (Color.FromArgb(0, light.R, light.G, light.B), 1));
        var hd = Math.Max(ww, wh) * 2.6;
        var bloom = new Ellipse { Width = hd, Height = hd, Fill = Frozen(halo), Opacity = 0 };
        Canvas.SetLeft(bloom, left + ww / 2 - hd / 2);
        Canvas.SetTop(bloom, top + wh / 2 - hd / 2);
        Layer.Children.Add(bloom);

        // The lit pane itself: a rectangle topped by a pointed arch.
        static string N(double v) => v.ToString(CultureInfo.InvariantCulture);
        var pane = new Path
        {
            Data    = Geometry.Parse($"M0,{N(archH)} L0,{N(archH + wh)} L{N(ww)},{N(archH + wh)} L{N(ww)},{N(archH)} Q{N(ww / 2)},{N(-archH * 0.4)} 0,{N(archH)} Z"),
            Fill    = Solid(Color.FromArgb(220, light.R, light.G, light.B)),
            Opacity = 0,
        };
        Canvas.SetLeft(pane, left);
        Canvas.SetTop(pane, top);
        Layer.Children.Add(pane);

        // Independent slow flicker — the halo and pane share a rhythm but never quite go dark.
        var period = 3.5 + _rng.NextDouble() * 3.5;
        var phase  = _rng.NextDouble() * 2;
        Loop(bloom, OpacityProperty, 0.30, 0.75, period, phase, AmbientFrameRate);
        Loop(pane,  OpacityProperty, 0.55, 1.0, period, phase, AmbientFrameRate);
    }

    // ── Clouds: pale moonlit wisps drifting across the upper sky at varied heights ──
    private void AddClouds(double w, double h, int n)
    {
        for (var i = 0; i < n; i++)
        {
            var cloud = MakeCloud();
            // The banks spread across the upper sky at distinct heights (a ladder and jitter), so a few drift high and a few lower;
            // the moon's line sits within the band, so a couple still cross the disc.
            var frac  = (i + 0.5) / n;
            var baseY = h * (0.04 + 0.42 * frac) + h * 0.04 * (_rng.NextDouble() - 0.5);
            Canvas.SetTop(cloud, baseY);

            var move = new TranslateTransform();
            cloud.RenderTransform = move;
            Layer.Children.Add(cloud);

            var toRight = _rng.Next(2) == 0;
            double startX = toRight ? -260 : w + 260;
            double endX   = toRight ? w + 260 : -260;
            double seconds = 55 + _rng.Next(45);

            Canvas.SetLeft(cloud, startX);
            Animate(move, TranslateTransform.XProperty, Ramp(0, endX - startX, seconds), AmbientFrameRate, _rng.NextDouble() * seconds);
        }
    }

    private Control MakeCloud()
    {
        // A few overlapping moonlit-lavender wisps, soft-edged and faint — visible against the night, and a lighter backdrop a dark
        // bat can silhouette against away from the moon.
        var cloud = new Canvas { Width = 220, Height = 70 };
        var puffs = 4 + _rng.Next(3);
        for (var i = 0; i < puffs; i++)
        {
            double pw = 70 + _rng.Next(90), ph = pw * (0.45 + _rng.NextDouble() * 0.2);
            var wisp = Bloom((Color.FromArgb(72, 0x6E, 0x5C, 0x92), 0), (Color.FromArgb(40, 0x52, 0x42, 0x78), 0.6), (Color.FromArgb(0, 0x40, 0x32, 0x60), 1));
            var puff = new Ellipse { Width = pw, Height = ph, Fill = Frozen(wisp) };
            Canvas.SetLeft(puff, i * 34 - 10 + _rng.Next(18));
            Canvas.SetTop(puff, (70 - ph) * 0.5 + _rng.Next(14) - 7);
            cloud.Children.Add(puff);
        }
        return cloud;
    }

    // ── Fog: low mist rolling along the foot of the tower, drifting and breathing ─
    private void AddFog(double w, double h)
    {
        var n = Math.Clamp((int)(w / 280.0), 3, 6);
        for (var i = 0; i < n; i++)
        {
            double fw = 300 + _rng.Next(280), fh = 110 + _rng.Next(80);
            var mist = Bloom((Color.FromArgb(120, 0x40, 0x32, 0x64), 0), (Color.FromArgb(0, 0x36, 0x2A, 0x56), 1));
            var drift = new TranslateTransform();
            var bank = new Ellipse { Width = fw, Height = fh, Fill = Frozen(mist), Opacity = 0, RenderTransform = drift };
            Canvas.SetLeft(bank, w * (0.05 + 0.9 * i / Math.Max(1, n - 1)) - fw / 2);
            Canvas.SetTop(bank, h - fh * 0.5);
            Layer.Children.Add(bank);

            Loop(bank, OpacityProperty, 0.3, 0.8, 6 + _rng.Next(4), i * 0.7, AmbientFrameRate);
            Loop(drift, TranslateTransform.XProperty, -30, 30, 16 + _rng.Next(10), i * 0.9, AmbientFrameRate);
        }
    }

    // ── Bats: dark silhouettes flapping across the sky, bobbing, looping off-screen ─
    private void AddBats(double w, double h, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var toRight = _rng.Next(2) == 0;
            var scale   = 0.75 + _rng.NextDouble() * 1.25;
            var swooper = _rng.Next(3) == 0;            // some dive in big arcs, most cruise
            var baseY   = h * (0.10 + 0.55 * _rng.NextDouble());

            var bat = MakeBat();
            Canvas.SetTop(bat, baseY);

            var move = new TranslateTransform();
            bat.RenderTransform = new TransformGroup { Children = { About(new ScaleTransform(toRight ? scale : -scale, scale), 15, 7), move } };
            Cache(bat, scale);
            Layer.Children.Add(bat);

            double startX = toRight ? -120 : w + 120;
            double endX   = toRight ? w + 120 : -120;
            double seconds = 14 + _rng.Next(16);

            // Parked at its start; the crossing translates from there.
            Canvas.SetLeft(bat, startX);
            Animate(move, TranslateTransform.XProperty, Ramp(0, endX - startX, seconds), phaseSeconds: _rng.NextDouble() * seconds);

            // Erratic flight bob — swoopers dip far, cruisers barely waver.
            double amp = swooper ? 40 + _rng.Next(40) : 10 + _rng.Next(12);
            Loop(move, TranslateTransform.YProperty, -amp, amp, (swooper ? 2.6 : 3.2) + _rng.NextDouble() * 2, _rng.NextDouble());
        }
    }

    private Control MakeBat()
    {
        // A near-black silhouette, a true shadow against the moon and the moonlit clouds, with only the faintest violet rim.
        var brush  = Solid(Color.FromArgb(238, 0x0C, 0x06, 0x14));
        var stroke = Solid(Color.FromArgb(70, 0x3A, 0x26, 0x60));
        var bat    = new Canvas { Width = 30, Height = 14 };

        // The wings live in their own canvas so a vertical squash animates a believable flap.
        var wings = new Canvas { Width = 30, Height = 14 };
        var flap  = new ScaleTransform(1, 1);
        wings.RenderTransform = About(flap, 15, 7);

        // Left membrane: swept up to the tip, scalloped trailing edge back to the body.
        wings.Children.Add(new Polygon
        {
            Points =
            [
                new Point(15, 5), new Point(8, 3), new Point(2, 5), new Point(1, 7),
                new Point(4, 6), new Point(5, 8), new Point(8, 6), new Point(9, 8),
                new Point(12, 6), new Point(13, 8), new Point(15, 7),
            ],
            Fill = brush, Stroke = stroke, StrokeThickness = 0.6,
        });
        // Right membrane: the mirror image about x = 15.
        wings.Children.Add(new Polygon
        {
            Points =
            [
                new Point(15, 5), new Point(22, 3), new Point(28, 5), new Point(29, 7),
                new Point(26, 6), new Point(25, 8), new Point(22, 6), new Point(21, 8),
                new Point(18, 6), new Point(17, 8), new Point(15, 7),
            ],
            Fill = brush, Stroke = stroke, StrokeThickness = 0.6,
        });

        // Body and two tiny ears.
        var body = new Ellipse { Width = 3, Height = 7, Fill = brush };
        Canvas.SetLeft(body, 13.5);
        Canvas.SetTop(body, 3.5);
        var ears = new Polygon
        {
            Points = [new Point(13.6, 4), new Point(14.3, 1.5), new Point(15, 4), new Point(15, 4), new Point(15.7, 1.5), new Point(16.4, 4)],
            Fill   = brush,
        };

        bat.Children.Add(wings);
        bat.Children.Add(body);
        bat.Children.Add(ears);

        // Quick wing-beat — wings sweep down and lift, never fully flat.
        Animate(flap, ScaleTransform.ScaleYProperty, Swing(1.0, 0.45, 0.22 + _rng.NextDouble() * 0.12, SineInOut));
        return bat;
    }
}
