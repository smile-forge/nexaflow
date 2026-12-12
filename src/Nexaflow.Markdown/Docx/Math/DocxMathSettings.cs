namespace Nexaflow.Markdown.Docx;

/// <summary>
/// How a document's formulas are set, as its settings say (<c>m:mathPr</c>, ISO/IEC 29500-1 22.1.2.62): the face they are set in, how a
/// display formula stands on its line and how far it keeps from the paragraph's edges, the room above, below and between display formulas,
/// whether a formula standing apart is set as a display at all, where an n-ary operator's limits go, and how a display formula's lines are
/// carried on. What a document does not say is what Word sets a document it makes with.
/// </summary>
internal sealed record DocxMathSettings
{
    public static DocxMathSettings Usual { get; } = new();

    /// <summary>The face formulas are set in.</summary>
    public string Font { get; init; } = "Cambria Math";

    /// <summary>Where a line broken at a binary operator puts it: <c>before</c> — starting the next line — <c>after</c>, ending this one, or <c>repeat</c>, both.</summary>
    public string BreakBinary { get; init; } = "before";

    /// <summary>What a minus a line is broken at is written as either side of the break where it is written on both: <c>--</c>, <c>-+</c> or <c>+-</c>.</summary>
    public string BreakSubtraction { get; init; } = "--";

    /// <summary>Whether a display formula's fractions are set as small as those of a formula in a line of text.</summary>
    public bool SmallFractions { get; init; }

    /// <summary>Whether a formula standing apart is set as a display — its operators larger, their limits over and under them — rather than as one in a line.</summary>
    public bool DisplayDefaults { get; init; } = true;

    /// <summary>How far a display formula keeps from the start of its paragraph, in points.</summary>
    public double LeftMargin { get; init; }

    /// <summary>How far a display formula keeps from the end of its paragraph, in points.</summary>
    public double RightMargin { get; init; }

    /// <summary>How a display formula stands on its line where it says nothing itself: <c>left</c>, <c>right</c>, <c>center</c> or <c>centerGroup</c>.</summary>
    public string Justification { get; init; } = "centerGroup";

    /// <summary>The room above a paragraph of formulas, in points.</summary>
    public double Before { get; init; }

    /// <summary>The room below a paragraph of formulas, in points.</summary>
    public double After { get; init; }

    /// <summary>The room between the formulas of a paragraph of them, in points.</summary>
    public double Between { get; init; }

    /// <summary>The room between the lines one display formula is broken onto, in points.</summary>
    public double Within { get; init; }

    /// <summary>How far the lines after a display formula's first are set in, in points, where they are not set against its end.</summary>
    public double WrapIndent { get; init; } = 72;

    /// <summary>Whether the lines after a display formula's first are set against its end rather than set in.</summary>
    public bool WrapRight { get; init; }

    /// <summary>Where an integral's limits go: <c>subSup</c>, beside it, or <c>undOvr</c>, under and over it.</summary>
    public string IntegralLimits { get; init; } = "subSup";

    /// <summary>Where the limits of every other n-ary operator go.</summary>
    public string NaryLimits { get; init; } = "undOvr";

    /// <summary>What <paramref name="properties"/> (<c>m:mathPr</c>) says, over what Word sets a document with.</summary>
    public static DocxMathSettings Of(DocxElement? properties)
    {
        if (properties is null) return Usual;

        var read = Usual;
        foreach (var setting in properties.Elements())
        {
            if (setting.Space != DocxSpaces.M) continue;

            var value = DocxMathValues.Val(setting);
            read = setting.Local switch
            {
                "mathFont" when value is { Length: > 0 } => read with { Font = value },
                "brkBin" when value is "before" or "after" or "repeat" => read with { BreakBinary = value },
                "brkBinSub" when value is "--" or "-+" or "+-" => read with { BreakSubtraction = value },
                "smallFrac" => read with { SmallFractions = DocxMathValues.Switch(setting) },
                "dispDef" => read with { DisplayDefaults = DocxMathValues.Switch(setting) },
                "lMargin" => read with { LeftMargin = DocxValues.Twips(value) ?? 0 },
                "rMargin" => read with { RightMargin = DocxValues.Twips(value) ?? 0 },
                "defJc" when value is "left" or "right" or "center" or "centerGroup" => read with { Justification = value },
                "preSp" => read with { Before = DocxValues.Twips(value) ?? 0 },
                "postSp" => read with { After = DocxValues.Twips(value) ?? 0 },
                "interSp" => read with { Between = DocxValues.Twips(value) ?? 0 },
                "intraSp" => read with { Within = DocxValues.Twips(value) ?? 0 },
                "wrapIndent" => read with { WrapIndent = DocxValues.Twips(value) ?? read.WrapIndent },
                "wrapRight" => read with { WrapRight = DocxMathValues.Switch(setting) },
                "intLim" when value is "subSup" or "undOvr" => read with { IntegralLimits = value },
                "naryLim" when value is "subSup" or "undOvr" => read with { NaryLimits = value },
                _ => read,
            };
        }

        return read;
    }
}

/// <summary>What the properties of the maths vocabulary say: each written as its <c>m:val</c>.</summary>
internal static class DocxMathValues
{
    /// <summary>The <c>m:val</c> of <paramref name="element"/>, or null.</summary>
    public static string? Val(DocxElement? element) => element?.Attribute(DocxSpaces.M, "val");

    /// <summary>What an on/off property says: on, written with no value or with <c>on</c>, <c>1</c> or <c>true</c>; off for <c>off</c>, <c>0</c> or <c>false</c>.</summary>
    public static bool Switch(DocxElement element) => Val(element) is not ("off" or "0" or "false");

    /// <summary>What the on/off property <paramref name="local"/> of <paramref name="properties"/> says, or <paramref name="usual"/> where it is not written.</summary>
    public static bool Switch(DocxElement? properties, string local, bool usual) =>
        properties?.Child(DocxSpaces.M, local) is { } element ? Switch(element) : usual;

    /// <summary>The value of the property <paramref name="local"/> of <paramref name="properties"/>, or null where it is not written.</summary>
    public static string? Value(DocxElement? properties, string local) => Val(properties?.Child(DocxSpaces.M, local));

    /// <summary>
    /// The character the property <paramref name="local"/> of <paramref name="properties"/> names — empty where it names none, as a delimiter
    /// left off is written — or <paramref name="usual"/> where it is not written.
    /// </summary>
    public static string Character(DocxElement? properties, string local, string usual) =>
        properties?.Child(DocxSpaces.M, local) is { } element ? Val(element) ?? usual : usual;

    /// <summary>The whole number the property <paramref name="local"/> of <paramref name="properties"/> says, or <paramref name="usual"/>.</summary>
    public static int Integer(DocxElement? properties, string local, int usual) => DocxValues.Integer(Value(properties, local)) ?? usual;
}
