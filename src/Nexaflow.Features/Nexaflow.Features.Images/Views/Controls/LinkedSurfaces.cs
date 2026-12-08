using Avalonia;
using Nexaflow.Features.Images.Services;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// The surfaces of a comparison zoomed and panned together: as one is drawn somewhere new — frame by frame while it glides, at once
/// under a drag — every other is put at the same zoom against its own fit, on the same point of its own picture
/// (<see cref="CompareGeometry"/>). Following the view as drawn, not where it is going, keeps them moving as one.
/// </summary>
internal sealed class LinkedSurfaces : IDisposable
{
    private readonly IReadOnlyList<PanZoomSurface> _surfaces;
    private bool _following;

    public LinkedSurfaces(IReadOnlyList<PanZoomSurface> surfaces)
    {
        _surfaces = surfaces;
        foreach (var surface in _surfaces) surface.PropertyChanged += OnSurfaceChanged;
    }

    private void OnSurfaceChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_following || e.Property != PanZoomSurface.ShownViewProperty || sender is not PanZoomSurface leader || RoomOf(leader) is not { } from) return;
        _following = true;
        try
        {
            foreach (var follower in _surfaces)
                if (!ReferenceEquals(follower, leader) && RoomOf(follower) is { } to)
                    follower.RestoreView(CompareGeometry.Follow(leader.ShownView, from, to));
        }
        finally
        {
            _following = false;
        }
    }

    private static CompareGeometry.Room? RoomOf(PanZoomSurface surface) =>
        surface.Extent is { Width: > 0, Height: > 0 } extent && surface.Bounds is { Width: > 0, Height: > 0 } bounds
            ? new CompareGeometry.Room(extent, bounds.Width, bounds.Height, surface.MinScale, Math.Min(surface.FitUpTo, surface.MaxScale))
            : null;

    public void Dispose()
    {
        foreach (var surface in _surfaces) surface.PropertyChanged -= OnSurfaceChanged;
    }
}
