using System.Collections.Immutable;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>How a run of an OpenDocument's text is set, every measure in points — worked out from its styles by the stages.</summary>
internal sealed record OdtRunLook
{
    /// <summary>Twelve points, what a document says nothing about.</summary>
    public const double OrdinarySize = 12;

    public string? Font { get; init; }

    public double Size { get; init; } = OrdinarySize;

    /// <summary>100 to 900; 400 regular, 700 bold.</summary>
    public int Weight { get; init; } = 400;

    public bool Italic { get; init; }

    public OdtLine Underline { get; init; }

    public OdtLine Strike { get; init; }

    /// <summary>Whether its words may be hyphenated at the end of a line.</summary>
    public bool Hyphenates { get; init; }

    /// <summary>The language its words are written in, and the country, as the document says — what they are hyphenated by.</summary>
    public string? Language { get; init; }

    public string? Country { get; init; }

    /// <summary>The fewest letters a hyphenated word leaves before its break and after it, where the document says; the language's own where not.</summary>
    public int? HyphenLeft { get; init; }

    public int? HyphenRight { get; init; }

    /// <summary>Whether a word in capitals alone is left whole.</summary>
    public bool HyphenNoCaps { get; init; }

    /// <summary>The shortest word hyphenated, in letters, where the document says.</summary>
    public int? HyphenShortest { get; init; }

    /// <summary>
    /// How far the words are turned in their line, counter-clockwise: nought, ninety or two hundred and seventy degrees — what a word processor
    /// turns words by, any other turn written set as the last of these, as Writer sets it.
    /// </summary>
    public int Turned { get; init; }

    /// <summary>The character the words are struck through with, written over each letter, where the strike is one rather than a line.</summary>
    public string? StrikeWith { get; init; }

    /// <summary>The underline's own colour, or null for the letters'.</summary>
    public uint? UnderlineColour { get; init; }

    /// <summary>The line over the words, as the underline is under them.</summary>
    public OdtLine Overline { get; init; }

    /// <summary>The overline's own colour, where it has one rather than the words'.</summary>
    public uint? OverlineColour { get; init; }

    /// <summary>Whether its underline is one the builder rules itself — coloured apart from the words, doubled, dashed or waved — rather than one set with the letters.</summary>
    public bool RulesUnderline => Underline is not OdtLine.None && (UnderlineColour is not null || Underline is not (OdtLine.Solid or OdtLine.Dotted));

    /// <summary>The letters' colour, or null for the reader's — or black where the writer said to use the window's colour, on paper.</summary>
    public uint? Ink { get; init; }

    public uint? Wash { get; init; }

    /// <summary>How far the run is raised, as a fraction of its size — negative lowered: a superscript's +0.33.</summary>
    public double Raise { get; init; }

    /// <summary>How big a raised or lowered run is set, as a fraction of its size: a superscript's 0.58.</summary>
    public double Scale { get; init; } = 1;

    public OdtCase Case { get; init; }

    /// <summary>Room added between letters, in points.</summary>
    public double LetterSpacing { get; init; }

    /// <summary>How wide letters are set, as a fraction of their width.</summary>
    public double Widen { get; init; } = 1;

    public bool Hidden { get; init; }

    public bool Outlined { get; init; }

    public bool Shadowed { get; init; }

    /// <summary>What the run is set in from <paramref name="said"/>, its text properties resolved down to this run.</summary>
    public static OdtRunLook From(OdtProperties said, IReadOnlyDictionary<string, string> fonts)
    {
        var font = said[Style.FontName] is { } named && fonts.TryGetValue(named, out var family) ? family : Family(said[Fo.FontFamily]);
        var (raise, scale) = Position(said[Style.TextPosition]);

        return new OdtRunLook
        {
            Font = font,
            Size = said.Points(Fo.FontSize) is > 0 and var size ? size : OrdinarySize,
            Weight = Weighed(said[Fo.FontWeight]),
            Italic = said[Fo.FontStyle] is "italic" or "oblique",
            Underline = Line(said[Style.TextUnderlineStyle], said[Style.TextUnderlineType]),
            UnderlineColour = said[Style.TextUnderlineColor] is "font-color" ? null : said.Colour(Style.TextUnderlineColor),
            Overline = Line(said[Style.TextOverlineStyle], said[Style.TextOverlineType]),
            OverlineColour = said[Style.TextOverlineColor] is "font-color" ? null : said.Colour(Style.TextOverlineColor),
            Strike = Line(said[Style.TextLineThroughStyle], said[Style.TextLineThroughType]),
            Hyphenates = said.True(Fo.Hyphenate),
            Language = said[Fo.Language] is { } language && language is not ("zxx" or "none") ? language : null,
            Country = said[Fo.Country] is { } country && country != "none" ? country : null,
            HyphenLeft = said.Number(Fo.HyphenationRemainCharCount),
            HyphenRight = said.Number(Fo.HyphenationPushCharCount),
            HyphenNoCaps = said.True(Loext.HyphenationNoCaps),
            HyphenShortest = said.Number(Loext.HyphenationWordCharCount),
            Turned = said[Style.TextRotationAngle] is { } angle && double.TryParse(angle.TrimEnd('d', 'e', 'g'), System.Globalization.NumberStyles.Float,
                                                                                    System.Globalization.CultureInfo.InvariantCulture, out var degrees)
                ? ((((int)Math.Round(degrees) % 360) + 360) % 360) switch { 0 => 0, 90 => 90, _ => 270 }
                : 0,
            StrikeWith = said[Style.TextLineThroughText] is { Length: > 0 } with && Line(said[Style.TextLineThroughStyle], said[Style.TextLineThroughType]) != OdtLine.None ? with : null,
            Ink = said.True(Style.UseWindowFontColor) ? null : said.Colour(Fo.Color),
            Wash = said.Colour(Fo.BackgroundColor),
            Raise = raise,
            Scale = scale,
            Case = said[Fo.FontVariant] == "small-caps" ? OdtCase.SmallCapitals : said[Fo.TextTransform] switch
            {
                "uppercase" => OdtCase.Upper,
                "lowercase" => OdtCase.Lower,
                "capitalize" => OdtCase.Capitalised,
                _ => OdtCase.AsWritten,
            },
            LetterSpacing = said[Fo.LetterSpacing] is "normal" or null ? 0 : said.Points(Fo.LetterSpacing) ?? 0,
            Widen = said.Percent(Style.TextScale) is > 0 and var widen ? widen : 1,
            Hidden = said[Text.Display] == "none" || said[new OdtName(FoSpace, "display")] == "none",
            Outlined = said.True(Style.TextOutline),
            Shadowed = said[Fo.TextShadow] is { } shadow && shadow != "none",
        };
    }

    /// <summary>The first family a font-family list names, its quotes taken off.</summary>
    public static string? Family(string? written)
    {
        if (string.IsNullOrWhiteSpace(written)) return null;

        var first = written.Split(',')[0].Trim().Trim('\'', '"').Trim();
        return first.Length > 0 ? first : null;
    }

    private static int Weighed(string? written) => written switch
    {
        null or "normal" => 400,
        "bold" => 700,
        _ when int.TryParse(written, out var weight) => Math.Clamp(weight, 100, 900),
        _ => 400,
    };

    private static OdtLine Line(string? style, string? type)
    {
        if (style is null or "none" || type == "none") return OdtLine.None;

        var doubled = type == "double";

        return style switch
        {
            "dotted" => OdtLine.Dotted,
            "dash" or "long-dash" or "dot-dash" or "dot-dot-dash" => OdtLine.Dashed,
            "wave" => OdtLine.Wave,
            _ => doubled ? OdtLine.Double : OdtLine.Solid,
        };
    }

    /// <summary><c>super 58%</c>, <c>-33% 58%</c>, <c>sub</c>: how far up, and how big.</summary>
    private static (double Raise, double Scale) Position(string? written)
    {
        if (written is null) return (0, 1);

        var words = written.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return (0, 1);

        var raise = words[0] switch
        {
            "super" => 0.33,
            "sub" => -0.33,
            _ => OdtMeasure.Percent(words[0]) ?? 0,
        };

        var scale = words.Length > 1 ? OdtMeasure.Percent(words[1]) ?? 1 : raise == 0 ? 1 : 0.58;

        return (raise, scale <= 0 ? 1 : scale);
    }
}

/// <summary>How a line under or through a run is drawn.</summary>
internal enum OdtLine
{
    None,
    Solid,
    Double,
    Dotted,
    Dashed,
    Wave,
}

/// <summary>Which case a run is set in, whatever it was written in.</summary>
internal enum OdtCase
{
    AsWritten,
    Upper,
    Lower,
    Capitalised,
    SmallCapitals,
}

/// <summary>One side of a box's border: how thick, how drawn, in what colour.</summary>
internal readonly record struct OdtBorder(double Width, OdtLine Style, uint Colour)
{
    /// <summary><c>0.06pt solid #000000</c> — or none, for <c>none</c>, <c>hidden</c> or nothing.</summary>
    public static OdtBorder? Of(string? written)
    {
        if (written is null) return null;

        double? width = null;
        var style = OdtLine.Solid;
        uint colour = 0xFF000000;
        var drawn = true;

        foreach (var word in written.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (word)
            {
                case "none" or "hidden": drawn = false; break;
                case "solid": style = OdtLine.Solid; break;
                case "double": style = OdtLine.Double; break;
                case "dotted": style = OdtLine.Dotted; break;
                case "dashed": style = OdtLine.Dashed; break;
                case "thin": width = 0.5; break;
                case "medium": width = 1; break;
                case "thick": width = 2; break;
                default:
                    if (OdtMeasure.Colour(word) is { } c) colour = c;
                    else if (OdtMeasure.Points(word) is { } w) width = w;
                    break;
            }
        }

        return drawn && width is not 0 ? new OdtBorder(width ?? 0.5, style, colour) : null;
    }
}

/// <summary>How a picture behind a box is laid over it: tiled from its corner at its own size, stretched over it, or once, where its position puts it.</summary>
internal enum OdtTiling
{
    Repeat,
    Stretch,
    Once,
}

/// <summary>A picture behind a box — a page, a paragraph, a cell, a frame — by the name it is found by, and how it is laid over the box.</summary>
/// <param name="Position">Where a picture laid once stands in the box: <c>center</c>, or a side and a centre or two sides, as <c>top left</c>.</param>
internal sealed record OdtBackdrop(string Picture, OdtTiling Tiling, string Position)
{
    /// <summary>What a <c>style:background-image</c> says, or null where it names no picture — as an office suite writes one it emptied.</summary>
    public static OdtBackdrop? Of(OdtElementNode? image) =>
        image?[Xlink.Href] is { Length: > 0 } href
            ? new OdtBackdrop(href, image[Style.Repeat] switch { "stretch" => OdtTiling.Stretch, "no-repeat" => OdtTiling.Once, _ => OdtTiling.Repeat },
                              image[Style.Position] ?? "center")
            : null;
}

/// <summary>What a box is drawn with round what it holds: room outside it, its borders, room inside them, and what is washed behind.</summary>
internal sealed record OdtBoxLook
{
    public static OdtBoxLook None { get; } = new();

    public double MarginLeft { get; init; }
    public double MarginRight { get; init; }
    public double MarginTop { get; init; }
    public double MarginBottom { get; init; }

    public OdtBorder? BorderLeft { get; init; }
    public OdtBorder? BorderRight { get; init; }
    public OdtBorder? BorderTop { get; init; }
    public OdtBorder? BorderBottom { get; init; }

    public double PaddingLeft { get; init; }
    public double PaddingRight { get; init; }
    public double PaddingTop { get; init; }
    public double PaddingBottom { get; init; }

    public uint? Background { get; init; }

    /// <summary>A picture laid behind it, where the style names one.</summary>
    public OdtBackdrop? Backdrop { get; init; }

    public bool Bordered => BorderLeft is not null || BorderRight is not null || BorderTop is not null || BorderBottom is not null;

    /// <summary>How much wider than what it holds it stands, borders and padding — not its margins.</summary>
    public double Across => (BorderLeft?.Width ?? 0) + PaddingLeft + PaddingRight + (BorderRight?.Width ?? 0);

    /// <summary>How much taller than what it holds it stands, borders and padding — not its margins.</summary>
    public double Down => (BorderTop?.Width ?? 0) + PaddingTop + PaddingBottom + (BorderBottom?.Width ?? 0);

    /// <summary>What <paramref name="said"/> says of a box.</summary>
    public static OdtBoxLook From(OdtProperties said, OdtBackdrop? backdrop = null)
    {
        var margin = said.Points(Fo.Margin);
        var padding = said.Points(Fo.Padding);
        var border = OdtBorder.Of(said[Fo.Border]);

        var look = new OdtBoxLook
        {
            MarginLeft = said.Points(Fo.MarginLeft) ?? margin ?? 0,
            MarginRight = said.Points(Fo.MarginRight) ?? margin ?? 0,
            MarginTop = said.Points(Fo.MarginTop) ?? margin ?? 0,
            MarginBottom = said.Points(Fo.MarginBottom) ?? margin ?? 0,
            BorderLeft = said[Fo.BorderLeft] is { } left ? OdtBorder.Of(left) : border,
            BorderRight = said[Fo.BorderRight] is { } right ? OdtBorder.Of(right) : border,
            BorderTop = said[Fo.BorderTop] is { } top ? OdtBorder.Of(top) : border,
            BorderBottom = said[Fo.BorderBottom] is { } bottom ? OdtBorder.Of(bottom) : border,
            PaddingLeft = said.Points(Fo.PaddingLeft) ?? padding ?? 0,
            PaddingRight = said.Points(Fo.PaddingRight) ?? padding ?? 0,
            PaddingTop = said.Points(Fo.PaddingTop) ?? padding ?? 0,
            PaddingBottom = said.Points(Fo.PaddingBottom) ?? padding ?? 0,
            Background = said.Colour(Fo.BackgroundColor),
            Backdrop = backdrop,
        };

        return look == None ? None : look;
    }
}

/// <summary>Where a paragraph or a table breaks onto a new page or column before or after it.</summary>
internal enum OdtBreak
{
    None,
    Column,
    Page,
}

/// <summary>How tall a paragraph's lines are.</summary>
internal readonly record struct OdtLineHeight(OdtLineHeightKind Kind, double Value)
{
    public static OdtLineHeight Single { get; } = new(OdtLineHeightKind.Proportional, 1);
}

internal enum OdtLineHeightKind
{
    /// <summary>A fraction of the line's own height: 1.5 for half as tall again.</summary>
    Proportional,

    /// <summary>Exactly this many points, however big its letters.</summary>
    Exact,

    /// <summary>At least this many points.</summary>
    AtLeast,

    /// <summary>The line's own height and this many points more.</summary>
    Leading,
}

/// <summary>Which way a paragraph's lines are set.</summary>
internal enum OdtAlign
{
    Start,
    Centre,
    End,
    Justified,
}

/// <summary>A tab stop: where it stands from the paragraph's start, which way what follows it is set, and what fills the room to it.</summary>
internal sealed record OdtTabStop(double Position, OdtTabKind Kind, char DecimalCharacter, string? Leader);

internal enum OdtTabKind
{
    Left,
    Centre,
    Right,
    Decimal,
}

/// <summary>A letter or a word dropped into the lines below as a large capital.</summary>
internal sealed record OdtDropCap(int Lines, int Length, double Distance, bool Word);

/// <summary>How a paragraph is set: its box, its lines, its stops, where it breaks — and how its own text is set.</summary>
internal sealed record OdtParagraphLook
{
    public OdtAlign Align { get; init; }

    /// <summary>How its last line is set where it is justified.</summary>
    public OdtAlign LastAlign { get; init; }

    /// <summary>How much further in its first line starts — negative to hang it out.</summary>
    public double FirstLine { get; init; }

    /// <summary>Whether its first line is indented by the size of its letters, the writer having said so rather than how far.</summary>
    public bool AutoFirstLine { get; init; }

    /// <summary>The most lines in a row that end hyphenated, where the document limits them.</summary>
    public int? HyphenLadder { get; init; }

    public OdtLineHeight LineHeight { get; init; } = OdtLineHeight.Single;

    public OdtBoxLook Box { get; init; } = OdtBoxLook.None;

    public ImmutableArray<OdtTabStop> Stops { get; init; } = [];

    /// <summary>How far apart the stops past the last one stand, in points.</summary>
    public double EveryStop { get; init; } = 36;

    public OdtBreak BreakBefore { get; init; }

    public OdtBreak BreakAfter { get; init; }

    public bool KeepWithNext { get; init; }

    public bool KeepTogether { get; init; }

    public int Widows { get; init; } = 2;

    public int Orphans { get; init; } = 2;

    /// <summary>The master page a paragraph starting a page starts it on, where its style names one.</summary>
    public string? MasterPage { get; init; }

    /// <summary>The page number a paragraph starting a page numbers it with, where its style says.</summary>
    public int? PageNumber { get; init; }

    public OdtDropCap? DropCap { get; init; }

    /// <summary>How its own text is set — what each run in it is set in, unless a span says otherwise.</summary>
    public OdtRunLook Run { get; init; } = new();

    /// <summary>
    /// The list style its style names, where it is a heading of the document's outline or a paragraph whose style numbers it, and what
    /// it numbers by — or null.
    /// </summary>
    public string? ListStyle { get; init; }

    /// <summary>
    /// Whether the paragraph says its own indents — its automatic style, the formatting written on it, setting its margins or first line —
    /// which LibreOffice sets it by in place of its list's.
    /// </summary>
    public bool OwnIndent { get; init; }

    /// <summary>Where a heading stands in the document's outline, one being the highest — or null for a paragraph.</summary>
    public int? OutlineLevel { get; init; }

    /// <summary>The label a list or the outline gives it, set before its words — or null where it has none.</summary>
    public OdtLabel? Label { get; init; }

    public OdtParagraphLook Labelled(OdtLabel? label) => label == Label ? this : this with { Label = label };
}

/// <summary>
/// The label a list or the outline gives a paragraph — <c>2.3)</c>, <c>•</c> — set as its level says: how it is set, and where it and the
/// paragraph's words stand.
/// </summary>
internal sealed record OdtLabel(string Text, OdtRunLook Run, OdtLabelPlace Place)
{
    /// <summary>A picture standing for the label, by the name it is found by — a list's picture bullet — or null.</summary>
    public string? Picture { get; init; }

    /// <summary>How big the picture is drawn, in points.</summary>
    public (double Width, double Height)? PictureSize { get; init; }

    /// <summary>Where the picture stands against its line: its middle on the line's (<c>middle</c>), its top at the line's (<c>top</c>), or on its baseline.</summary>
    public string PictureAlign { get; init; } = "bottom";
}

/// <summary>
/// Where a label and the words after it stand, from the start of the paragraph's room: the paragraph's own indent and first line as the
/// list level says them, and what comes between the label and the words — a tab to a stop, a space, nothing.
/// </summary>
internal sealed record OdtLabelPlace(double Indent, double FirstLine, OdtLabelGap Gap, double? TabStop, OdtAlign Align, double MinWidth);

internal enum OdtLabelGap
{
    Tab,
    Space,
    Nothing,
}

/// <summary>How a table is set: how wide, where, with what room round it and where it breaks.</summary>
internal sealed record OdtTableLook
{
    public double? Width { get; init; }

    /// <summary>How wide as a fraction of its room, where the writer said so.</summary>
    public double? RelativeWidth { get; init; }

    /// <summary><c>margins</c>, <c>left</c>, <c>center</c>, <c>right</c>.</summary>
    public string Align { get; init; } = "margins";

    public OdtBoxLook Box { get; init; } = OdtBoxLook.None;

    public OdtBreak BreakBefore { get; init; }

    public OdtBreak BreakAfter { get; init; }

    public bool KeepWithNext { get; init; }

    /// <summary>Whether neighbouring cells share one border rather than each drawing its own.</summary>
    public bool Collapsing { get; init; } = true;

    public string? MasterPage { get; init; }

    public bool Hidden { get; init; }
}

/// <summary>How wide a table's column is: in points, or as a share of the table weighed against the others' shares.</summary>
internal sealed record OdtColumnLook(double? Width, double? Share)
{
    public static OdtColumnLook Unsaid { get; } = new(null, null);
}

/// <summary>How tall a table's row is, and what is washed behind it.</summary>
internal sealed record OdtRowLook(double? Height, double? MinHeight, uint? Background, bool KeepTogether)
{
    public static OdtRowLook Unsaid { get; } = new(null, null, null, false);
}

/// <summary>How a cell is drawn: its box, and where what it holds stands up and down in it.</summary>
internal sealed record OdtCellLook(OdtBoxLook Box, string VerticalAlign)
{
    public static OdtCellLook Unsaid { get; } = new(OdtBoxLook.None, "top");

    /// <summary>
    /// What the cell shows in place of its paragraphs, where its value says so: the string it holds, or — its paragraphs saying nothing — its
    /// number, date or time as its data style writes it. Null where its paragraphs are what it shows.
    /// </summary>
    public string? Shown { get; init; }
}

/// <summary>
/// How a section is set: in how many columns, with what room between them and what line, and whether it is shown at all.
/// </summary>
internal sealed record OdtSectionLook(OdtColumns Columns, OdtBoxLook Box, bool Hidden, bool Balanced)
{
    public static OdtSectionLook Unsaid { get; } = new(OdtColumns.One, OdtBoxLook.None, false, true);
}

/// <summary>Columns a page or a section is set in: their shares of the room, the gaps between them, and the line drawn down each gap.</summary>
internal sealed record OdtColumns(ImmutableArray<(double Share, double Before, double After)> Each, double Gap, OdtBorder? Separator)
{
    public static OdtColumns One { get; } = new([], 0, null);

    public int Count => Math.Max(1, Each.Length);
}

/// <summary>Where a frame is anchored and how text runs round it.</summary>
internal enum OdtAnchor
{
    /// <summary>In the line, as a letter would be.</summary>
    Character,

    /// <summary>In the line, standing on it as a letter does — ODF's <c>as-char</c>.</summary>
    AsCharacter,

    Paragraph,
    Page,
    Frame,
}

/// <summary>What kind of control a form shows on the page, as it is drawn.</summary>
internal enum OdtControlKind
{
    /// <summary>A box of words: a text field, a date, a time, a number.</summary>
    Field,

    /// <summary>A box of lines of words.</summary>
    Area,

    /// <summary>A list dropped down from a box showing the one chosen, or a combo box.</summary>
    Drop,

    /// <summary>A list open, its choices one under another.</summary>
    List,

    Button,

    /// <summary>A check box and its label.</summary>
    Check,

    /// <summary>A radio button and its label.</summary>
    Choice,

    /// <summary>Words fixed on the form.</summary>
    Label,

    /// <summary>A box its label opens, round the controls it groups.</summary>
    Group,

    /// <summary>A picture's place.</summary>
    Picture,
}

/// <summary>A form's control as a shape shows it: its kind, the words in or beside it, whether it is ticked or chosen, the choices a list offers, and the look of its words.</summary>
internal sealed record OdtControl(OdtControlKind Kind, string Shown, bool Chosen, IReadOnlyList<(string Said, bool Chosen)> Options, OdtRunLook Words);

/// <summary>
/// A shape's gradient fill as <c>draw:gradient</c> says it: its kind (linear, axial, radial, ellipsoid, square, rectangular), its colours as
/// their intensities make them, how far it is turned in degrees counter-clockwise from running top to bottom, how much of it at its start is
/// the start colour alone, and where a round one's centre stands across and down the shape, each as a fraction.
/// </summary>
internal sealed record OdtGradient(string Kind, uint Start, uint End, double Angle, double Border, double CentreX, double CentreY)
{
    /// <summary>What a <c>draw:gradient</c> says, or null for none.</summary>
    public static OdtGradient? Of(OdtElementNode? gradient)
    {
        if (gradient is null) return null;

        uint Coloured(OdtName name, OdtName intensity, uint otherwise)
        {
            var colour = gradient[name] is { } written ? OdtMeasure.Colour(written) ?? otherwise : otherwise;
            var strength = gradient[intensity] is { } said ? OdtMeasure.Percent(said) ?? 1 : 1;

            byte Part(int shift) => (byte)Math.Round(((colour >> shift) & 0xFF) * Math.Clamp(strength, 0, 1));
            return 0xFF000000 | ((uint)Part(16) << 16) | ((uint)Part(8) << 8) | Part(0);
        }

        double Fraction(OdtName name, double otherwise) => gradient[name] is { } said ? OdtMeasure.Percent(said) ?? otherwise : otherwise;

        return new OdtGradient(gradient[Draw.GradientStyle] ?? "linear",
                               Coloured(Draw.StartColor, Draw.StartIntensity, 0xFF000000), Coloured(Draw.EndColor, Draw.EndIntensity, 0xFFFFFFFF),
                               Degrees(gradient[Draw.Angle]), Math.Clamp(Fraction(Draw.Border, 0), 0, 1), Fraction(Draw.Cx, 0.5), Fraction(Draw.Cy, 0.5));
    }

    /// <summary>An angle as ODF writes one — with its unit, or, bare, in tenths of a degree as an office suite writes it — in degrees.</summary>
    private static double Degrees(string? written)
    {
        if (string.IsNullOrWhiteSpace(written)) return 0;

        var said = written.Trim();
        double Number(string text) => double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : 0;

        if (said.EndsWith("deg", StringComparison.Ordinal)) return Number(said[..^3]);
        if (said.EndsWith("grad", StringComparison.Ordinal)) return Number(said[..^4]) * 0.9;
        if (said.EndsWith("rad", StringComparison.Ordinal)) return Number(said[..^3]) * 180 / Math.PI;

        return Number(said) / 10;
    }
}

/// <summary>A shape's shadow: how far across and down from it in points, in what colour, how opaque.</summary>
internal sealed record OdtShadow(double X, double Y, uint Colour, double Opacity);

/// <summary>How a frame or a shape is set: where, how big, how text runs round it, and what it is drawn with.</summary>
internal sealed record OdtFrameLook
{
    public OdtAnchor Anchor { get; init; } = OdtAnchor.Paragraph;

    /// <summary>The form's control the shape shows, where it is a <c>draw:control</c> naming one the document's forms declare.</summary>
    public OdtControl? Control { get; init; }

    public int? AnchorPage { get; init; }

    public double X { get; init; }
    public double Y { get; init; }

    public double? Width { get; init; }
    public double? Height { get; init; }

    /// <summary>How wide and tall as fractions of its room, where the writer said so.</summary>
    public double? RelativeWidth { get; init; }

    public double? RelativeHeight { get; init; }

    public double MinHeight { get; init; }

    /// <summary><c>none</c>, <c>left</c>, <c>right</c>, <c>parallel</c>, <c>dynamic</c>, <c>run-through</c>, <c>biggest</c>.</summary>
    public string Wrap { get; init; } = "none";

    public string HorizontalPosition { get; init; } = "from-left";

    public string HorizontalRelation { get; init; } = "paragraph";

    public string VerticalPosition { get; init; } = "from-top";

    public string VerticalRelation { get; init; } = "paragraph";

    public OdtBoxLook Box { get; init; } = OdtBoxLook.None;

    /// <summary>What a shape is filled with, or null for nothing.</summary>
    public uint? Fill { get; init; }

    /// <summary>The gradient it is filled with instead, where its style fills it with one.</summary>
    public OdtGradient? Gradient { get; init; }

    /// <summary>The shadow it casts, where its style casts one.</summary>
    public OdtShadow? Shadow { get; init; }

    /// <summary>The line round a shape, or null for none.</summary>
    public OdtBorder? Stroke { get; init; }

    public double Opacity { get; init; } = 1;

    public int ZIndex { get; init; }

    /// <summary>Whether it is drawn behind the text rather than over it.</summary>
    public bool Behind { get; init; }

    public string VerticalAlign { get; init; } = "top";
}

/// <summary>
/// How a note's citation is set in the text, how its number is set leading its body, whether it is an endnote, and the number the document's
/// notes of its class come to at it, as their configuration writes it — what it is cited as where nothing is written in its citation.
/// </summary>
internal sealed record OdtNoteLook(OdtRunLook Citation, OdtRunLook InBody, bool Endnote, string Number = "");
