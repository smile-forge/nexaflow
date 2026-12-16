namespace Nexaflow.Markdown.Docx;

/// <summary>
/// How a run of text is set (<c>w:rPr</c>), as one layer of formatting writes it or as every layer comes to together: a property no layer
/// wrote is null. Laid one over another by <see cref="Over"/>, which is how a document's defaults, its styles and what is written on the run
/// itself come to what the run is set in (<see cref="DocxStyles"/>).
/// </summary>
internal sealed record DocxRunLook
{
    public string? Style { get; init; }

    public bool? Bold { get; init; }
    public bool? Italic { get; init; }
    public bool? Caps { get; init; }
    public bool? SmallCaps { get; init; }
    public bool? Strike { get; init; }
    public bool? DoubleStrike { get; init; }
    public bool? Outline { get; init; }
    public bool? Shadow { get; init; }
    public bool? Emboss { get; init; }
    public bool? Imprint { get; init; }
    public bool? Hidden { get; init; }
    public bool? RightToLeft { get; init; }
    public bool? NoProof { get; init; }
    public bool? Math { get; init; }

    /// <summary>How it is underlined — <c>single</c>, <c>double</c>, <c>thick</c>, <c>dotted</c>, <c>dash</c>, <c>wave</c>, <c>words</c>… — or <c>none</c>.</summary>
    public string? Underline { get; init; }
    public DocxColor? UnderlineColor { get; init; }

    public DocxColor? Color { get; init; }

    /// <summary>A highlighter's colour, by the name Word gives it: <c>yellow</c>, <c>green</c>, <c>none</c>.</summary>
    public string? Highlight { get; init; }
    public DocxShade? Shade { get; init; }
    public DocxBorder? Border { get; init; }

    public DocxFonts? Fonts { get; init; }

    /// <summary>Its size in points.</summary>
    public double? Size { get; init; }

    /// <summary>Its size in points where its script is a complex one.</summary>
    public double? ComplexSize { get; init; }

    /// <summary><c>superscript</c>, <c>subscript</c> or <c>baseline</c>.</summary>
    public string? VerticalAlign { get; init; }

    /// <summary>How far above the line it is raised, in points — below, where negative.</summary>
    public double? Raise { get; init; }

    /// <summary>How much further apart its letters are set, in points.</summary>
    public double? Spacing { get; init; }

    /// <summary>How wide its letters are drawn, against their own width.</summary>
    public double? Stretch { get; init; }

    /// <summary>The size in points from which its letters are kerned.</summary>
    public double? Kern { get; init; }

    /// <summary>Which of its font's ligatures join its letters, as <c>w14:ligatures</c> names them — <c>none</c>, <c>all</c>, or those it lists.</summary>
    public string? Ligatures { get; init; }

    /// <summary>Whether its letters take the forms the letters beside them choose (<c>w14:cntxtAlts</c>).</summary>
    public bool? ContextualAlternates { get; init; }

    /// <summary>The mark over or under each letter for emphasis: <c>dot</c>, <c>comma</c>, <c>circle</c>, <c>underDot</c>.</summary>
    public string? Emphasis { get; init; }

    /// <summary>An animated effect Word no longer draws, kept as written.</summary>
    public string? Effect { get; init; }

    public string? Language { get; init; }

    /// <summary>This look laid over <paramref name="under"/>: each property it writes standing, each it leaves to <paramref name="under"/>.</summary>
    public DocxRunLook Over(DocxRunLook? under) => under is null ? this : new()
    {
        Style = Style ?? under.Style,
        Bold = Bold ?? under.Bold,
        Italic = Italic ?? under.Italic,
        Caps = Caps ?? under.Caps,
        SmallCaps = SmallCaps ?? under.SmallCaps,
        Strike = Strike ?? under.Strike,
        DoubleStrike = DoubleStrike ?? under.DoubleStrike,
        Outline = Outline ?? under.Outline,
        Shadow = Shadow ?? under.Shadow,
        Emboss = Emboss ?? under.Emboss,
        Imprint = Imprint ?? under.Imprint,
        Hidden = Hidden ?? under.Hidden,
        RightToLeft = RightToLeft ?? under.RightToLeft,
        NoProof = NoProof ?? under.NoProof,
        Math = Math ?? under.Math,
        Underline = Underline ?? under.Underline,
        UnderlineColor = Underline is not null ? UnderlineColor : UnderlineColor ?? under.UnderlineColor,
        Color = Color ?? under.Color,
        Highlight = Highlight ?? under.Highlight,
        Shade = Shade ?? under.Shade,
        Border = Border ?? under.Border,
        Fonts = Fonts?.Over(under.Fonts) ?? under.Fonts,
        Size = Size ?? under.Size,
        ComplexSize = ComplexSize ?? under.ComplexSize,
        VerticalAlign = VerticalAlign ?? under.VerticalAlign,
        Raise = Raise ?? under.Raise,
        Spacing = Spacing ?? under.Spacing,
        Stretch = Stretch ?? under.Stretch,
        Kern = Kern ?? under.Kern,
        Ligatures = Ligatures ?? under.Ligatures,
        ContextualAlternates = ContextualAlternates ?? under.ContextualAlternates,
        Emphasis = Emphasis ?? under.Emphasis,
        Effect = Effect ?? under.Effect,
        Language = Language ?? under.Language,
    };

    /// <summary>
    /// The properties a style turns over rather than sets (ISO/IEC 29500-1 17.7.3): bold, italic, capitals, small capitals, strike, double
    /// strike, outline, shadow, emboss, engrave and hidden. Set on in two kinds of style a run is in — its table's, its paragraph's and its
    /// own — they cancel out; direct formatting sets them whatever the styles say.
    /// </summary>
    public DocxRunLook Toggled(DocxRunLook? by) => by is null ? this : this with
    {
        Bold = Flip(Bold, by.Bold),
        Italic = Flip(Italic, by.Italic),
        Caps = Flip(Caps, by.Caps),
        SmallCaps = Flip(SmallCaps, by.SmallCaps),
        Strike = Flip(Strike, by.Strike),
        DoubleStrike = Flip(DoubleStrike, by.DoubleStrike),
        Outline = Flip(Outline, by.Outline),
        Shadow = Flip(Shadow, by.Shadow),
        Emboss = Flip(Emboss, by.Emboss),
        Imprint = Flip(Imprint, by.Imprint),
        Hidden = Flip(Hidden, by.Hidden),
    };

    private static bool? Flip(bool? was, bool? by) => by is null ? was : (was ?? false) ^ by.Value;

    /// <summary>The same look with none of the properties a style turns over said — what the rest of a style's layer is laid with.</summary>
    public DocxRunLook Untoggled() => this with
    {
        Bold = null, Italic = null, Caps = null, SmallCaps = null, Strike = null, DoubleStrike = null,
        Outline = null, Shadow = null, Emboss = null, Imprint = null, Hidden = null,
    };

    /// <summary>The look <paramref name="properties"/> (<c>w:rPr</c>) writes, or null where it writes nothing.</summary>
    public static DocxRunLook? Of(DocxElement? properties)
    {
        if (properties is null) return null;

        var look = new DocxRunLook();
        foreach (var property in properties.Elements())
        {
            if (property.Space == DocxSpaces.W14)
            {
                look = property.Local switch
                {
                    "ligatures" => look with { Ligatures = property.Attribute(DocxSpaces.W14, "val") },
                    "cntxtAlts" => look with { ContextualAlternates = property.Attribute(DocxSpaces.W14, "val") is not ("false" or "0" or "off") },
                    _ => look,
                };
                continue;
            }

            if (property.Space != DocxSpaces.W) continue;

            look = property.Local switch
            {
                "rStyle" => look with { Style = DocxValues.Val(property) },
                "b" => look with { Bold = DocxValues.Switch(property) },
                "i" => look with { Italic = DocxValues.Switch(property) },
                "caps" => look with { Caps = DocxValues.Switch(property) },
                "smallCaps" => look with { SmallCaps = DocxValues.Switch(property) },
                "strike" => look with { Strike = DocxValues.Switch(property) },
                "dstrike" => look with { DoubleStrike = DocxValues.Switch(property) },
                "outline" => look with { Outline = DocxValues.Switch(property) },
                "shadow" => look with { Shadow = DocxValues.Switch(property) },
                "emboss" => look with { Emboss = DocxValues.Switch(property) },
                "imprint" => look with { Imprint = DocxValues.Switch(property) },
                "vanish" => look with { Hidden = DocxValues.Switch(property) },
                "rtl" => look with { RightToLeft = DocxValues.Switch(property) },
                "noProof" => look with { NoProof = DocxValues.Switch(property) },
                "oMath" => look with { Math = DocxValues.Switch(property) },
                "u" => look with { Underline = DocxValues.Val(property) ?? "single", UnderlineColor = DocxColor.Of(property, "color") },
                "color" => look with { Color = DocxColor.Of(property) },
                "highlight" => look with { Highlight = DocxValues.Val(property) },
                "shd" => look with { Shade = DocxShade.Of(property) },
                "bdr" => look with { Border = DocxBorder.Of(property) },
                "rFonts" => look with { Fonts = DocxFonts.Of(property) },
                "sz" => look with { Size = RunTextSize(DocxValues.Val(property)) },
                "szCs" => look with { ComplexSize = RunTextSize(DocxValues.Val(property)) },
                "vertAlign" => look with { VerticalAlign = DocxValues.Val(property) },
                "position" => look with { Raise = DocxValues.HalfPoints(DocxValues.Val(property)) },
                "spacing" => look with { Spacing = DocxValues.Twips(DocxValues.Val(property)) },
                "w" => CharacterScale(DocxValues.Val(property)) is { } scale ? look with { Stretch = scale } : look,
                "kern" => look with { Kern = DocxValues.HalfPoints(DocxValues.Val(property)) },
                "em" => look with { Emphasis = DocxValues.Val(property) },
                "effect" => look with { Effect = DocxValues.Val(property) },
                "lang" => look with { Language = DocxValues.Val(property) },
                _ => look,
            };
        }

        return look;
    }

    /// <summary>
    /// A run's text size in points as Word holds it (17.3.2.38 <c>sz</c>): a count of half points from 1 to 3,276 — one written outside that set at the
    /// nearest Word allows, so no run is set at nothing.
    /// </summary>
    private static double? RunTextSize(string? written) =>
        DocxValues.HalfPoints(written) is { } size && double.IsFinite(size) ? System.Math.Clamp(size, 0.5, 1638) : null;

    /// <summary>
    /// How far a run's characters are stretched (17.3.2.43 <c>w</c>), a share from 1% to 600% — or null for one written outside that, which Word does
    /// not apply, leaving the stretch the run has without it.
    /// </summary>
    private static double? CharacterScale(string? written) =>
        DocxValues.Number(written?.TrimEnd('%')) is { } percent && percent is >= 1 and <= 600 ? percent / 100 : null;
}

/// <summary>
/// The faces a run's characters are set in, by the script each is written in — Latin up to U+007F (<see cref="Ascii"/>) and past it
/// (<see cref="HighAnsi"/>), East Asian, complex scripts — each named outright or as one of the theme's.
/// </summary>
internal sealed record DocxFonts(string? Ascii, string? HighAnsi, string? EastAsia, string? Complex,
                                 string? AsciiTheme, string? HighAnsiTheme, string? EastAsiaTheme, string? ComplexTheme, string? Hint)
{
    public static DocxFonts Of(DocxElement element) => new(
        element.Attribute(DocxSpaces.W, "ascii"), element.Attribute(DocxSpaces.W, "hAnsi"),
        element.Attribute(DocxSpaces.W, "eastAsia"), element.Attribute(DocxSpaces.W, "cs"),
        element.Attribute(DocxSpaces.W, "asciiTheme"), element.Attribute(DocxSpaces.W, "hAnsiTheme"),
        element.Attribute(DocxSpaces.W, "eastAsiaTheme"), element.Attribute(DocxSpaces.W, "cstheme"),
        element.Attribute(DocxSpaces.W, "hint"));

    /// <summary>These faces laid over <paramref name="under"/>, a script at a time: a theme's face written over a face named outright stands, and the other way round.</summary>
    public DocxFonts Over(DocxFonts? under) => under is null ? this : new(
        Ascii ?? (AsciiTheme is null ? under.Ascii : null), HighAnsi ?? (HighAnsiTheme is null ? under.HighAnsi : null),
        EastAsia ?? (EastAsiaTheme is null ? under.EastAsia : null), Complex ?? (ComplexTheme is null ? under.Complex : null),
        AsciiTheme ?? (Ascii is null ? under.AsciiTheme : null), HighAnsiTheme ?? (HighAnsi is null ? under.HighAnsiTheme : null),
        EastAsiaTheme ?? (EastAsia is null ? under.EastAsiaTheme : null), ComplexTheme ?? (Complex is null ? under.ComplexTheme : null),
        Hint ?? under.Hint);
}
