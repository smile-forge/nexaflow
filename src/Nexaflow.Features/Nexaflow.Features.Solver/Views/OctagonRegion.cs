using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering;
using Avalonia.Media.Immutable;

namespace Nexaflow.Features.Solver.Views;

/// <summary>
/// One region of an <see cref="OctagonNavigator"/>: a button cut to a polygon, filled with its <see cref="TemplatedControl.Background"/>
/// and its label centred in it.
/// <para>
/// It answers the pointer only inside its polygon, so where a corner tile's box overlaps the centre's the mitre goes to whichever
/// one is drawn there. It never takes the keyboard: a symbol tile types into the editor the caret is in, and a tile that took focus
/// on being pressed would take the caret's place with it.
/// </para>
/// </summary>
public sealed class OctagonRegion : Button, ICustomHitTest
{
    /// <summary>The region's outline, in its own coordinates.</summary>
    public static readonly StyledProperty<Geometry?> ShapeProperty =
        AvaloniaProperty.Register<OctagonRegion, Geometry?>(nameof(Shape));

    /// <summary>What the region reads.</summary>
    public static readonly StyledProperty<string> LabelProperty =
        AvaloniaProperty.Register<OctagonRegion, string>(nameof(Label), string.Empty);

    /// <summary>The label's type size.</summary>
    public static readonly StyledProperty<double> LabelSizeProperty =
        AvaloniaProperty.Register<OctagonRegion, double>(nameof(LabelSize), 11);

    /// <summary>The label's colour; null reads black or white, whichever the fill can be read against.</summary>
    public static readonly StyledProperty<IBrush?> LabelBrushProperty =
        AvaloniaProperty.Register<OctagonRegion, IBrush?>(nameof(LabelBrush));

    /// <summary>The line round the region.</summary>
    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<OctagonRegion, IBrush?>(nameof(Stroke));

    /// <summary>How much lighter a region is drawn under the pointer, and how much more while it is held down.</summary>
    private const byte HoverLift = 38, PressLift = 60;

    static OctagonRegion()
    {
        FocusableProperty.OverrideDefaultValue<OctagonRegion>(false);
        AffectsRender<OctagonRegion>(ShapeProperty, LabelProperty, LabelSizeProperty, LabelBrushProperty, StrokeProperty,
                                     BackgroundProperty, IsPointerOverProperty, IsPressedProperty, FontFamilyProperty);
    }

    /// <inheritdoc cref="ShapeProperty"/>
    public Geometry? Shape
    {
        get => GetValue(ShapeProperty);
        set => SetValue(ShapeProperty, value);
    }

    /// <inheritdoc cref="LabelProperty"/>
    public string Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <inheritdoc cref="LabelSizeProperty"/>
    public double LabelSize
    {
        get => GetValue(LabelSizeProperty);
        set => SetValue(LabelSizeProperty, value);
    }

    /// <inheritdoc cref="LabelBrushProperty"/>
    public IBrush? LabelBrush
    {
        get => GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    /// <inheritdoc cref="StrokeProperty"/>
    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    /// <summary>
    /// A button that draws itself, so no template of a theme's: a template's box would be hit and drawn over the whole rectangle the
    /// region stands in, where the region is only the polygon cut from it.
    /// </summary>
    public OctagonRegion() => Template = null;

    /// <summary>A button of its own kind, which no theme of Button's styles.</summary>
    protected override Type StyleKeyOverride => typeof(OctagonRegion);

    /// <summary>
    /// Cuts the region to the polygon through <paramref name="corners"/>, given in its navigator's coordinates, and places it over
    /// the polygon's bounds — called as the navigator arranges.
    /// </summary>
    internal void Cut(params Point[] corners)
    {
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        foreach (var p in corners)
        {
            left = Math.Min(left, p.X);
            top = Math.Min(top, p.Y);
            right = Math.Max(right, p.X);
            bottom = Math.Max(bottom, p.Y);
        }

        var shape = new StreamGeometry();
        using (var outline = shape.Open())
        {
            outline.BeginFigure(new Point(corners[0].X - left, corners[0].Y - top), isFilled: true);
            for (var i = 1; i < corners.Length; i++) outline.LineTo(new Point(corners[i].X - left, corners[i].Y - top));
            outline.EndFigure(isClosed: true);
        }

        Shape = shape;
        Arrange(new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top)));
    }

    /// <inheritdoc/>
    public bool HitTest(Point point) => Shape?.FillContains(point) == true;

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        if (Shape is not { } shape) return;

        var pen = Stroke is { } stroke ? new Pen(stroke, 1.5) : null;
        var fill = Background;
        var lift = !IsEffectivelyEnabled ? (byte)0 : IsPressed ? PressLift : IsPointerOver ? HoverLift : (byte)0;
        context.DrawGeometry(lift > 0 ? Lighten(fill, lift) : fill, pen, shape);

        DrawLabel(context, fill);
    }

    /// <summary>
    /// The label, centred in the region's box and wrapped onto at most two lines. For a corner tile the box is the whole rectangle:
    /// the mitre only bites the corner within one bevel of the octagon, which a centred line of text never reaches.
    /// </summary>
    private void DrawLabel(DrawingContext context, IBrush? fill)
    {
        var box = Bounds.Size;
        if (string.IsNullOrEmpty(Label) || box.Width <= 0 || box.Height <= 0) return;

        var width = Math.Max(16, box.Width - 8);
        using var text = new Avalonia.Media.TextFormatting.TextLayout(
            Label,
            new Typeface(FontFamily, FontStyle.Normal, FontWeight.SemiBold),
            LabelSize,
            LabelBrush ?? Contrast(fill),
            TextAlignment.Center,
            TextWrapping.Wrap,
            TextTrimming.CharacterEllipsis,
            maxWidth: width,
            maxHeight: Math.Max(12, box.Height - 4),
            maxLines: 2);

        // The text centres itself inside its width, so the origin is only the padding — offsetting by the text's own width as well
        // would centre it twice and push every label to one side.
        text.Draw(context, new Point((box.Width - width) / 2, (box.Height - text.Height) / 2));
    }

    /// <summary>Black or white, whichever the region's own colour can be read against.</summary>
    private static IBrush Contrast(IBrush? fill)
    {
        if (fill is not ISolidColorBrush solid) return Brushes.White;
        var c = solid.Color;
        var luma = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
        return luma > 0.6 ? Brushes.Black : Brushes.White;
    }

    private static IBrush? Lighten(IBrush? fill, byte by)
    {
        if (fill is not ISolidColorBrush solid) return fill;
        var c = solid.Color;
        return new ImmutableSolidColorBrush(Color.FromArgb(c.A,
            (byte)Math.Min(255, c.R + by), (byte)Math.Min(255, c.G + by), (byte)Math.Min(255, c.B + by)), solid.Opacity);
    }
}
