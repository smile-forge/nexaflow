using Nexaflow.Localization;

namespace Nexaflow.Features.Font.Models;

/// <summary>
/// The typographer's words for a face's style values — "SemiBold", "Condensed", "Italic" — as the details panel and the assistant
/// show them beside the numbers they stand for. They are the names OpenType gives the values, so they are not translated.
/// </summary>
public static class FontStyleNames
{
    private static readonly (int Weight, string Name)[] Weights =
    [
        (100, "Thin"), (200, "ExtraLight"), (300, "Light"), (400, "Normal"), (500, "Medium"),
        (600, "SemiBold"), (700, "Bold"), (800, "ExtraBold"), (900, "Black"), (950, "ExtraBlack"),
    ];

    private static readonly string[] Widths =
    [
        "UltraCondensed", "ExtraCondensed", "Condensed", "SemiCondensed", "Normal",
        "SemiExpanded", "Expanded", "ExtraExpanded", "UltraExpanded",
    ];

    /// <summary>"Bold (700)", or "Regular (400)" in the user's language for the regular weight; a weight with no name is its number.</summary>
    public static string DescribeWeight(int weight)
    {
        if (weight == 400) return Str.Format("Font.Detail.RegularWeightFormat", 400);
        foreach (var (value, name) in Weights)
            if (value == weight) return $"{name} ({weight})";
        return weight.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static string Width(int widthClass) => widthClass is >= 1 and <= 9 ? Widths[widthClass - 1] : "Normal";

    public static string Slant(FontSlant slant) => slant switch
    {
        FontSlant.Italic => "Italic",
        FontSlant.Oblique => "Oblique",
        _ => "Normal",
    };

    /// <summary>What the OS/2 <c>fsType</c> bits allow: installable, restricted, preview &amp; print or editable, and the limits beside.</summary>
    public static string Embedding(int flags)
    {
        var usage = (flags & 0x2) != 0 ? "RestrictedLicense"
                  : (flags & 0x4) != 0 ? "PreviewAndPrint"
                  : (flags & 0x8) != 0 ? "Editable"
                  : "Installable";
        if ((flags & 0x100) != 0) usage += ", NoSubsetting";
        if ((flags & 0x200) != 0) usage += ", BitmapOnly";
        return usage;
    }
}
