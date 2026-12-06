using Avalonia;
using Avalonia.Controls;
using Nexaflow.Features.WindowsFileSystem.Model;

namespace Nexaflow.Features.WindowsFileSystem.Controls;

/// <summary>
/// Draws a This PC place by its <see cref="Kind"/> and <see cref="Status"/>, which it states as pseudo-classes
/// (<c>:disk</c> with <c>:hdd</c>/<c>:ssd</c>/<c>:network</c>/<c>:cddvd</c>, <c>:removable</c>, <c>:cloud</c>,
/// <c>:linux</c>; <c>:loading</c>, <c>:unavailable</c>) for its styles to show the right silhouette and tint.
/// </summary>
public partial class DriveGlyph : UserControl
{
    public static readonly StyledProperty<DriveIconType> KindProperty =
        AvaloniaProperty.Register<DriveGlyph, DriveIconType>(nameof(Kind), DriveIconType.HDD);

    public static readonly StyledProperty<DriveStatus> StatusProperty =
        AvaloniaProperty.Register<DriveGlyph, DriveStatus>(nameof(Status), DriveStatus.Ready);

    public static readonly StyledProperty<double> GlyphSizeProperty =
        AvaloniaProperty.Register<DriveGlyph, double>(nameof(GlyphSize), 13);

    public static readonly StyledProperty<double> DotSizeProperty =
        AvaloniaProperty.Register<DriveGlyph, double>(nameof(DotSize), 7);

    public DriveGlyph()
    {
        InitializeComponent();
        ShowState();
    }

    public DriveIconType Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public DriveStatus Status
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
        PseudoClasses.Set(":disk", kind is DriveIconType.HDD or DriveIconType.SSD or DriveIconType.Network or DriveIconType.CDDVD);
        PseudoClasses.Set(":hdd", kind == DriveIconType.HDD);
        PseudoClasses.Set(":ssd", kind == DriveIconType.SSD);
        PseudoClasses.Set(":network", kind == DriveIconType.Network);
        PseudoClasses.Set(":cddvd", kind == DriveIconType.CDDVD);
        PseudoClasses.Set(":removable", kind == DriveIconType.Removable);
        PseudoClasses.Set(":cloud", kind == DriveIconType.Cloud);
        PseudoClasses.Set(":linux", kind == DriveIconType.Linux);
        PseudoClasses.Set(":loading", Status == DriveStatus.Loading);
        PseudoClasses.Set(":unavailable", Status == DriveStatus.Unavailable);
    }
}
