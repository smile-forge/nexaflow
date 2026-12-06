using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Interaction.Viewport;
using Avalonia.Rendering;

namespace Nexaflow.Visuals.Avalonia.Common.Viewport;

/// <summary>
/// What a <see cref="PanZoomSurface"/>'s overview shows of its content, drawn by the host that knows what the content is: a
/// board's notes in their own colours, a diagram as a picture of itself — whatever a reader recognises the whole by, which a
/// single box standing for it is not. It is drawn whenever the overview is — as the view moves, and when it raises
/// <see cref="Changed"/> — so a host whose drawing costs anything to make (a picture of a diagram) keeps what it made and lets go
/// of it when the content changes, not when the view does.
/// </summary>
public interface IPanZoomOverview
{
    /// <summary>Draws the content onto the overview; <paramref name="placement"/> says where a part of it lands there.</summary>
    void Draw(DrawingContext context, OverviewPlacement placement);

    /// <summary>What <see cref="Draw"/> would draw has changed.</summary>
    event EventHandler? Changed;
}

/// <summary>Where content lands on an overview for one paint.</summary>
public readonly struct OverviewPlacement(MiniMapMapping mapping)
{
    /// <summary>The mapping the overview is drawn with.</summary>
    public MiniMapMapping Mapping { get; } = mapping;

    /// <summary>
    /// Where a rectangle of the content, in its own coordinates, sits on the overview — never smaller than
    /// <paramref name="minSize"/> a side, so a small item still shows.
    /// </summary>
    public Rect Of(Rect content, double minSize = 1.5)
    {
        var (x, y, w, h) = PanZoomGeometry.Box(Mapping, content.X, content.Y, content.Width, content.Height, minSize);
        return new Rect(x, y, w, h);
    }
}

/// <summary>
/// The overview a <see cref="PanZoomSurface"/> shows in a corner while some of its content is off screen: the content, small —
/// drawn by the host's <see cref="IPanZoomOverview"/>, or as its outline in <see cref="ItemBrush"/> where there is none — and the
/// box of what the viewport shows, in <see cref="ViewportStroke"/>. It draws what the surface hands it and nothing else; a press
/// on it is the surface's to answer.
/// </summary>
public sealed class PanZoomOverview : Control, ICustomHitTest
{
    /// <summary>The outline drawn for content whose host draws none of its own; drawn at two-thirds strength.</summary>
    public static readonly StyledProperty<IBrush?> ItemBrushProperty =
        AvaloniaProperty.Register<PanZoomOverview, IBrush?>(nameof(ItemBrush));

    /// <summary>The edge of the viewport's box.</summary>
    public static readonly StyledProperty<IBrush?> ViewportStrokeProperty =
        AvaloniaProperty.Register<PanZoomOverview, IBrush?>(nameof(ViewportStroke));

    /// <summary>The inside of the viewport's box; left null, its edge's colour, faint.</summary>
    public static readonly StyledProperty<IBrush?> ViewportFillProperty =
        AvaloniaProperty.Register<PanZoomOverview, IBrush?>(nameof(ViewportFill));

    private MiniMapMapping? _mapping;
    private CanvasBounds? _extent;
    private IPanZoomOverview? _content;

    static PanZoomOverview() => AffectsRender<PanZoomOverview>(ItemBrushProperty, ViewportStrokeProperty, ViewportFillProperty);

    public IBrush? ItemBrush
    {
        get => GetValue(ItemBrushProperty);
        set => SetValue(ItemBrushProperty, value);
    }

    public IBrush? ViewportStroke
    {
        get => GetValue(ViewportStrokeProperty);
        set => SetValue(ViewportStrokeProperty, value);
    }

    public IBrush? ViewportFill
    {
        get => GetValue(ViewportFillProperty);
        set => SetValue(ViewportFillProperty, value);
    }

    /// <summary>The mapping in force: null while everything is on screen.</summary>
    internal MiniMapMapping? Mapping => _mapping;

    /// <summary>Draws <paramref name="extent"/> through <paramref name="mapping"/>, with <paramref name="content"/> drawing what is on it.</summary>
    internal void Show(MiniMapMapping? mapping, CanvasBounds? extent, IPanZoomOverview? content)
    {
        if (mapping == _mapping && extent == _extent && ReferenceEquals(content, _content)) return;
        (_mapping, _extent, _content) = (mapping, extent, content);
        InvalidateVisual();
    }

    /// <summary>What the host draws has changed: drawn again through the same mapping.</summary>
    internal void Redraw() => InvalidateVisual();

    /// <summary>Hit everywhere on it while it shows anything, not only where something is drawn: a press anywhere on it moves the view there.</summary>
    public bool HitTest(Point point) => _mapping is not null && new Rect(Bounds.Size).Contains(point);

    public override void Render(DrawingContext context)
    {
        if (_mapping is not { } mapping || _extent is not { } extent) return;



        var placement = new OverviewPlacement(mapping);
        if (_content is not null) _content.Draw(context, placement);
        else if (ItemBrush is { } item)
        {
            using (context.PushOpacity(0.67))
                context.FillRectangle(item, placement.Of(new Rect(extent.MinX, extent.MinY, extent.Width, extent.Height)));
        }

        var (x, y, w, h) = PanZoomGeometry.ViewportBox(mapping);
        var box = new Rect(x, y, w, h);
        if (ViewportFill is { } fill) context.FillRectangle(fill, box);
        else if (ViewportStroke is { } faint)
        {
            using (context.PushOpacity(0.13))
                context.FillRectangle(faint, box);
        }
        if (ViewportStroke is { } stroke) context.DrawRectangle(new Pen(stroke, 1.4), box);
    }
}
