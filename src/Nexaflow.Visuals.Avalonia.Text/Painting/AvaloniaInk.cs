using System.Runtime.CompilerServices;
using Avalonia.Media;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// An ink, as what the painter paints it with in Skia (<see cref="InkPaint"/>) — immutable once made, so any thread may lay with it and any
/// draw with it. One that is a colour or a gradient is also the brush Avalonia paints it with, for what a surface draws round the content.
/// </summary>
public sealed class AvaloniaInk : LayoutInk
{
    private IBrush? _brush;

    /// <param name="reach">
    /// Where an ink made to mask with reaches (<see cref="ILayoutMedium.MaskInk"/>): a mask is a layer of the size it is told, so the mask
    /// carries the area it was made for. Empty for every other ink.
    /// </param>
    internal AvaloniaInk(InkPaint paint, LayoutRect reach)
    {
        Paint = paint;
        Reach = reach;
    }

    /// <summary>A brush a theme holds, as an ink — a colour or a gradient.</summary>
    /// <exception cref="NotSupportedException">A brush of another kind.</exception>
    public AvaloniaInk(IBrush brush) : this(InkPaint.Of(brush), LayoutRect.Empty) => _brush = brush;

    /// <summary>What the painter paints it with.</summary>
    internal InkPaint Paint { get; }

    /// <summary>The area a mask made of this ink covers — empty where it is no mask.</summary>
    public LayoutRect Reach { get; }

    /// <summary>
    /// The brush Avalonia paints it with — the one it was made from, or one made the first time it is asked for, which is this ink again to
    /// the medium (<see cref="Of"/>).
    /// </summary>
    /// <exception cref="NotSupportedException">An ink of a picture, a pattern or a mask, which only the painter paints.</exception>
    public IBrush Brush
    {
        get
        {
            if (_brush is { } brush) return brush;

            var made = Paint.Brush() ?? throw new NotSupportedException("an ink of a picture, a pattern or a mask is painted only by the painter");
            if (Interlocked.CompareExchange(ref _brush, made, null) is { } other) return other;

            Inks.AddOrUpdate(made, this);
            return made;
        }
    }

    /// <summary>
    /// <paramref name="brush"/> as an ink: the ink it is the brush of, where it is one (<see cref="Brush"/>), so an ink handed out as a brush
    /// comes back as itself, and otherwise the same ink each time it is asked for the same brush.
    /// </summary>
    public static AvaloniaInk Of(IBrush brush) => Inks.GetValue(brush, static held => new AvaloniaInk(held));

    private static readonly ConditionalWeakTable<IBrush, AvaloniaInk> Inks = [];

    public override LayoutColor Color => Paint.Color;

    public override bool Solid => Paint.Solid;
}
