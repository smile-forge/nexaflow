using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// A histogram's clip mark: a corner triangle, lit while its end of the tones clips (<c>:clipping</c>), pressed to keep that clipping
/// tinted on the picture. Pointing at it shows the clipping while it is pointed at; that is the view's to follow.
/// </summary>
[PseudoClasses(Clipping)]
public sealed class ClipMark : ToggleButton
{
    private const string Clipping = ":clipping";

    public static readonly StyledProperty<bool> IsClippingProperty =
        AvaloniaProperty.Register<ClipMark, bool>(nameof(IsClipping));

    /// <summary>Its end of the tones clips: the mark is lit.</summary>
    public bool IsClipping
    {
        get => GetValue(IsClippingProperty);
        set => SetValue(IsClippingProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(ClipMark);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsClippingProperty) PseudoClasses.Set(Clipping, change.GetNewValue<bool>());
    }
}
