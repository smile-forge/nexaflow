using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Nexaflow.Features.ProductManager.Model;
using Nexaflow.Visuals.Avalonia.Common.Controls;

namespace Nexaflow.Features.ProductManager.Views;

/// <summary>
/// Paints a <see cref="ProductArc"/> tree in the theme the sunburst is shown in: each branch on the ramp from the accent to the
/// second accent, a leaf a lighter tint of its branch, the centre neutral, and every arc's status marker in its
/// <c>Status.*</c> colour. Asked again when the theme changes, so the sunburst follows it.
/// </summary>
internal sealed class SunburstPalette(Control owner)
{
    /// <summary>How far a leaf is tinted toward white.</summary>
    private const double LeafTint = 0.42;

    private readonly Dictionary<string, IBrush> _cache = [];

    public SunburstNode? Paint(ProductArc? arc)
    {
        _cache.Clear();
        if (arc is null) return null;

        var accent  = ColorOf("AccentBrush");
        var accent2 = ColorOf("Accent2Brush");
        return Paint(arc, accent, accent2);
    }

    private SunburstNode Paint(ProductArc arc, Color accent, Color accent2) => new()
    {
        Id          = arc.Id,
        Label       = arc.Label,
        Weight      = arc.Weight,
        Fill        = FillOf(arc.Shade, accent, accent2),
        StatusFill  = arc.Status is { } s ? Brush(ProductConverters.StatusKeyOf(s)) : null,
        HasChildren = arc.HasChildren,
        Children    = [.. arc.Children.Select(c => Paint(c, accent, accent2))],
    };

    private IBrush FillOf(ArcShade shade, Color accent, Color accent2)
    {
        if (shade.IsCentre) return Brush("Surface2Brush");
        var branch = Mix(accent, accent2, shade.Ramp);
        return new ImmutableSolidColorBrush(shade.IsLeaf ? Mix(branch, Colors.White, LeafTint) : branch);
    }

    private IBrush Brush(string key)
    {
        if (_cache.TryGetValue(key, out var brush)) return brush;
        brush = owner.TryFindResource(key, owner.ActualThemeVariant, out var found) && found is IBrush b ? b : Brushes.Gray;
        _cache[key] = brush;
        return brush;
    }

    private Color ColorOf(string key) => Brush(key) is ISolidColorBrush solid ? solid.Color : Colors.Gray;

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
