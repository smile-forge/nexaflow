using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// The squares behind anything translucent, so alpha reads as alpha: <see cref="Light"/> with every other cell
/// <see cref="Dark"/>. The two brushes are properties rather than looked up, so markup gives them the theme's own
/// (<c>{DynamicResource …}</c>) and the squares follow a theme switch as everything else does.
/// </summary>
internal sealed class Checkerboard : Control
{
    /// <summary>The side of one square, in DIPs.</summary>
    private const double Cell = 4;

    public static readonly StyledProperty<IBrush?> LightProperty = AvaloniaProperty.Register<Checkerboard, IBrush?>(nameof(Light));
    public static readonly StyledProperty<IBrush?> DarkProperty  = AvaloniaProperty.Register<Checkerboard, IBrush?>(nameof(Dark));

    static Checkerboard() => AffectsRender<Checkerboard>(LightProperty, DarkProperty);

    public IBrush? Light
    {
        get => GetValue(LightProperty);
        set => SetValue(LightProperty, value);
    }

    public IBrush? Dark
    {
        get => GetValue(DarkProperty);
        set => SetValue(DarkProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (Light is { } light) context.FillRectangle(light, new Rect(size));
        if (Dark is not { } dark) return;

        for (var row = 0; row * Cell < size.Height; row++)
            for (var column = row % 2; column * Cell < size.Width; column += 2)
                context.FillRectangle(dark, new Rect(column * Cell, row * Cell, Cell, Cell));
    }
}
