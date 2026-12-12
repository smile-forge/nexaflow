using System.Globalization;

namespace Nexaflow.Markdown.Docx.Drawing;

/// <summary>
/// How VML writes a value (ECMA-376 Part 4, 19.1), read: a shape's <c>style</c>, its properties written as CSS's are; a length in a unit it
/// names, or in pixels, English Metric Units or the coordinate space's own units where it names none; a fraction, written as one or in
/// 65536ths (<c>32768f</c>); a switch (<c>t</c>, <c>f</c>); a colour, by number or by name, or worked from the fill's.
/// </summary>
internal static class VmlValues
{
    /// <summary>A pixel to a point: VML's pixels are a ninety-sixth of an inch.</summary>
    public const double PixelPoints = 0.75;

    /// <summary>An English Metric Unit to a point.</summary>
    public const double EmuPoints = 1 / DocxValues.EmuPerPoint;

    /// <summary>The properties a <c>style</c> writes, by name — <c>position:absolute;margin-left:9pt</c> — the last of a name written twice standing.</summary>
    public static IReadOnlyDictionary<string, string> Style(string? written)
    {
        var style = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (written is null) return style;

        foreach (var property in written.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = property.IndexOf(':');
            if (colon <= 0) continue;

            style[property[..colon].Trim()] = property[(colon + 1)..].Trim();
        }

        return style;
    }

    /// <summary>
    /// A length as points: in the unit it names — <c>pt</c>, <c>in</c>, <c>cm</c>, <c>mm</c>, <c>pc</c>, <c>px</c>, <c>emu</c> — or, where it
    /// names none, <paramref name="unitless"/> points to each of what it writes. Null where it reads as none.
    /// </summary>
    public static double? Length(string? written, double unitless)
    {
        if (written is null) return null;

        var text = written.Trim();
        if (text.Length == 0) return null;

        foreach (var (unit, points) in Units)
            if (text.EndsWith(unit, StringComparison.OrdinalIgnoreCase) && Number(text[..^unit.Length]) is { } value)
                return value * points;

        return Number(text) is { } bare ? bare * unitless : null;
    }

    private static readonly (string Unit, double Points)[] Units =
        [("emu", EmuPoints), ("pt", 1), ("in", 72), ("cm", 72 / 2.54), ("mm", 72 / 25.4), ("pc", 12), ("pi", 12), ("px", PixelPoints)];

    /// <summary>Two lengths written apart by a comma — <c>2pt,2pt</c> — each as <see cref="Length"/> reads it, with <paramref name="usual"/> for one left out.</summary>
    public static (double X, double Y) Pair(string? written, double unitless, (double X, double Y) usual)
    {
        if (written is null) return usual;

        var parts = written.Split(',');
        return (Length(parts[0], unitless) ?? usual.X, parts.Length > 1 ? Length(parts[1], unitless) ?? usual.Y : usual.Y);
    }

    /// <summary>A fraction as written — <c>0.5</c>, <c>50%</c>, or in 65536ths, <c>32768f</c> — or null.</summary>
    public static double? Fraction(string? written)
    {
        if (written is null) return null;

        var text = written.Trim();
        if (text.EndsWith('f')) return Number(text[..^1]) / 65536;
        if (text.EndsWith('%')) return Number(text[..^1]) / 100;
        return Number(text);
    }

    /// <summary>An angle as degrees: written as degrees, or in 65536ths of one (<c>5898240fd</c>).</summary>
    public static double? Angle(string? written)
    {
        if (written is null) return null;

        var text = written.Trim();
        return text.EndsWith("fd", StringComparison.Ordinal) ? Number(text[..^2]) / 65536 : Number(text);
    }

    /// <summary>What a switch says — <c>t</c>, <c>true</c>, <c>on</c> or <c>1</c> on, <c>f</c>, <c>false</c>, <c>off</c> or <c>0</c> off — or null where it is not written.</summary>
    public static bool? Switch(string? written) => written?.Trim().ToLowerInvariant() switch
    {
        null => null,
        "t" or "true" or "on" or "1" => true,
        "f" or "false" or "off" or "0" => false,
        _ => null,
    };

    /// <summary>
    /// A colour as <c>0xAARRGGBB</c>: <c>#RRGGBB</c> or <c>#RGB</c>, <c>rgb(r,g,b)</c>, a name as CSS names it — the number Word writes after it
    /// for the palette (<c>white [3212]</c>) passed over — or worked from <paramref name="fill"/>, the shape's fill colour, darker or lighter
    /// (<c>fill darken(118)</c>). Null where it reads as none.
    /// </summary>
    public static uint? Color(string? written, uint? fill = null)
    {
        if (written is null) return null;

        var text = written.Trim();
        var palette = text.IndexOf('[');
        if (palette > 0) text = text[..palette].Trim();
        if (text.Length == 0) return null;

        if (text[0] == '#')
        {
            var hex = text[1..];
            if (hex.Length == 3) hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
            return hex.Length >= 6 && uint.TryParse(hex.AsSpan(0, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb) ? 0xFF000000 | rgb : null;
        }

        if (text.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && text.EndsWith(')'))
        {
            var channels = text[4..^1].Split(',');
            if (channels.Length == 3 && channels.All(channel => Number(channel) is not null))
                return 0xFF000000 | ((uint)Channel(channels[0]) << 16) | ((uint)Channel(channels[1]) << 8) | (uint)Channel(channels[2]);
        }

        if (text.StartsWith("fill", StringComparison.OrdinalIgnoreCase) || text.StartsWith("line", StringComparison.OrdinalIgnoreCase))
            return Worked(text[4..].Trim(), fill ?? 0xFFFFFFFF);

        return System(text) ?? DrawingColors.CssNamed(text);

        static byte Channel(string written) => (byte)Math.Clamp(Math.Round(Number(written) ?? 0), 0, 255);
    }

    /// <summary>
    /// <paramref name="color"/> worked as VML's colour functions say (19.1.2.7): <c>darken(n)</c> scales each channel by n/255,
    /// <c>lighten(n)</c> takes it toward white by what is left of n/255; with none, the colour itself.
    /// </summary>
    private static uint Worked(string function, uint color)
    {
        var open = function.IndexOf('(');
        var close = function.IndexOf(')');
        if (open < 0 || close < open) return color;

        var amount = Math.Clamp((Number(function[(open + 1)..close]) ?? 255) / 255, 0, 1);
        var name = function[..open].Trim().ToLowerInvariant();

        byte Changed(int shift)
        {
            var channel = (color >> shift) & 0xFF;
            return name switch
            {
                "darken" => (byte)Math.Round(channel * amount),
                "lighten" => (byte)Math.Round(255 - ((255 - channel) * amount)),
                _ => (byte)channel,
            };
        }

        return (color & 0xFF000000) | ((uint)Changed(16) << 16) | ((uint)Changed(8) << 8) | Changed(0);
    }

    /// <summary>The colours VML names after the system's own — a window, its text, a button — as Windows' usual scheme gives them.</summary>
    private static uint? System(string name) => name.ToLowerInvariant() switch
    {
        "window" or "buttonhighlight" or "highlighttext" => 0xFFFFFFFF,
        "windowtext" or "buttontext" or "captiontext" or "infotext" or "menutext" => 0xFF000000,
        "buttonface" or "menu" or "threedface" => 0xFFF0F0F0,
        "buttonshadow" or "graytext" => 0xFF808080,
        "highlight" => 0xFF0078D7,
        "infobackground" => 0xFFFFFFE1,
        "windowframe" => 0xFF646464,
        _ => null,
    };

    private static double? Number(string? written) =>
        written is not null && double.TryParse(written.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
}
