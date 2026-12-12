namespace Nexaflow.Markdown.Docx.Drawing;

/// <summary>How a shape's inside is filled (20.1.8): not at all, in one colour, a gradient, a pattern, a picture, or as its group is.</summary>
internal abstract record DrawingFill
{
    /// <summary>The fill an element holding a DrawingML fill holds — <c>a:spPr</c>, <c>a:fillStyleLst</c>'s child, a line — or null where it says none.</summary>
    public static DrawingFill? In(DocxElement? holder)
    {
        if (holder is null) return null;

        foreach (var fill in holder.Elements())
        {
            if (fill.Space != DocxSpaces.A) continue;

            DrawingFill? read = fill.Local switch
            {
                "noFill" => DrawingNoFill.Instance,
                "solidFill" => new DrawingSolidFill(DrawingColor.In(fill)),
                "gradFill" => DrawingGradientFill.Of(fill),
                "pattFill" => new DrawingPatternFill(fill.Attribute("prst") ?? "pct5",
                    DrawingColor.In(fill.Child(DocxSpaces.A, "fgClr")), DrawingColor.In(fill.Child(DocxSpaces.A, "bgClr"))),
                "blipFill" => DrawingPictureFill.Of(fill),
                "grpFill" => DrawingGroupFill.Instance,
                _ => null,
            };

            if (read is not null) return read;
        }

        return null;
    }
}

internal sealed record DrawingNoFill : DrawingFill
{
    public static DrawingNoFill Instance { get; } = new();
}

internal sealed record DrawingSolidFill(DrawingColor? Color) : DrawingFill;

/// <summary>A gradient: its stops, and whether it runs along a line at an angle or out from a point in a path's shape.</summary>
/// <param name="Angle">For a linear gradient, the angle it runs at, clockwise from left to right, in degrees.</param>
/// <param name="Scaled">Whether the angle turns with the shape's aspect.</param>
/// <param name="Path"><c>circle</c>, <c>rect</c> or <c>shape</c> for one running out from <paramref name="FillTo"/>; null for linear.</param>
/// <param name="FillTo">The rectangle a path gradient runs out from, as fractions of the shape's box in from each side.</param>
internal sealed record DrawingGradientFill(IReadOnlyList<(double At, DrawingColor? Color)> Stops, double Angle, bool Scaled, string? Path,
                                           (double Left, double Top, double Right, double Bottom) FillTo, bool RotatesWithShape) : DrawingFill
{
    public static DrawingGradientFill Of(DocxElement fill)
    {
        var stops = fill.Child(DocxSpaces.A, "gsLst")?.Elements(DocxSpaces.A, "gs")
                        .Select(stop => ((DocxValues.Number(stop.Attribute("pos")) ?? 0) / 100000, DrawingColor.In(stop)))
                        .OrderBy(stop => stop.Item1).ToList() ?? [];

        var linear = fill.Child(DocxSpaces.A, "lin");
        var path = fill.Child(DocxSpaces.A, "path");
        var to = path?.Child(DocxSpaces.A, "fillToRect");

        return new DrawingGradientFill(
            stops,
            DocxValues.Angle(linear?.Attribute("ang")) ?? 0,
            linear?.Attribute("scaled") is "1" or "true",
            path?.Attribute("path"),
            (Fraction(to?.Attribute("l")), Fraction(to?.Attribute("t")), Fraction(to?.Attribute("r")), Fraction(to?.Attribute("b"))),
            fill.Attribute("rotWithShape") is not ("0" or "false"));

        static double Fraction(string? written) => (DocxValues.Number(written) ?? 0) / 100000;
    }

    /// <summary>The same gradient — compared by its stops, not by which list holds them.</summary>
    public bool Equals(DrawingGradientFill? other) =>
        other is not null && Stops.SequenceEqual(other.Stops) && Angle == other.Angle && Scaled == other.Scaled && Path == other.Path
        && FillTo == other.FillTo && RotatesWithShape == other.RotatesWithShape;

    public override int GetHashCode() => HashCode.Combine(Stops.Count, Angle, Path);
}

/// <summary>A pattern (20.1.10.51 ST_PresetPatternVal) of a foreground colour over a background one.</summary>
internal sealed record DrawingPatternFill(string Pattern, DrawingColor? Foreground, DrawingColor? Background) : DrawingFill;

/// <summary>
/// A picture filling a shape: the part it is, by its relationship's id, the part of the picture shown (cropped from each side, as
/// fractions), whether it is stretched over the shape or tiled across it, and how see-through it is.
/// </summary>
internal sealed record DrawingPictureFill(string? Embed, string? Link, (double Left, double Top, double Right, double Bottom) Crop, bool Tiled,
                                          (double Left, double Top, double Right, double Bottom) StretchTo, double Opacity) : DrawingFill
{
    public static DrawingPictureFill Of(DocxElement fill)
    {
        var blip = fill.Child(DocxSpaces.A, "blip");
        var crop = fill.Child(DocxSpaces.A, "srcRect");
        var stretch = fill.Child(DocxSpaces.A, "stretch")?.Child(DocxSpaces.A, "fillRect");
        var alpha = blip?.Child(DocxSpaces.A, "alphaModFix")?.Attribute("amt");

        return new DrawingPictureFill(
            blip?.Attribute(DocxSpaces.R, "embed"), blip?.Attribute(DocxSpaces.R, "link"),
            (Fraction(crop?.Attribute("l")), Fraction(crop?.Attribute("t")), Fraction(crop?.Attribute("r")), Fraction(crop?.Attribute("b"))),
            fill.Child(DocxSpaces.A, "tile") is not null,
            (Fraction(stretch?.Attribute("l")), Fraction(stretch?.Attribute("t")), Fraction(stretch?.Attribute("r")), Fraction(stretch?.Attribute("b"))),
            alpha is null ? 1 : (DocxValues.Number(alpha) ?? 100000) / 100000);

        static double Fraction(string? written) => (DocxValues.Number(written) ?? 0) / 100000;
    }
}

/// <summary>Filled as the group holding the shape is.</summary>
internal sealed record DrawingGroupFill : DrawingFill
{
    public static DrawingGroupFill Instance { get; } = new();
}

/// <summary>An arrowhead at an end of a line: its kind, and how wide and long against the line's width.</summary>
internal sealed record DrawingLineEnd(string Kind, string Width, string Length);

/// <summary>
/// How a shape's outline is drawn (20.1.2.2.24 <c>a:ln</c>): how wide, filled in what, dashed how, its ends and corners, single or
/// compound, and its arrowheads.
/// </summary>
internal sealed record DrawingLine(double? Width, DrawingFill? Fill, string? Dash, IReadOnlyList<double>? CustomDash, string? Cap, string? Join,
                                   string? Compound, DrawingLineEnd? Head, DrawingLineEnd? Tail)
{
    public static DrawingLine? Of(DocxElement? line)
    {
        if (line is null) return null;

        var join = line.Child(DocxSpaces.A, "round") is not null ? "round" : line.Child(DocxSpaces.A, "bevel") is not null ? "bevel"
                 : line.Child(DocxSpaces.A, "miter") is not null ? "miter" : null;

        return new DrawingLine(
            DocxValues.Emu(line.Attribute("w")),
            DrawingFill.In(line),
            line.Child(DocxSpaces.A, "prstDash")?.Attribute("val"),
            line.Child(DocxSpaces.A, "custDash") is { } custom
                ? [.. custom.Elements(DocxSpaces.A, "ds").SelectMany(ds => new[] { (DocxValues.Number(ds.Attribute("d")) ?? 0) / 100000, (DocxValues.Number(ds.Attribute("sp")) ?? 0) / 100000 })]
                : null,
            line.Attribute("cap"), join, line.Attribute("cmpd"),
            End(line.Child(DocxSpaces.A, "headEnd")), End(line.Child(DocxSpaces.A, "tailEnd")));

        static DrawingLineEnd? End(DocxElement? end) =>
            end is null || end.Attribute("type") is null or "none" ? null : new DrawingLineEnd(end.Attribute("type")!, end.Attribute("w") ?? "med", end.Attribute("len") ?? "med");
    }

    /// <summary>This line laid over <paramref name="under"/> — what a shape's own line says, over what its style's says.</summary>
    public DrawingLine Over(DrawingLine? under) => under is null ? this : new(
        Width ?? under.Width, Fill ?? under.Fill, Dash ?? under.Dash, CustomDash ?? under.CustomDash, Cap ?? under.Cap, Join ?? under.Join,
        Compound ?? under.Compound, Head ?? under.Head, Tail ?? under.Tail);

    public bool Equals(DrawingLine? other) =>
        other is not null && Width == other.Width && Equals(Fill, other.Fill) && Dash == other.Dash
        && (CustomDash is null ? other.CustomDash is null : other.CustomDash is not null && CustomDash.SequenceEqual(other.CustomDash))
        && Cap == other.Cap && Join == other.Join && Compound == other.Compound && Equals(Head, other.Head) && Equals(Tail, other.Tail);

    public override int GetHashCode() => HashCode.Combine(Width, Fill, Dash, Compound);
}

/// <summary>A shadow a shape casts (<c>a:outerShdw</c>, or <c>a:innerShdw</c> where <paramref name="Inner"/>): its colour, blur, and how far and which way.</summary>
internal sealed record DrawingShadow(DrawingColor? Color, double Blur, double Distance, double Direction, bool Inner, double ScaleX, double ScaleY);

/// <summary>What a shape's effects (<c>a:effectLst</c>) draw round it: a shadow, a glow, soft edges, a reflection.</summary>
internal sealed record DrawingEffects(DrawingShadow? Shadow, (DrawingColor? Color, double Radius)? Glow, double? SoftEdge, (double Distance, double Fade)? Reflection)
{
    public static DrawingEffects? Of(DocxElement? effects)
    {
        if (effects is null) return null;

        DrawingShadow? shadow = null;
        if ((effects.Child(DocxSpaces.A, "outerShdw") ?? effects.Child(DocxSpaces.A, "innerShdw")) is { } cast)
            shadow = new DrawingShadow(DrawingColor.In(cast), DocxValues.Emu(cast.Attribute("blurRad")) ?? 0, DocxValues.Emu(cast.Attribute("dist")) ?? 0,
                DocxValues.Angle(cast.Attribute("dir")) ?? 0, cast.Local == "innerShdw",
                (DocxValues.Number(cast.Attribute("sx")) ?? 100000) / 100000, (DocxValues.Number(cast.Attribute("sy")) ?? 100000) / 100000);

        var glow = effects.Child(DocxSpaces.A, "glow") is { } glowing ? (DrawingColor.In(glowing), DocxValues.Emu(glowing.Attribute("rad")) ?? 0) : ((DrawingColor?, double)?)null;
        var soft = DocxValues.Emu(effects.Child(DocxSpaces.A, "softEdge")?.Attribute("rad"));
        var reflection = effects.Child(DocxSpaces.A, "reflection") is { } reflected
            ? (DocxValues.Emu(reflected.Attribute("dist")) ?? 0, (DocxValues.Number(reflected.Attribute("endPos")) ?? 100000) / 100000)
            : ((double, double)?)null;

        return new DrawingEffects(shadow, glow, soft, reflection);
    }
}

/// <summary>
/// Where a shape stands and how it is turned (<c>a:xfrm</c>), in points: its offset and size, its rotation clockwise in degrees, whether it is
/// mirrored — and, for a group, the space its children are placed in.
/// </summary>
internal sealed record DrawingTransform(double X, double Y, double Width, double Height, double Rotation, bool FlipH, bool FlipV,
                                        double ChildX, double ChildY, double ChildWidth, double ChildHeight)
{
    public static DrawingTransform? Of(DocxElement? transform)
    {
        if (transform is null) return null;

        var offset = transform.Child(DocxSpaces.A, "off");
        var extent = transform.Child(DocxSpaces.A, "ext");
        var childOffset = transform.Child(DocxSpaces.A, "chOff");
        var childExtent = transform.Child(DocxSpaces.A, "chExt");

        var width = DocxValues.Emu(extent?.Attribute("cx")) ?? 0;
        var height = DocxValues.Emu(extent?.Attribute("cy")) ?? 0;

        return new DrawingTransform(
            DocxValues.Emu(offset?.Attribute("x")) ?? 0, DocxValues.Emu(offset?.Attribute("y")) ?? 0, width, height,
            DocxValues.Angle(transform.Attribute("rot")) ?? 0,
            transform.Attribute("flipH") is "1" or "true", transform.Attribute("flipV") is "1" or "true",
            DocxValues.Emu(childOffset?.Attribute("x")) ?? 0, DocxValues.Emu(childOffset?.Attribute("y")) ?? 0,
            DocxValues.Emu(childExtent?.Attribute("cx")) ?? width, DocxValues.Emu(childExtent?.Attribute("cy")) ?? height);
    }
}

/// <summary>Which of the theme's line, fill, effect and font styles a shape takes (<c>wps:style</c>, <c>dsp:style</c>), each with the colour standing for its placeholder.</summary>
internal sealed record DrawingStyleRefs((int Index, DrawingColor? Color)? Line, (int Index, DrawingColor? Color)? Fill, (int Index, DrawingColor? Color)? Effect,
                                       (string Index, DrawingColor? Color)? Font)
{
    public static DrawingStyleRefs? Of(DocxElement? style)
    {
        if (style is null) return null;

        static (int, DrawingColor?)? Ref(DocxElement? reference) =>
            reference is null ? null : (DocxValues.Integer(reference.Attribute("idx")) ?? 0, DrawingColor.In(reference));

        var font = style.Child(DocxSpaces.A, "fontRef");
        return new DrawingStyleRefs(
            Ref(style.Child(DocxSpaces.A, "lnRef")), Ref(style.Child(DocxSpaces.A, "fillRef")), Ref(style.Child(DocxSpaces.A, "effectRef")),
            font is null ? null : (font.Attribute("idx") ?? "minor", DrawingColor.In(font)));
    }
}

/// <summary>
/// How text is set in a shape (<c>a:bodyPr</c>, <c>wps:bodyPr</c>): its insets, where it stands up and down, whether it wraps, which way it
/// runs, its own turn, whether the shape grows to fit it, its columns, and the warp WordArt bends it by.
/// </summary>
internal sealed record DrawingTextBody(double Left, double Top, double Right, double Bottom, string Anchor, bool AnchorCentred, bool Wraps,
                                       string Vertical, double Rotation, bool Upright, string Fit, int Columns, double ColumnSpace, string? Warp,
                                       IReadOnlyList<DrawingGuide> WarpAdjusts)
{
    public static DrawingTextBody Usual { get; } = new(7.2, 3.6, 7.2, 3.6, "t", false, true, "horz", 0, false, "none", 1, 0, null, []);

    public static DrawingTextBody Of(DocxElement? body)
    {
        if (body is null) return Usual;

        var warp = body.Child(DocxSpaces.A, "prstTxWarp");
        var fit = body.Child(DocxSpaces.A, "spAutoFit") is not null ? "shape" : body.Child(DocxSpaces.A, "normAutofit") is not null ? "text" : "none";

        return new DrawingTextBody(
            DocxValues.Emu(body.Attribute("lIns")) ?? 7.2, DocxValues.Emu(body.Attribute("tIns")) ?? 3.6,
            DocxValues.Emu(body.Attribute("rIns")) ?? 7.2, DocxValues.Emu(body.Attribute("bIns")) ?? 3.6,
            body.Attribute("anchor") ?? "t", body.Attribute("anchorCtr") is "1" or "true",
            body.Attribute("wrap") != "none", body.Attribute("vert") ?? "horz",
            DocxValues.Angle(body.Attribute("rot")) ?? 0, body.Attribute("upright") is "1" or "true", fit,
            DocxValues.Integer(body.Attribute("numCol")) ?? 1, DocxValues.Emu(body.Attribute("spcCol")) ?? 0,
            warp?.Attribute("prst"), DrawingGeometryDefinition.Listed(warp?.Child(DocxSpaces.A, "avLst")));
    }

    public bool Equals(DrawingTextBody? other) =>
        other is not null && Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom && Anchor == other.Anchor
        && AnchorCentred == other.AnchorCentred && Wraps == other.Wraps && Vertical == other.Vertical && Rotation == other.Rotation
        && Upright == other.Upright && Fit == other.Fit && Columns == other.Columns && ColumnSpace == other.ColumnSpace && Warp == other.Warp
        && WarpAdjusts.SequenceEqual(other.WarpAdjusts);

    public override int GetHashCode() => HashCode.Combine(Left, Top, Anchor, Vertical, Fit, Warp);
}
