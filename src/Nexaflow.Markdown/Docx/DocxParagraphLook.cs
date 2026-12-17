namespace Nexaflow.Markdown.Docx;

/// <summary>
/// How a paragraph is set (<c>w:pPr</c>), as one layer of formatting writes it or as every layer comes to together — a property no layer
/// wrote is null. Measures are in points.
/// </summary>
internal sealed record DocxParagraphLook
{
    public string? Style { get; init; }

    public bool? KeepNext { get; init; }
    public bool? KeepLines { get; init; }
    public bool? PageBreakBefore { get; init; }
    public bool? WidowControl { get; init; }
    public bool? ContextualSpacing { get; init; }
    public bool? RightToLeft { get; init; }
    public bool? SuppressLineNumbers { get; init; }
    public bool? SuppressAutoHyphens { get; init; }
    public bool? MirrorIndents { get; init; }

    /// <summary>Which list it is an item of, and at which level — a list numbered nought being none.</summary>
    public int? NumberingId { get; init; }
    public int? NumberingLevel { get; init; }

    public DocxBorder? BorderTop { get; init; }
    public DocxBorder? BorderBottom { get; init; }
    public DocxBorder? BorderStart { get; init; }
    public DocxBorder? BorderEnd { get; init; }
    public DocxBorder? BorderBetween { get; init; }
    public DocxBorder? BorderBar { get; init; }
    public DocxShade? Shade { get; init; }

    /// <summary>Its tab stops, nearest the start first — a stop cleared standing as one that clears the style's stop there.</summary>
    public IReadOnlyList<DocxTabStop>? Tabs { get; init; }

    public double? Before { get; init; }
    public double? After { get; init; }
    public bool? BeforeAuto { get; init; }
    public bool? AfterAuto { get; init; }
    public double? BeforeLines { get; init; }
    public double? AfterLines { get; init; }

    /// <summary>Its line spacing: for <c>auto</c>, lines (one is single); for <c>exact</c> and <c>atLeast</c>, points.</summary>
    public double? Line { get; init; }

    /// <summary><c>auto</c>, <c>exact</c> or <c>atLeast</c>.</summary>
    public string? LineRule { get; init; }

    public double? Start { get; init; }
    public double? End { get; init; }
    public double? FirstLine { get; init; }
    public double? Hanging { get; init; }

    /// <summary><c>start</c>/<c>left</c>, <c>center</c>, <c>end</c>/<c>right</c>, <c>both</c>, <c>distribute</c>, and the Thai and Arabic kashida justifications.</summary>
    public string? Justification { get; init; }

    /// <summary>Where on a line its characters stand: <c>auto</c>, <c>baseline</c>, <c>top</c>, <c>center</c>, <c>bottom</c>.</summary>
    public string? TextAlignment { get; init; }

    public int? OutlineLevel { get; init; }

    /// <summary>A frame it is set in, apart from the text round it.</summary>
    public DocxFrame? Frame { get; init; }

    /// <summary>This look laid over <paramref name="under"/>.</summary>
    public DocxParagraphLook Over(DocxParagraphLook? under) => under is null ? this : new()
    {
        Style = Style ?? under.Style,
        KeepNext = KeepNext ?? under.KeepNext,
        KeepLines = KeepLines ?? under.KeepLines,
        PageBreakBefore = PageBreakBefore ?? under.PageBreakBefore,
        WidowControl = WidowControl ?? under.WidowControl,
        ContextualSpacing = ContextualSpacing ?? under.ContextualSpacing,
        RightToLeft = RightToLeft ?? under.RightToLeft,
        SuppressLineNumbers = SuppressLineNumbers ?? under.SuppressLineNumbers,
        SuppressAutoHyphens = SuppressAutoHyphens ?? under.SuppressAutoHyphens,
        MirrorIndents = MirrorIndents ?? under.MirrorIndents,
        NumberingId = NumberingId ?? under.NumberingId,
        NumberingLevel = NumberingId is not null ? NumberingLevel ?? 0 : NumberingLevel ?? under.NumberingLevel,
        BorderTop = BorderTop ?? under.BorderTop,
        BorderBottom = BorderBottom ?? under.BorderBottom,
        BorderStart = BorderStart ?? under.BorderStart,
        BorderEnd = BorderEnd ?? under.BorderEnd,
        BorderBetween = BorderBetween ?? under.BorderBetween,
        BorderBar = BorderBar ?? under.BorderBar,
        Shade = Shade ?? under.Shade,
        Tabs = DocxTabStop.Over(Tabs, under.Tabs),
        Before = Before ?? under.Before,
        After = After ?? under.After,
        BeforeAuto = BeforeAuto ?? under.BeforeAuto,
        AfterAuto = AfterAuto ?? under.AfterAuto,
        BeforeLines = BeforeLines ?? under.BeforeLines,
        AfterLines = AfterLines ?? under.AfterLines,
        Line = Line ?? under.Line,
        LineRule = Line is not null ? LineRule ?? "auto" : LineRule ?? under.LineRule,
        Start = Start ?? under.Start,
        End = End ?? under.End,

        // A first line and a hanging one are one setting written two ways: whichever the top layer writes stands, the other going with it.
        FirstLine = FirstLine ?? (Hanging is null ? under.FirstLine : null),
        Hanging = Hanging ?? (FirstLine is null ? under.Hanging : null),
        Justification = Justification ?? under.Justification,
        TextAlignment = TextAlignment ?? under.TextAlignment,
        OutlineLevel = OutlineLevel ?? under.OutlineLevel,
        Frame = Frame?.Over(under.Frame) ?? under.Frame,
    };

    /// <summary>How much further in the first line starts than the rest: negative where it hangs.</summary>
    public double FirstLineIndent => Hanging is { } hanging ? -hanging : FirstLine ?? 0;

    /// <summary>The look <paramref name="properties"/> (<c>w:pPr</c>) writes, or null where it writes nothing.</summary>
    public static DocxParagraphLook? Of(DocxElement? properties)
    {
        if (properties is null) return null;

        var look = new DocxParagraphLook();
        foreach (var property in properties.Elements())
        {
            if (property.Space != DocxSpaces.W) continue;

            switch (property.Local)
            {
                case "pStyle": look = look with { Style = DocxValues.Val(property) }; break;
                case "keepNext": look = look with { KeepNext = DocxValues.Switch(property) }; break;
                case "keepLines": look = look with { KeepLines = DocxValues.Switch(property) }; break;
                case "pageBreakBefore": look = look with { PageBreakBefore = DocxValues.Switch(property) }; break;
                case "widowControl": look = look with { WidowControl = DocxValues.Switch(property) }; break;
                case "contextualSpacing": look = look with { ContextualSpacing = DocxValues.Switch(property) }; break;
                case "bidi": look = look with { RightToLeft = DocxValues.Switch(property) }; break;
                case "suppressLineNumbers": look = look with { SuppressLineNumbers = DocxValues.Switch(property) }; break;
                case "suppressAutoHyphens": look = look with { SuppressAutoHyphens = DocxValues.Switch(property) }; break;
                case "mirrorIndents": look = look with { MirrorIndents = DocxValues.Switch(property) }; break;
                case "outlineLvl": look = look with { OutlineLevel = DocxValues.Integer(DocxValues.Val(property)) }; break;
                case "jc": look = look with { Justification = DocxValues.Val(property) }; break;
                case "textAlignment": look = look with { TextAlignment = DocxValues.Val(property) }; break;
                case "shd": look = look with { Shade = DocxShade.Of(property) }; break;
                case "framePr": look = look with { Frame = DocxFrame.Of(property) }; break;

                case "numPr":
                    look = look with
                    {
                        NumberingId = DocxValues.Integer(DocxValues.Val(property.Child(DocxSpaces.W, "numId"))) ?? look.NumberingId,
                        NumberingLevel = DocxValues.Integer(DocxValues.Val(property.Child(DocxSpaces.W, "ilvl"))) ?? look.NumberingLevel,
                    };
                    break;

                case "pBdr":
                    look = look with
                    {
                        BorderTop = DocxBorder.Of(property.Child(DocxSpaces.W, "top")),
                        BorderBottom = DocxBorder.Of(property.Child(DocxSpaces.W, "bottom")),
                        BorderStart = DocxBorder.Of(property.Child(DocxSpaces.W, "left") ?? property.Child(DocxSpaces.W, "start")),
                        BorderEnd = DocxBorder.Of(property.Child(DocxSpaces.W, "right") ?? property.Child(DocxSpaces.W, "end")),
                        BorderBetween = DocxBorder.Of(property.Child(DocxSpaces.W, "between")),
                        BorderBar = DocxBorder.Of(property.Child(DocxSpaces.W, "bar")),
                    };
                    break;

                case "tabs":
                    look = look with { Tabs = [.. property.Elements(DocxSpaces.W, "tab").Select(DocxTabStop.Of).OrderBy(stop => stop.At)] };
                    break;

                case "spacing":
                    look = look with
                    {
                        Before = DocxValues.Twips(property.Attribute(DocxSpaces.W, "before")) ?? look.Before,
                        After = DocxValues.Twips(property.Attribute(DocxSpaces.W, "after")) ?? look.After,
                        BeforeAuto = Switched(property.Attribute(DocxSpaces.W, "beforeAutospacing")) ?? look.BeforeAuto,
                        AfterAuto = Switched(property.Attribute(DocxSpaces.W, "afterAutospacing")) ?? look.AfterAuto,
                        BeforeLines = DocxValues.Number(property.Attribute(DocxSpaces.W, "beforeLines")) / 100 ?? look.BeforeLines,
                        AfterLines = DocxValues.Number(property.Attribute(DocxSpaces.W, "afterLines")) / 100 ?? look.AfterLines,
                        Line = Lined(property) ?? look.Line,
                        LineRule = property.Attribute(DocxSpaces.W, "line") is null ? look.LineRule : property.Attribute(DocxSpaces.W, "lineRule") ?? "auto",
                    };
                    break;

                case "ind":
                    look = look with
                    {
                        Start = DocxValues.Twips(property.Attribute(DocxSpaces.W, "start") ?? property.Attribute(DocxSpaces.W, "left")) ?? look.Start,
                        End = DocxValues.Twips(property.Attribute(DocxSpaces.W, "end") ?? property.Attribute(DocxSpaces.W, "right")) ?? look.End,
                        FirstLine = DocxValues.Twips(property.Attribute(DocxSpaces.W, "firstLine")) ?? look.FirstLine,
                        Hanging = DocxValues.Twips(property.Attribute(DocxSpaces.W, "hanging")) ?? look.Hanging,
                    };
                    break;
            }
        }

        return look;
    }

    /// <summary>The line spacing a <c>w:spacing</c> writes, in lines for <c>auto</c> (240ths of one) and points for the rest.</summary>
    private static double? Lined(DocxElement spacing)
    {
        var line = DocxValues.Number(spacing.Attribute(DocxSpaces.W, "line"));
        if (line is null) return null;

        return (spacing.Attribute(DocxSpaces.W, "lineRule") ?? "auto") == "auto" ? line / 240 : line / DocxValues.TwipsPerPoint;
    }

    private static bool? Switched(string? written) => written switch
    {
        null => null,
        "true" or "1" or "on" => true,
        _ => false,
    };

    /// <summary>The same look: every setting alike, and the same tab stops — compared by what the stops are rather than by which list holds them.</summary>
    public bool Equals(DocxParagraphLook? other) =>
        other is not null
        && EqualityContract == other.EqualityContract
        && Style == other.Style && KeepNext == other.KeepNext && KeepLines == other.KeepLines && PageBreakBefore == other.PageBreakBefore
        && WidowControl == other.WidowControl && ContextualSpacing == other.ContextualSpacing && RightToLeft == other.RightToLeft
        && SuppressLineNumbers == other.SuppressLineNumbers && SuppressAutoHyphens == other.SuppressAutoHyphens && MirrorIndents == other.MirrorIndents
        && NumberingId == other.NumberingId && NumberingLevel == other.NumberingLevel
        && Equals(BorderTop, other.BorderTop) && Equals(BorderBottom, other.BorderBottom) && Equals(BorderStart, other.BorderStart)
        && Equals(BorderEnd, other.BorderEnd) && Equals(BorderBetween, other.BorderBetween) && Equals(BorderBar, other.BorderBar)
        && Equals(Shade, other.Shade)
        && (Tabs is null ? other.Tabs is null : other.Tabs is not null && Tabs.SequenceEqual(other.Tabs))
        && Before == other.Before && After == other.After && BeforeAuto == other.BeforeAuto && AfterAuto == other.AfterAuto
        && BeforeLines == other.BeforeLines && AfterLines == other.AfterLines && Line == other.Line && LineRule == other.LineRule
        && Start == other.Start && End == other.End && FirstLine == other.FirstLine && Hanging == other.Hanging
        && Justification == other.Justification && TextAlignment == other.TextAlignment && OutlineLevel == other.OutlineLevel
        && Equals(Frame, other.Frame);

    public override int GetHashCode() => HashCode.Combine(Style, Justification, Start, End, Before, After, Line, Tabs?.Count ?? -1);
}

/// <summary>A tab stop: where it stands from the start of the line, in points; how what reaches it is set against it; and what leads up to it.</summary>
/// <param name="Kind"><c>start</c>/<c>left</c>, <c>center</c>, <c>end</c>/<c>right</c>, <c>decimal</c>, <c>bar</c>, <c>num</c>, or <c>clear</c>.</param>
/// <param name="Leader"><c>none</c>, <c>dot</c>, <c>hyphen</c>, <c>underscore</c>, <c>heavy</c>, <c>middleDot</c>.</param>
internal sealed record DocxTabStop(double At, string Kind, string Leader)
{
    public static DocxTabStop Of(DocxElement tab) => new(
        DocxValues.Twips(tab.Attribute(DocxSpaces.W, "pos")) ?? 0,
        tab.Attribute(DocxSpaces.W, "val") ?? "left",
        tab.Attribute(DocxSpaces.W, "leader") ?? "none");

    /// <summary>
    /// The stops of a layer laid over those of the layer under it: every stop of either, but a stop the upper layer clears taking away the
    /// one under it at the same place.
    /// </summary>
    public static IReadOnlyList<DocxTabStop>? Over(IReadOnlyList<DocxTabStop>? upper, IReadOnlyList<DocxTabStop>? under)
    {
        if (upper is null) return under;
        if (under is null) return upper;

        var stops = under.Where(stop => !upper.Any(top => System.Math.Abs(top.At - stop.At) < 0.05)).ToList();
        stops.AddRange(upper);

        return [.. stops.OrderBy(stop => stop.At)];
    }
}

/// <summary>
/// A paragraph's frame (<c>w:framePr</c>, 17.3.1.11) as written — each setting null where it says nothing of it, so a paragraph's own frame is laid over
/// its style's setting by setting (<see cref="Over"/>), as Word reads them — and what it comes to where nothing says otherwise.
/// </summary>
internal sealed record DocxFrame(double? Width, double? Height, string? HeightRule, double? X, double? Y, string? XAlign, string? YAlign,
                                 string? HorizontalAnchor, string? VerticalAnchor, string? Wrap, double? HorizontalSpace, double? VerticalSpace,
                                 int? DropLines, string? DropCap)
{
    /// <summary>How its height is taken: <c>auto</c> unless it says <c>exact</c> or <c>atLeast</c>.</summary>
    public string SizedAs => this.HeightRule ?? "auto";

    /// <summary>What it stands against across the page — the column (<c>text</c>) where it names nothing, as Word places it.</summary>
    public string AcrossFrom => this.HorizontalAnchor ?? "text";

    /// <summary>What it stands against down the page — where the text has come to (<c>text</c>) where it names nothing, as Word places it.</summary>
    public string DownFrom => this.VerticalAnchor ?? "text";

    /// <summary>How the text round it goes: beside it (<c>around</c>) unless it says otherwise.</summary>
    public string TextRound => this.Wrap ?? "around";

    public static DocxFrame Of(DocxElement frame) => new(
        DocxValues.Twips(frame.Attribute(DocxSpaces.W, "w")), DocxValues.Twips(frame.Attribute(DocxSpaces.W, "h")), frame.Attribute(DocxSpaces.W, "hRule"),
        DocxValues.Twips(frame.Attribute(DocxSpaces.W, "x")), DocxValues.Twips(frame.Attribute(DocxSpaces.W, "y")),
        frame.Attribute(DocxSpaces.W, "xAlign"), frame.Attribute(DocxSpaces.W, "yAlign"),
        frame.Attribute(DocxSpaces.W, "hAnchor"), frame.Attribute(DocxSpaces.W, "vAnchor"), frame.Attribute(DocxSpaces.W, "wrap"),
        DocxValues.Twips(frame.Attribute(DocxSpaces.W, "hSpace")), DocxValues.Twips(frame.Attribute(DocxSpaces.W, "vSpace")),
        DocxValues.Integer(frame.Attribute(DocxSpaces.W, "lines")), frame.Attribute(DocxSpaces.W, "dropCap"));

    /// <summary>This frame laid over <paramref name="under"/>, its style's: each setting this one says, the rest as <paramref name="under"/> says them.</summary>
    public DocxFrame Over(DocxFrame? under) => under is null ? this : new(
        this.Width ?? under.Width, this.Height ?? under.Height, this.HeightRule ?? under.HeightRule, this.X ?? under.X, this.Y ?? under.Y,
        this.XAlign ?? under.XAlign, this.YAlign ?? under.YAlign, this.HorizontalAnchor ?? under.HorizontalAnchor,
        this.VerticalAnchor ?? under.VerticalAnchor, this.Wrap ?? under.Wrap, this.HorizontalSpace ?? under.HorizontalSpace,
        this.VerticalSpace ?? under.VerticalSpace, this.DropLines ?? under.DropLines, this.DropCap ?? under.DropCap);
}
