using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// A formula (<c>m:oMath</c>) or a paragraph of them (<c>m:oMathPara</c>), worked out (<see cref="DocxMath"/>): whether it stands apart, on
/// lines of its own, whether it is set as a display, how it stands on its line, the document's settings for formulas, and the look of the
/// text it stands in — what its marks are set in where nothing inside it says.
/// </summary>
internal sealed class DocxMathNode : DocxElement, IDocxWorkedOut
{
    public DocxMathNode(DocxElement element, bool apart, bool display, string justification, DocxMathSettings settings, DocxRunLook look)
        : base(element)
    {
        Apart = apart;
        Display = display;
        Justification = justification;
        Settings = settings;
        Look = look;
    }

    /// <summary>Whether it stands apart from the text, on lines of its own: a paragraph of formulas, or one of its formulas.</summary>
    public bool Apart { get; }

    /// <summary>Whether it is set as a display — its operators larger, their limits over and under them — rather than as a formula in a line.</summary>
    public bool Display { get; }

    /// <summary>How it stands on its line, standing apart: <c>left</c>, <c>right</c>, <c>center</c> or <c>centerGroup</c>.</summary>
    public string Justification { get; }

    public DocxMathSettings Settings { get; }

    /// <summary>The look of the text it stands in: what its marks are set in where nothing inside it says.</summary>
    public DocxRunLook Look { get; }

    /// <summary>Whether it is a paragraph of formulas (<c>m:oMathPara</c>) rather than one formula.</summary>
    public bool IsParagraph => Local == "oMathPara";

    public object? WorkedOut => new DocxWorkedOut([Apart, Display, Justification, Settings, Look]);

    protected override ContentNode Reshaped(ContentNode shape) =>
        new DocxMathNode(new DocxElement(shape, Space, Local, Attributes, Ignored), Apart, Display, Justification, Settings, Look);
}

/// <summary>A formula's run (<c>m:r</c>): the look its <c>w:rPr</c> comes to through the document's styles, and how its maths properties set it.</summary>
internal sealed class DocxMathRun : DocxElement, IDocxWorkedOut
{
    public DocxMathRun(DocxElement element, DocxRunLook look, DocxMathRunStyle style) : base(element)
    {
        Look = look;
        Style = style;
    }

    /// <summary>What its text is set at and in: its size, its colour — and, for ordinary text in the formula, its face and the rest of its look.</summary>
    public DocxRunLook Look { get; }

    public DocxMathRunStyle Style { get; }

    public object? WorkedOut => Look;

    protected override ContentNode Reshaped(ContentNode shape) => new DocxMathRun(new DocxElement(shape, Space, Local, Attributes, Ignored), Look, Style);
}

/// <summary>How a formula's run is set, as its maths properties (<c>m:rPr</c>) say.</summary>
/// <param name="Style"><c>p</c>, <c>b</c>, <c>i</c> or <c>bi</c> — upright, bold, italic, bold italic — or null for the usual: letters italic, the rest upright.</param>
/// <param name="Script"><c>roman</c>, <c>script</c>, <c>fraktur</c>, <c>double-struck</c>, <c>sans-serif</c> or <c>monospace</c> — or null for roman.</param>
/// <param name="Normal">Whether it is ordinary text in the formula (<c>m:nor</c>), set in the run's own face and look rather than as maths.</param>
/// <param name="Literal">Whether its characters are taken literally (<c>m:lit</c>) — what a formula's linear form is told, and nothing drawn is.</param>
/// <param name="Breaks">Whether a display formula's line breaks at it (<c>m:brk</c>).</param>
/// <param name="BreakAlignment">Under which operator of the formula's first line the line it starts is set (<c>m:brk m:alnAt</c>), counted from one; null for none.</param>
/// <param name="Aligns">Whether the formulas of a paragraph of them are set with this run under one another (<c>m:aln</c>).</param>
internal sealed record DocxMathRunStyle(string? Style, string? Script, bool Normal, bool Literal, bool Breaks, int? BreakAlignment, bool Aligns)
{
    public static DocxMathRunStyle Usual { get; } = new(null, null, false, false, false, null, false);

    /// <summary>What <paramref name="properties"/> (<c>m:rPr</c>) says.</summary>
    public static DocxMathRunStyle Of(DocxElement? properties)
    {
        if (properties is null) return Usual;

        var breaking = properties.Child(DocxSpaces.M, "brk");
        return new DocxMathRunStyle(
            DocxMathValues.Value(properties, "sty") is ("p" or "b" or "i" or "bi") and var style ? style : null,
            DocxMathValues.Value(properties, "scr"),
            DocxMathValues.Switch(properties, "nor", false),
            DocxMathValues.Switch(properties, "lit", false),
            breaking is not null,
            DocxValues.Integer(breaking?.Attribute(DocxSpaces.M, "alnAt")),
            DocxMathValues.Switch(properties, "aln", false));
    }
}

/// <summary>
/// A part of a formula's structure — a fraction, a radical, an n-ary operator, scripts, delimiters, a matrix, an accent, a bar, a box, a group
/// character, a limit, a function, an equation array, a phantom — or one of their arguments, with what its properties say
/// (<see cref="Construct"/>) and the look its marks are set in.
/// </summary>
internal sealed class DocxMathElement : DocxElement, IDocxWorkedOut
{
    public DocxMathElement(DocxElement element, DocxMathConstruct construct, DocxRunLook control) : base(element)
    {
        Construct = construct;
        Control = control;
    }

    public DocxMathConstruct Construct { get; }

    /// <summary>
    /// What its marks — a fraction's bar, a radical's sign, delimiters — are set at and in: its control properties (<c>m:ctrlPr</c>), else
    /// what holds it says.
    /// </summary>
    public DocxRunLook Control { get; }

    public object? WorkedOut => Control;

    protected override ContentNode Reshaped(ContentNode shape) =>
        new DocxMathElement(new DocxElement(shape, Space, Local, Attributes, Ignored), Construct, Control);
}

/// <summary>What a part of a formula's structure is, and what its properties say (ISO/IEC 29500-1 22.1.2).</summary>
internal abstract record DocxMathConstruct;

/// <summary>
/// An argument of a part of a formula's structure — <c>e</c>, <c>num</c>, <c>den</c>, <c>sub</c>, <c>sup</c>, <c>deg</c>, <c>lim</c>,
/// <c>fName</c> — and how much larger or smaller than where it stands it is set (<c>m:argSz</c>, from two smaller to two larger).
/// </summary>
internal sealed record DocxMathArgument(string Name, int Size) : DocxMathConstruct;

/// <summary>A fraction (<c>m:f</c>): <c>bar</c>, stacked with a bar; <c>skw</c>, skewed; <c>lin</c>, linear; <c>noBar</c>, stacked without one.</summary>
internal sealed record DocxMathFraction(string Kind) : DocxMathConstruct;

/// <summary>A radical (<c>m:rad</c>), and whether its degree is hidden.</summary>
internal sealed record DocxMathRadical(bool HideDegree) : DocxMathConstruct;

/// <summary>An n-ary operator (<c>m:nary</c>): its character, where its limits go (null for where the document's settings put them), whether it grows with what it operates on, and which limits are hidden.</summary>
internal sealed record DocxMathNary(string Operator, string? Limits, bool Grow, bool HideSubscript, bool HideSuperscript) : DocxMathConstruct;

/// <summary>Scripts on a base: <c>sSub</c>, <c>sSup</c>, <c>sSubSup</c> after it, or <c>sPre</c> before it — and, for both after it, whether they are aligned.</summary>
internal sealed record DocxMathScripts(string Kind, bool Aligned) : DocxMathConstruct;

/// <summary>Delimiters (<c>m:d</c>): its opening, closing and separating characters — each empty for none — whether they grow with what they hold, and whether they match its height rather than standing centred on the axis.</summary>
internal sealed record DocxMathDelimiter(string Begin, string End, string Separator, bool Grow, bool Matched) : DocxMathConstruct;

/// <summary>
/// A matrix (<c>m:m</c>): where its baseline stands (<c>top</c>, <c>center</c>, <c>bot</c>), whether empty cells' placeholders are hidden, the rule
/// and amount of the room between its rows and between its columns as written, the least room between columns in points, and how each
/// column's cells stand in it.
/// </summary>
internal sealed record DocxMathMatrix(string BaseJustification, bool HidePlaceholders, int RowRule, int RowSpacing, int ColumnGapRule, int ColumnGap,
                                      double ColumnSpacing, DocxMathColumns Columns) : DocxMathConstruct;

/// <summary>How the columns of a matrix stand, column by column — <c>left</c>, <c>center</c>, <c>right</c> — compared by what they say.</summary>
internal sealed record DocxMathColumns(IReadOnlyList<string> Justifications)
{
    public static DocxMathColumns None { get; } = new([]);

    /// <summary>How column <paramref name="index"/> stands: as said, else centred.</summary>
    public string Of(int index) => index < Justifications.Count ? Justifications[index] : "center";

    public bool Equals(DocxMathColumns? other) => other is not null && Justifications.SequenceEqual(other.Justifications);

    public override int GetHashCode() => Justifications.Count;
}

/// <summary>A matrix's row (<c>m:mr</c>).</summary>
internal sealed record DocxMathMatrixRow : DocxMathConstruct
{
    public static DocxMathMatrixRow Instance { get; } = new();
}

/// <summary>An accent (<c>m:acc</c>) and its character.</summary>
internal sealed record DocxMathAccent(string Character) : DocxMathConstruct;

/// <summary>A bar over (<c>top</c>) or under its base (<c>m:bar</c>).</summary>
internal sealed record DocxMathBar(bool Top) : DocxMathConstruct;

/// <summary>A box (<c>m:box</c>): whether it emulates an operator, may not be broken, is a differential, aligns the formulas of its paragraph or breaks a line.</summary>
internal sealed record DocxMathBox(bool OperatorEmulator, bool NoBreak, bool Differential, bool Aligns, bool Breaks) : DocxMathConstruct;

/// <summary>A box drawn round its base (<c>m:borderBox</c>): which of its sides are hidden, and which strikes are drawn through it.</summary>
internal sealed record DocxMathBorderBox(bool HideTop, bool HideBottom, bool HideLeft, bool HideRight,
                                         bool StrikeHorizontal, bool StrikeVertical, bool StrikeRising, bool StrikeFalling) : DocxMathConstruct;

/// <summary>A character grouping its base (<c>m:groupChr</c>): the character, over (<c>top</c>) or under (<c>bot</c>) it, and which of the two stands on the baseline (<c>m:vertJc</c>).</summary>
internal sealed record DocxMathGroupCharacter(string Character, string Position, string VerticalJustification) : DocxMathConstruct;

/// <summary>A limit under (<c>m:limLow</c>) or over (<c>m:limUpp</c>) its base.</summary>
internal sealed record DocxMathLimit(bool Lower) : DocxMathConstruct;

/// <summary>A function applied (<c>m:func</c>): its name, and its argument.</summary>
internal sealed record DocxMathFunction : DocxMathConstruct
{
    public static DocxMathFunction Instance { get; } = new();
}

/// <summary>An equation array (<c>m:eqArr</c>): where its baseline stands, whether it is spread to its room, and the rule and amount of the room between its rows as written.</summary>
internal sealed record DocxMathEquationArray(string BaseJustification, bool MaxDistribution, bool ObjectDistribution, int RowRule, int RowSpacing)
    : DocxMathConstruct;

/// <summary>A phantom (<c>m:phant</c>): whether what it holds is shown, which of its extents count for nothing, and whether it is transparent to the spacing round it.</summary>
internal sealed record DocxMathPhantom(bool Show, bool ZeroWidth, bool ZeroAscent, bool ZeroDescent, bool Transparent) : DocxMathConstruct;
