using Avalonia;
using Avalonia.Controls;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// Draws an <see cref="IconRef"/>: the emoji in the surrounding font, or the Fluent glyph in the bundled font. It is a
/// <see cref="TextBlock"/>, so <c>FontSize</c> and <c>Foreground</c> size and tint it like any text.
/// </summary>
public class IconGlyph : TextBlock
{
    public static readonly StyledProperty<IconRef> IconProperty = AvaloniaProperty.Register<IconGlyph, IconRef>(nameof(Icon));

    public IconRef Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IconProperty) Apply();
    }

    private void Apply()
    {
        var icon = Icon;
        if (IconFonts.FontFor(icon) is { } font) FontFamily = font;
        else ClearValue(FontFamilyProperty);
        Text = IconCatalog.GlyphFor(icon);
    }
}
