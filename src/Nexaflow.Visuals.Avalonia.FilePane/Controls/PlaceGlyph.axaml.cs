using Avalonia;
using Avalonia.Controls;
using Nexaflow.FilePane;

namespace Nexaflow.Visuals.Avalonia.FilePane.Controls;

/// <summary>
/// Draws a place home lists by its <see cref="Kind"/> and <see cref="Status"/>, which it states as pseudo-classes
/// (<c>:disk</c> with <c>:hdd</c>/<c>:ssd</c>/<c>:network</c>/<c>:optical</c>, <c>:removable</c>, <c>:cloud</c>, <c>:linux</c>,
/// <c>:phone</c>, <c>:folder</c>; <c>:loading</c>, <c>:unavailable</c>, <c>:stopped</c>) for its styles to show the right silhouette
/// and tint.
/// </summary>
public partial class PlaceGlyph : UserControl
{
    public static readonly StyledProperty<PlaceIcon> KindProperty =
        AvaloniaProperty.Register<PlaceGlyph, PlaceIcon>(nameof(Kind), PlaceIcon.Disk);

    public static readonly StyledProperty<PlaceStatus> StatusProperty =
        AvaloniaProperty.Register<PlaceGlyph, PlaceStatus>(nameof(Status), PlaceStatus.Ready);

    public static readonly StyledProperty<double> GlyphSizeProperty =
        AvaloniaProperty.Register<PlaceGlyph, double>(nameof(GlyphSize), 13);

    public static readonly StyledProperty<double> DotSizeProperty =
        AvaloniaProperty.Register<PlaceGlyph, double>(nameof(DotSize), 7);

    public PlaceGlyph()
    {
        InitializeComponent();
        ShowState();
    }

    public PlaceIcon Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public PlaceStatus Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    /// <summary>The disk glyph's size: the list's rows draw it a size larger than the tree's.</summary>
    public double GlyphSize
    {
        get => GetValue(GlyphSizeProperty);
        set => SetValue(GlyphSizeProperty, value);
    }

    public double DotSize
    {
        get => GetValue(DotSizeProperty);
        set => SetValue(DotSizeProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty || change.Property == StatusProperty) ShowState();
    }

    private void ShowState()
    {
        var kind = Kind;
        PseudoClasses.Set(":disk", kind is PlaceIcon.Disk or PlaceIcon.SolidState or PlaceIcon.Network or PlaceIcon.Optical);
        PseudoClasses.Set(":hdd", kind == PlaceIcon.Disk);
        PseudoClasses.Set(":ssd", kind == PlaceIcon.SolidState);
        PseudoClasses.Set(":network", kind == PlaceIcon.Network);
        PseudoClasses.Set(":optical", kind == PlaceIcon.Optical);
        PseudoClasses.Set(":removable", kind == PlaceIcon.Removable);
        PseudoClasses.Set(":cloud", kind == PlaceIcon.Cloud);
        PseudoClasses.Set(":linux", kind == PlaceIcon.Linux);
        PseudoClasses.Set(":phone", kind == PlaceIcon.Phone);
        PseudoClasses.Set(":folder", kind == PlaceIcon.Folder);
        PseudoClasses.Set(":loading", Status == PlaceStatus.Reading);
        PseudoClasses.Set(":unavailable", Status == PlaceStatus.Unavailable);
        PseudoClasses.Set(":stopped", Status == PlaceStatus.Stopped);
    }
}
