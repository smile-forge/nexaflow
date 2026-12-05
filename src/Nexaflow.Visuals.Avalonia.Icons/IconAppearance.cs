using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// How the icons in a part of the window are drawn, set once on a container and inherited by every <see cref="ResourceIcon"/> and
/// <see cref="IconGlyph"/> inside it.
/// </summary>
public static class IconAppearance
{
    /// <summary>Whether icons are tinted (the default) or drawn in their own colours.</summary>
    public static readonly AttachedProperty<IconInk> InkProperty =
        AvaloniaProperty.RegisterAttached<Control, IconInk>("Ink", typeof(IconAppearance), IconInk.Tinted, inherits: true);

    public static IconInk GetInk(Control element) => element.GetValue(InkProperty);

    public static void SetInk(Control element, IconInk ink) => element.SetValue(InkProperty, ink);
}
