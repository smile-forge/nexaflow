using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Nexaflow.Features.Images.Map;
using Nexaflow.Features.Images.ViewModels;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// The world's land and borders with the pictures' pins over them, drawn as one square <see cref="WorldSize"/> units across for a
/// pan/zoom surface to move and scale. Lines and pins are drawn against <see cref="Scale"/> — the surface's zoom as drawn — so they
/// stay the same size on screen at any zoom, and pins near each other on screen are one, with its count. The sea, the land, the
/// borders and the pins take the theme's own colours.
/// </summary>
public sealed class WorldMap : Control
{
    /// <summary>How wide and high the world is drawn, in the map's own units.</summary>
    public const double WorldSize = 2048;

    /// <summary>How far apart pins stay on screen, in pixels; nearer than this, they are one.</summary>
    private const double PinCell = 44;

    private const double PinRadius = 6, ClusterRadius = 11, BorderWidth = 0.8;

    public static readonly StyledProperty<double> ScaleProperty = AvaloniaProperty.Register<WorldMap, double>(nameof(Scale), 1);

    public static readonly StyledProperty<IReadOnlyList<MapPlace>?> PlacesProperty =
        AvaloniaProperty.Register<WorldMap, IReadOnlyList<MapPlace>?>(nameof(Places));

    private static readonly Lazy<StreamGeometry> Land = new(Drawn);

    /// <summary>The pins as last drawn, for a press to be found on.</summary>
    private IReadOnlyList<(PlaceCluster Cluster, double Radius)> _pins = [];

    static WorldMap() => AffectsRender<WorldMap>(ScaleProperty, PlacesProperty);

    public WorldMap()
    {
        Tapped += OnTapped;
        // Its colours are the theme's: another theme draws it afresh.
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>Screen pixels to one of the map's units, as the surface draws it.</summary>
    public double Scale
    {
        get => GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    public IReadOnlyList<MapPlace>? Places
    {
        get => GetValue(PlacesProperty);
        set => SetValue(PlacesProperty, value);
    }

    /// <summary>A pin pressed: the places it stands for.</summary>
    public event EventHandler<IReadOnlyList<MapPlace>>? PinPressed;

    protected override Size MeasureOverride(Size availableSize) => new(WorldSize, WorldSize);

    public override void Render(DrawingContext context)
    {
        double scale = Math.Max(Scale, 1e-6);
        var sea = Brush("BgBrush");
        var land = Brush("Surface2Brush");
        var border = Brush("BorderBrush");
        var pin = Brush("AccentBrush");
        var onPin = Brush("OnAccentBrush");
        var ring = Brush("SurfaceBrush");

        context.FillRectangle(sea ?? Brushes.Transparent, new Rect(0, 0, WorldSize, WorldSize));
        context.DrawGeometry(land, border is null ? null : new Pen(border, BorderWidth / scale), Land.Value);

        var places = Places ?? [];
        var clusters = PlaceClusters.Of([.. places.Select(p => (p.X * WorldSize, p.Y * WorldSize))], scale, PinCell);
        var pins = new List<(PlaceCluster, double)>(clusters.Count);
        var outline = ring is null ? null : new Pen(ring, 1.5 / scale);
        foreach (var cluster in clusters)
        {
            bool many = cluster.Members.Count > 1;
            double radius = (many ? ClusterRadius : PinRadius) / scale;
            var centre = new Point(cluster.X, cluster.Y);
            context.DrawEllipse(pin, outline, centre, radius, radius);
            if (many && onPin is not null)
            {
                var count = new FormattedText(cluster.Members.Count.ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                                              FlowDirection.LeftToRight, Typeface.Default, 10 / scale, onPin);
                context.DrawText(count, new Point(centre.X - count.Width / 2, centre.Y - count.Height / 2));
            }
            pins.Add((cluster, radius));
        }
        _pins = pins;
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        var at = e.GetPosition(this);
        if (Places is not { } places) return;
        foreach (var (cluster, radius) in _pins)
        {
            double dx = at.X - cluster.X, dy = at.Y - cluster.Y;
            if (dx * dx + dy * dy > radius * radius * 1.5) continue;
            PinPressed?.Invoke(this, [.. cluster.Members.Select(i => places[i])]);
            e.Handled = true;
            return;
        }
    }

    private IBrush? Brush(string key) => this.TryFindResource(key, ActualThemeVariant, out var value) ? value as IBrush : null;

    /// <summary>Every country's polygons, projected onto the square, as one path filled even-odd so its holes stay open.</summary>
    private static StreamGeometry Drawn()
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.SetFillRule(FillRule.EvenOdd);
        foreach (var polygon in WorldOutline.Polygons)
            foreach (var ring in polygon.Rings)
            {
                if (ring.Length < 6) continue;
                for (int i = 0; i < ring.Length; i += 2)
                {
                    var (x, y) = Mercator.Project(ring[i], ring[i + 1]);
                    var point = new Point(x * WorldSize, y * WorldSize);
                    if (i == 0) context.BeginFigure(point, isFilled: true);
                    else context.LineTo(point);
                }
                context.EndFigure(isClosed: true);
            }
        return geometry;
    }
}
