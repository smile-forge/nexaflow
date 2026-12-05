using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// Draws an <see cref="IconRef"/>: the Fluent glyph in the bundled font, or the emoji in the surrounding text's family and the
/// emoji faces after it (<see cref="IconFonts.FamilyFor"/>). Sized by <c>FontSize</c> and tinted by <c>Foreground</c> like text, and
/// takes the room its text would; drawn tinted unless <see cref="IconAppearance.InkProperty"/> asks for the glyph's own colours.
/// </summary>
public class IconGlyph : Control
{
    public static readonly StyledProperty<IconRef> IconProperty = AvaloniaProperty.Register<IconGlyph, IconRef>(nameof(Icon));

    public static readonly StyledProperty<double> FontSizeProperty = TextElement.FontSizeProperty.AddOwner<IconGlyph>();

    /// <summary>The family of the text around the icon, which an emoji is looked for in first.</summary>
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner<IconGlyph>();

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<IconGlyph>();

    public static readonly StyledProperty<IconInk> InkProperty = IconAppearance.InkProperty.AddOwner<IconGlyph>();

    private readonly IconGlyphPainter _painter = new();

    static IconGlyph()
    {
        AffectsRender<IconGlyph>(IconProperty, FontSizeProperty, FontFamilyProperty, ForegroundProperty, InkProperty);
        AffectsMeasure<IconGlyph>(IconProperty, FontSizeProperty, FontFamilyProperty);
    }

    public IconRef Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }

    public double FontSize { get => GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }

    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public IconInk Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    /// <summary>The text drawn: the icon's glyph.</summary>
    public string Glyph => IconCatalog.GlyphFor(Icon);

    /// <summary>The family the glyph is drawn in.</summary>
    public FontFamily Family => IconFonts.FamilyFor(Icon, FontFamily);

    protected override Size MeasureOverride(Size availableSize)
    {
        var text = Layout();
        return new Size(text.WidthIncludingTrailingWhitespace, text.Height);
    }

    public override void Render(DrawingContext context)
    {
        var text = Layout();
        var room = Bounds.Size;
        _painter.Paint(context, new Point((room.Width - text.WidthIncludingTrailingWhitespace) / 2, (room.Height - text.Height) / 2),
                       Foreground, Ink);
    }

    private TextLayout Layout() => _painter.Layout(Glyph, Family, FontSize, FlowDirection);
}
