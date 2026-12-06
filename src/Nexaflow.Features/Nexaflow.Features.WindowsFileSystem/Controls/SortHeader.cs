using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Nexaflow.Features.WindowsFileSystem.Controls;

/// <summary>
/// A sortable file-list column's header: its words, and beside them a pair of chevrons — or the one the rows run by, in the accent colour, on the column the
/// rows are sorted by. The order is the listing's own (folders first, then by the column), so the header shows it rather
/// than the grid working one out.
/// </summary>
public sealed class SortHeader : Grid
{
    public static readonly StyledProperty<string> LabelProperty =
        AvaloniaProperty.Register<SortHeader, string>(nameof(Label), string.Empty);

    /// <summary>The entry property this column sorts by.</summary>
    public static readonly StyledProperty<string> KeyProperty =
        AvaloniaProperty.Register<SortHeader, string>(nameof(Key), string.Empty);

    /// <summary>The property the rows are sorted by now.</summary>
    public static readonly StyledProperty<string?> ActiveKeyProperty =
        AvaloniaProperty.Register<SortHeader, string?>(nameof(ActiveKey));

    public static readonly StyledProperty<bool> AscendingProperty =
        AvaloniaProperty.Register<SortHeader, bool>(nameof(Ascending), true);

    private readonly TextBlock _label = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    // Drawn rather than typed: ↕, ▲ and ▼ come out of a font, where the colour-emoji face can answer for ↕.
    private static readonly Geometry Up = Geometry.Parse("M0,5 L4.5,0 L9,5 Z");
    private static readonly Geometry Down = Geometry.Parse("M0,0 L9,0 L4.5,5 Z");
    private static readonly Geometry Either = Geometry.Parse("M1,4 L4.5,0 L8,4 Z M1,6 L4.5,10 L8,6 Z");

    private readonly Avalonia.Controls.Shapes.Path _glyph = new() { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

    public SortHeader()
    {
        ColumnDefinitions = new ColumnDefinitions("*,Auto");
        SetColumn(_glyph, 1);
        Children.Add(_label);
        Children.Add(_glyph);
        Show();
    }

    public string Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public string Key
    {
        get => GetValue(KeyProperty);
        set => SetValue(KeyProperty, value);
    }

    public string? ActiveKey
    {
        get => GetValue(ActiveKeyProperty);
        set => SetValue(ActiveKeyProperty, value);
    }

    public bool Ascending
    {
        get => GetValue(AscendingProperty);
        set => SetValue(AscendingProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LabelProperty || change.Property == KeyProperty
            || change.Property == ActiveKeyProperty || change.Property == AscendingProperty)
            Show();
    }

    private void Show()
    {
        _label.Text = Label;
        bool sorted = Key.Length > 0 && string.Equals(ActiveKey, Key, StringComparison.Ordinal);
        _glyph.Data = !sorted ? Either : Ascending ? Up : Down;
        _glyph.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, this.GetResourceObservable(sorted ? "AccentBrush" : "TextMutedBrush"));
    }
}
