using System.Globalization;

namespace Nexaflow.Markdown.Docx.Drawing;

/// <summary>
/// A colour as DrawingML writes it (ISO/IEC 29500-1 20.1.2.3): one of its own (<c>a:srgbClr</c>, <c>a:scrgbClr</c>, <c>a:hslClr</c>,
/// <c>a:sysClr</c>, <c>a:prstClr</c>) or one of the scheme's (<c>a:schemeClr</c>), with the transforms written inside it applied in the
/// order written — tints, shades, alpha, lightness, saturation, hue, and the rest.
/// </summary>
internal sealed record DrawingColor(string Kind, string Value, IReadOnlyList<(string Transform, double Amount)> Transforms)
{
    /// <summary>The same colour, transformed the same way.</summary>
    public bool Equals(DrawingColor? other) => other is not null && Kind == other.Kind && Value == other.Value && Transforms.SequenceEqual(other.Transforms);

    public override int GetHashCode() => HashCode.Combine(Kind, Value, Transforms.Count);

    /// <summary>The colour <paramref name="holder"/> holds — whichever of DrawingML's colour elements it holds first — or null.</summary>
    public static DrawingColor? In(DocxElement? holder)
    {
        if (holder is null) return null;

        foreach (var color in holder.Elements())
        {
            if (color.Space != DocxSpaces.A) continue;

            var value = color.Local switch
            {
                "srgbClr" or "schemeClr" or "prstClr" => color.Attribute("val"),
                "sysClr" => color.Attribute("lastClr") ?? color.Attribute("val"),
                "scrgbClr" => $"{color.Attribute("r")},{color.Attribute("g")},{color.Attribute("b")}",
                "hslClr" => $"{color.Attribute("hue")},{color.Attribute("sat")},{color.Attribute("lum")}",
                _ => null,
            };

            if (value is null) continue;

            var transforms = color.Elements().Where(transform => transform.Space == DocxSpaces.A)
                                  .Select(transform => (transform.Local, DocxValues.Number(transform.Attribute("val")) ?? 0))
                                  .ToList();

            return new DrawingColor(color.Local, value, transforms);
        }

        return null;
    }

    /// <summary>
    /// The colour as drawn, as <c>0xAARRGGBB</c>: a scheme's colour read from <paramref name="scheme"/> — <c>phClr</c> standing for
    /// <paramref name="placeholder"/> — with every transform applied.
    /// </summary>
    public uint? Resolve(Func<string, uint?> scheme, uint? placeholder = null)
    {
        uint? argb = Kind switch
        {
            "srgbClr" or "sysClr" => DocxValues.Hex(Value),
            "schemeClr" => Value == "phClr" ? placeholder : scheme(Value),
            "prstClr" => DrawingColors.Preset(Value),
            "scrgbClr" => Linear(Value),
            "hslClr" => Hsl(Value),
            _ => null,
        };

        if (argb is not { } color) return null;

        foreach (var (transform, amount) in Transforms) color = DrawingColors.Transformed(color, transform, amount);
        return color;
    }

    private static uint? Linear(string value)
    {
        var parts = value.Split(',');
        if (parts.Length != 3) return null;

        byte Channel(string written)
        {
            var linear = (DocxValues.Number(written) ?? 0) / 100000;
            var gamma = linear <= 0.0031308 ? linear * 12.92 : (1.055 * Math.Pow(linear, 1 / 2.4)) - 0.055;
            return (byte)Math.Clamp(Math.Round(gamma * 255), 0, 255);
        }

        return 0xFF000000 | ((uint)Channel(parts[0]) << 16) | ((uint)Channel(parts[1]) << 8) | Channel(parts[2]);
    }

    private static uint? Hsl(string value)
    {
        var parts = value.Split(',');
        if (parts.Length != 3) return null;

        var hue = (DocxValues.Number(parts[0]) ?? 0) / 60000 / 360;
        var saturation = (DocxValues.Number(parts[1]) ?? 0) / 100000;
        var lightness = (DocxValues.Number(parts[2]) ?? 0) / 100000;
        return DocxColours.FromHsl(hue, saturation, lightness);
    }
}

/// <summary>DrawingML's colour transforms (20.1.2.3) and its preset colours, worked as Office works them.</summary>
internal static class DrawingColors
{
    /// <summary><paramref name="argb"/> with the transform <paramref name="transform"/> of <paramref name="amount"/> (in thousandths of a percent, or sixty-thousandths of a degree) applied.</summary>
    public static uint Transformed(uint argb, string transform, double amount)
    {
        var fraction = amount / 100000;
        var alpha = (argb >> 24) / 255.0;

        switch (transform)
        {
            case "alpha": return WithAlpha(argb, fraction);
            case "alphaMod": return WithAlpha(argb, alpha * fraction);
            case "alphaOff": return WithAlpha(argb, alpha + fraction);

            case "tint":
                // Toward white by what is left of the fraction, in linear light.
                return Linearly(argb, channel => channel * fraction + (1 - fraction));

            case "shade":
                return Linearly(argb, channel => channel * fraction);

            case "lumMod" or "lumOff" or "lum" or "satMod" or "satOff" or "sat" or "hueMod" or "hueOff" or "hue":
            {
                var (h, s, l) = DocxColours.ToHsl(argb);
                switch (transform)
                {
                    case "lumMod": l *= fraction; break;
                    case "lumOff": l += fraction; break;
                    case "lum": l = fraction; break;
                    case "satMod": s *= fraction; break;
                    case "satOff": s += fraction; break;
                    case "sat": s = fraction; break;
                    case "hueMod": h = (h * fraction) % 1; break;
                    case "hueOff": h = ((h + (amount / 60000 / 360)) % 1 + 1) % 1; break;
                    case "hue": h = amount / 60000 / 360; break;
                }

                return DocxColours.FromHsl(h, s, l, (byte)(argb >> 24));
            }

            case "comp":
            {
                var (h, s, l) = DocxColours.ToHsl(argb);
                return DocxColours.FromHsl((h + 0.5) % 1, s, l, (byte)(argb >> 24));
            }

            case "inv": return (argb & 0xFF000000) | (~argb & 0x00FFFFFF);

            case "gray":
            {
                var gray = (byte)Math.Round((0.3 * ((argb >> 16) & 0xFF)) + (0.59 * ((argb >> 8) & 0xFF)) + (0.11 * (argb & 0xFF)));
                return (argb & 0xFF000000) | ((uint)gray << 16) | ((uint)gray << 8) | gray;
            }

            case "red" or "green" or "blue" or "redMod" or "greenMod" or "blueMod" or "redOff" or "greenOff" or "blueOff":
            {
                var shift = transform.StartsWith("red", StringComparison.Ordinal) ? 16 : transform.StartsWith("green", StringComparison.Ordinal) ? 8 : 0;
                var channel = Linear((argb >> shift) & 0xFF);
                channel = transform.EndsWith("Mod", StringComparison.Ordinal) ? channel * fraction
                        : transform.EndsWith("Off", StringComparison.Ordinal) ? channel + fraction
                        : fraction;
                var written = Gamma(Math.Clamp(channel, 0, 1));
                return (argb & ~(0xFFu << shift)) | ((uint)written << shift);
            }

            default: return argb;
        }
    }

    private static uint WithAlpha(uint argb, double alpha) => ((uint)Math.Clamp(Math.Round(alpha * 255), 0, 255) << 24) | (argb & 0x00FFFFFF);

    private static uint Linearly(uint argb, Func<double, double> change)
    {
        byte Channel(int shift) => Gamma(Math.Clamp(change(Linear((argb >> shift) & 0xFF)), 0, 1));
        return (argb & 0xFF000000) | ((uint)Channel(16) << 16) | ((uint)Channel(8) << 8) | Channel(0);
    }

    private static double Linear(uint channel)
    {
        var value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static byte Gamma(double linear)
    {
        var value = linear <= 0.0031308 ? linear * 12.92 : (1.055 * Math.Pow(linear, 1 / 2.4)) - 0.055;
        return (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
    }

    /// <summary>A preset colour by its name (<c>a:prstClr</c>), as CSS names it.</summary>
    public static uint? Preset(string name)
    {
        // DrawingML's preset names are CSS's, a few spelled with "dk", "lt" and "med" for dark, light and medium.
        var css = name.Replace("dk", "dark", StringComparison.Ordinal).Replace("lt", "light", StringComparison.Ordinal)
                      .Replace("med", "medium", StringComparison.Ordinal).ToLowerInvariant();

        return Named.TryGetValue(css, out var rgb) ? 0xFF000000 | rgb : null;
    }

    /// <summary>A colour by the name CSS gives it — <c>red</c>, <c>mediumblue</c> — as VML writes one, or null.</summary>
    public static uint? CssNamed(string name) => Named.TryGetValue(name.Trim().ToLowerInvariant(), out var rgb) ? 0xFF000000 | rgb : null;

    private static readonly Dictionary<string, uint> Named = Parse(
        "aliceblue F0F8FF antiquewhite FAEBD7 aqua 00FFFF aquamarine 7FFFD4 azure F0FFFF beige F5F5DC bisque FFE4C4 black 000000 " +
        "blanchedalmond FFEBCD blue 0000FF blueviolet 8A2BE2 brown A52A2A burlywood DEB887 cadetblue 5F9EA0 chartreuse 7FFF00 " +
        "chocolate D2691E coral FF7F50 cornflowerblue 6495ED cornsilk FFF8DC crimson DC143C cyan 00FFFF darkblue 00008B darkcyan 008B8B " +
        "darkgoldenrod B8860B darkgray A9A9A9 darkgrey A9A9A9 darkgreen 006400 darkkhaki BDB76B darkmagenta 8B008B darkolivegreen 556B2F " +
        "darkorange FF8C00 darkorchid 9932CC darkred 8B0000 darksalmon E9967A darkseagreen 8FBC8F darkslateblue 483D8B darkslategray 2F4F4F " +
        "darkslategrey 2F4F4F darkturquoise 00CED1 darkviolet 9400D3 deeppink FF1493 deepskyblue 00BFFF dimgray 696969 dimgrey 696969 " +
        "dodgerblue 1E90FF firebrick B22222 floralwhite FFFAF0 forestgreen 228B22 fuchsia FF00FF gainsboro DCDCDC ghostwhite F8F8FF " +
        "gold FFD700 goldenrod DAA520 gray 808080 grey 808080 green 008000 greenyellow ADFF2F honeydew F0FFF0 hotpink FF69B4 " +
        "indianred CD5C5C indigo 4B0082 ivory FFFFF0 khaki F0E68C lavender E6E6FA lavenderblush FFF0F5 lawngreen 7CFC00 lemonchiffon FFFACD " +
        "lightblue ADD8E6 lightcoral F08080 lightcyan E0FFFF lightgoldenrodyellow FAFAD2 lightgray D3D3D3 lightgrey D3D3D3 lightgreen 90EE90 " +
        "lightpink FFB6C1 lightsalmon FFA07A lightseagreen 20B2AA lightskyblue 87CEFA lightslategray 778899 lightslategrey 778899 " +
        "lightsteelblue B0C4DE lightyellow FFFFE0 lime 00FF00 limegreen 32CD32 linen FAF0E6 magenta FF00FF maroon 800000 " +
        "mediumaquamarine 66CDAA mediumblue 0000CD mediumorchid BA55D3 mediumpurple 9370DB mediumseagreen 3CB371 mediumslateblue 7B68EE " +
        "mediumspringgreen 00FA9A mediumturquoise 48D1CC mediumvioletred C71585 midnightblue 191970 mintcream F5FFFA mistyrose FFE4E1 " +
        "moccasin FFE4B5 navajowhite FFDEAD navy 000080 oldlace FDF5E6 olive 808000 olivedrab 6B8E23 orange FFA500 orangered FF4500 " +
        "orchid DA70D6 palegoldenrod EEE8AA palegreen 98FB98 paleturquoise AFEEEE palevioletred DB7093 papayawhip FFEFD5 peachpuff FFDAB9 " +
        "peru CD853F pink FFC0CB plum DDA0DD powderblue B0E0E6 purple 800080 red FF0000 rosybrown BC8F8F royalblue 4169E1 " +
        "saddlebrown 8B4513 salmon FA8072 sandybrown F4A460 seagreen 2E8B57 seashell FFF5EE sienna A0522D silver C0C0C0 skyblue 87CEEB " +
        "slateblue 6A5ACD slategray 708090 slategrey 708090 snow FFFAFA springgreen 00FF7F steelblue 4682B4 tan D2B48C teal 008080 " +
        "thistle D8BFD8 tomato FF6347 turquoise 40E0D0 violet EE82EE wheat F5DEB3 white FFFFFF whitesmoke F5F5F5 yellow FFFF00 yellowgreen 9ACD32");

    private static Dictionary<string, uint> Parse(string pairs)
    {
        var words = pairs.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var named = new Dictionary<string, uint>(StringComparer.Ordinal);
        for (var at = 0; at + 1 < words.Length; at += 2)
            named[words[at]] = uint.Parse(words[at + 1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        return named;
    }
}
