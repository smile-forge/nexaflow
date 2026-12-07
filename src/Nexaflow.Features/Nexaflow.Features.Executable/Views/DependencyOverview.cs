using System;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Visuals.Avalonia.Common.Viewport;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Executable.Views;

/// <summary>
/// The import graph's picture for the pan/zoom surface's overview: the graph itself, shrunk, rather than a box standing for it — a
/// dependency graph is recognised by its shape, which is the whole of what an overview is for.
/// <para>
/// Taken once per laying out of the diagram and kept. The overview is drawn every time the view moves, and painting the whole graph
/// on every notch of the wheel would cost more than the zoom does; only a new laying out changes what the picture would show.
/// </para>
/// </summary>
internal sealed class DependencyOverview(NexaTextSurface diagram) : IPanZoomOverview
{
    private Bitmap? _picture;

    public event EventHandler? Changed;

    public void Draw(DrawingContext context, OverviewPlacement placement)
    {
        var laid = diagram.LaidSize;
        if (laid.Width <= 0 || laid.Height <= 0) return;

        var at = placement.Of(new Rect(0, 0, laid.Width, laid.Height));
        _picture ??= diagram.CapturePicture(at.Size);
        if (_picture is not null) context.DrawImage(_picture, at);
    }

    /// <summary>The diagram was laid out again: the picture is retaken the next time the overview draws.</summary>
    public void Retake()
    {
        _picture = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
