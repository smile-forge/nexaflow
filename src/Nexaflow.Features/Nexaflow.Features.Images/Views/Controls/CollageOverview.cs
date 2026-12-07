using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Features.Images.Services;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// What the collage's overview shows, and where the collage is. It has no size of its own — it is wherever its cards were scattered —
/// so this follows every card as the layout places it, tells the surface the extent they cover, and draws each one on the overview, so
/// it shows the shape of the pile rather than one blank rectangle that cannot be navigated by.
/// </summary>
internal sealed class CollageOverview : IPanZoomOverview, IDisposable
{
    private readonly PanZoomSurface _surface;
    private readonly ObservableCollection<ImageThumbItem> _cards;
    private readonly HashSet<ImageThumbItem> _followed = [];

    public CollageOverview(PanZoomSurface surface, ObservableCollection<ImageThumbItem> cards)
    {
        _surface = surface;
        _cards   = cards;
        _cards.CollectionChanged += OnCardsChanged;
        _surface.ActualThemeVariantChanged += OnThemeChanged;
        Follow(_cards);
        Moved();
    }

    public event EventHandler? Changed;

    public void Draw(DrawingContext context, OverviewPlacement placement)
    {
        if (!_surface.TryFindResource("TextMutedBrush", _surface.ActualThemeVariant, out var found) || found is not IBrush card) return;
        foreach (var item in _cards)
            context.FillRectangle(card, placement.Of(new Rect(item.CollageX, item.CollageY, CollageGeometry.CardW, CollageGeometry.CardH)));
    }

    private void OnCardsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var card in _followed) card.PropertyChanged -= OnCardChanged;
            _followed.Clear();
            Follow(_cards);
        }
        else
        {
            if (e.OldItems is { } gone)
                foreach (ImageThumbItem card in gone)
                    if (_followed.Remove(card)) card.PropertyChanged -= OnCardChanged;
            if (e.NewItems is { } come) Follow(come.Cast<ImageThumbItem>());
        }
        Moved();
    }

    private void Follow(IEnumerable<ImageThumbItem> cards)
    {
        foreach (var card in cards)
            if (_followed.Add(card)) card.PropertyChanged += OnCardChanged;
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ImageThumbItem.CollageX) or nameof(ImageThumbItem.CollageY)) Moved();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The cards cover another part of the canvas: the surface reckons against it, and the overview draws them where they now are.</summary>
    private void Moved()
    {
        _surface.Extent = CollageGeometry.ContentBounds(_cards.Select(c => (c.CollageX, c.CollageY)));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _cards.CollectionChanged -= OnCardsChanged;
        _surface.ActualThemeVariantChanged -= OnThemeChanged;
        foreach (var card in _followed) card.PropertyChanged -= OnCardChanged;
        _followed.Clear();
    }
}
