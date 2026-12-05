using Avalonia.Media;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A face, as the typeface Avalonia sets words in and the glyph typeface it places glyphs from — found once, when the face is
/// made, and held with it, so setting a run in it never asks the font manager again.
/// </summary>
public sealed class AvaloniaFace : LayoutFace
{
    public AvaloniaFace(Typeface typeface)
    {
        Typeface = typeface;
        Glyphs = FontManager.Current.TryGetGlyphTypeface(typeface, out var glyphs) ? glyphs : null;
    }

    /// <summary>A face for the font a typesetter's glyphs are taken from, already opened.</summary>
    public AvaloniaFace(Typeface typeface, GlyphTypeface glyphs)
    {
        Typeface = typeface;
        Glyphs = glyphs;
    }

    public Typeface Typeface { get; }

    /// <summary>The font its glyphs are placed from, or null where no font answers to the typeface.</summary>
    public GlyphTypeface? Glyphs { get; }

    /// <summary>What the face's own tables say of where a line set in it stands, or null where it has no font.</summary>
    internal FaceTables? Tables => Glyphs is { } glyphs ? FaceTables.Of(glyphs) : null;

    public override string Family => Typeface.FontFamily.Name;

    public override int Weight => (int)Typeface.Weight;

    public override bool Italic => Typeface.Style != FontStyle.Normal;
}
