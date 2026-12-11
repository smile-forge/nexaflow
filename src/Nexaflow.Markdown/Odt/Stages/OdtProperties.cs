using System.Collections.Frozen;
using System.Globalization;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// What one properties element of a style says — <c>style:text-properties</c>, <c>style:paragraph-properties</c> — every attribute by its
/// name, read as ODF spells measures, colours and choices. Laid over another set (<see cref="Over"/>) as a style is over its parent, the
/// nearer one winning, a size written as a percentage taken of the size it is laid over.
/// </summary>
internal sealed class OdtProperties
{
    private readonly FrozenDictionary<OdtName, string> _said;

    private OdtProperties(FrozenDictionary<OdtName, string> said) => _said = said;

    /// <summary>A set that says nothing.</summary>
    public static OdtProperties None { get; } = new(FrozenDictionary<OdtName, string>.Empty);

    /// <summary>What an element's attributes say.</summary>
    public static OdtProperties Of(IReadOnlyDictionary<OdtName, string> attributes) =>
        attributes.Count == 0 ? None : new OdtProperties(attributes.ToFrozenDictionary());

    /// <summary>Whether it says nothing at all.</summary>
    public bool IsEmpty => _said.Count == 0;

    /// <summary>What it says for <paramref name="name"/>, or null.</summary>
    public string? this[OdtName name] => _said.TryGetValue(name, out var value) ? value : null;

    /// <summary>Whether it says <paramref name="name"/> is <paramref name="value"/>.</summary>
    public bool Says(OdtName name, string value) => string.Equals(this[name], value, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// This set laid over <paramref name="under"/>: what this one says, and what that one says that this one does not. A size or a margin
    /// written as a percentage is taken of what <paramref name="under"/> says for it, where that is a measure.
    /// </summary>
    public OdtProperties Over(OdtProperties under)
    {
        if (under.IsEmpty) return this;
        if (IsEmpty) return under;

        var merged = new Dictionary<OdtName, string>(under._said);

        // A name that sets what another sets too, said nearer, takes the other's place beneath it: a style's own colour is its colour, whatever
        // its parent said of the window's.
        foreach (var (name, value) in _said)
            if (Alike.TryGetValue(name, out var alike) && value != "false") merged.Remove(alike);

        foreach (var (name, value) in _said)
        {
            if (OdtMeasure.Percent(value) is { } percent && Relative.Contains(name) && under[name] is { } beneath
                && OdtMeasure.Points(beneath) is { } points)
            {
                merged[name] = OdtMeasure.Written(points * percent);
                continue;
            }

            merged[name] = value;
        }

        return new OdtProperties(merged.ToFrozenDictionary());
    }

    /// <summary>The properties a percentage of is a percentage of what the style beneath says.</summary>
    private static readonly FrozenSet<OdtName> Relative = new[]
    {
        OdtNames.Fo.FontSize, new OdtName(OdtNames.StyleSpace, "font-size-asian"), new OdtName(OdtNames.StyleSpace, "font-size-complex"),
        OdtNames.Fo.MarginLeft, OdtNames.Fo.MarginRight, OdtNames.Fo.MarginTop, OdtNames.Fo.MarginBottom, OdtNames.Fo.TextIndent,
    }.ToFrozenSet();

    /// <summary>Names that set the same thing as each other, each by the other: a colour of its own or the window's; a face by its declaration or by its family.</summary>
    private static readonly FrozenDictionary<OdtName, OdtName> Alike = new Dictionary<OdtName, OdtName>
    {
        [OdtNames.Fo.Color] = OdtNames.Style.UseWindowFontColor,
    [OdtNames.Style.UseWindowFontColor] = OdtNames.Fo.Color,
        [OdtNames.Fo.FontFamily] = OdtNames.Style.FontName,
        [OdtNames.Style.FontName] = OdtNames.Fo.FontFamily,
    }.ToFrozenDictionary();

    /// <summary>A measure, in points — or null where it says none, or one that is not a measure.</summary>
    public double? Points(OdtName name) => this[name] is { } value ? OdtMeasure.Points(value) : null;

    /// <summary>A percentage as a fraction — 120% is 1.2 — or null.</summary>
    public double? Percent(OdtName name) => this[name] is { } value ? OdtMeasure.Percent(value) : null;

    /// <summary>A colour as <c>0xAARRGGBB</c> — or null where it says none, or says transparent.</summary>
    public uint? Colour(OdtName name) => this[name] is { } value ? OdtMeasure.Colour(value) : null;

    /// <summary>A whole number, or null.</summary>
    public int? Number(OdtName name) =>
        this[name] is { } value && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>Whether it says <c>true</c>.</summary>
    public bool True(OdtName name) => Says(name, "true");

    public override bool Equals(object? obj) =>
        obj is OdtProperties other && other._said.Count == _said.Count && _said.All(pair => other[pair.Key] == pair.Value);

    public override int GetHashCode()
    {
        var hash = _said.Count;
        foreach (var (name, value) in _said) hash ^= HashCode.Combine(name, value);

        return hash;
    }
}

/// <summary>How ODF spells a measure, a percentage and a colour.</summary>
internal static class OdtMeasure
{
    /// <summary>
    /// <paramref name="written"/> in points: <c>2.54cm</c>, <c>25.4mm</c>, <c>1in</c>, <c>72pt</c>, <c>6pc</c>, <c>96px</c>, or a bare
    /// number, which is points — null where it is no measure.
    /// </summary>
    public static double? Points(string written)
    {
        var text = written.AsSpan().Trim();
        var end = 0;

        while (end < text.Length && (char.IsAsciiDigit(text[end]) || text[end] is '.' or '-' or '+' or 'e' or 'E')) end++;

        // An 'e' starting 'em' is the unit, not an exponent.
        if (end > 0 && text[end - 1] is 'e' or 'E') end--;

        if (!double.TryParse(text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return null;

        return text[end..].Trim() switch
        {
            "" or "pt" => number,
            "cm" => number * 72 / 2.54,
            "mm" => number * 72 / 25.4,
            "in" or "inch" => number * 72,
            "pc" => number * 12,
            "px" => number * 0.75,
            _ => null,
        };
    }

    /// <summary><paramref name="written"/> as a fraction where it is a percentage — <c>120%</c> is 1.2 — else null.</summary>
    public static double? Percent(string written)
    {
        var text = written.AsSpan().Trim();
        if (text.Length < 2 || text[^1] != '%') return null;

        return double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number / 100 : null;
    }

    /// <summary>A measure in points, written as ODF writes one.</summary>
    public static string Written(double points) => points.ToString("0.###", CultureInfo.InvariantCulture) + "pt";

    /// <summary><c>#rrggbb</c> as <c>0xFFRRGGBB</c>; null for <c>transparent</c> or anything else.</summary>
    public static uint? Colour(string written)
    {
        var text = written.AsSpan().Trim();
        if (text.Length != 7 || text[0] != '#') return null;

        return uint.TryParse(text[1..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb) ? 0xFF000000u | rgb : null;
    }
}
