using System.Globalization;
using Nexaflow.Localization;

namespace Nexaflow.Features.Font.ViewModels;

/// <summary>One cell of the glyph map: a character the face maps, and the code point it is named by.</summary>
public sealed record GlyphCell(int CodePoint)
{
    /// <summary>The character, as text to set in the face and to copy.</summary>
    public string Text { get; } = char.ConvertFromUtf32(CodePoint);

    /// <summary>"U+00C4" — how the cell's tip names it.</summary>
    public string Label => "U+" + CodePoint.ToString(CodePoint > 0xFFFF ? "X6" : "X4", CultureInfo.InvariantCulture);

    /// <summary>The cell's tip: its code point, and that a press copies it.</summary>
    public string Tip => Str.Format("Font.Glyphs.CopyTipFormat", Label);
}
