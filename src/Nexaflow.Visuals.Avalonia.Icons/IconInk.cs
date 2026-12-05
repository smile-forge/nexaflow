namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>How an icon's glyph is coloured (<see cref="IconAppearance.InkProperty"/>).</summary>
public enum IconInk
{
    /// <summary>
    /// The glyph's outline filled with the foreground: every icon one colour, the colour of the text around it, as the WPF shell
    /// draws them — an emoji included, whose own colours a toolkit drawing colour fonts would otherwise show.
    /// </summary>
    Tinted,

    /// <summary>The face's own colours where it has them — an emoji as the emoji font paints it — and the foreground elsewhere.</summary>
    Colour,
}
