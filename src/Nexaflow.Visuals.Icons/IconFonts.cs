using System.Windows.Media;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Icons;

/// <summary>
/// The font WPF draws an icon's glyph (<see cref="IconCatalog.GlyphFor"/>) in: the bundled Fluent UI System Icons font for a
/// Fluent icon, the surrounding text's for an emoji.
/// </summary>
public static class IconFonts
{
    /// <summary>The file the Fluent face ships as, among the app's faces (<see cref="WpfFonts"/>).</summary>
    private const string FluentFile = "FluentSystemIcons-Resizable.ttf";

    /// <summary>The bundled Fluent font, opened where every face the app ships is. Both faces share it; regular and filled are
    /// separate glyphs within it.</summary>
    public static FontFamily FluentFont => WpfFonts.Instance.Family(FluentFile);

    /// <summary>The font an icon draws with — null for an emoji, which takes the surrounding text's font and its
    /// fallback, as ribbon icons always have.</summary>
    public static FontFamily? FontFor(IconRef icon) => icon.IsFluent ? FluentFont : null;
}
