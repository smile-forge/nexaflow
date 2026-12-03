using System.Text.RegularExpressions;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// The installed family that stands in for a font a PDF names — for the words a reader selects over its glyphs, and for a font the
/// document names without carrying: the standard fonts by the faces every machine has, anything else by its own name, spaced.
/// </summary>
public static partial class PdfStandIns
{
    /// <summary>What stands in for a font with no name, or none this machine knows.</summary>
    public const string Fallback = "Arial";

    /// <summary>The family standing in for <paramref name="name"/>, a font's name as the document wrote it.</summary>
    public static string Family(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Fallback;

        var bare = SubsetPrefix().Replace(name, string.Empty);
        var root = bare.Split('-', ',')[0];

        return root switch
        {
            "Helvetica" or "Arial" or "ArialMT" => "Arial",
            "Times" or "Times-Roman" or "TimesNewRoman" or "TimesNewRomanPS" or "TimesNewRomanPSMT" => "Times New Roman",
            "Courier" or "CourierNew" or "CourierNewPSMT" => "Courier New",
            "Symbol" => "Symbol",
            "ZapfDingbats" => "Segoe UI Symbol",
            _ => Spaced(root),
        };
    }

    /// <summary>A font's name as a family is named: a PostScript suffix dropped, and a space between the words run together.</summary>
    private static string Spaced(string root)
    {
        var trimmed = root.EndsWith("MT", StringComparison.Ordinal) || root.EndsWith("PS", StringComparison.Ordinal) ? root[..^2] : root;
        return CamelBoundary().Replace(trimmed, " $1");
    }

    /// <summary>The six capitals and a plus a subset of a font is named with (9.6.4).</summary>
    [GeneratedRegex("^[A-Z]{6}\\+")]
    private static partial Regex SubsetPrefix();

    [GeneratedRegex("(?<=[a-z])([A-Z])")]
    private static partial Regex CamelBoundary();
}
