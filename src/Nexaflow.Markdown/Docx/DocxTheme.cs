namespace Nexaflow.Markdown.Docx;

/// <summary>
/// A document's theme (<c>a:theme</c>): the colours it names (<c>dk1</c>, <c>accent1</c>…), the faces it sets headings and body text in,
/// and the fills, lines and effects its shapes' styles refer to by number.
/// </summary>
internal sealed class DocxTheme
{
    private readonly Dictionary<string, uint> _colors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _major = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _minor = new(StringComparer.Ordinal);

    /// <summary>A theme naming nothing: Office's own colours, and Calibri and Calibri Light.</summary>
    public static DocxTheme Office { get; } = Of(null);

    /// <summary>The fills a shape's style picks by number (<c>a:fillStyleLst</c>), then those its background picks from 1001 on.</summary>
    public IReadOnlyList<DocxElement> Fills { get; private init; } = [];

    public IReadOnlyList<DocxElement> BackgroundFills { get; private init; } = [];

    public IReadOnlyList<DocxElement> Lines { get; private init; } = [];

    public IReadOnlyList<DocxElement> Effects { get; private init; } = [];

    /// <summary>The theme <paramref name="theme"/> (<c>a:theme</c>) writes — Office's own where it writes none.</summary>
    public static DocxTheme Of(DocxElement? theme)
    {
        var elements = theme?.Child(DocxSpaces.A, "themeElements");
        var scheme = elements?.Child(DocxSpaces.A, "clrScheme");
        var fonts = elements?.Child(DocxSpaces.A, "fontScheme");
        var formats = elements?.Child(DocxSpaces.A, "fmtScheme");

        var read = new DocxTheme
        {
            Fills = [.. formats?.Child(DocxSpaces.A, "fillStyleLst")?.Elements() ?? []],
            BackgroundFills = [.. formats?.Child(DocxSpaces.A, "bgFillStyleLst")?.Elements() ?? []],
            Lines = [.. formats?.Child(DocxSpaces.A, "lnStyleLst")?.Elements() ?? []],
            Effects = [.. formats?.Child(DocxSpaces.A, "effectStyleLst")?.Elements() ?? []],
        };

        foreach (var (name, rgb) in OfficeColors) read._colors[name] = rgb;

        if (scheme is not null)
            foreach (var color in scheme.Elements())
            {
                var value = color.Child(DocxSpaces.A, "srgbClr")?.Attribute("val") ?? color.Child(DocxSpaces.A, "sysClr")?.Attribute("lastClr");
                if (DocxValues.Hex(value) is { } rgb) read._colors[color.Local] = rgb;
            }

        Faces(fonts?.Child(DocxSpaces.A, "majorFont"), read._major, "Calibri Light");
        Faces(fonts?.Child(DocxSpaces.A, "minorFont"), read._minor, "Calibri");

        return read;
    }

    private static void Faces(DocxElement? font, Dictionary<string, string> into, string usual)
    {
        into["latin"] = usual;
        if (font is null) return;

        foreach (var face in font.Elements(DocxSpaces.A, "latin")) Set("latin", face);
        foreach (var face in font.Elements(DocxSpaces.A, "ea")) Set("ea", face);
        foreach (var face in font.Elements(DocxSpaces.A, "cs")) Set("cs", face);
        foreach (var face in font.Elements(DocxSpaces.A, "font"))
            if (face.Attribute("script") is { } script) Set(script, face);

        void Set(string script, DocxElement face)
        {
            if (face.Attribute("typeface") is { Length: > 0 } typeface) into[script] = typeface;
        }
    }

    /// <summary>The colour the theme names <paramref name="name"/> — in its own words (<c>accent1</c>) or WordprocessingML's (<c>dark1</c>, <c>text1</c>) — or null.</summary>
    public uint? Color(string name) => _colors.TryGetValue(Scheme(name), out var rgb) ? rgb : null;

    /// <summary>The name of the colour scheme's slot WordprocessingML's name for it names.</summary>
    public static string Scheme(string name) => name switch
    {
        "dark1" or "text1" or "tx1" => "dk1",
        "light1" or "background1" or "bg1" => "lt1",
        "dark2" or "text2" or "tx2" => "dk2",
        "light2" or "background2" or "bg2" => "lt2",
        "hyperlink" => "hlink",
        "followedHyperlink" => "folHlink",
        _ => name,
    };

    /// <summary>
    /// The face the theme's font named <paramref name="themed"/> is — <c>majorHAnsi</c>, <c>minorEastAsia</c>, <c>+mn-lt</c> — or null where
    /// it names none.
    /// </summary>
    public string? Face(string themed)
    {
        var (faces, script) = themed switch
        {
            "majorAscii" or "majorHAnsi" or "+mj-lt" => (_major, "latin"),
            "majorEastAsia" or "+mj-ea" => (_major, "ea"),
            "majorBidi" or "+mj-cs" => (_major, "cs"),
            "minorAscii" or "minorHAnsi" or "+mn-lt" => (_minor, "latin"),
            "minorEastAsia" or "+mn-ea" => (_minor, "ea"),
            "minorBidi" or "+mn-cs" => (_minor, "cs"),
            _ => (null, string.Empty),
        };

        return faces is not null && faces.TryGetValue(script, out var face) && face.Length > 0 ? face : faces?["latin"];
    }

    /// <summary>Office's own colour scheme, what a document naming no theme draws in.</summary>
    private static (string, uint)[] OfficeColors =>
    [
        ("dk1", 0xFF000000), ("lt1", 0xFFFFFFFF), ("dk2", 0xFF44546A), ("lt2", 0xFFE7E6E6),
        ("accent1", 0xFF4472C4), ("accent2", 0xFFED7D31), ("accent3", 0xFFA5A5A5), ("accent4", 0xFFFFC000),
        ("accent5", 0xFF5B9BD5), ("accent6", 0xFF70AD47), ("hlink", 0xFF0563C1), ("folHlink", 0xFF954F72),
    ];

    /// <summary>
    /// <paramref name="color"/> as drawn: its own colour, or the theme's it names taken toward white by its tint or toward black by its
    /// shade, as Word takes them (in its lightness) — or null for the reader's own.
    /// </summary>
    public uint? Resolved(DocxColor? color)
    {
        if (color is null) return null;

        var rgb = color.Theme is { } theme && Color(theme) is { } named ? named : color.Rgb;
        if (rgb is not { } argb) return null;
        if (color.Theme is null || (color.Tint is null && color.Shade is null)) return argb;

        var (h, s, l) = DocxColours.ToHsl(argb);
        if (color.Tint is { } tint) l = (l * tint) + (1 - tint);
        if (color.Shade is { } shade) l *= shade;

        return DocxColours.FromHsl(h, s, l, (byte)(argb >> 24));
    }
}

/// <summary>Colours worked out the ways Office works them out: in hue, saturation and lightness, and a highlighter's colours by name.</summary>
internal static class DocxColours
{
    public static (double H, double S, double L) ToHsl(uint argb)
    {
        double r = ((argb >> 16) & 0xFF) / 255.0, g = ((argb >> 8) & 0xFF) / 255.0, b = (argb & 0xFF) / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max == min) return (0, 0, l);

        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        var h = max == r ? ((g - b) / d) + (g < b ? 6 : 0) : max == g ? ((b - r) / d) + 2 : ((r - g) / d) + 4;

        return (h / 6, s, l);
    }

    public static uint FromHsl(double h, double s, double l, byte alpha = 0xFF)
    {
        l = Math.Clamp(l, 0, 1);
        s = Math.Clamp(s, 0, 1);

        double r, g, b;
        if (s == 0) r = g = b = l;
        else
        {
            var q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
            var p = (2 * l) - q;
            r = Hue(p, q, h + (1.0 / 3));
            g = Hue(p, q, h);
            b = Hue(p, q, h - (1.0 / 3));
        }

        return ((uint)alpha << 24) | ((uint)Math.Round(r * 255) << 16) | ((uint)Math.Round(g * 255) << 8) | (uint)Math.Round(b * 255);

        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + ((q - p) * 6 * t);
            if (t < 0.5) return q;
            if (t < 2.0 / 3) return p + ((q - p) * ((2.0 / 3) - t) * 6);
            return p;
        }
    }

    /// <summary>A highlighter's colour by the name Word gives it, or null for <c>none</c> and what is no colour.</summary>
    public static uint? Highlight(string? name) => name switch
    {
        "black" => 0xFF000000, "blue" => 0xFF0000FF, "cyan" => 0xFF00FFFF, "green" => 0xFF00FF00,
        "magenta" => 0xFFFF00FF, "red" => 0xFFFF0000, "yellow" => 0xFFFFFF00, "white" => 0xFFFFFFFF,
        "darkBlue" => 0xFF000080, "darkCyan" => 0xFF008080, "darkGreen" => 0xFF008000, "darkMagenta" => 0xFF800080,
        "darkRed" => 0xFF800000, "darkYellow" => 0xFF808000, "darkGray" => 0xFF808080, "lightGray" => 0xFFC0C0C0,
        _ => null,
    };

    /// <summary>
    /// What shading comes to as one colour: its fill, with its colour laid over it as much as its pattern covers — or null where it shades
    /// nothing. A pattern of lines or a grid is drawn as the share of the cell it covers.
    /// </summary>
    public static uint? Shaded(DocxShade? shade, DocxTheme theme, uint automatic)
    {
        if (shade is null) return null;

        var fill = theme.Resolved(shade.Fill);
        var colour = theme.Resolved(shade.Color) ?? automatic;
        var cover = Cover(shade.Pattern);

        if (cover <= 0) return fill;
        if (fill is null && cover >= 1) return colour;

        var under = fill ?? 0xFFFFFFFF;
        return Mixed(under, colour, cover);
    }

    /// <summary>How much of a cell the pattern <paramref name="pattern"/> covers in its colour.</summary>
    private static double Cover(string pattern) => pattern switch
    {
        "clear" or "nil" => 0,
        "solid" => 1,
        _ when pattern.StartsWith("pct", StringComparison.Ordinal) && DocxValues.Number(pattern[3..]) is { } percent => percent / 100,
        "horzStripe" or "vertStripe" or "reverseDiagStripe" or "diagStripe" => 0.5,
        "horzCross" or "diagCross" => 0.75,
        "thinHorzStripe" or "thinVertStripe" or "thinReverseDiagStripe" or "thinDiagStripe" => 0.25,
        "thinHorzCross" or "thinDiagCross" => 0.4375,
        _ => 0,
    };

    /// <summary><paramref name="over"/> laid on <paramref name="under"/>, <paramref name="share"/> of it.</summary>
    public static uint Mixed(uint under, uint over, double share)
    {
        byte Channel(int shift) => (byte)Math.Round((((under >> shift) & 0xFF) * (1 - share)) + (((over >> shift) & 0xFF) * share));

        return 0xFF000000 | ((uint)Channel(16) << 16) | ((uint)Channel(8) << 8) | Channel(0);
    }
}
