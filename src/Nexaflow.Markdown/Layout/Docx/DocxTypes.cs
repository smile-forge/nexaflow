using Nexaflow.Markdown.Docx;
using Nexaflow.Fonts;
using Nexaflow.Markdown.Layout.Maths;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>Points, the unit a document measures in, as the device-independent pixels its layout is made in.</summary>
internal static class DocxUnits
{
    /// <summary>Device-independent pixels to a point.</summary>
    public const double PerPoint = 96.0 / 72.0;

    public static double Dip(double points) => points * PerPoint;
}

/// <summary>Which of the faces a run names a character is set in: Latin up to U+007F, Latin and the rest past it, East Asian, or a complex script.</summary>
internal enum DocxScript
{
    Ascii,
    HighAnsi,
    EastAsia,
    Complex,
}

/// <summary>How one stretch of a run is set: the face, the size and ink, where it stands against the line, and the rules drawn with it.</summary>
/// <param name="Size">Its size in device-independent pixels — smaller for a script set above or below the line.</param>
/// <param name="Lift">How far its baseline stands above the line's, in device-independent pixels.</param>
/// <param name="Rgb">Its colour, as drawn.</param>
/// <param name="Wash">What is washed behind it — a highlighter's colour or its shading — or null.</param>
internal sealed record DocxType(LayoutFace Face, double Size, double Lift, uint Rgb, LayoutInk Ink, uint? Wash, DocxRunLook Look)
{
    /// <summary>How it is underlined, or null for not at all.</summary>
    public string? Underline => Look.Underline is null or "none" ? null : Look.Underline;

    public bool Strike => Look.Strike == true;

    public bool DoubleStrike => Look.DoubleStrike == true;

    /// <summary>Whether its letters are drawn as capitals whatever they were written as.</summary>
    public bool Capitals => Look.Caps == true;

    /// <summary>Whether its small letters are drawn as smaller capitals.</summary>
    public bool SmallCapitals => Look.SmallCaps == true && Look.Caps != true;

    /// <summary>
    /// Which of its font's own features its letters are shaped with, as Word shapes them: kerned only from the size <c>w:kern</c> names, joined
    /// only by the ligatures <c>w14:ligatures</c> names, and their forms chosen by the letters beside them only where <c>w14:cntxtAlts</c> says.
    /// </summary>
    public LayoutFontFeatures Features { get; } = Shaped(Look, Size);

    private static LayoutFontFeatures Shaped(DocxRunLook look, double size)
    {
        var features = LayoutFontFeatures.None;
        if (look.Kern is > 0 and var from && size >= DocxUnits.Dip(from) - 0.001) features |= LayoutFontFeatures.Kerning;
        if (look.ContextualAlternates == true) features |= LayoutFontFeatures.ContextualAlternates;

        if (look.Ligatures is { } ligatures && ligatures != "none")
        {
            var all = ligatures == "all";
            if (all || ligatures.Contains("standard", StringComparison.OrdinalIgnoreCase)) features |= LayoutFontFeatures.StandardLigatures;
            if (all || ligatures.Contains("contextual", StringComparison.OrdinalIgnoreCase)) features |= LayoutFontFeatures.ContextualLigatures;
            if (all || ligatures.Contains("historical", StringComparison.OrdinalIgnoreCase)) features |= LayoutFontFeatures.HistoricalLigatures;
            if (all || ligatures.Contains("discretional", StringComparison.OrdinalIgnoreCase)) features |= LayoutFontFeatures.DiscretionalLigatures;
        }

        return features;
    }
}

/// <summary>
/// How a document's runs are set in the medium it is laid in: the face each names for each script, found once; the theme's colours
/// read; sizes as device-independent pixels — every look worked out once and kept for the laying.
/// </summary>
internal sealed class DocxTypesetting(ILayoutMedium medium, DocxFacts facts)
{
    /// <summary>What Word sets text in where nothing names a face.</summary>
    public const string UsualFace = "Times New Roman";

    /// <summary>What Word sets text at where nothing names a size, in points.</summary>
    public const double UsualSize = 10;

    /// <summary>How much smaller a script set above or below the line is.</summary>
    private const double ScriptScale = 2.0 / 3.0;

    private readonly Dictionary<(DocxRunLook, DocxScript, uint?), DocxType> _types = [];
    private readonly Dictionary<uint, LayoutInk> _inks = [];

    public ILayoutMedium Medium => medium;

    public DocxFacts Facts => facts;

    /// <summary>The face Word draws each family this document names in.</summary>
    public DocxStandIns StandIns { get; } = new(medium, facts.Fonts);

    /// <summary>A face words are set in, in the face Word draws <paramref name="family"/> in.</summary>
    public LayoutFace Face(string family, int weight = 400, bool italic = false) => medium.Face(StandIns.For(family), weight, italic);

    /// <summary>How <paramref name="look"/> sets a character of <paramref name="script"/>, standing on <paramref name="behind"/> — which decides what colour the reader's own text colour is.</summary>
    public DocxType Type(DocxRunLook look, DocxScript script, uint? behind = null)
    {
        if (_types.TryGetValue((look, script, behind), out var known)) return known;

        var family = Family(look.Fonts, script) ?? UsualFace;
        var face = Face(family, look.Bold == true ? 700 : 400, look.Italic == true);

        var points = (script == DocxScript.Complex ? look.ComplexSize ?? look.Size : look.Size) ?? UsualSize;
        var size = DocxUnits.Dip(points);
        var lift = DocxUnits.Dip(look.Raise ?? 0);

        switch (look.VerticalAlign)
        {
            case "superscript":
                lift += size * 0.33;
                size *= ScriptScale;
                break;
            case "subscript":
                lift -= size * 0.14;
                size *= ScriptScale;
                break;
        }

        var wash = DocxColours.Highlight(look.Highlight) ?? DocxColours.Shaded(look.Shade, facts.Theme, Automatic(behind));
        var rgb = facts.Theme.Resolved(look.Color) ?? Automatic(wash ?? behind);

        var type = new DocxType(face, size, lift, rgb, Ink(rgb), wash, look);
        _types[(look, script, behind)] = type;
        return type;
    }

    /// <summary>
    /// How large Word draws a letter written in lower case in small capitals, against the run's own size: four fifths, rounded to the half
    /// point Word sizes letters in — as its pages measure, a synthesised small capital, never the face's own.
    /// </summary>
    private const double SmallCapitalScale = 0.8;

    private readonly Dictionary<DocxType, DocxType> _smallCapitals = [];

    /// <summary>The type a run in small capitals draws its lower-case letters in: the same, at <see cref="SmallCapitalScale"/> of its size, to the half point.</summary>
    public DocxType SmallCapital(DocxType type)
    {
        if (_smallCapitals.TryGetValue(type, out var known)) return known;

    var points = Math.Round(type.Size / DocxUnits.PerPoint * SmallCapitalScale * 2, MidpointRounding.AwayFromZero) / 2;
        var lowered = new DocxType(type.Face, DocxUnits.Dip(points), type.Lift, type.Rgb, type.Ink, type.Wash, type.Look);
        _smallCapitals[type] = lowered;
        return lowered;
    }

    private readonly Dictionary<LayoutFace, double> _gaps = [];

    /// <summary>
    /// The gap <paramref name="face"/> asks for between its lines, in ems, as its own tables say — nought where the medium does not hand them over.
    /// The medium stands a line with half of it above the words and half below; Word stands all of it above.
    /// </summary>
    public double LineGap(LayoutFace face)
    {
        if (_gaps.TryGetValue(face, out var known)) return known;

        var gap = medium is ILayoutFontTables tables
            && FontLineMetrics.Read(tables.Table(face, "head").Span, tables.Table(face, "hhea").Span, tables.Table(face, "OS/2").Span) is { } line ? line.Gap : 0;
        return _gaps[face] = gap;
    }

    /// <summary>The reader's own text colour on <paramref name="behind"/>: black, or white on what is dark — as Word draws <c>auto</c>.</summary>
    public static uint Automatic(uint? behind)
    {
        if (behind is not { } back) return 0xFF000000;

        var luminance = (0.299 * ((back >> 16) & 0xFF)) + (0.587 * ((back >> 8) & 0xFF)) + (0.114 * (back & 0xFF));
        return luminance < 96 ? 0xFFFFFFFF : 0xFF000000;
    }

    /// <summary>The face <paramref name="fonts"/> names for <paramref name="script"/>, a theme's face read as the face it is.</summary>
    public string? Family(DocxFonts? fonts, DocxScript script)
    {
        if (fonts is null) return null;

        var (named, themed) = script switch
        {
            DocxScript.Ascii => (fonts.Ascii, fonts.AsciiTheme),
            DocxScript.HighAnsi => (fonts.HighAnsi ?? fonts.Ascii, fonts.HighAnsiTheme ?? fonts.AsciiTheme),
            DocxScript.EastAsia => (fonts.EastAsia ?? fonts.HighAnsi ?? fonts.Ascii, fonts.EastAsiaTheme),
            _ => (fonts.Complex ?? fonts.Ascii, fonts.ComplexTheme),
        };

        if (themed is not null && facts.Theme.Face(themed) is { } face) return face;
        return named;
    }

    /// <summary>The ink of <paramref name="argb"/>, made once.</summary>
    public LayoutInk Ink(uint argb)
    {
        if (_inks.TryGetValue(argb, out var ink)) return ink;

        return _inks[argb] = medium.Ink(new LayoutColor((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
    }

    /// <summary>Which of a run's faces <paramref name="c"/> is set in, by where it stands in Unicode.</summary>
    public static DocxScript ScriptOf(char c, string? hint) => c switch
    {
        < '\u0080' => DocxScript.Ascii,
        >= '\u0590' and < '\u0900' => DocxScript.Complex,
        >= '\u0E00' and < '\u0E80' => DocxScript.Complex,
        >= '\u1100' and < '\u1200' => DocxScript.EastAsia,
        >= '\u2E80' and < '\uA000' => DocxScript.EastAsia,
        >= '\uAC00' and < '\uD7B0' => DocxScript.EastAsia,
        >= '\uF900' and < '\uFB00' => DocxScript.EastAsia,
        >= '\uFF00' and < '\uFFF0' => DocxScript.EastAsia,
        _ when hint == "eastAsia" && c is >= '\u2000' and < '\u2E80' => DocxScript.EastAsia,
        _ => DocxScript.HighAnsi,
    };
}
