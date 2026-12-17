using System.Collections.Concurrent;
using Avalonia.Media;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// The family Avalonia draws an icon's glyph (<see cref="IconCatalog.GlyphFor"/>) in: the bundled Fluent UI System Icons font for
/// a Fluent icon; for an emoji, the face WPF's composite font picks for it, named outright.
/// </summary>
public static class IconFonts
{
    /// <summary>The file the Fluent face ships as, among the app's faces (<see cref="AvaloniaFonts"/>).</summary>
    private const string FluentFile = "FluentSystemIcons-Resizable.ttf";

    /// <summary>The file the monochrome emoji face ships as, among the app's faces.</summary>
    private const string MonochromeEmojiFile = "NotoEmoji.ttf";

    /// <summary>
    /// The faces a character is looked for in after the surrounding text's, by its block: the map of WPF's composite font (its
    /// <c>GlobalUserInterface.CompositeFont</c>, as current Windows has it), so an icon is the same design in both shells — the
    /// emoji face for emoji and most dingbats, the symbol face's plainer designs for arrows, shapes and the rest.
    /// </summary>
    private static readonly (int From, int To, string[] Faces)[] CompositeFallback =
    [
        (0x2000, 0x20CF, ["Segoe UI", "Segoe UI Symbol"]),
        (0x20D0, 0x20FF, ["Segoe UI Symbol"]),
        (0x2100, 0x214F, ["Segoe UI Emoji", "Segoe UI", "Segoe UI Symbol"]),
        (0x2150, 0x22FF, ["Segoe UI", "Segoe UI Symbol"]),
        (0x2300, 0x23FF, ["Segoe UI Emoji", "Segoe UI", "Segoe UI Symbol"]),
        (0x2400, 0x245F, ["Segoe UI Symbol"]),
        (0x2460, 0x25FF, ["Segoe UI", "Segoe UI Symbol"]),
        (0x2600, 0x27BF, ["Segoe UI Emoji", "Segoe UI", "Segoe UI Symbol"]),
        (0x27C0, 0x2BFF, ["Segoe UI Symbol", "Cambria Math"]),
        (0x1F000, 0x1F6FF, ["Segoe UI Emoji", "Segoe UI Symbol"]),
        (0x1F700, 0x1F77F, ["Segoe UI Symbol"]),
        (0x1F780, 0x1F7FF, ["Segoe UI", "Segoe UI Symbol"]),
        (0x1F800, 0x1F8FF, ["Segoe UI Symbol", "Cambria Math"]),
        (0x1F900, 0x1F9FF, ["Segoe UI Emoji", "Segoe UI Symbol"]),
    ];

    /// <summary>The faces for a character outside every block the map names: the emoji face, then the symbol face.</summary>
    private static readonly string[] OtherFallback = ["Segoe UI Emoji", "Segoe UI Symbol"];

    private static readonly ConcurrentDictionary<(string Surrounding, string Glyph), FontFamily> EmojiFamilies = new();

    /// <summary>The bundled Fluent font, opened where every face the app ships is. Both faces share it; regular and filled are
    /// separate glyphs within it.</summary>
    public static FontFamily FluentFont => AvaloniaFonts.Instance.Family(FluentFile);

    /// <summary>
    /// The bundled monochrome emoji face (Noto Emoji): what a tinted emoji is drawn from where the face it is set in holds no outline
    /// for it — a colour face drawn from bitmaps, as Android's and Apple's are.
    /// </summary>
    public static FontFamily MonochromeEmoji => AvaloniaFonts.Instance.Family(MonochromeEmojiFile);

    /// <summary>
    /// The family <paramref name="icon"/> is drawn in where the text around it is in <paramref name="surrounding"/>: the bundled face for
    /// a Fluent icon; for an emoji, the first of the surrounding faces and then the emoji faces that holds its glyph. Named outright
    /// because Avalonia hands a glyph its face lacks to the platform's own match, not to the family's later names, and that match
    /// picks the symbol face's older design for many emoji.
    /// </summary>
    public static FontFamily FamilyFor(IconRef icon, FontFamily surrounding)
        => icon.IsFluent
            ? FluentFont
            : EmojiFamilies.GetOrAdd((string.Join(", ", surrounding.FamilyNames), IconCatalog.GlyphFor(icon)), key => FaceHolding(key.Glyph, surrounding));

    /// <summary>
    /// The first face holding <paramref name="glyph"/>'s first character: the surrounding family's faces — <c>$Default</c> standing as
    /// the face it names — then the faces WPF's composite font falls back to for that character's block. None holding it, the
    /// surrounding family, whose own fallback then decides.
    /// </summary>
    private static FontFamily FaceHolding(string glyph, FontFamily surrounding)
    {
        if (string.IsNullOrEmpty(glyph)) return surrounding;
        var character = char.ConvertToUtf32(glyph, 0);
        var defaultName = FontFamily.Default.Name;
        var fallback = CompositeFallback.FirstOrDefault(block => character >= block.From && character <= block.To).Faces ?? OtherFallback;
        var faces = surrounding.FamilyNames
            .Select(name => name == defaultName ? FontManager.Current.DefaultFontFamily.Name : name)
            .Concat(fallback)
            .Distinct();
        foreach (var name in faces)
            if (FontManager.Current.TryGetGlyphTypeface(new Typeface(name), out var face)
                && face.FamilyName == name && face.CharacterToGlyphMap.ContainsGlyph(character))
                return new FontFamily(name);
        return surrounding;
    }
}
