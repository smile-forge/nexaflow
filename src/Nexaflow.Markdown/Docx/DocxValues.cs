using System.Globalization;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// How WordprocessingML writes a value, read: an on/off switch, a measure in twentieths of a point, a half point, an English Metric Unit,
/// a colour in hex. Every reader of a property reads through these, so a value is read one way wherever it is written.
/// </summary>
internal static class DocxValues
{
    /// <summary>English Metric Units to a point.</summary>
    public const double EmuPerPoint = 12700;

    /// <summary>Twentieths of a point (twips) to a point.</summary>
    public const double TwipsPerPoint = 20;

    /// <summary>
    /// What an on/off property says: written with no value, or <c>true</c>, <c>1</c> or <c>on</c>, it is on; <c>false</c>, <c>0</c>,
    /// <c>off</c> or <c>none</c>, off. Null where <paramref name="element"/> is not written at all.
    /// </summary>
    public static bool? Switch(DocxElement? element)
    {
        if (element is null) return null;

        return element.Attribute(DocxSpaces.W, "val") switch
        {
            null => true,
            "true" or "1" or "on" => true,
            "false" or "0" or "off" or "none" => false,
            _ => true,
        };
    }

    /// <summary>The <c>w:val</c> of <paramref name="element"/>, or null.</summary>
    public static string? Val(DocxElement? element) => element?.Attribute(DocxSpaces.W, "val");

    /// <summary>A whole number as written, or null where it is none.</summary>
    public static int? Integer(string? written) =>
        written is not null && int.TryParse(written.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value
        : written is not null && double.TryParse(written.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var real) ? (int)Math.Round(real)
        : null;

    /// <summary>A number as written, or null where it is none.</summary>
    public static double? Number(string? written) =>
        written is not null && double.TryParse(written.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>
    /// A measure written in twentieths of a point, or in a unit it names (<c>2.5cm</c>, <c>1in</c>, <c>12pt</c>), as points — or null where
    /// it reads as none.
    /// </summary>
    public static double? Twips(string? written)
    {
        if (written is null) return null;

        var text = written.Trim();
        foreach (var (unit, points) in Units)
            if (text.EndsWith(unit, StringComparison.Ordinal) && Number(text[..^unit.Length]) is { } value)
                return value * points;

        return Number(text) is { } twips ? twips / TwipsPerPoint : null;
    }

    private static readonly (string Unit, double Points)[] Units = [("mm", 72 / 25.4), ("cm", 72 / 2.54), ("in", 72), ("pt", 1), ("pc", 12), ("pi", 12)];

    /// <summary>A measure written in half points, as points.</summary>
    public static double? HalfPoints(string? written) =>
        written is not null && Units.Any(unit => written.EndsWith(unit.Unit, StringComparison.Ordinal)) ? Twips(written) : Number(written) / 2;

    /// <summary>A measure written in English Metric Units, as points.</summary>
    public static double? Emu(string? written) => Number(written) is { } emu ? emu / EmuPerPoint : null;

    /// <summary>A measure written in eighths of a point — a border's width — as points.</summary>
    public static double? Eighths(string? written) => Number(written) / 8;

    /// <summary>A colour written as six hex digits, as <c>0xAARRGGBB</c> — or null for <c>auto</c> and what is no colour.</summary>
    public static uint? Hex(string? written)
    {
        if (written is null || written.Length < 6 || written.Equals("auto", StringComparison.OrdinalIgnoreCase)) return null;

        return uint.TryParse(written.AsSpan(written.Length - 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb) ? 0xFF000000 | rgb : null;
    }

    /// <summary>An angle written in sixty-thousandths of a degree, as degrees.</summary>
    public static double? Angle(string? written) => Number(written) / 60000;

    /// <summary>A fraction written in thousandths of a percent (<c>50000</c>), or as a percent (<c>50%</c>), as a fraction of one.</summary>
    public static double? Percentage(string? written)
    {
        if (written is null) return null;

        return written.EndsWith('%') ? Number(written[..^1]) / 100 : Number(written) / 100000;
    }
}

/// <summary>A colour as a document writes it: one of its own, a colour of the theme's tinted or shaded, or the reader's own.</summary>
/// <param name="Rgb">The colour written, as <c>0xAARRGGBB</c>, or null for <c>auto</c>.</param>
/// <param name="Theme">The colour of the theme it names, which stands before <paramref name="Rgb"/> where the theme has it.</param>
/// <param name="Tint">How far toward white the theme's colour is taken, nought to one.</param>
/// <param name="Shade">How far toward black.</param>
internal sealed record DocxColor(uint? Rgb, string? Theme = null, double? Tint = null, double? Shade = null)
{
    /// <summary>The colour <paramref name="element"/> writes in its <paramref name="value"/> attribute and the theme attributes beside it.</summary>
    public static DocxColor? Of(DocxElement? element, string value = "val", string theme = "themeColor", string tint = "themeTint", string shade = "themeShade")
    {
        if (element is null) return null;

        var written = element.Attribute(DocxSpaces.W, value);
        var themed = element.Attribute(DocxSpaces.W, theme);
        if (written is null && themed is null) return null;

        return new DocxColor(DocxValues.Hex(written), themed,
            ByteFraction(element.Attribute(DocxSpaces.W, tint)), ByteFraction(element.Attribute(DocxSpaces.W, shade)));
    }

    private static double? ByteFraction(string? hex) =>
        hex is not null && byte.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) ? value / 255.0 : null;

    /// <summary>Whether it says the reader's own colour: <c>auto</c>, and no theme's.</summary>
    public bool IsAuto => Rgb is null && Theme is null;
}

/// <summary>A border round a paragraph, a cell, a table or a page: how it is drawn, how wide, in what, and how far from what it borders.</summary>
/// <param name="Style">How it is drawn — <c>single</c>, <c>double</c>, <c>dotted</c>, <c>dashed</c>, <c>thick</c>, <c>wave</c> and the rest, or <c>none</c>.</param>
/// <param name="Width">How wide, in points.</param>
/// <param name="Space">How far from what it borders, in points.</param>
internal sealed record DocxBorder(string Style, double Width, DocxColor? Color, double Space, bool Shadow, bool Frame)
{
    /// <summary>The border <paramref name="element"/> writes, or null where it writes none.</summary>
    public static DocxBorder? Of(DocxElement? element)
    {
        if (element is null) return null;

        return new DocxBorder(
            element.Attribute(DocxSpaces.W, "val") ?? "none",
            DocxValues.Eighths(element.Attribute(DocxSpaces.W, "sz")) ?? 0.5,
            DocxColor.Of(element, "color"),
            DocxValues.Number(element.Attribute(DocxSpaces.W, "space")) ?? 0,
            element.Attribute(DocxSpaces.W, "shadow") is "1" or "true" or "on",
            element.Attribute(DocxSpaces.W, "frame") is "1" or "true" or "on");
    }

    /// <summary>Whether it draws nothing.</summary>
    public bool IsNone => Style is "none" or "nil";

    /// <summary>
    /// The rules it draws side by side with the gaps between them, each as thick as this says in points, the first rule at the top or the left. A style's
    /// thick rule, or its gap, is as wide as the border says it is, and the rest as wide as the style has them.
    /// </summary>
    public IReadOnlyList<double> Bands => Style switch
    {
        "none" or "nil" => [],
        "double" => [Width, Width, Width],
        "triple" => [Width, Width, Width, Width, Width],
        "thinThickSmallGap" => [Width, 0.75, 0.75],
        "thickThinSmallGap" => [0.75, 0.75, Width],
        "thinThickThinSmallGap" => [0.75, 0.75, Width, 0.75, 0.75],
        "thinThickMediumGap" => [Width, Width / 2, Width / 2],
        "thickThinMediumGap" => [Width / 2, Width / 2, Width],
        "thinThickThinMediumGap" => [Width / 2, Width / 2, Width, Width / 2, Width / 2],
        "thinThickLargeGap" => [1.5, Width, 0.75],
        "thickThinLargeGap" => [0.75, Width, 1.5],
        "thinThickThinLargeGap" => [0.75, Width, 1.5, Width, 0.75],
        _ => [Width],
    };

    /// <summary>How thick it is altogether, in points.</summary>
    public double Across => this.Bands.Sum();
}

/// <summary>Shading behind a run, a paragraph or a cell: a pattern of a colour over a fill.</summary>
/// <param name="Pattern">The pattern — <c>clear</c> for the fill alone, <c>solid</c> for the colour alone, <c>pct25</c> for a quarter of it over the fill.</param>
internal sealed record DocxShade(string Pattern, DocxColor? Color, DocxColor? Fill)
{
    public static DocxShade? Of(DocxElement? element)
    {
        if (element is null) return null;

        return new DocxShade(element.Attribute(DocxSpaces.W, "val") ?? "clear", DocxColor.Of(element, "color"),
            DocxColor.Of(element, "fill", "themeFill", "themeFillTint", "themeFillShade"));
    }
}

/// <summary>A width a table, a cell or a margin writes: an amount in points, a share of what holds it, or left to its content.</summary>
/// <param name="Amount">Points, or for a share, the share of one.</param>
/// <param name="Kind"><c>dxa</c> (points), <c>pct</c> (a share), <c>auto</c> or <c>nil</c>.</param>
internal sealed record DocxWidth(double Amount, string Kind)
{
    public static DocxWidth? Of(DocxElement? element)
    {
        if (element is null) return null;

        var kind = element.Attribute(DocxSpaces.W, "type") ?? "dxa";
        var written = element.Attribute(DocxSpaces.W, "w");

        return kind switch
        {
            "pct" => new DocxWidth(written is not null && written.EndsWith('%') ? (DocxValues.Number(written[..^1]) ?? 0) / 100 : (DocxValues.Number(written) ?? 0) / 5000, kind),
            "dxa" => new DocxWidth(DocxValues.Twips(written) ?? 0, kind),
            _ => new DocxWidth(0, kind),
        };
    }

    /// <summary>How much of <paramref name="room"/> it comes to, or null where it leaves it to the content.</summary>
    public double? Within(double room) => Kind switch
    {
        "pct" => Amount * room,
        "dxa" => Amount,
        _ => null,
    };
}
