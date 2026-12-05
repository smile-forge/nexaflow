using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

using Nexaflow.Visuals.Avalonia.Common.Controls;

using static Nexaflow.Shell.Themes.Scenes.SceneMotion;
using Path = Avalonia.Controls.Shapes.Path;

namespace Nexaflow.Shell.Themes.Scenes;

/// <summary>
/// The Flowers backdrop: four or five rough horizontal beds with plants growing up out of them — daisies, roses, tulips, poppies,
/// lilies, spikes, bell sprays, pompoms and sunflowers, among leaves, fronds, grasses, gypsophila and berry sprigs — drawn once over
/// unprinted paper and then left completely alone. Theme art for the Flowers theme's <c>StillScene.Window</c>.
///
/// <para><b>A planting uses only some of them.</b> Fourteen motifs are available and a launch draws a handful — four to six flowers
/// and three or four fillers, chosen from the seed. Showing everything every time averages every launch into the same picture; a
/// subset gives each launch a character of its own.</para>
///
/// <para><b>The composition is beds, not a scatter</b>, and that is why it reads as planting rather than as wallpaper:</para>
/// <list type="number">
///   <item><b>Every plant is rooted on a line.</b> Motifs anchor at the foot of the stem, not at their centre — the render origin is
///   the root — so scaling and leaning both leave that point where it is, the way a real stem behaves.</item>
///   <item><b>Everything grows upward.</b> Orientation is a lean from the root, never a spin.</item>
///   <item><b>The lean fans away from the centre line</b>, by <see cref="FanDegrees"/> at the margins: what a bunch does, held in
///   the middle and opening at the top.</item>
///   <item><b>The greenery runs on its own lines.</b> Filler beds sit between the flower lines, at a tighter pitch and a little
///   smaller, so the flower rows stand out of them.</item>
///   <item><b>Stem length varies independently of head size</b>, so a tall thin stem stands next to a short fat one.</item>
/// </list>
///
/// <para>Beds recede upward: the back bed is drawn smaller and paler, which is the whole of the depth available to a still picture,
/// and beds are drawn back to front. Motifs are shaded rather than flat-filled; nothing animates, so the whole plate is rasterised
/// once into a single cached texture and the shading is free from the second frame onward.</para>
///
/// <para>It never animates: it derives from <see cref="AnimatedScene"/> for the build and rebuild cycle and the cache pass, and asks
/// for no frames — which is what earns it the <c>StillScene.*</c> key the battery policy does not suppress. The whole planting is one
/// child of the layer, so it caches as one texture. And the beds are drawn once per instance, not once per build: a resize lays out
/// the beds it already has and reaches further along them, rather than replanting under the user.</para>
///
/// <para>Colours are literals: this file is the theme's art.</para>
/// </summary>
public partial class FlowerbedScene : AnimatedScene
{
    public FlowerbedScene() => InitializeComponent();

    protected override Panel SceneLayer => Layer;

    /// <summary>Motifs are authored in a nominal 100-unit-wide box and scaled to their planted size.</summary>
    private const double Box = 100;

    /// <summary>Centre of a flower head in box coordinates. Heads occupy roughly y 0..64; the stem runs from just under the head down
    /// to the root, and its length is what varies per plant.</summary>
    private const double HeadY = 32, HeadFoot = 62;

    /// <summary>Slots along a bed, and beds in a planting — ceilings: how many are planted follows from how many fit the region at a
    /// fixed pixel pitch, so a bigger window shows more of the same planting rather than the same planting stretched.</summary>
    private const int PerBed = 60, MaxBeds = 24;

    /// <summary>How a filler bed differs from a flower bed: between the flower lines, at a tighter pitch, a little smaller.</summary>
    private const double FillerLift = 0.45, FillerPitch = 0.62, FillerScale = 0.82;

    /// <summary>Separation between neighbours along a bed, and between beds, as multiples of a plant's own size — never fractions of
    /// the window, or flowers would slide together as it narrows. The bed gap is far shorter than a plant is tall, so beds overlap and
    /// read as one deep border.</summary>
    private const double PitchFactor = 0.72, BedGapFactor = 0.83;

    /// <summary>How far a plant at the very edge leans away from the centre line. Small: the pivot is the root, so the head of a tall
    /// plant travels a long way for a few degrees.</summary>
    private const double FanDegrees = 15;

    /// <summary>How much two neighbouring heads may overlap before they are pushed apart — some overlap is what makes a bed look
    /// planted rather than laid out; this only stops the pile-ups a jittered position produces by chance.</summary>
    private const double Crowd = 0.62;

    /// <summary>The most a stem's foot can sit to one side of its head, in box units: a bend in the stem, not a lean of the plant.</summary>
    private const double MaxCurve = 30;

    /// <summary>How faint the whole plate sits behind the shell — one number to balance against the theme's page veil.</summary>
    private const double PlateOpacity = 0.62;

    // ── The plate's own colours ────────────────────────────────────────────────────────────────
    private static readonly Color[] Blooms =
    [
        Color.FromRgb(0xC4, 0x40, 0x5C),   // zinnia rose
        Color.FromRgb(0xE0, 0x6A, 0x86),   // cosmos pink
        Color.FromRgb(0xC9, 0x27, 0x3C),   // deep red
        Color.FromRgb(0xE4, 0x70, 0x2A),   // orange bloom
        Color.FromRgb(0xE8, 0xA6, 0x2E),   // marigold
        Color.FromRgb(0x7A, 0x64, 0xB0),   // lavender petal
        Color.FromRgb(0xF0, 0x8A, 0x7C),   // coral
        Color.FromRgb(0xCD, 0xAA, 0x1E),   // sunflower ray
    ];

    private static readonly Color[] Greens =
    [
        Color.FromRgb(0x2F, 0x7D, 0x4E),   // stem green
        Color.FromRgb(0x3E, 0x8E, 0x52),   // leaf
        Color.FromRgb(0x57, 0xA0, 0x5A),   // mid green
        Color.FromRgb(0x8C, 0xA8, 0x3F),   // olive frond
        Color.FromRgb(0xA8, 0xC7, 0x9A),   // sage
        Color.FromRgb(0x1F, 0x3D, 0x5C),   // the plate's one navy leaf
    ];

    private static readonly Color[] Berries =
    [
        Color.FromRgb(0x2F, 0xA7, 0x92),   // teal berry
        Color.FromRgb(0xE0, 0x6A, 0x86),   // pink berry
        Color.FromRgb(0xC9, 0x27, 0x3C),   // red berry
        Color.FromRgb(0x2E, 0x9B, 0xC4),   // sky berry
    ];

    /// <summary>Flower hearts and the pale inner rings of a rose — the plate's cream and butter tones.</summary>
    private static readonly Color[] Hearts =
    [
        Color.FromRgb(0xF6, 0xE8, 0xC8),
        Color.FromRgb(0xFA, 0xF2, 0xDE),
        Color.FromRgb(0xE8, 0xA6, 0x2E),
    ];

    private static readonly Color StemColour = Color.FromRgb(0x7C, 0x5F, 0x6D);   // dusty mauve stem

    private enum Motif
    {
        // Flowers
        Daisy, Rose, Tulip, Poppy, Lily, Spike, Bell, Pompom, Sunflower,
        // Filler — the greenery and the small stuff a bunch is mostly made of
        Leaf, Frond, Grass, Gyp, Berries,
    }

    private static readonly Motif[] AllFlowers =
        [Motif.Daisy, Motif.Rose, Motif.Tulip, Motif.Poppy, Motif.Lily, Motif.Spike, Motif.Bell, Motif.Pompom, Motif.Sunflower];

    private static readonly Motif[] AllFiller = [Motif.Leaf, Motif.Frond, Motif.Grass, Motif.Gyp, Motif.Berries];

    /// <summary>The flowers that hold up at better than twice size. A rose is concentric rings — a flower at 70px and a bullseye at
    /// 250 — and a bell spray is fine detail for the same reason.</summary>
    private static readonly Motif[] FeatureFlowers = [Motif.Daisy, Motif.Tulip, Motif.Poppy, Motif.Lily, Motif.Sunflower, Motif.Pompom];

    /// <summary>One plant on a bed: where it stands along the bed, and everything about it that must survive a resize unchanged.
    /// <c>Stem</c> is in box units and independent of <c>Scale</c>.</summary>
    private readonly record struct Plant(
        int Slot, double Jitter, double Wobble, double Scale, double Stem,
        double CurveMag, bool CurveWithFan, double TiltJitter, Motif Kind, int ColourSeed);

    /// <summary>A bed: its plants, the phase that offsets the whole run along the pitch (so plants do not line up in columns across
    /// the beds), and whether it is a flower bed or a filler one.</summary>
    private readonly record struct Bed(Plant[] Plants, double Phase, bool IsFiller);

    // A different planting every launch: the seed is taken once, when the scene is constructed.
    private readonly int _seed = Random.Shared.Next();
    private Bed[]? _beds;

    protected override void BuildScene(double width, double height)
    {
        var beds = _beds ??= GenerateBeds();

        // Size follows the short edge, and every gap is a fixed multiple of it in pixels: a wider window reaches further along each
        // bed; a taller one reveals more beds.
        var basis  = Math.Clamp(Math.Min(width, height) / 7.0, 90, 230);
        var pitch  = basis * PitchFactor;
        var bedGap = basis * BedGapFactor;

        // How many beds the region can show; depth is graded over these, not over MaxBeds.
        var visible = Math.Clamp((int)((height + bedGap) / bedGap) + 1, 1, beds.Length);

        // Everything into one canvas: the base's cache pass makes the entire plate one texture.
        var field = new Canvas { Opacity = PlateOpacity };

        // Two layers: every filler bed, then every flower bed, each back to front. Bed 0 is nearest and roots just past the bottom
        // edge, so the front planting is cropped by it. Filler goes behind the flowers whatever ladder position it holds — greenery
        // behind, flowers in front.
        for (var layer = 0; layer < 2; layer++)
        for (var b = beds.Length - 1; b >= 0; b--)
        {
            var bed = beds[b];
            if (bed.IsFiller != (layer == 0)) continue;

            // A filler bed is lifted off the flower ladder so the greenery runs between the flower lines.
            var bedY = height + bedGap * 0.08 - b * bedGap - (bed.IsFiller ? bedGap * FillerLift : 0);
            if (bedY < -bedGap * 0.35) continue;

            // 1 at the front bed, 0 at the back: smaller and paler with distance.
            var depth    = visible == 1 ? 1 : 1 - Math.Min(b, visible - 1) / (double)(visible - 1);
            var bedScale = (0.70 + depth * 0.30) * (bed.IsFiller ? FillerScale : 1);
            var rowPitch = pitch * (bed.IsFiller ? FillerPitch : 1);

            // Nested, so the bed's opacity composites into the single cached texture above.
            var row     = new Canvas { Opacity = 0.58 + depth * 0.42 };
            var planted = bed.Plants[..Math.Min(PerBed, (int)(width / rowPitch) + 2)];

            // Slots are in order along the bed, so the prefix is its left-hand run and a wider window extends it rightward.
            var px = new double[planted.Length];
            var hw = new double[planted.Length];
            for (var i = 0; i < planted.Length; i++)
            {
                px[i] = (planted[i].Slot + planted[i].Jitter + bed.Phase) * rowPitch;
                // A head is roughly 62 of the 100 box units across; that is what must not collide.
                hw[i] = basis * planted[i].Scale * bedScale * 0.62;
            }

            // Ease the pile-ups: two sweeps of pairwise pushing, in x only, where heads overlap by more than Crowd.
            for (var sweep = 0; sweep < 2; sweep++)
            {
                for (var i = 1; i < planted.Length; i++) Separate(px, hw, i - 1, i);
                for (var i = planted.Length - 1; i > 0; i--) Separate(px, hw, i - 1, i);
            }

            // Largest first, so the tall plants stand behind the low ones within their own bed.
            var order = Enumerable.Range(0, planted.Length).ToArray();
            Array.Sort(order, (i, j) => planted[j].Scale.CompareTo(planted[i].Scale));

            foreach (var idx in order)
            {
                var p    = planted[idx];
                var k    = basis * p.Scale * bedScale / Box;
                var root = HeadFoot + p.Stem;          // the foot of this plant's stem, in box units

                // Where the plant ended up across the window — the fan and the bend both follow the relaxed position.
                var nx      = width < 1 ? 0.5 : px[idx] / width;
                var fanSign = nx < 0.5 ? -1 : 1;
                var curve   = p.CurveMag * MaxCurve * (p.CurveWithFan ? fanSign : -fanSign);
                var tilt    = (nx - 0.5) * 2 * FanDegrees + p.TiltJitter;

                var motif = Draw(p.Kind, p.Stem, curve, new Random(p.ColourSeed));
                motif.Width  = Box;
                motif.Height = root;

                // The root, not the centre: a plant grows out of the ground and leans from it, so the scale and the tilt both leave
                // that point where it is.
                motif.RenderTransformOrigin = Rel(0.5, 1.0);
                motif.RenderTransform = new TransformGroup { Children = { new ScaleTransform(k, k), new RotateTransform(tilt) } };

                Canvas.SetLeft(motif, px[idx] - Box / 2);
                Canvas.SetTop(motif, bedY + p.Wobble * bedGap - root);
                row.Children.Add(motif);
            }

            field.Children.Add(row);
        }

        SceneLayer.Children.Add(field);
    }

    /// <summary>Pushes two neighbours apart, half the shortfall each, if their heads overlap by more than <see cref="Crowd"/> allows.</summary>
    private static void Separate(double[] x, double[] w, int a, int b)
    {
        var need = (w[a] + w[b]) * 0.5 * Crowd;
        var gap  = x[b] - x[a];
        if (gap >= need) return;

        var push = (need - gap) * 0.5;
        x[a] -= push;
        x[b] += push;
    }

    /// <summary>The beds, in slots rather than coordinates — generated once and laid out at whatever pitch the region wants.</summary>
    private Bed[] GenerateBeds()
    {
        var rng     = new Random(_seed);
        var species = ChooseSpecies(rng);
        var beds    = new Bed[MaxBeds];

        // The roles alternate, starting on either, so the front bed is sometimes flowers and sometimes greenery.
        var roleStart = rng.Next(2);

        for (var b = 0; b < beds.Length; b++)
        {
            var isFiller = (b + roleStart) % 2 == 1;
            var bed      = new Plant[PerBed];

            for (var i = 0; i < PerBed; i++)
            {
                // Mostly modest, with roughly one in five a feature bloom; filler has no feature tier.
                var feature = !isFiller && rng.NextDouble() < 0.20;
                var scale   = feature ? 1.30 + rng.NextDouble() * 0.45 : 0.62 + rng.NextDouble() * 0.62;

                var kind = isFiller ? species.Filler[rng.Next(species.Filler.Length)]
                         : feature  ? PickFeatureKind(species.Flowers, rng)
                                    : species.Flowers[rng.Next(species.Flowers.Length)];

                bed[i] = new Plant(
                    Slot:   i,
                    // Under half a pitch either way, so the slots stay in order and the prefix is the bed's left run.
                    Jitter: (rng.NextDouble() - 0.5) * 0.84,
                    Wobble: (rng.NextDouble() - 0.5) * 0.10,
                    Scale:  scale,
                    // A wide range, uncorrelated with Scale; filler runs longer and thinner than the flowers it stands behind.
                    Stem: kind is Motif.Frond or Motif.Berries or Motif.Gyp or Motif.Grass
                              ? 75 + rng.NextDouble() * 105
                              : 42 + rng.NextDouble() * 108,
                    // Squared, so most stems are near-straight and a few sweep hard; usually curving the way the plant leans.
                    CurveMag:     Math.Pow(rng.NextDouble(), 2),
                    CurveWithFan: rng.NextDouble() < 0.72,
                    // On top of the fan. Foliage swings wider than a flower head, which turns to face you.
                    TiltJitter: (rng.NextDouble() * 2 - 1) * (kind is Motif.Leaf or Motif.Frond or Motif.Grass ? 14 : 7),
                    Kind:       kind,
                    ColourSeed: rng.Next());
            }

            beds[b] = new Bed(bed, rng.NextDouble(), isFiller);
        }

        return beds;
    }

    /// <summary>This planting's species: a few flowers and a few fillers out of everything the plate can draw.</summary>
    private static (Motif[] Flowers, Motif[] Filler) ChooseSpecies(Random rng) =>
        (Sample(AllFlowers, 4 + rng.Next(3), rng), Sample(AllFiller, 3 + rng.Next(2), rng));

    /// <summary><paramref name="n"/> distinct members of <paramref name="bank"/>, chosen uniformly.</summary>
    private static Motif[] Sample(Motif[] bank, int n, Random rng)
    {
        var pool = (Motif[])bank.Clone();
        for (var i = pool.Length - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }
        return pool[..Math.Min(n, pool.Length)];
    }

    /// <summary>A feature plant is one of this planting's own flowers that survives being enlarged — a daisy when there is none.</summary>
    private static Motif PickFeatureKind(Motif[] flowers, Random rng)
    {
        var eligible = Array.FindAll(flowers, f => Array.IndexOf(FeatureFlowers, f) >= 0);
        return eligible.Length == 0 ? Motif.Daisy : eligible[rng.Next(eligible.Length)];
    }

    private static Canvas Draw(Motif kind, double stem, double curve, Random rng) => kind switch
    {
        Motif.Daisy     => Daisy(stem, curve, rng),
        Motif.Rose      => Rose(stem, curve, rng),
        Motif.Tulip     => Tulip(stem, curve, rng),
        Motif.Leaf      => Leaf(stem, curve, rng),
        Motif.Berries   => BerrySprig(stem, curve, rng),
        Motif.Gyp       => Gyp(stem, curve, rng),
        Motif.Grass     => Grass(stem, curve, rng),
        Motif.Poppy     => Poppy(stem, curve, rng),
        Motif.Lily      => Lily(stem, curve, rng),
        Motif.Spike     => Spike(stem, curve, rng),
        Motif.Bell      => Bells(stem, curve, rng),
        Motif.Pompom    => Pompom(stem, curve, rng),
        Motif.Sunflower => Sunflower(stem, curve, rng),
        _               => Frond(stem, curve, rng),
    };

    // ── Motifs ────────────────────────────────────────────────────────────────────────────────
    // Each is authored 100 units wide with its head around y=HeadY, its stem running down to y = HeadFoot + stem, and its root at the
    // bottom edge of the element. Geometry strings are formatted invariantly: a culture that writes decimals with a comma would turn
    // "72.5,50" into three numbers.

    private static Path Stroked(string data, IBrush stroke, double thickness, bool rounded = true) => new()
    {
        Data            = Geometry.Parse(data),
        Stroke          = stroke,
        StrokeThickness = thickness,
        StrokeLineCap   = rounded ? PenLineCap.Round : PenLineCap.Flat,
    };

    /// <summary>
    /// A stem from just under the head down to the root, carrying a leaf or two: once every head is on a stem, the shared vertical
    /// turns a row into a border.
    /// </summary>
    private static void AddStem(Canvas canvas, double top, double stem, double curve, Color green, Random rng)
    {
        var root = HeadFoot + stem;
        var dark = new SolidColorBrush(Darken(green, 0.16));

        // The bend: a real stem leaves the ground offset from where its head ends up and straightens as it rises, so the curve is
        // spent between the root and the head rather than out and back. The head stays at x=50 either way.
        var footX = 50 + curve;
        var ctlX  = 50 + curve * 0.34;
        var ctlY  = (top + root) / 2;

        canvas.Children.Add(Stroked(FormattableString.Invariant($"M {footX},{root} Q {ctlX},{ctlY} 50,{top}"), dark, 3.2));

        // One leaf per ~55 units of stem, each on the curve rather than on the straight line the stem no longer is.
        var leaves = Math.Clamp((int)(stem / 55) + 1, 1, 3);
        for (var i = 0; i < leaves; i++)
        {
            var t      = 0.66 - i * 0.26;                    // measured from the root upward
            var (x, y) = Bend(t, footX, root, ctlX, ctlY, 50, top);
            var dir    = i % 2 == 0 ? -1 : 1;
            var len    = (0.22 + rng.NextDouble() * 0.16) * (stem + 60);

            var leaf = new Path
            {
                Data = Geometry.Parse(BladePath(len, rng)),
                // Lit along its length: pale where it turns to the light, the base green in its shadow.
                Fill = Sweep(Lighten(green, 0.30), green, horizontal: true),
                RenderTransform = new TransformGroup
                {
                    Children = { new ScaleTransform(dir, 1), new RotateTransform(-28 - rng.NextDouble() * 14), new TranslateTransform(x, y) },
                },
            };
            canvas.Children.Add(leaf);
        }
    }

    /// <summary>
    /// One blade, pointing along +x from (0,0), and never the same shape twice: both edges get their own belly, the widest point slides
    /// along the length, and the tip lifts or droops — a stem hung with identical leaves reads as a machined part.
    /// </summary>
    private static string BladePath(double len, Random rng)
    {
        var up1   = len * (0.16 + rng.NextDouble() * 0.17);
        var up2   = len * (0.09 + rng.NextDouble() * 0.21);
        var dn1   = len * (0.07 + rng.NextDouble() * 0.15);
        var dn2   = len * (0.05 + rng.NextDouble() * 0.17);
        var tipY  = len * (rng.NextDouble() * 0.32 - 0.13);   // curled up, or drooping
        var waist = 0.22 + rng.NextDouble() * 0.20;

        // Each fragment invariant on its own: concatenating interpolated strings first produces a plain string, which Invariant cannot
        // then take back and re-format.
        return FormattableString.Invariant($"M 0,0 C {len * waist},{-up1} {len * (1 - waist)},{-up2} {len},{tipY} ")
             + FormattableString.Invariant($"C {len * (1 - waist * 0.9)},{tipY + dn2} {len * waist * 0.9},{dn1} 0,0 Z");
    }

    /// <summary>A point on a quadratic bend, so anything hung off a stem sits on the curve.</summary>
    private static (double X, double Y) Bend(double t, double x0, double y0, double x1, double y1, double x2, double y2)
    {
        var u = 1 - t;
        return (u * u * x0 + 2 * u * t * x1 + t * t * x2, u * u * y0 + 2 * u * t * y1 + t * t * y2);
    }

    /// <summary>Radiating strap petals around a disc — daisies and cosmos. Two rings, the back one darker and offset by half a step,
    /// so the head has a front and a behind.</summary>
    private static Canvas Daisy(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var petal  = Pick(Blooms, rng);
        var heart  = Pick(Hearts, rng);

        AddStem(canvas, HeadY + 10, stem, curve, Pick(Greens, rng), rng);

        var petals = 8 + rng.Next(6);
        var petalW = 11 + rng.NextDouble() * 4;
        var petalH = 25 + rng.NextDouble() * 8;

        // Back ring first: darker, a little longer, half a step around — the petals between the front ones give the head thickness.
        AddPetalRing(canvas, petals, petalW * 0.92, petalH * 1.12, 180.0 / petals, Sweep(Darken(petal, 0.24), Darken(petal, 0.40)));
        AddPetalRing(canvas, petals, petalW, petalH, 0, Sweep(Lighten(petal, 0.26), Darken(petal, 0.10)));

        // Disc: lit from the upper left, with a ring of seed dots inside it.
        var d = 15 + rng.NextDouble() * 7;
        canvas.Children.Add(Dome(50 - d / 2, HeadY - d / 2, d, heart));

        var dots = 6 + rng.Next(4);
        for (var i = 0; i < dots; i++)
        {
            var a = i * 2 * Math.PI / dots + rng.NextDouble() * 0.3;
            var dot = new Ellipse { Width = d * 0.16, Height = d * 0.16, Fill = new SolidColorBrush(Darken(heart, 0.34)) };
            Canvas.SetLeft(dot, 50 + Math.Cos(a) * d * 0.26 - d * 0.08);
            Canvas.SetTop(dot, HeadY + Math.Sin(a) * d * 0.26 - d * 0.08);
            canvas.Children.Add(dot);
        }

        return canvas;
    }

    /// <summary>One ring of strap petals about the head centre.</summary>
    private static void AddPetalRing(Canvas canvas, int petals, double w, double h, double phase, IBrush fill)
    {
        for (var i = 0; i < petals; i++)
        {
            var e = new Ellipse { Width = w, Height = h, Fill = fill };
            // Directly above the head centre, then turned about it.
            Canvas.SetLeft(e, 50 - w / 2);
            Canvas.SetTop(e, HeadY - h - 5);
            e.RenderTransform = new RotateTransform(phase + i * 360.0 / petals, w / 2, h + 5);
            canvas.Children.Add(e);
        }
    }

    /// <summary>Concentric offset rings — a cabbage rose. Each ring is domed rather than flat, which turns circles into curled petals.</summary>
    private static Canvas Rose(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var outer  = Pick(Blooms, rng);

        AddStem(canvas, HeadY + 8, stem, curve, Pick(Greens, rng), rng);

        var rings = 4 + rng.Next(2);
        double r = 29;
        for (var i = 0; i < rings; i++)
        {
            // Each ring drifts off the last — toward the light, so the shading reads as a curl rather than an accident.
            var ox   = (rng.NextDouble() - 0.5) * 5 - 1.5;
            var oy   = (rng.NextDouble() - 0.5) * 5 - 1.5;
            var tone = i % 2 == 0 ? outer : Lighten(outer, 0.30);

            canvas.Children.Add(new Ellipse
            {
                Width  = r * 2,
                Height = r * 2,
                Fill   = Sweep(Lighten(tone, 0.22), Darken(tone, 0.18)),
                Margin = new Thickness(50 - r + ox, HeadY - r + oy, 0, 0),
            });
            r *= 0.70;
        }

        return canvas;
    }

    /// <summary>Three tapered petals on a stem — tulips and lotus heads. The outer two are shaded down so the middle one reads nearest.</summary>
    private static Canvas Tulip(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var petal  = Pick(Blooms, rng);

        const double Base = 46;                     // where the petals meet the stem
        AddStem(canvas, Base - 4, stem, curve, Pick(Greens, rng), rng);

        foreach (var lean in new[] { -33.0, 33.0 })
        {
            var e = new Ellipse { Width = 23, Height = 40, Fill = Sweep(Lighten(petal, 0.16), Darken(petal, 0.26)) };
            Canvas.SetLeft(e, 50 - 11.5);
            Canvas.SetTop(e, Base - 40);
            e.RenderTransform = new RotateTransform(lean, 11.5, 40);
            canvas.Children.Add(e);
        }

        var centre = new Ellipse { Width = 25, Height = 46, Fill = Sweep(Lighten(petal, 0.34), Darken(petal, 0.08)) };
        Canvas.SetLeft(centre, 50 - 12.5);
        Canvas.SetTop(centre, Base - 46);
        canvas.Children.Add(centre);

        // A highlight down the near petal — the one mark that most says "rounded".
        var gleam = new Ellipse { Width = 6, Height = 20, Fill = new SolidColorBrush(Lighten(petal, 0.55)) { Opacity = 0.65 } };
        Canvas.SetLeft(gleam, 50 - 8);
        Canvas.SetTop(gleam, Base - 40);
        canvas.Children.Add(gleam);

        return canvas;
    }

    /// <summary>A pointed blade on its own stem, with the far half in shadow beyond the midrib — the cheapest way to make a flat
    /// shape look folded.</summary>
    private static Canvas Leaf(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var green  = Pick(Greens, rng);
        var belly  = 17 + rng.NextDouble() * 9;
        var tip    = HeadY - 30;
        var foot   = HeadFoot + stem;

        canvas.Children.Add(Stroked(FormattableString.Invariant($"M {50 + curve},{foot} Q {50 + curve * 0.34},{(foot + HeadFoot) / 2} 50,{HeadFoot - 4}"),
                                    new SolidColorBrush(Darken(green, 0.16)), 3));

        // Lit half, then the shaded half over it, then the midrib along the seam — each side its own belly and shoulder, so the blade
        // is not a mirror of itself.
        var belly2 = belly * (0.62 + rng.NextDouble() * 0.5);
        var sh1    = HeadY + (rng.NextDouble() - 0.5) * 12;
        var sh2    = HeadY + (rng.NextDouble() - 0.5) * 12;

        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse(FormattableString.Invariant($"M 50,{tip} Q {50 + belly},{sh1} 50,{HeadFoot} Q {50 - belly2},{sh2} 50,{tip} Z")),
            Fill = Sweep(Lighten(green, 0.26), green),
        });
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse(FormattableString.Invariant($"M 50,{tip} Q {50 + belly},{sh1} 50,{HeadFoot} L 50,{tip} Z")),
            Fill = new SolidColorBrush(Darken(green, 0.20)) { Opacity = 0.7 },
        });
        canvas.Children.Add(Stroked(FormattableString.Invariant($"M 50,{tip + 5} L 50,{HeadFoot - 4}"), new SolidColorBrush(Lighten(green, 0.44)), 2.2, rounded: false));

        return canvas;
    }

    /// <summary>A curved stem hung with berries — teal and pink berry sprigs. Each berry is domed, which at this size is most of what
    /// makes a circle read as fruit.</summary>
    private static Canvas BerrySprig(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var berry  = Pick(Berries, rng);
        var foot   = HeadFoot + stem;
        var top    = HeadY - 28;
        var bend   = (rng.NextDouble() - 0.5) * 34;

        canvas.Children.Add(Stroked(FormattableString.Invariant($"M {50 + curve},{foot} Q {50 + curve * 0.34 + bend},{(top + foot) / 2} 50,{top}"),
                                    new SolidColorBrush(StemColour), 2.6));

        var berries = 6 + rng.Next(5);
        for (var i = 0; i < berries; i++)
        {
            var t = (i + 0.5) / berries;                  // 0 at the root, 1 at the tip
            var d = 9 + rng.NextDouble() * 7;
            var x = 50 + bend * 4 * t * (1 - t)           // following the stem's curve
                       + (i % 2 == 0 ? -1 : 1) * (7 + rng.NextDouble() * 5);
            var y = foot - t * (foot - top);
            canvas.Children.Add(Dome(x - d / 2, y - d / 2, d, berry));
        }

        return canvas;
    }

    /// <summary>A stem with paired leaflets — ferns and grasses.</summary>
    private static Canvas Frond(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var green  = Pick(Greens, rng);
        var foot   = HeadFoot + stem;
        var top    = HeadY - 30;
        var fill   = Sweep(Lighten(green, 0.24), Darken(green, 0.12), horizontal: true);

        canvas.Children.Add(Stroked(FormattableString.Invariant($"M {50 + curve},{foot} Q {54 + curve * 0.34},{(top + foot) / 2} 50,{top}"),
                                    new SolidColorBrush(Darken(green, 0.14)), 2.6));

        var pairs = Math.Clamp((int)(stem / 14) + 3, 4, 11);
        for (var i = 0; i < pairs; i++)
        {
            var t = (i + 0.6) / (pairs + 0.4);
            var y = foot - t * (foot - top);
            // Leaflets shorten toward the tip, which makes it a frond and not a comb.
            var len = (16 - t * 9) * (0.8 + rng.NextDouble() * 0.4);

            foreach (var dir in new[] { -1, 1 })
            {
                var e = new Ellipse { Width = len, Height = 7.5, Fill = fill };
                Canvas.SetLeft(e, dir < 0 ? 50 - len : 50);
                Canvas.SetTop(e, y - 3.75);
                e.RenderTransform = new RotateTransform(dir * -32, dir < 0 ? len : 0, 3.75);
                canvas.Children.Add(e);
            }
        }

        return canvas;
    }

    /// <summary>Gypsophila: a stem that forks into sprays, each ending in a knot of tiny pale florets — air between the flowers.</summary>
    private static Canvas Gyp(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var green  = Pick(Greens, rng);
        var floret = Pick(Hearts, rng);
        var twig   = new SolidColorBrush(Lighten(green, 0.10));
        var foot   = HeadFoot + stem;
        var top    = HeadY - 30;

        canvas.Children.Add(Stroked(FormattableString.Invariant($"M {50 + curve},{foot} Q {53 + curve * 0.34},{(top + foot) / 2} 50,{top + 14}"), twig, 1.9));

        var sprays = 4 + rng.Next(4);
        for (var i = 0; i < sprays; i++)
        {
            // Sprays leave the stem in its upper half and reach up and out; the lowest are the longest, which gives a gyp stem its cone.
            var t    = 0.34 + (i + rng.NextDouble()) / (sprays + 1) * 0.66;
            var y    = foot - t * (foot - top);
            var dir  = i % 2 == 0 ? -1 : 1;
            var len  = (13 + rng.NextDouble() * 12) * (1.25 - t * 0.5);
            var tipX = 50 + dir * len;
            var tipY = y - len * (0.55 + rng.NextDouble() * 0.5);

            canvas.Children.Add(Stroked(FormattableString.Invariant($"M 50,{y} Q {50 + dir * len * 0.4},{y - len * 0.15} {tipX},{tipY}"), twig, 1.2, rounded: false));

            var florets = 3 + rng.Next(4);
            for (var f = 0; f < florets; f++)
            {
                var d = 2.6 + rng.NextDouble() * 2.4;
                var e = new Ellipse { Width = d, Height = d, Fill = new SolidColorBrush(floret) };
                Canvas.SetLeft(e, tipX + (rng.NextDouble() - 0.5) * 9 - d / 2);
                Canvas.SetTop(e, tipY + (rng.NextDouble() - 0.5) * 9 - d / 2);
                canvas.Children.Add(e);
            }
        }

        return canvas;
    }

    /// <summary>Grasses: a fan of tapered blades from one root, filled slivers rather than strokes — a stroke of even width reads as
    /// wire. The outer blades arc hardest, so the fan opens.</summary>
    private static Canvas Grass(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var green  = Pick(Greens, rng);
        var foot   = HeadFoot + stem;

        var blades = 5 + rng.Next(5);
        for (var i = 0; i < blades; i++)
        {
            // Spread across the fan, filling out from the middle.
            var across = (i / (double)Math.Max(1, blades - 1) - 0.5) * 2;   // -1 .. 1
            var reach  = across * (16 + rng.NextDouble() * 26);
            var rise   = (foot - HeadY + 26) * (0.55 + rng.NextDouble() * 0.5) * (1 - Math.Abs(across) * 0.22);
            var tipX   = 50 + reach;
            var tipY   = foot - rise;
            var baseW  = 2.6 + rng.NextDouble() * 2.2;

            canvas.Children.Add(new Path
            {
                Data = Geometry.Parse(
                    FormattableString.Invariant($"M {50 + curve - baseW / 2},{foot} ")
                    + FormattableString.Invariant($"Q {50 + curve * 0.5 + reach * 0.22},{foot - rise * 0.55} {tipX},{tipY} ")
                    + FormattableString.Invariant($"Q {50 + curve * 0.5 + reach * 0.30},{foot - rise * 0.52} {50 + curve + baseW / 2},{foot} Z")),
                // Pale at the tip where it catches the light, deeper at the root in the clump's shade.
                Fill = Sweep(Darken(green, 0.10), Lighten(green, 0.34)),
            });
        }

        return canvas;
    }

    /// <summary>A petal pointing straight up from (0,0): <paramref name="len"/> long, <paramref name="w"/> across at its widest, coming
    /// to a point. Turn copies of it about a centre and the silhouette is whatever the angles say.</summary>
    private static string PetalPath(double len, double w) =>
        FormattableString.Invariant($"M 0,0 Q {w / 2},{-len * 0.42} 0,{-len} Q {-w / 2},{-len * 0.42} 0,0 Z");

    /// <summary>Places <paramref name="shape"/> at the head centre, turned by <paramref name="angle"/>.</summary>
    private static void AtHead(Canvas canvas, Shape shape, double angle)
    {
        shape.RenderTransform = new TransformGroup { Children = { new RotateTransform(angle), new TranslateTransform(50, HeadY) } };
        canvas.Children.Add(shape);
    }

    /// <summary>Four or five broad round petals about a dark eye, with a ring of stamens — the poppy, and a buttercup or a hibiscus
    /// depending on the colour it draws.</summary>
    private static Canvas Poppy(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var petal  = Pick(Blooms, rng);
        AddStem(canvas, HeadY + 12, stem, curve, Pick(Greens, rng), rng);

        var petals = 4 + rng.Next(2);
        var len    = 30 + rng.NextDouble() * 8;
        var fill   = Sweep(Lighten(petal, 0.30), Darken(petal, 0.16));

        for (var i = 0; i < petals; i++)
            AtHead(canvas, new Path { Data = Geometry.Parse(PetalPath(len, len * 1.35)), Fill = fill }, i * 360.0 / petals + rng.NextDouble() * 6);

        var d = 9 + rng.NextDouble() * 5;
        canvas.Children.Add(Dome(50 - d / 2, HeadY - d / 2, d, Darken(petal, 0.72)));

        var stamens = 7 + rng.Next(5);
        for (var i = 0; i < stamens; i++)
        {
            var a  = i * 2 * Math.PI / stamens;
            var rr = d * 0.75;
            var dot = new Ellipse { Width = 2.6, Height = 2.6, Fill = new SolidColorBrush(Darken(petal, 0.6)) };
            Canvas.SetLeft(dot, 50 + Math.Cos(a) * rr - 1.3);
            Canvas.SetTop(dot, HeadY + Math.Sin(a) * rr - 1.3);
            canvas.Children.Add(dot);
        }

        return canvas;
    }

    /// <summary>Six pointed petals in a star with stamens reaching out of the throat — the lily, the one spiky silhouette here.</summary>
    private static Canvas Lily(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var petal  = Pick(Blooms, rng);
        AddStem(canvas, HeadY + 10, stem, curve, Pick(Greens, rng), rng);

        var len = 32 + rng.NextDouble() * 8;

        // Back three, then front three offset by half a turn: the daisy's two-ring trick.
        for (var ring = 0; ring < 2; ring++)
        {
            var fill = ring == 0 ? Sweep(Darken(petal, 0.20), Darken(petal, 0.38)) : Sweep(Lighten(petal, 0.34), Darken(petal, 0.06));
            for (var i = 0; i < 3; i++)
                AtHead(canvas, new Path { Data = Geometry.Parse(PetalPath(len * (ring == 0 ? 1.04 : 1), len * 0.46)), Fill = fill }, ring * 60 + i * 120);
        }

        // Stamens: a short line out of the throat with a heavy anther on the end.
        var anther = new SolidColorBrush(Darken(Pick(Hearts, rng), 0.34));
        const int Count = 5;
        for (var i = 0; i < Count; i++)
        {
            var a = -90 + (i - (Count - 1) / 2.0) * 15;
            var r = len * 0.42;
            var x = 50 + Math.Cos(a * Math.PI / 180) * r;
            var y = HeadY + Math.Sin(a * Math.PI / 180) * r;

            canvas.Children.Add(Stroked(FormattableString.Invariant($"M 50,{HeadY} L {x},{y}"), anther, 1.2, rounded: false));

            var head = new Ellipse { Width = 3.4, Height = 2.2, Fill = anther };
            Canvas.SetLeft(head, x - 1.7);
            Canvas.SetTop(head, y - 1.1);
            canvas.Children.Add(head);
        }

        return canvas;
    }

    /// <summary>A tapering column of small florets — lavender, hyacinth, gladiolus. Tall and narrow: it breaks a skyline of round heads.</summary>
    private static Canvas Spike(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var petal  = Pick(Blooms, rng);
        AddStem(canvas, HeadY + 20, stem, curve, Pick(Greens, rng), rng);

        var bottom = HeadY + 24;
        var top    = HeadY - 34;
        var rows   = 10 + rng.Next(8);

        for (var i = 0; i < rows; i++)
        {
            var t = i / (double)(rows - 1);                 // 0 at the base, 1 at the tip
            var y = bottom - t * (bottom - top);
            var w = (7.5 - t * 5.5) * (0.85 + rng.NextDouble() * 0.3);

            // Florets pair either side of the stem, tighter and smaller toward the tip.
            foreach (var dir in new[] { -1, 1 })
            {
                var e = new Ellipse { Width = w, Height = w * 1.25, Fill = Sweep(Lighten(petal, 0.34 - t * 0.10), Darken(petal, 0.10 + t * 0.12)) };
                Canvas.SetLeft(e, 50 + dir * (w * 0.42) - w / 2);
                Canvas.SetTop(e, y - w * 0.62);
                canvas.Children.Add(e);
            }
        }

        return canvas;
    }

    /// <summary>Bells hanging off an arching stem — bluebell, fuchsia. The only motif that hangs rather than faces.</summary>
    private static Canvas Bells(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var petal  = Pick(Blooms, rng);
        var green  = Pick(Greens, rng);
        var foot   = HeadFoot + stem;
        var top    = HeadY - 26;
        var side   = rng.Next(2) == 0 ? -1 : 1;
        var arc    = side * (10 + rng.NextDouble() * 10);
        var twig   = new SolidColorBrush(Darken(green, 0.14));

        canvas.Children.Add(Stroked(FormattableString.Invariant($"M {50 + curve},{foot} Q {50 + curve * 0.34 + arc * 0.4},{(top + foot) / 2} {50 + arc},{top}"), twig, 2.4));

        var bells = 3 + rng.Next(3);
        for (var i = 0; i < bells; i++)
        {
            var t = 0.34 + (i + 0.5) / bells * 0.62;
            var y = foot - t * (foot - top);
            var x = 50 + arc * t * t + side * 3;
            var w = 9 + rng.NextDouble() * 4;
            var h = w * (1.15 + rng.NextDouble() * 0.4);

            // A short pedicel, then the bell: rounded shoulders flaring to an open mouth.
            canvas.Children.Add(Stroked(FormattableString.Invariant($"M {x - side * 3},{y} L {x},{y + 4}"), twig, 1.2, rounded: false));
            canvas.Children.Add(new Path
            {
                Data = Geometry.Parse(
                    FormattableString.Invariant($"M {x - w / 2},{y + 4} ")
                    + FormattableString.Invariant($"C {x - w / 2},{y + 4 + h * 0.8} {x - w * 0.62},{y + 4 + h} {x},{y + 4 + h} ")
                    + FormattableString.Invariant($"C {x + w * 0.62},{y + 4 + h} {x + w / 2},{y + 4 + h * 0.8} {x + w / 2},{y + 4} Z")),
                Fill = Sweep(Lighten(petal, 0.32), Darken(petal, 0.22)),
            });
        }

        return canvas;
    }

    /// <summary>A dense ball of small petals in rings — dahlia, globe amaranth, carnation. The heaviest head on the plate, which
    /// anchors a bed the way a big round flower anchors a bunch.</summary>
    private static Canvas Pompom(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var petal  = Pick(Blooms, rng);
        AddStem(canvas, HeadY + 14, stem, curve, Pick(Greens, rng), rng);

        var r     = 27 + rng.NextDouble() * 6;
        var rings = 3 + rng.Next(2);

        for (var ring = 0; ring < rings; ring++)
        {
            var rr    = r * (1 - ring * 0.27);
            var count = Math.Max(5, (int)(rr * 0.62));
            // Outer rings darker: a ball is lit on the top of its dome and shaded at the rim.
            var fill = Sweep(Lighten(petal, 0.16 + ring * 0.14), Darken(petal, Math.Max(0.02, 0.26 - ring * 0.14)));

            for (var i = 0; i < count; i++)
            {
                var a   = i * 360.0 / count + ring * 11;
                var rad = a * Math.PI / 180;
                var e = new Ellipse { Width = rr * 0.52, Height = rr * 0.66, Fill = fill };
                Canvas.SetLeft(e, 50 + Math.Cos(rad) * rr * 0.66 - rr * 0.26);
                Canvas.SetTop(e, HeadY + Math.Sin(rad) * rr * 0.66 - rr * 0.33);
                e.RenderTransform = new RotateTransform(a + 90, rr * 0.26, rr * 0.33);
                canvas.Children.Add(e);
            }
        }

        var d = r * 0.34;
        canvas.Children.Add(Dome(50 - d / 2, HeadY - d / 2, d, Lighten(petal, 0.40)));
        return canvas;
    }

    /// <summary>A big seeded disc ringed with narrow rays — mostly centre, which tells it apart from a daisy at any size.</summary>
    private static Canvas Sunflower(double stem, double curve, Random rng)
    {
        var canvas = new Canvas();
        var ray    = rng.Next(2) == 0 ? Color.FromRgb(0xE8, 0xA6, 0x2E) : Color.FromRgb(0xCD, 0xAA, 0x1E);
        AddStem(canvas, HeadY + 16, stem, curve, Pick(Greens, rng), rng);

        var rays = 16 + rng.Next(8);
        var len  = 30 + rng.NextDouble() * 7;

        // Two turns of rays, the back one darker and offset, so the collar has depth.
        for (var ring = 0; ring < 2; ring++)
        {
            var fill = ring == 0 ? Sweep(Darken(ray, 0.22), Darken(ray, 0.40)) : Sweep(Lighten(ray, 0.30), Darken(ray, 0.06));
            for (var i = 0; i < rays; i++)
                AtHead(canvas, new Path { Data = Geometry.Parse(PetalPath(len * (ring == 0 ? 1.1 : 1), len * 0.30)), Fill = fill },
                       ring * (180.0 / rays) + i * 360.0 / rays);
        }

        var seedColour = Color.FromRgb(0x5A, 0x3A, 0x1E);
        var d = 24 + rng.NextDouble() * 6;
        canvas.Children.Add(Dome(50 - d / 2, HeadY - d / 2, d, seedColour));

        // A couple of seed whorls: enough texture to read as a head rather than as a disc.
        var seed = new SolidColorBrush(Lighten(seedColour, 0.28));
        for (var whorl = 1; whorl <= 2; whorl++)
        {
            var rr = d * 0.16 * whorl;
            var n  = 6 * whorl;
            for (var i = 0; i < n; i++)
            {
                var a = i * 2 * Math.PI / n + whorl * 0.4;
                var dot = new Ellipse { Width = 2, Height = 2, Fill = seed };
                Canvas.SetLeft(dot, 50 + Math.Cos(a) * rr - 1);
                Canvas.SetTop(dot, HeadY + Math.Sin(a) * rr - 1);
                canvas.Children.Add(dot);
            }
        }

        return canvas;
    }

    // ── Shading ───────────────────────────────────────────────────────────────────────────────
    // Gradients are normally the expensive thing to put in a scene, but this scene draws once and is then a cached texture.

    /// <summary>A lit-to-shaded sweep along a shape's own axis: down its length by default, across it when
    /// <paramref name="horizontal"/>. Petals and leaflets are drawn tip-first, so "down" is from the lit tip toward the shaded base.</summary>
    private static LinearGradientBrush Sweep(Color lit, Color shade, bool horizontal = false) => new()
    {
        StartPoint    = Rel(horizontal ? 0 : 0.35, horizontal ? 0.3 : 0),
        EndPoint      = Rel(horizontal ? 1 : 0.65, horizontal ? 0.7 : 1),
        GradientStops = { new GradientStop(lit, 0), new GradientStop(shade, 1) },
    };

    /// <summary>A sphere lit from the upper left — a disc, a berry, a seed head.</summary>
    private static Ellipse Dome(double left, double top, double d, Color c)
    {
        var fill = new RadialGradientBrush
        {
            GradientOrigin = Rel(0.36, 0.32),
            Center         = Rel(0.5, 0.5),
            RadiusX        = Radius(0.62),
            RadiusY        = Radius(0.62),
            GradientStops  = { new GradientStop(Lighten(c, 0.42), 0), new GradientStop(c, 0.62), new GradientStop(Darken(c, 0.22), 1) },
        };
        var e = new Ellipse { Width = d, Height = d, Fill = fill };
        Canvas.SetLeft(e, left);
        Canvas.SetTop(e, top);
        return e;
    }

    private static Color Pick(Color[] bank, Random rng) => bank[rng.Next(bank.Length)];

    /// <summary>Mix toward white. Both keep a motif's tones on one hue, so the shading reads as light falling on a thing.</summary>
    private static Color Lighten(Color c, double amount) => Color.FromRgb(
        (byte)(c.R + (255 - c.R) * amount), (byte)(c.G + (255 - c.G) * amount), (byte)(c.B + (255 - c.B) * amount));

    /// <summary>Mix toward black.</summary>
    private static Color Darken(Color c, double amount) => Color.FromRgb(
        (byte)(c.R * (1 - amount)), (byte)(c.G * (1 - amount)), (byte)(c.B * (1 - amount)));
}
