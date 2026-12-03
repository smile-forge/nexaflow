using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// What a button shows: an icon, and beside it a label where one is given — the icon alone for what it plainly says, the two
/// together for what it does not. Both take the button's foreground; the label its font size, the icon a little larger.
/// </summary>
public sealed class IconLabel : StackPanel
{
    public static readonly StyledProperty<IconRef> IconProperty = AvaloniaProperty.Register<IconLabel, IconRef>(nameof(Icon));

    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<IconLabel, string?>(nameof(Text));

    /// <summary>The label's size — the icon stays a little larger — inherited from the button unless set.</summary>
    public static readonly StyledProperty<double> FontSizeProperty = TextElement.FontSizeProperty.AddOwner<IconLabel>();

    private readonly IconGlyph _glyph = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _label = new() { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };

    public IconLabel()
    {
        Orientation = Orientation.Horizontal;
        Children.Add(_glyph);
        Children.Add(_label);
    }

    public IconRef Icon
    {
        get => GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>The label beside the icon; none, the icon alone — the button's tooltip and accessible name then say what it does.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double FontSize
    {
        get => GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IconProperty) _glyph.Icon = Icon;
        else if (change.Property == TextProperty) ShowText(Text);
    }

    private void ShowText(string? text)
    {
        _label.Text = text ?? string.Empty;
        _label.IsVisible = !string.IsNullOrEmpty(text);
    }
}
