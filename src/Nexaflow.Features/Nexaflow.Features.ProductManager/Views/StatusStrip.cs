using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.Views;

/// <summary>
/// The stacked bar under the Product page's title: the leaves in scope split done, should, faulted, shouldn't, each its share
/// of the width in its <c>Status.*</c> colour, in a rounded track.
/// </summary>
public sealed class StatusStrip : Control
{
    public static readonly StyledProperty<ProductAggregator.StatusCount?> CountProperty =
        AvaloniaProperty.Register<StatusStrip, ProductAggregator.StatusCount?>(nameof(Count));

    public static readonly StyledProperty<double> RadiusProperty =
        AvaloniaProperty.Register<StatusStrip, double>(nameof(Radius), 4);

    static StatusStrip() => AffectsRender<StatusStrip>(CountProperty, RadiusProperty);

    public StatusStrip()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public ProductAggregator.StatusCount? Count
    {
        get => GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    public double Radius
    {
        get => GetValue(RadiusProperty);
        set => SetValue(RadiusProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || Count is not { Total: > 0 } count) return;

        using (context.PushClip(new RoundedRect(bounds, Radius)))
        {
            var x = 0.0;
            foreach (var (share, key) in new[]
                     {
                         (count.Done, "Status.Done"), (count.Should, "Status.Should"),
                         (count.Faulted, "Status.Faulted"), (count.Shouldnt, "Status.Shouldnt"),
                     })
            {
                if (share == 0) continue;
                var width = bounds.Width * share / count.Total;
                if (this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush)
                    context.FillRectangle(brush, new Rect(x, 0, width, bounds.Height));
                x += width;
            }
        }
    }
}
